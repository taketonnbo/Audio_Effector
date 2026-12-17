#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/ 配下の PowerShell スクリプト (.ps1) の Windows PowerShell 5.1 互換性を検証する単体テスト。

Windows PowerShell 5.1 環境で頻発する以下の落とし穴を事前に機械検証する:
1. UTF-8 BOM 欠落による日本語文字列の Shift-JIS 誤解釈・パースエラー
2. PowerShell 7 専用構文（&& / || / 三項演算子等）の混入による AST パースエラー
3. git diff --name-only 実行時の core.quotepath=false 欠落による日本語パス 8 進エスケープ
4. [System.IO.File]::WriteAllText 利用時の PowerShell カレントディレクトリ基準パス解決漏れ
5. GitHub Actions ワークフロー (.github/workflows/*.yml, *.yaml) の shell: powershell 配下 run: ブロックへの非 ASCII 文字混入
"""

from __future__ import annotations

import codecs
import json
import re
import subprocess
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
TOOLS_DIR = REPO_ROOT / "tools"
WORKFLOWS_DIR = REPO_ROOT / ".github" / "workflows"
EXCLUDED_DIRS = {"bin", "obj", "__pycache__"}

GIT_DIFF_NAME_ONLY_RE = re.compile(r'diff"\s*,\s*"--name-only"|git\s+diff\s+--name-only', re.IGNORECASE)
YAML_KEY_VALUE_RE = re.compile(r"^([A-Za-z0-9_.-]+)\s*:(?:\s+(.*))?$")
YAML_BLOCK_SCALAR_RE = re.compile(r"^[|>](?:[+-]\d*|\d*[+-]?)?(?:\s+#.*)?$")


def find_ps1_files(root: Path) -> list[Path]:
    """対象ディレクトリ配下の .ps1 ファイル一覧を返す（bin/obj 等は除外）。"""
    result: list[Path] = []
    for path in sorted(root.rglob("*.ps1")):
        if any(part in EXCLUDED_DIRS for part in path.parts):
            continue
        result.append(path)
    return result


def find_workflow_files(root: Path) -> list[Path]:
    """GitHub Actions ワークフロー YAML (.yml / .yaml) 一覧を返す。"""
    if not root.exists():
        return []
    files = list(root.glob("*.yml")) + list(root.glob("*.yaml"))
    return sorted(set(files))


def _parse_yaml_scalar(raw_value: str) -> str:
    """YAML の単一行スカラー値からクォートと末尾コメントを除去する。"""
    val = raw_value.strip()
    if not val:
        return ""
    if val[0] in ("'", '"'):
        quote = val[0]
        end_idx = val.find(quote, 1)
        if end_idx != -1:
            return val[1:end_idx]
        return val[1:]
    comment_idx = val.find(" #")
    if comment_idx != -1:
        val = val[:comment_idx].strip()
    elif val.startswith("#"):
        return ""
    return val


def extract_powershell_run_blocks_from_workflow(text: str) -> list[dict[str, object]]:
    """GitHub Actions ワークフロー YAML から shell: powershell が適用される run: ブロックを抽出する。

    ワークフロー既定 (defaults.run.shell)、ジョブ既定 (jobs.<id>.defaults.run.shell)、
    およびステップ単位の shell 指定・上書きをすべて考慮する。
    """
    blocks: list[dict[str, object]] = []

    workflow_default_shell: str | None = None
    in_workflow_defaults = False
    workflow_defaults_indent = -1
    in_workflow_defaults_run = False
    workflow_defaults_run_indent = -1

    in_jobs = False
    jobs_indent = -1
    current_job: str | None = None
    job_indent = -1
    job_default_shell: str | None = None
    in_job_defaults = False
    job_defaults_indent = -1
    in_job_defaults_run = False
    job_defaults_run_indent = -1

    in_steps = False
    steps_indent = -1
    step_indent = -1
    step_key_indent = -1
    step_index = 0
    step_name = ""
    step_shell: str | None = None
    step_run_lines: list[tuple[int, str]] = []

    collecting_run_block = False
    run_key_indent = -1
    skip_block_indent: int | None = None

    def flush_step() -> None:
        nonlocal step_name, step_shell, step_run_lines, step_key_indent
        if current_job is not None and step_run_lines:
            effective_shell = (
                step_shell
                if step_shell is not None
                else (job_default_shell if job_default_shell is not None else workflow_default_shell)
            )
            if effective_shell == "powershell":
                blocks.append(
                    {
                        "job": current_job,
                        "step_name": step_name or f"step #{step_index}",
                        "lines": list(step_run_lines),
                    }
                )
        step_name = ""
        step_shell = None
        step_run_lines = []
        step_key_indent = -1

    def handle_step_key_value(key: str, raw_val: str, key_indent: int, lineno: int) -> None:
        nonlocal step_key_indent, step_name, step_shell, collecting_run_block, run_key_indent, skip_block_indent
        if step_key_indent == -1:
            step_key_indent = key_indent
        if key_indent != step_key_indent:
            if YAML_BLOCK_SCALAR_RE.fullmatch(raw_val.strip()):
                skip_block_indent = key_indent
            return

        val_stripped = raw_val.strip()
        if key == "name":
            step_name = _parse_yaml_scalar(val_stripped)
        elif key == "shell":
            step_shell = _parse_yaml_scalar(val_stripped).lower()
        elif key == "run":
            if YAML_BLOCK_SCALAR_RE.fullmatch(val_stripped):
                collecting_run_block = True
                run_key_indent = key_indent
            elif val_stripped:
                step_run_lines.append((lineno, val_stripped))
                collecting_run_block = True
                run_key_indent = key_indent
        elif YAML_BLOCK_SCALAR_RE.fullmatch(val_stripped):
            skip_block_indent = key_indent

    for lineno, raw_line in enumerate(text.splitlines(), start=1):
        stripped = raw_line.strip()
        indent = len(raw_line) - len(raw_line.lstrip(" "))

        if skip_block_indent is not None:
            if not stripped or indent > skip_block_indent:
                continue
            skip_block_indent = None

        if collecting_run_block:
            if not stripped or indent > run_key_indent:
                step_run_lines.append((lineno, raw_line))
                continue
            collecting_run_block = False
            run_key_indent = -1

        if not stripped or stripped.startswith("#"):
            continue

        # トップレベルセクションの切り替え
        if indent == 0:
            flush_step()
            in_workflow_defaults = False
            workflow_defaults_indent = -1
            in_workflow_defaults_run = False
            workflow_defaults_run_indent = -1
            in_jobs = False
            jobs_indent = -1
            current_job = None
            job_indent = -1
            job_default_shell = None
            in_job_defaults = False
            job_defaults_indent = -1
            in_job_defaults_run = False
            job_defaults_run_indent = -1
            in_steps = False
            steps_indent = -1
            step_indent = -1
            step_index = 0

            m_top = YAML_KEY_VALUE_RE.match(stripped)
            if m_top:
                top_key = m_top.group(1)
                top_val = (m_top.group(2) or "").strip()
                if top_key == "defaults" and not top_val:
                    in_workflow_defaults = True
                    workflow_defaults_indent = 0
                elif top_key == "jobs" and not top_val:
                    in_jobs = True
                    jobs_indent = 0
                elif YAML_BLOCK_SCALAR_RE.fullmatch(top_val):
                    skip_block_indent = 0
            continue

        # ワークフローレベル defaults.run.shell
        if in_workflow_defaults:
            if indent <= workflow_defaults_indent:
                in_workflow_defaults = False
                in_workflow_defaults_run = False
            else:
                if in_workflow_defaults_run and indent <= workflow_defaults_run_indent:
                    in_workflow_defaults_run = False
                    workflow_defaults_run_indent = -1
                m_kv = YAML_KEY_VALUE_RE.match(stripped)
                if m_kv:
                    k, v = m_kv.group(1), (m_kv.group(2) or "").strip()
                    if not in_workflow_defaults_run and k == "run" and not v:
                        in_workflow_defaults_run = True
                        workflow_defaults_run_indent = indent
                    elif in_workflow_defaults_run and k == "shell":
                        workflow_default_shell = _parse_yaml_scalar(v).lower()
                    elif YAML_BLOCK_SCALAR_RE.fullmatch(v):
                        skip_block_indent = indent
                continue

        if not in_jobs or indent <= jobs_indent:
            continue

        # 新しいジョブ定義の開始
        if job_indent == -1 or indent == job_indent:
            m_job = YAML_KEY_VALUE_RE.match(stripped)
            if m_job:
                flush_step()
                current_job = m_job.group(1)
                job_indent = indent
                job_default_shell = None
                in_job_defaults = False
                job_defaults_indent = -1
                in_job_defaults_run = False
                job_defaults_run_indent = -1
                in_steps = False
                steps_indent = -1
                step_indent = -1
                step_index = 0
                continue

        if current_job is None or indent <= job_indent:
            continue

        # ジョブ内サブセクションの終了判定
        if in_job_defaults and indent <= job_defaults_indent:
            in_job_defaults = False
            job_defaults_indent = -1
            in_job_defaults_run = False
            job_defaults_run_indent = -1
        if in_job_defaults_run and indent <= job_defaults_run_indent:
            in_job_defaults_run = False
            job_defaults_run_indent = -1
        if in_steps and (indent < steps_indent or (indent == steps_indent and not stripped.startswith("-"))):
            flush_step()
            in_steps = False
            steps_indent = -1
            step_indent = -1

        if in_steps:
            is_list_item = stripped == "-" or stripped.startswith("- ")
            if is_list_item and (step_indent == -1 or indent == step_indent):
                flush_step()
                step_indent = indent
                step_index += 1
                after_dash = raw_line[indent + 1:]
                after_stripped = after_dash.lstrip(" ")
                if after_stripped and not after_stripped.startswith("#"):
                    inline_key_indent = indent + 1 + (len(after_dash) - len(after_stripped))
                    m_inline = YAML_KEY_VALUE_RE.match(after_stripped)
                    if m_inline:
                        handle_step_key_value(
                            m_inline.group(1),
                            m_inline.group(2) or "",
                            inline_key_indent,
                            lineno,
                        )
                continue

            if step_indent != -1 and indent > step_indent:
                m_step_kv = YAML_KEY_VALUE_RE.match(stripped)
                if m_step_kv:
                    handle_step_key_value(
                        m_step_kv.group(1),
                        m_step_kv.group(2) or "",
                        indent,
                        lineno,
                    )
            continue

        # ジョブ直下のキー（defaults / steps 等）
        m_job_kv = YAML_KEY_VALUE_RE.match(stripped)
        if m_job_kv:
            k, v = m_job_kv.group(1), (m_job_kv.group(2) or "").strip()
            if in_job_defaults:
                if not in_job_defaults_run and k == "run" and not v:
                    in_job_defaults_run = True
                    job_defaults_run_indent = indent
                elif in_job_defaults_run and k == "shell":
                    job_default_shell = _parse_yaml_scalar(v).lower()
                elif YAML_BLOCK_SCALAR_RE.fullmatch(v):
                    skip_block_indent = indent
            elif k == "defaults" and not v:
                in_job_defaults = True
                job_defaults_indent = indent
            elif k == "steps" and not v:
                in_steps = True
                steps_indent = indent
                step_indent = -1
            elif YAML_BLOCK_SCALAR_RE.fullmatch(v):
                skip_block_indent = indent

    flush_step()
    return blocks


def find_non_ascii_violations_in_workflow(text: str) -> list[dict[str, object]]:
    """ワークフロー YAML 内の shell: powershell 対象 run: ブロックから非 ASCII 文字違反を検出する。"""
    violations: list[dict[str, object]] = []
    for block in extract_powershell_run_blocks_from_workflow(text):
        lines = block["lines"]
        assert isinstance(lines, list)
        for lineno, line_text in lines:
            if not line_text.isascii():
                non_ascii = "".join(dict.fromkeys(ch for ch in line_text if ord(ch) > 127))
                violations.append(
                    {
                        "job": block["job"],
                        "step_name": block["step_name"],
                        "line": lineno,
                        "content": line_text.strip(),
                        "non_ascii_chars": non_ascii,
                    }
                )
    return violations


class PowerShellEncodingTests(unittest.TestCase):
    """tools/ 配下の .ps1 スクリプトの文字コード・Windows PowerShell 5.1 互換性検証テスト。"""

    def test_tools配下の全ps1ファイルがUTF8_BOM付きで正常デコードできること(self) -> None:
        # Arrange
        ps1_files = find_ps1_files(TOOLS_DIR)
        self.assertGreater(len(ps1_files), 0, "tools/ 配下に .ps1 ファイルが見つかりません。")

        # Act & Assert
        for ps1_path in ps1_files:
            rel_path = ps1_path.relative_to(REPO_ROOT).as_posix()
            with self.subTest(file=rel_path):
                raw = ps1_path.read_bytes()
                self.assertTrue(
                    raw.startswith(codecs.BOM_UTF8),
                    f"{rel_path} に UTF-8 BOM がありません。Windows PowerShell 5.1 互換のため UTF-8 (BOM 付き) で保存してください。",
                )
                # BOM 除去後に UTF-8 として正常デコードできることも検証
                decoded = raw[len(codecs.BOM_UTF8):].decode("utf-8")
                self.assertGreater(len(decoded), 0)

    def test_tools配下の全ps1ファイルがPowerShell5_1パーサーで構文エラー0件であること(self) -> None:
        # Arrange
        ps1_files = find_ps1_files(TOOLS_DIR)
        self.assertGreater(len(ps1_files), 0)
        paths_json = json.dumps([str(p) for p in ps1_files], ensure_ascii=False)
        ps_script = (
            "$ErrorActionPreference = 'Stop'; "
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; "
            f"$paths = ConvertFrom-Json '{paths_json}'; "
            "$results = @(); "
            "foreach ($p in $paths) { "
            "  $tokens = $null; $errors = $null; "
            "  [void][System.Management.Automation.Language.Parser]::ParseFile($p, [ref]$tokens, [ref]$errors); "
            "  $errs = @($errors | ForEach-Object { \"$($_.Extent.StartLineNumber): $($_.Message)\" }); "
            "  $results += [ordered]@{ file = $p; errors = $errs }; "
            "}; "
            "ConvertTo-Json -InputObject $results -Depth 4"
        )

        # Act
        proc = subprocess.run(
            ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", ps_script],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            check=False,
        )

        # Assert
        self.assertEqual(proc.returncode, 0, msg=f"PowerShell AST パース実行に失敗しました:\n{proc.stderr}")
        parsed = json.loads(proc.stdout)
        if isinstance(parsed, dict):
            parsed = [parsed]
        for item in parsed:
            with self.subTest(file=item["file"]):
                self.assertEqual(
                    item["errors"],
                    [],
                    msg=f"{item['file']} に Windows PowerShell 5.1 構文エラーがあります: {item['errors']}",
                )

    def test_git_diff_name_only使用時にcore_quotepath_falseが指定されていること(self) -> None:
        # Arrange
        ps1_files = find_ps1_files(TOOLS_DIR)

        # Act & Assert
        for ps1_path in ps1_files:
            rel_path = ps1_path.relative_to(REPO_ROOT).as_posix()
            text = ps1_path.read_text(encoding="utf-8-sig")
            for lineno, line in enumerate(text.splitlines(), start=1):
                if GIT_DIFF_NAME_ONLY_RE.search(line):
                    with self.subTest(file=rel_path, line=lineno):
                        self.assertIn(
                            "core.quotepath=false",
                            line,
                            msg=(
                                f"{rel_path}:{lineno} の git diff --name-only に core.quotepath=false がありません。"
                                "日本語パス（設計/ 配下等）の 8 進エスケープを防ぐため -c core.quotepath=false を付与してください。"
                            ),
                        )

    def test_WriteAllText使用時にPowerShellカレントディレクトリ基準のパス解決を行っていること(self) -> None:
        # Arrange
        ps1_files = find_ps1_files(TOOLS_DIR)

        # Act & Assert
        for ps1_path in ps1_files:
            rel_path = ps1_path.relative_to(REPO_ROOT).as_posix()
            text = ps1_path.read_text(encoding="utf-8-sig")
            if "[System.IO.File]::WriteAllText" not in text:
                continue
            with self.subTest(file=rel_path):
                self.assertIn(
                    "GetUnresolvedProviderPathFromPSPath",
                    text,
                    msg=(
                        f"{rel_path} は [System.IO.File]::WriteAllText を使用していますが "
                        "GetUnresolvedProviderPathFromPSPath による PowerShell カレントディレクトリ基準のパス解決が見つかりません。"
                    ),
                )

    def test_GitHub_Actionsワークフローのpowershellステップに非ASCII文字が混入していないこと(self) -> None:
        # Arrange
        workflow_files = find_workflow_files(WORKFLOWS_DIR)
        self.assertGreater(len(workflow_files), 0, ".github/workflows/ 配下にワークフロー YAML が見つかりません。")

        # Act & Assert
        for wf_path in workflow_files:
            rel_path = wf_path.relative_to(REPO_ROOT).as_posix()
            with self.subTest(file=rel_path):
                text = wf_path.read_text(encoding="utf-8")
                violations = find_non_ascii_violations_in_workflow(text)
                if violations:
                    details = "\n".join(
                        f"  - {rel_path}:{v['line']} [job={v['job']} / step={v['step_name']}] "
                        f"非ASCII({v['non_ascii_chars']}): {v['content']}"
                        for v in violations
                    )
                    self.fail(
                        f"{rel_path} の shell: powershell 対象 run: ブロックに非 ASCII 文字が混入しています。"
                        "GitHub Actions の Windows PowerShell 5.1 は UTF-8 BOM なしで一時スクリプトを実行するため、"
                        "ASCII のみで記述してください。\n"
                        f"{details}"
                    )


class GitHubActionsPowerShellAsciiDetectionTests(unittest.TestCase):
    """GitHub Actions ワークフロー YAML の shell: powershell 非 ASCII 検知ロジック単体テスト。"""

    def test_ジョブdefaults継承とステップ単位shell指定の非ASCII混入を検知すること(self) -> None:
        # Arrange
        yaml_text = """
name: Sample CI
on:
  schedule:
    # ワークフロー YAML コメントの日本語は run: ブロック外なので許容
    - cron: '0 23 * * 0'

jobs:
  job-inherited:
    runs-on: windows-latest
    defaults:
      run:
        shell: powershell
    steps:
      - name: 日本語ステップ名自体は許容
        run: |
          Write-Host "ASCII only"
      - name: Inherited multiline non-ASCII
        run: |
          # 日本語コメント混入
          Write-Host "テスト"
      - name: Inherited single-line non-ASCII
        run: Write-Host "単一行エラー"
      - name: Overridden with pwsh
        shell: pwsh
        run: |
          Write-Host "pwsh は UTF-8 のため対象外"
      - name: Overridden with bash
        shell: bash
        run: echo "bash も対象外"

  job-step-level:
    runs-on: windows-latest
    steps:
      - name: Step explicit shell after run
        run: |
          Write-Host "後置shell指定の検知"
        shell: powershell
      - run: Write-Host "ダッシュ直後run指定の検知"
        shell: 'PowerShell'
      - name: Default non-powershell step
        run: |
          Write-Host "shell未指定は対象外"
"""

        # Act
        violations = find_non_ascii_violations_in_workflow(yaml_text)

        # Assert
        summary = [(v["job"], v["step_name"]) for v in violations]
        self.assertEqual(
            summary,
            [
                ("job-inherited", "Inherited multiline non-ASCII"),
                ("job-inherited", "Inherited multiline non-ASCII"),
                ("job-inherited", "Inherited single-line non-ASCII"),
                ("job-step-level", "Step explicit shell after run"),
                ("job-step-level", "step #2"),
            ],
        )

    def test_ワークフローレベルdefaultsのshell_powershell継承も検知し非runブロックスカラーを誤認しないこと(self) -> None:
        # Arrange
        yaml_text = """
name: Workflow Default Shell
defaults:
  run:
    shell: powershell

jobs:
  build:
    if: >-
      github.event_name == 'push'
    runs-on: windows-latest
    steps:
      - name: Cache
        uses: actions/cache@v4
        with:
          restore-keys: |
            nuget-日本語キー
      - name: Build step
        run: |
          Write-Host "ワークフロー既定継承の検知"
"""

        # Act
        violations = find_non_ascii_violations_in_workflow(yaml_text)

        # Assert
        self.assertEqual(len(violations), 1)
        self.assertEqual(violations[0]["job"], "build")
        self.assertEqual(violations[0]["step_name"], "Build step")
        self.assertIn("ワークフロー既定継承の検知", str(violations[0]["content"]))


if __name__ == "__main__":
    unittest.main()
