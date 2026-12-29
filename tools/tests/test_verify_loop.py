#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/verify_loop.ps1 の並列ワークツリー対応・比較ベース解決・ビルド Mutex 保護の検証テスト。"""

from __future__ import annotations

import codecs
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
import uuid
from pathlib import Path

_TESTS_DIR = str(Path(__file__).resolve().parent)
if _TESTS_DIR not in sys.path:
    sys.path.insert(0, _TESTS_DIR)
from _ps_session import PowerShellSession

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
VERIFY_LOOP = REPO_ROOT / "tools" / "verify_loop.ps1"

_SHARED_PS_SESSION: PowerShellSession | None = None


def _cleanup_shared_ps_session(session: PowerShellSession) -> None:
    global _SHARED_PS_SESSION
    session.close()
    if _SHARED_PS_SESSION is session:
        _SHARED_PS_SESSION = None
_VERIFY_LOOP_PRELOADED_FUNCTIONS = [
    "Stop-ProcessTree",
    "Invoke-ExternalCommand",
    "Test-IsGitWorktree",
    "Resolve-BaseMergeCommit",
    "Invoke-WithBuildLock",
    "Remove-AgentBuildDir",
    "Get-ChangedFiles",
    "New-GateResult",
    "Invoke-PythonToolsTestGate",
    "Invoke-LicenseSyncGate",
    "Invoke-CommitMessageGate",
    "Invoke-DddArchitectureGate",
    "Invoke-UseCaseMappingGate",
    "Invoke-CanonGuardGate",
    "Invoke-TestTraitsCheck",
    "Invoke-SpecSyncGate",
]


def _run_git(args: list[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    result = subprocess.run(
        ["git", *args],
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )
    if result.returncode != 0:
        raise AssertionError(
            f"git {' '.join(args)} failed (code={result.returncode}):\nSTDOUT:\n{result.stdout}\nSTDERR:\n{result.stderr}"
        )
    return result


def _run_ps_command(script: str, cwd: Path, timeout: int = 30) -> subprocess.CompletedProcess[str]:
    if _SHARED_PS_SESSION is not None:
        return _SHARED_PS_SESSION.run_command(script, cwd=cwd, timeout=timeout)
    cmd = [
        "powershell",
        "-NoProfile",
        "-ExecutionPolicy",
        "Bypass",
        "-Command",
        script,
    ]
    return subprocess.run(
        cmd,
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
        check=False,
    )


def _is_pid_alive(pid: int) -> bool:
    """Windows 環境で指定 PID のプロセスがまだ生存しているかを返す。"""
    if pid <= 0:
        return False
    res = subprocess.run(
        ["tasklist", "/FI", f"PID eq {pid}", "/FO", "CSV", "/NH"],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )
    return f'"{pid}"' in res.stdout


def _run_ps1_file(script_path: Path, args: list[str], cwd: Path, timeout: int = 30) -> subprocess.CompletedProcess[str]:
    cmd = [
        "powershell",
        "-NoProfile",
        "-ExecutionPolicy",
        "Bypass",
        "-File",
        str(script_path),
        *args,
    ]
    return subprocess.run(
        cmd,
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=timeout,
        check=False,
    )


def _ps_loader_snippet(ps1_path: Path, function_names: list[str], *, force_reload: bool = False) -> str:
    """verify_loop.ps1 から指定関数群のみを AST 抽出してロードする PowerShell スニペットを返す。

    常駐セッションで全対象関数をプリロード済みの場合は空文字列を返し、AST 再パースを回避する。
    別プロセス (subprocess.Popen) へ渡す場合は force_reload=True を指定する。
    """
    if (
        not force_reload
        and _SHARED_PS_SESSION is not None
        and ps1_path.resolve() == VERIFY_LOOP.resolve()
        and set(function_names).issubset(_VERIFY_LOOP_PRELOADED_FUNCTIONS)
    ):
        return ""
    names_literal = ", ".join(f"'{name}'" for name in function_names)
    escaped_path = str(ps1_path).replace("'", "''")
    return f"""
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile('{escaped_path}', [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) {{ throw "Parse errors: $($errors | Out-String)" }}
$targetNames = @({names_literal})
$funcs = $ast.FindAll({{ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and ($targetNames -contains $n.Name) }}, $false)
foreach ($f in $funcs) {{ Invoke-Expression $f.Extent.Text }}
"""


def _wait_for_file(path: Path, timeout_sec: float = 15.0) -> bool:
    deadline = time.monotonic() + timeout_sec
    while time.monotonic() < deadline:
        if path.exists():
            return True
        time.sleep(0.025)
    return False


def _wait_for_pid_file(path: Path, timeout_sec: float = 10.0) -> int | None:
    deadline = time.monotonic() + timeout_sec
    while time.monotonic() < deadline:
        if path.is_file():
            try:
                raw = path.read_text(encoding="utf-8").strip()
                if raw:
                    pid = int(raw)
                    if pid > 0:
                        return pid
            except (OSError, ValueError):
                pass
        time.sleep(0.025)
    return None


class VerifyLoopParallelWorktreeTests(unittest.TestCase):
    """tools/verify_loop.ps1 の構文・比較ベース解決・JSON スキーマ・Mutex 保護テスト。"""

    _tpl_tmp: tempfile.TemporaryDirectory[str]
    _tpl_minimal: Path
    _tpl_origin: Path
    _tpl_repo: Path
    _tpl_pusher: Path
    _tpl_c1: str
    _tpl_c2: str

    @classmethod
    def setUpClass(cls) -> None:
        global _SHARED_PS_SESSION
        session = PowerShellSession()
        _SHARED_PS_SESSION = session
        cls.addClassCleanup(_cleanup_shared_ps_session, session)
        session.preload_ast_functions(VERIFY_LOOP, _VERIFY_LOOP_PRELOADED_FUNCTIONS)

        tpl_tmp = tempfile.TemporaryDirectory(prefix="ae_vloop_tpl_")
        cls.addClassCleanup(tpl_tmp.cleanup)
        cls._tpl_tmp = tpl_tmp
        tpl_root = Path(tpl_tmp.name)

        # 最小ローカルリポジトリテンプレートを構築
        min_dir = tpl_root / "minimal_repo"
        min_dir.mkdir(parents=True, exist_ok=True)
        _run_git(["init", "-b", "develop"], cwd=min_dir)
        _run_git(["config", "user.name", "Test User"], cwd=min_dir)
        _run_git(["config", "user.email", "test@example.com"], cwd=min_dir)
        (min_dir / "file.txt").write_text("v1\n", encoding="utf-8")
        _run_git(["add", "."], cwd=min_dir)
        _run_git(["commit", "-m", "chore: init"], cwd=min_dir)
        _run_git(["checkout", "-b", "feat/min-test"], cwd=min_dir)
        cls._tpl_minimal = min_dir

        # origin 乖離サンドボックステンプレートを構築（worktree は絶対パス依存のため各テストで作成）
        origin_dir = tpl_root / "origin.git"
        repo_dir = tpl_root / "repo"
        pusher_dir = tpl_root / "pusher"
        _run_git(["init", "--bare", str(origin_dir)], cwd=tpl_root)
        _run_git(["clone", str(origin_dir), str(repo_dir)], cwd=tpl_root)
        _run_git(["config", "user.name", "Test User"], cwd=repo_dir)
        _run_git(["config", "user.email", "test@example.com"], cwd=repo_dir)
        _run_git(["checkout", "-b", "develop"], cwd=repo_dir)
        (repo_dir / "file.txt").write_text("v1\n", encoding="utf-8")
        _run_git(["add", "."], cwd=repo_dir)
        _run_git(["commit", "-m", "chore: c1"], cwd=repo_dir)
        _run_git(["push", "-u", "origin", "develop"], cwd=repo_dir)
        cls._tpl_c1 = _run_git(["rev-parse", "HEAD"], cwd=repo_dir).stdout.strip()

        _run_git(["clone", str(origin_dir), str(pusher_dir)], cwd=tpl_root)
        _run_git(["config", "user.name", "Test User"], cwd=pusher_dir)
        _run_git(["config", "user.email", "test@example.com"], cwd=pusher_dir)
        _run_git(["checkout", "develop"], cwd=pusher_dir)
        (pusher_dir / "file.txt").write_text("v2\n", encoding="utf-8")
        _run_git(["add", "."], cwd=pusher_dir)
        _run_git(["commit", "-m", "chore: c2"], cwd=pusher_dir)
        _run_git(["push", "origin", "develop"], cwd=pusher_dir)
        cls._tpl_c2 = _run_git(["rev-parse", "HEAD"], cwd=pusher_dir).stdout.strip()

        _run_git(["fetch", "origin", "develop"], cwd=repo_dir)
        _run_git(["checkout", "-b", "feat/main-work", "origin/develop"], cwd=repo_dir)
        (repo_dir / "work.txt").write_text("main work\n", encoding="utf-8")
        _run_git(["add", "."], cwd=repo_dir)
        _run_git(["commit", "-m", "feat: main work"], cwd=repo_dir)

        cls._tpl_origin = origin_dir
        cls._tpl_repo = repo_dir
        cls._tpl_pusher = pusher_dir

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_vloop_test_")
        self.base_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _create_minimal_local_repo(self, name: str = "minimal_repo") -> Path:
        """origin や linked worktree を伴わない最小ローカル git リポジトリをテンプレートから高速複製する。"""
        repo_dir = self.base_dir / name
        shutil.copytree(self._tpl_minimal, repo_dir)
        return repo_dir

    def _create_diverged_origin_sandbox(self) -> dict[str, Path | str]:
        """ローカル develop が古く、origin/develop が 1 コミット進んだサンドボックスとワークツリーを構築する。"""
        origin_dir = self.base_dir / "origin.git"
        repo_dir = self.base_dir / "repo"
        pusher_dir = self.base_dir / "pusher"

        shutil.copytree(self._tpl_origin, origin_dir)
        shutil.copytree(self._tpl_repo, repo_dir)
        shutil.copytree(self._tpl_pusher, pusher_dir)
        _run_git(["remote", "set-url", "origin", str(origin_dir)], cwd=repo_dir)
        _run_git(["remote", "set-url", "origin", str(origin_dir)], cwd=pusher_dir)

        # linked worktree を origin/develop (C2) から作成
        wt_dir = repo_dir / ".agent_worktrees" / "issue-999"
        wt_dir.parent.mkdir(parents=True, exist_ok=True)
        _run_git(["worktree", "add", "-b", "feat/999-wt-test", str(wt_dir), "origin/develop"], cwd=repo_dir)
        (wt_dir / "wt.txt").write_text("wt work\n", encoding="utf-8")
        _run_git(["add", "."], cwd=wt_dir)
        _run_git(["commit", "-m", "feat: wt work"], cwd=wt_dir)

        return {
            "origin_dir": origin_dir,
            "repo_dir": repo_dir,
            "pusher_dir": pusher_dir,
            "wt_dir": wt_dir,
            "c1": self._tpl_c1,
            "c2": self._tpl_c2,
        }

    def test_エンコーディングとPowerShell51構文および新規パラメータ定義が正しいこと(self) -> None:
        # Arrange & Act: UTF-8 with BOM & CRLF 検証
        raw = VERIFY_LOOP.read_bytes()
        self.assertTrue(raw.startswith(codecs.BOM_UTF8), "verify_loop.ps1 に UTF-8 BOM がありません。")
        decoded = raw[len(codecs.BOM_UTF8):].decode("utf-8")
        self.assertIn("\r\n", decoded, "verify_loop.ps1 は CRLF で保存されている必要があります。")
        self.assertNotIn("\n", decoded.replace("\r\n", ""), "verify_loop.ps1 に LF のみの行が混在しています。")

        # Act: PowerShell 5.1 AST パーサーで構文エラーとパラメータ定義・ヘルプを検証
        escaped_path = str(VERIFY_LOOP).replace("'", "''")
        ps_script = f"""
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile('{escaped_path}', [ref]$tokens, [ref]$errors)
$params = @{{}}
foreach ($p in $ast.ParamBlock.Parameters) {{
    $params[$p.Name.VariablePath.UserPath] = if ($null -ne $p.DefaultValue) {{ $p.DefaultValue.Extent.Text }} else {{ $null }}
}}
$pyGateFunc = $ast.FindAll({{ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Invoke-PythonToolsTestGate' }}, $false) | Select-Object -First 1
$pyGateParams = @{{}}
if ($null -ne $pyGateFunc -and $null -ne $pyGateFunc.Body.ParamBlock) {{
    foreach ($p in $pyGateFunc.Body.ParamBlock.Parameters) {{
        $pyGateParams[$p.Name.VariablePath.UserPath] = if ($null -ne $p.DefaultValue) {{ $p.DefaultValue.Extent.Text }} else {{ $null }}
    }}
}}
[PSCustomObject]@{{
    error_count    = $errors.Count
    errors         = @($errors | ForEach-Object {{ $_.Message }})
    params         = $params
    py_gate_params = $pyGateParams
}} | ConvertTo-Json -Depth 4
"""
        res = _run_ps_command(ps_script, cwd=REPO_ROOT)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        data = json.loads(res.stdout)

        # Assert
        self.assertEqual(data["error_count"], 0, msg=f"構文エラー: {data['errors']}")
        params = data["params"]
        for expected in (
            "PreferOriginBase",
            "FetchBase",
            "TestTimeoutSeconds",
            "BuildTimeoutSeconds",
            "BuildLockTimeoutSeconds",
            "NoBuildLock",
            "PythonTestTimeoutSeconds",
            "SkipLicenseSync",
            "StrictAllLicenses",
            "SkipCommitMessageCheck",
            "SkipDddCheck",
            "StrictAllDdd",
            "SkipUseCaseMappingCheck",
            "StrictAllUseCaseMapping",
        ):
            self.assertIn(expected, params, msg=f"パラメータ -{expected} が未定義です。")
        self.assertEqual(params["TestTimeoutSeconds"], "480")
        self.assertEqual(params["BuildTimeoutSeconds"], "180")
        self.assertEqual(params["BuildLockTimeoutSeconds"], "300")
        self.assertEqual(params["PythonTestTimeoutSeconds"], "600")
        self.assertEqual(data["py_gate_params"].get("TimeoutSeconds"), "600")

        # Assert: コメントベースヘルプ (.PARAMETER) の既定値記載が実装値と一致すること
        self.assertIn(".PARAMETER TestTimeoutSeconds\r\n    dotnet test のタイムアウト秒数 (既定: 480)", decoded)
        self.assertIn(".PARAMETER BuildTimeoutSeconds\r\n    dotnet build のタイムアウト秒数 (既定: 180)", decoded)
        self.assertIn(".PARAMETER PythonTestTimeoutSeconds\r\n    Python ツール単体テスト (Gate 5) のタイムアウト秒数 (既定: 600)", decoded)

    def test_比較ベース解決が通常リポジトリとワークツリーおよびフォールバックで正しく動作すること(self) -> None:
        # Arrange
        sb = self._create_diverged_origin_sandbox()
        repo_dir = Path(sb["repo_dir"])
        wt_dir = Path(sb["wt_dir"])

        # origin リモートを持たないローカル専用リポジトリも作成
        local_only = self.base_dir / "local_only"
        local_only.mkdir()
        _run_git(["init"], cwd=local_only)
        _run_git(["config", "user.name", "Test User"], cwd=local_only)
        _run_git(["config", "user.email", "test@example.com"], cwd=local_only)
        _run_git(["checkout", "-b", "develop"], cwd=local_only)
        (local_only / "a.txt").write_text("local\n", encoding="utf-8")
        _run_git(["add", "."], cwd=local_only)
        _run_git(["commit", "-m", "chore: local"], cwd=local_only)
        local_hash = _run_git(["rev-parse", "HEAD"], cwd=local_only).stdout.strip()
        _run_git(["checkout", "-b", "feat/local-only"], cwd=local_only)

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "Test-IsGitWorktree", "Resolve-BaseMergeCommit"],
        )
        ps_script = loader + f"""
$rNormalDefault = Resolve-BaseMergeCommit -BaseRef 'develop' -WorkingDirectory '{str(repo_dir).replace("'", "''")}'
$rNormalPrefer  = Resolve-BaseMergeCommit -BaseRef 'develop' -PreferOriginBase -WorkingDirectory '{str(repo_dir).replace("'", "''")}'
$rWorktreeAuto  = Resolve-BaseMergeCommit -BaseRef 'develop' -WorkingDirectory '{str(wt_dir).replace("'", "''")}'
$rFallback      = Resolve-BaseMergeCommit -BaseRef 'develop' -PreferOriginBase -WorkingDirectory '{str(local_only).replace("'", "''")}'
[PSCustomObject]@{{
    normal_default = $rNormalDefault
    normal_prefer  = $rNormalPrefer
    worktree_auto  = $rWorktreeAuto
    fallback       = $rFallback
}} | ConvertTo-Json -Depth 4
"""
        # Act
        res = _run_ps_command(ps_script, cwd=REPO_ROOT)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        out = json.loads(res.stdout)

        # Assert: 通常リポジトリで -PreferOriginBase なし → ローカル develop (C1)
        self.assertTrue(out["normal_default"]["Success"])
        self.assertEqual(out["normal_default"]["ResolvedRef"], "develop")
        self.assertEqual(out["normal_default"]["MergeBase"], sb["c1"])

        # Assert: 通常リポジトリで -PreferOriginBase あり → origin/develop (C2)
        self.assertTrue(out["normal_prefer"]["Success"])
        self.assertEqual(out["normal_prefer"]["ResolvedRef"], "origin/develop")
        self.assertEqual(out["normal_prefer"]["MergeBase"], sb["c2"])

        # Assert: ワークツリー内実行（-PreferOriginBase 未指定） → 自動で origin/develop (C2) を優先
        self.assertTrue(out["worktree_auto"]["Success"])
        self.assertEqual(out["worktree_auto"]["ResolvedRef"], "origin/develop")
        self.assertEqual(out["worktree_auto"]["MergeBase"], sb["c2"])

        # Assert: origin/develop 不在時はローカル develop へフォールバック
        self.assertTrue(out["fallback"]["Success"])
        self.assertEqual(out["fallback"]["ResolvedRef"], "develop")
        self.assertEqual(out["fallback"]["MergeBase"], local_hash)

    def test_FetchBase指定時にリモート最新コミットを取得して比較ベースを解決できること(self) -> None:
        # Arrange
        sb = self._create_diverged_origin_sandbox()
        pusher_dir = Path(sb["pusher_dir"])
        wt_dir = Path(sb["wt_dir"])

        # リモート (origin/develop) にさらに C3 を push する（wt_dir からはまだ未 fetch）
        (pusher_dir / "file.txt").write_text("v3\n", encoding="utf-8")
        _run_git(["add", "."], cwd=pusher_dir)
        _run_git(["commit", "-m", "chore: c3"], cwd=pusher_dir)
        _run_git(["push", "origin", "develop"], cwd=pusher_dir)
        c3_hash = _run_git(["rev-parse", "HEAD"], cwd=pusher_dir).stdout.strip()

        before_ref = _run_git(["rev-parse", "origin/develop"], cwd=wt_dir).stdout.strip()
        self.assertEqual(before_ref, sb["c2"])

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "Test-IsGitWorktree", "Resolve-BaseMergeCommit"],
        )
        ps_script = loader + f"""
$res = Resolve-BaseMergeCommit -BaseRef 'develop' -PreferOriginBase -FetchBase -WorkingDirectory '{str(wt_dir).replace("'", "''")}'
$res | ConvertTo-Json -Depth 4
"""
        # Act
        res = _run_ps_command(ps_script, cwd=REPO_ROOT)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        data = json.loads(res.stdout)

        # Assert: fetch によって origin/develop が C3 へ更新され、解決も成功していること
        self.assertTrue(data["Success"], msg=data.get("Error"))
        self.assertEqual(data["ResolvedRef"], "origin/develop")
        after_ref = _run_git(["rev-parse", "origin/develop"], cwd=wt_dir).stdout.strip()
        self.assertEqual(after_ref, c3_hash)

    def test_JsonOut相対パス解決とワークツリー拡張JSONスキーマが正しく出力されること(self) -> None:
        # Arrange: サンドボックスのワークツリーに verify_loop.ps1 を配置
        sb = self._create_diverged_origin_sandbox()
        wt_dir = Path(sb["wt_dir"])
        wt_tools = wt_dir / "tools"
        wt_tools.mkdir(parents=True, exist_ok=True)
        wt_script = wt_tools / "verify_loop.ps1"
        shutil.copy2(VERIFY_LOOP, wt_script)

        # カレントディレクトリを別ディレクトリにして相対 -JsonOut の解決を確認
        caller_cwd = self.base_dir / "caller_cwd"
        caller_cwd.mkdir(parents=True, exist_ok=True)
        rel_json = Path("nested") / "verify_report.json"

        # Act: -Full と -TestFilter の併用で Preflight を即終了させつつ JSON 出力をエンドツーエンド検証
        res = _run_ps1_file(
            wt_script,
            ["-Full", "-TestFilter", "DummyFilter", "-JsonOut", str(rel_json)],
            cwd=caller_cwd,
        )

        # Assert: exit code 1 (Preflight 失敗) だが JSON はカレントディレクトリ基準で生成される
        self.assertEqual(res.returncode, 1, msg=res.stdout + "\n" + res.stderr)
        expected_json_path = caller_cwd / rel_json
        self.assertTrue(expected_json_path.is_file(), msg=f"JSON が期待パスに生成されていません: {expected_json_path}")

        report = json.loads(expected_json_path.read_text(encoding="utf-8"))
        for key in (
            "worktree_path",
            "branch_name",
            "resolved_base_ref",
            "resolved_base_commit",
            "build_lock_wait_seconds",
            "overall_passed",
            "exit_code",
            "gates",
        ):
            self.assertIn(key, report, msg=f"JSON レポートに必須キー '{key}' がありません。")

        self.assertEqual(Path(report["worktree_path"]).resolve(), wt_dir.resolve())
        self.assertEqual(report["branch_name"], "feat/999-wt-test")
        self.assertEqual(report["resolved_base_ref"], "origin/develop")
        self.assertEqual(report["resolved_base_commit"], sb["c2"])
        self.assertIsInstance(report["build_lock_wait_seconds"], (int, float))
        self.assertFalse(report["overall_passed"])
        self.assertEqual(report["exit_code"], 1)

    def test_ビルドロックMutexが並列実行を直列化しタイムアウトとAbandonedMutexを安全に処理すること(self) -> None:
        loader = _ps_loader_snippet(VERIFY_LOOP, ["Invoke-WithBuildLock"])

        # 1) 並列直列化と待機秒数計測の検証（2 段階ハンドシェイクで起動遅延依存を排除）
        with self.subTest(case="serialization_and_wait_seconds"):
            mutex_name = f"Local\\AudioEffector_TestLock_{uuid.uuid4().hex}"
            holder_ready_file = self.base_dir / "holder_ready.flag"
            waiter_ready_file = self.base_dir / "waiter_ready.flag"
            escaped_holder_ready = str(holder_ready_file).replace("'", "''")
            escaped_waiter_ready = str(waiter_ready_file).replace("'", "''")
            holder_script = f"""
$m = New-Object System.Threading.Mutex($false, '{mutex_name}')
$acquired = $m.WaitOne(5000, $false)
if (-not $acquired) {{ exit 2 }}
try {{
    [System.IO.File]::WriteAllText('{escaped_holder_ready}', 'ready')
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while (-not [System.IO.File]::Exists('{escaped_waiter_ready}') -and [DateTime]::UtcNow -lt $deadline) {{
        Start-Sleep -Milliseconds 25
    }}
    if (-not [System.IO.File]::Exists('{escaped_waiter_ready}')) {{
        exit 3
    }}
    Start-Sleep -Milliseconds 900
}} finally {{
    $m.ReleaseMutex()
    $m.Dispose()
}}
"""
            holder_proc = subprocess.Popen(
                ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", holder_script],
                cwd=str(REPO_ROOT),
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
            )
            try:
                self.assertTrue(_wait_for_file(holder_ready_file), "ロック保持プロセスの起動待機に失敗しました。")
                waiter_script = loader + f"""
[System.IO.File]::WriteAllText('{escaped_waiter_ready}', 'ready')
$res = Invoke-WithBuildLock -MutexName '{mutex_name}' -TimeoutSeconds 10 -Action {{ 'build_ok' }}
$res | ConvertTo-Json -Depth 4
"""
                waiter_res = _run_ps_command(waiter_script, cwd=REPO_ROOT)
                self.assertEqual(waiter_res.returncode, 0, msg=waiter_res.stdout + "\n" + waiter_res.stderr)
                payload = json.loads(waiter_res.stdout)
                self.assertTrue(payload["Acquired"])
                self.assertFalse(payload["TimedOut"])
                self.assertFalse(payload["WasAbandoned"])
                self.assertEqual(payload["Result"], "build_ok")
                self.assertGreaterEqual(payload["WaitSeconds"], 0.4)
                self.assertEqual(holder_proc.wait(timeout=15), 0, "ロック保持プロセスが異常終了しました。")
            finally:
                if holder_proc.poll() is None:
                    try:
                        holder_proc.wait(timeout=15)
                    except subprocess.TimeoutExpired:
                        holder_proc.kill()
                        holder_proc.wait(timeout=5)

        # 2) ロック取得タイムアウトの検証
        with self.subTest(case="timeout"):
            mutex_name = f"Local\\AudioEffector_TestLock_{uuid.uuid4().hex}"
            ready_file = self.base_dir / "timeout_holder_ready.flag"
            holder_script = f"""
$m = New-Object System.Threading.Mutex($false, '{mutex_name}')
$acquired = $m.WaitOne(5000, $false)
if (-not $acquired) {{ exit 2 }}
try {{
    [System.IO.File]::WriteAllText('{str(ready_file).replace("'", "''")}', 'ready')
    Start-Sleep -Seconds 30
}} finally {{
    $m.ReleaseMutex()
    $m.Dispose()
}}
"""
            holder_proc = subprocess.Popen(
                ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", holder_script],
                cwd=str(REPO_ROOT),
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
            )
            try:
                self.assertTrue(_wait_for_file(ready_file), "タイムアウト用ロック保持プロセスの起動待機に失敗しました。")
                waiter_script = loader + f"""
$res = Invoke-WithBuildLock -MutexName '{mutex_name}' -TimeoutSeconds 1 -Action {{ 'should_not_run' }}
$res | ConvertTo-Json -Depth 4
"""
                waiter_res = _run_ps_command(waiter_script, cwd=REPO_ROOT)
                self.assertEqual(waiter_res.returncode, 0, msg=waiter_res.stdout + "\n" + waiter_res.stderr)
                payload = json.loads(waiter_res.stdout)
                self.assertFalse(payload["Acquired"])
                self.assertTrue(payload["TimedOut"])
                self.assertIsNone(payload["Result"])
            finally:
                if holder_proc.poll() is None:
                    holder_proc.kill()
                holder_proc.wait(timeout=10)

        # 3) 前プロセス強制終了時の AbandonedMutexException 回復と解放の検証
        with self.subTest(case="abandoned_mutex_recovery"):
            mutex_name = f"Local\\AudioEffector_TestLock_{uuid.uuid4().hex}"
            ready_file = self.base_dir / "abandoned_holder_ready.flag"
            waiter_started_file = self.base_dir / "abandoned_waiter_started.flag"
            holder_script = f"""
$m = New-Object System.Threading.Mutex($false, '{mutex_name}')
$acquired = $m.WaitOne(5000, $false)
if (-not $acquired) {{ exit 2 }}
[System.IO.File]::WriteAllText('{str(ready_file).replace("'", "''")}', 'ready')
Start-Sleep -Seconds 30
"""
            holder_proc = subprocess.Popen(
                ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", holder_script],
                cwd=str(REPO_ROOT),
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
            )
            try:
                self.assertTrue(_wait_for_file(ready_file), "異常終了用ロック保持プロセスの起動待機に失敗しました。")

                # 待機プロセス側で先に同一 Mutex の参照ハンドルを保持してから通知することで、
                # 高負荷で WaitOne 到達が遅延しても保持プロセス強制終了時に Mutex カーネルオブジェクトが破棄されず
                # 確実に AbandonedMutexException を再現できる
                recover_loader = _ps_loader_snippet(VERIFY_LOOP, ["Invoke-WithBuildLock"], force_reload=True)
                recover_script = recover_loader + f"""
$keepAliveMutex = New-Object System.Threading.Mutex($false, '{mutex_name}')
try {{
    [System.IO.File]::WriteAllText('{str(waiter_started_file).replace("'", "''")}', 'waiting')
    $res = Invoke-WithBuildLock -MutexName '{mutex_name}' -TimeoutSeconds 10 -Action {{ 'recovered' }}
    $res | ConvertTo-Json -Depth 4
}} finally {{
    $keepAliveMutex.Dispose()
}}
"""
                waiter_proc = subprocess.Popen(
                    ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", recover_script],
                    cwd=str(REPO_ROOT),
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                    text=True,
                    encoding="utf-8",
                    errors="replace",
                )
                try:
                    self.assertTrue(_wait_for_file(waiter_started_file), "待機プロセスの起動確認に失敗しました。")
                    time.sleep(0.2)
                    # Mutex を解放せず強制終了して AbandonedMutexException を発生させる
                    holder_proc.kill()
                    holder_proc.wait(timeout=10)

                    stdout_text, stderr_text = waiter_proc.communicate(timeout=15)
                    self.assertEqual(waiter_proc.returncode, 0, msg=stdout_text + "\n" + stderr_text)
                    payload = json.loads(stdout_text)
                    self.assertTrue(payload["Acquired"])
                    self.assertTrue(payload["WasAbandoned"])
                    self.assertEqual(payload["Result"], "recovered")
                finally:
                    if waiter_proc.poll() is None:
                        waiter_proc.kill()
                        waiter_proc.wait(timeout=5)
            finally:
                if holder_proc.poll() is None:
                    holder_proc.kill()
                    holder_proc.wait(timeout=5)

            # 直後の再取得が通常通り（Abandoned ではなく）即時成功することを確認
            next_script = loader + f"""
$res = Invoke-WithBuildLock -MutexName '{mutex_name}' -TimeoutSeconds 5 -Action {{ 'next_ok' }}
$res | ConvertTo-Json -Depth 4
"""
            next_res = _run_ps_command(next_script, cwd=REPO_ROOT)
            self.assertEqual(next_res.returncode, 0, msg=next_res.stdout + "\n" + next_res.stderr)
            next_payload = json.loads(next_res.stdout)
            self.assertTrue(next_payload["Acquired"])
            self.assertFalse(next_payload["WasAbandoned"])
            self.assertEqual(next_payload["Result"], "next_ok")

    def test_スラッシュを含む統合ブランチ名でFetchBaseとPreflight比較ベース解決が正常動作すること(self) -> None:
        # Arrange: origin に epic/401-lyrics ブランチを作成し、子 Issue ワークツリーを分岐させる
        sb = self._create_diverged_origin_sandbox()
        repo_dir = Path(sb["repo_dir"])
        pusher_dir = Path(sb["pusher_dir"])

        _run_git(["checkout", "-b", "epic/401-lyrics", "develop"], cwd=pusher_dir)
        (pusher_dir / "epic_file.txt").write_text("epic v1\n", encoding="utf-8")
        _run_git(["add", "epic_file.txt"], cwd=pusher_dir)
        _run_git(["commit", "-m", "chore: #401 epic base"], cwd=pusher_dir)
        _run_git(["push", "-u", "origin", "epic/401-lyrics"], cwd=pusher_dir)
        epic_c1 = _run_git(["rev-parse", "HEAD"], cwd=pusher_dir).stdout.strip()

        # repo_dir 側で一度 fetch してワークツリーを origin/epic/401-lyrics から分岐
        _run_git(["fetch", "origin", "+refs/heads/epic/401-lyrics:refs/remotes/origin/epic/401-lyrics"], cwd=repo_dir)
        wt_epic = repo_dir / ".agent_worktrees" / "issue-402"
        _run_git(["worktree", "add", "-b", "feat/402-child", str(wt_epic), "origin/epic/401-lyrics"], cwd=repo_dir)
        (wt_epic / "child.txt").write_text("child\n", encoding="utf-8")
        _run_git(["add", "child.txt"], cwd=wt_epic)
        _run_git(["commit", "-m", "feat: #402 child"], cwd=wt_epic)

        # リモート側の epic/401-lyrics をさらに 1 コミット前進させる
        (pusher_dir / "epic_file.txt").write_text("epic v2\n", encoding="utf-8")
        _run_git(["add", "epic_file.txt"], cwd=pusher_dir)
        _run_git(["commit", "-m", "chore: #401 epic v2"], cwd=pusher_dir)
        _run_git(["push", "origin", "epic/401-lyrics"], cwd=pusher_dir)
        epic_c2 = _run_git(["rev-parse", "HEAD"], cwd=pusher_dir).stdout.strip()

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "Test-IsGitWorktree", "Resolve-BaseMergeCommit"],
        )
        escaped_wt_epic = str(wt_epic).replace("'", "''")
        ps_script = loader + f"""
$rMain     = Resolve-BaseMergeCommit -BaseRef 'epic/401-lyrics' -PreferOriginBase -FetchBase -WorkingDirectory '{escaped_wt_epic}'
$rPrefixed = Resolve-BaseMergeCommit -BaseRef '  refs/heads/epic/401-lyrics  ' -PreferOriginBase -FetchBase -WorkingDirectory '{escaped_wt_epic}'
$rBlank    = Resolve-BaseMergeCommit -BaseRef '   ' -PreferOriginBase -FetchBase -WorkingDirectory '{escaped_wt_epic}'
[PSCustomObject]@{{
    main     = $rMain
    prefixed = $rPrefixed
    blank    = $rBlank
}} | ConvertTo-Json -Depth 4
"""
        # Act 1 & 3: -FetchBase 付きで origin/epic/401-lyrics が最新化され、正規化・空白拒否も一貫動作すること
        res = _run_ps_command(ps_script, cwd=REPO_ROOT)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        all_data = json.loads(res.stdout)
        data = all_data["main"]
        self.assertTrue(data["Success"], msg=data.get("Error"))
        self.assertEqual(data["ResolvedRef"], "origin/epic/401-lyrics")
        self.assertEqual(data["MergeBase"], epic_c1)
        self.assertEqual(_run_git(["rev-parse", "origin/epic/401-lyrics"], cwd=wt_epic).stdout.strip(), epic_c2)
        self.assertTrue(all_data["prefixed"]["Success"], msg=all_data["prefixed"].get("Error"))
        self.assertEqual(all_data["prefixed"]["ResolvedRef"], "origin/epic/401-lyrics")
        self.assertEqual(all_data["prefixed"]["MergeBase"], epic_c1)
        self.assertFalse(all_data["blank"]["Success"])

        # Act 2: ワークツリー内の verify_loop.ps1 エンドツーエンド実行で -BaseBranch "epic/401-lyrics" がレポートに記録されること
        wt_tools = wt_epic / "tools"
        wt_tools.mkdir(parents=True, exist_ok=True)
        wt_script = wt_tools / "verify_loop.ps1"
        shutil.copy2(VERIFY_LOOP, wt_script)
        json_out = self.base_dir / "epic_verify_report.json"

        run_res = _run_ps1_file(
            wt_script,
            ["-Full", "-TestFilter", "Dummy", "-BaseBranch", "epic/401-lyrics", "-PreferOriginBase", "-JsonOut", str(json_out)],
            cwd=wt_epic,
        )
        self.assertEqual(run_res.returncode, 1, msg=run_res.stdout + "\n" + run_res.stderr)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["base_branch"], "epic/401-lyrics")
        self.assertEqual(report["resolved_base_ref"], "origin/epic/401-lyrics")
        self.assertEqual(report["resolved_base_commit"], epic_c1)

    def test_ライセンス同期ゲートが差分違反検出と正常合格およびJSON出力を行えること(self) -> None:
        # Arrange: サンドボックスリポジトリへ check_license_sync.py と製品 .csproj・THIRD-PARTY-NOTICES.md を配置
        lic_repo = self.base_dir / "lic_repo"
        lic_repo.mkdir(parents=True, exist_ok=True)
        _run_git(["init"], cwd=lic_repo)
        _run_git(["config", "user.name", "Test User"], cwd=lic_repo)
        _run_git(["config", "user.email", "test@example.com"], cwd=lic_repo)
        _run_git(["checkout", "-b", "develop"], cwd=lic_repo)

        tools_dst = lic_repo / "tools"
        tools_dst.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_license_sync.py", tools_dst / "check_license_sync.py")

        infra_csproj = lic_repo / "AudioEffector.Infrastructure" / "AudioEffector.Infrastructure.csproj"
        infra_csproj.parent.mkdir(parents=True, exist_ok=True)
        infra_csproj.write_text(
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            "  <ItemGroup>\n"
            "    <PackageReference Include=\"NAudio\" Version=\"2.2.1\" />\n"
            "  </ItemGroup>\n"
            "</Project>\n",
            encoding="utf-8",
        )
        notices_file = lic_repo / "THIRD-PARTY-NOTICES.md"
        notices_file.write_text("# Third-Party Notices\n\n## NAudio\n- **Version:** 2.2.1\n", encoding="utf-8")
        _run_git(["add", "."], cwd=lic_repo)
        _run_git(["commit", "-m", "chore: base"], cwd=lic_repo)
        base_commit = _run_git(["rev-parse", "HEAD"], cwd=lic_repo).stdout.strip()
        _run_git(["checkout", "-b", "feat/437-lic-gate"], cwd=lic_repo)

        # ベースコミットへ既存未記載パッケージ (NLog) を含めたブランチを作成し、全ケースを 1 回の PowerShell 起動で検証
        _run_git(["checkout", "develop"], cwd=lic_repo)
        infra_csproj.write_text(
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            "  <ItemGroup>\n"
            "    <PackageReference Include=\"NAudio\" Version=\"2.2.1\" />\n"
            "    <PackageReference Include=\"NLog\" Version=\"6.2.0\" />\n"
            "  </ItemGroup>\n"
            "</Project>\n",
            encoding="utf-8",
        )
        _run_git(["add", "."], cwd=lic_repo)
        _run_git(["commit", "-m", "chore: base with existing missing"], cwd=lic_repo)
        base_with_debt = _run_git(["rev-parse", "HEAD"], cwd=lic_repo).stdout.strip()
        _run_git(["checkout", "-b", "feat/437-branches"], cwd=lic_repo)

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "New-GateResult", "Invoke-LicenseSyncGate"],
        )
        escaped_repo = str(lic_repo).replace("'", "''")
        escaped_csproj = str(infra_csproj).replace("'", "''")
        whisper_csproj = (
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            "  <ItemGroup>\n"
            "    <PackageReference Include=\"NAudio\" Version=\"2.2.1\" />\n"
            "    <PackageReference Include=\"Whisper.net\" Version=\"1.9.0\" />\n"
            "  </ItemGroup>\n"
            "</Project>\n"
        )
        escaped_whisper = whisper_csproj.replace("'", "''")

        ps_all = loader + f"""
# Act 3 (feat/437-branches 上): スキップ分岐・非-Full 対象外ファイル・-Full -SkipLicenseSync 併用・-StrictAllLicenses
$rSkipOnly      = Invoke-LicenseSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_with_debt}' -ChangedFiles @('AudioEffector.Infrastructure/AudioEffector.Infrastructure.csproj') -SkipLicenseSync
$rFullOverrides = Invoke-LicenseSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_with_debt}' -ChangedFiles @() -Full -SkipLicenseSync
$rUnrelatedSkip = Invoke-LicenseSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_with_debt}' -ChangedFiles @('README.md')
$rTargetExec    = Invoke-LicenseSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_with_debt}' -ChangedFiles @('AudioEffector.Infrastructure/AudioEffector.Infrastructure.csproj')
$rStrictAll     = Invoke-LicenseSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_with_debt}' -ChangedFiles @() -Full -StrictAllLicenses

# feat/437-lic-gate へ切替えて Act 1 (変更なし合格) & Act 2 (新規パッケージ追加違反)
& git -C '{escaped_repo}' checkout --quiet feat/437-lic-gate
if ($LASTEXITCODE -ne 0) {{ throw "git checkout feat/437-lic-gate failed" }}
$rPass = Invoke-LicenseSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @() -Full
[System.IO.File]::WriteAllText('{escaped_csproj}', '{escaped_whisper}', (New-Object System.Text.UTF8Encoding($false)))
$rFail = Invoke-LicenseSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('AudioEffector.Infrastructure/AudioEffector.Infrastructure.csproj') -Full

[PSCustomObject]@{{
    pass_case      = $rPass
    fail_case      = $rFail
    skip_only      = $rSkipOnly
    full_overrides = $rFullOverrides
    unrelated_skip = $rUnrelatedSkip
    target_exec    = $rTargetExec
    strict_all     = $rStrictAll
}} | ConvertTo-Json -Depth 6
"""
        res_all = _run_ps_command(ps_all, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res_all.returncode, 0, msg=res_all.stdout + "\n" + res_all.stderr)
        all_data = json.loads(res_all.stdout)

        # Assert Act 1: 変更なし -Full 実行で PASSED ＆ Report が返ること
        pass_data = all_data["pass_case"]
        self.assertTrue(pass_data["Passed"])
        self.assertEqual(pass_data["GateResult"]["name"], "license_sync")
        self.assertEqual(pass_data["GateResult"]["status"], "PASSED")
        self.assertIsNotNone(pass_data["Report"])
        self.assertFalse(pass_data["Report"]["needs_update"])

        # Assert Act 2: 新規パッケージ追加（THIRD-PARTY-NOTICES.md 未更新）で FAILED になること
        fail_data = all_data["fail_case"]
        self.assertFalse(fail_data["Passed"])
        self.assertEqual(fail_data["GateResult"]["status"], "FAILED")
        self.assertGreaterEqual(fail_data["GateResult"]["error_count"], 1)
        self.assertTrue(fail_data["Report"]["needs_update"])
        self.assertIn("Whisper.net", fail_data["Report"]["missing_packages"])

        # Assert Act 3
        self.assertTrue(all_data["skip_only"]["Passed"])
        self.assertEqual(all_data["skip_only"]["GateResult"]["status"], "SKIPPED")
        self.assertTrue(all_data["full_overrides"]["Passed"])
        self.assertEqual(all_data["full_overrides"]["GateResult"]["status"], "PASSED")
        self.assertTrue(all_data["unrelated_skip"]["Passed"])
        self.assertEqual(all_data["unrelated_skip"]["GateResult"]["status"], "SKIPPED")
        self.assertTrue(all_data["target_exec"]["Passed"])
        self.assertEqual(all_data["target_exec"]["GateResult"]["status"], "PASSED")
        self.assertFalse(all_data["strict_all"]["Passed"])
        self.assertEqual(all_data["strict_all"]["GateResult"]["status"], "FAILED")
        self.assertTrue(all_data["strict_all"]["Report"]["needs_update"])

    def test_タイムアウトパラメータ既定値が正しく0以下指定でPreflightエラーとなること(self) -> None:
        # Arrange: 最小ローカルリポジトリに verify_loop.ps1 を配置し、AST 検証＋Preflight 検証を 1 回の PowerShell 起動で実行
        wt_dir = self._create_minimal_local_repo("preflight_timeout_repo")
        wt_tools = wt_dir / "tools"
        wt_tools.mkdir(parents=True, exist_ok=True)
        wt_script = wt_tools / "verify_loop.ps1"
        shutil.copy2(VERIFY_LOOP, wt_script)

        invalid_cases = [
            ("build_zero", "-BuildTimeoutSeconds", 0),
            ("build_negative", "-BuildTimeoutSeconds", -5),
            ("test_zero", "-TestTimeoutSeconds", 0),
            ("test_negative", "-TestTimeoutSeconds", -1),
            ("python_test_zero", "-PythonTestTimeoutSeconds", 0),
            ("python_test_negative", "-PythonTestTimeoutSeconds", -1),
        ]

        escaped_verify = str(VERIFY_LOOP).replace("'", "''")
        escaped_wt_script = str(wt_script).replace("'", "''")
        summary_json = self.base_dir / "preflight_timeout_summary.json"
        escaped_summary = str(summary_json).replace("'", "''")

        case_blocks: list[str] = []
        for case_name, param_name, param_val in invalid_cases:
            json_out = self.base_dir / f"preflight_{case_name}.json"
            escaped_json_out = str(json_out).replace("'", "''")
            case_blocks.append(
                f"""
$out_{case_name} = (& '{escaped_wt_script}' {param_name} {param_val} -JsonOut '{escaped_json_out}' *>&1 | Out-String)
$ec_{case_name} = $LASTEXITCODE
$caseResults['{case_name}'] = [PSCustomObject]@{{ exit_code = $ec_{case_name}; output = $out_{case_name} }}
"""
            )

        ps_script = (
            f"""
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile('{escaped_verify}', [ref]$tokens, [ref]$errors)
$params = @{{}}
foreach ($p in $ast.ParamBlock.Parameters) {{
    $params[$p.Name.VariablePath.UserPath] = if ($null -ne $p.DefaultValue) {{ $p.DefaultValue.Extent.Text }} else {{ $null }}
}}
$caseResults = @{{}}
"""
            + "\n".join(case_blocks)
            + f"""
$payload = [PSCustomObject]@{{
    params = $params
    cases  = $caseResults
}}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_summary}', ($payload | ConvertTo-Json -Depth 5), $utf8NoBom)
$global:LASTEXITCODE = 0
"""
        )

        # Act
        res = _run_ps_command(ps_script, cwd=wt_dir, timeout=60)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        self.assertTrue(summary_json.is_file(), msg=f"サマリ JSON が生成されていません: {summary_json}")
        summary = json.loads(summary_json.read_text(encoding="utf-8"))

        # Assert 1: 既定タイムアウト値
        params = summary["params"]
        self.assertEqual(params["BuildTimeoutSeconds"], "180")
        self.assertEqual(params["TestTimeoutSeconds"], "480")
        self.assertEqual(params["PythonTestTimeoutSeconds"], "600")

        # Assert 2: 各タイムアウトの 0 以下指定で Preflight エラーとなること
        for case_name, expected_param, _ in invalid_cases:
            with self.subTest(case=case_name):
                case_res = summary["cases"][case_name]
                self.assertEqual(case_res["exit_code"], 1, msg=case_res["output"])
                self.assertIn(expected_param, case_res["output"])
                json_out = self.base_dir / f"preflight_{case_name}.json"
                self.assertTrue(json_out.is_file(), msg=f"JSON レポートが生成されていません: {json_out}")
                report = json.loads(json_out.read_text(encoding="utf-8"))
                self.assertFalse(report["overall_passed"])
                self.assertEqual(report["exit_code"], 1)
                preflight_gates = [g for g in report["gates"] if g["name"] == "preflight"]
                self.assertEqual(len(preflight_gates), 1)
                self.assertEqual(preflight_gates[0]["status"], "FAILED")
                self.assertTrue(
                    any(expected_param in detail for detail in preflight_gates[0]["details"]),
                    msg=f"preflight details に {expected_param} のエラーが含まれていません: {preflight_gates[0]['details']}",
                )

    def test_InvokeExternalCommandがタイムアウト強制終了直前までの標準出力と標準エラーを取りこぼさず回収すること(self) -> None:
        # Arrange: 複数行を stdout/stderr へ即時フラッシュしてから長時間スリープするコマンドを 3 秒でタイムアウトさせる
        loader = _ps_loader_snippet(VERIFY_LOOP, ["Stop-ProcessTree", "Invoke-ExternalCommand"])
        py_payload = (
            "import sys, time; "
            "[print(f'OUT_LINE_{i:02d}', flush=True) for i in range(1, 6)]; "
            "[print(f'ERR_LINE_{i:02d}', file=sys.stderr, flush=True) for i in range(1, 4)]; "
            "time.sleep(30)"
        )
        escaped_repo = str(REPO_ROOT).replace("'", "''")
        ps_script = loader + f"""
$res = Invoke-ExternalCommand -FilePath 'python' -ArgumentList @('-u', '-c', "{py_payload}") -WorkingDirectory '{escaped_repo}' -TimeoutSeconds 3
$res | ConvertTo-Json -Depth 4
"""
        # Act
        res = _run_ps_command(ps_script, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        data = json.loads(res.stdout)

        # Assert
        self.assertTrue(data["TimedOut"])
        self.assertFalse(data["StartFailed"])
        for i in range(1, 6):
            self.assertIn(f"OUT_LINE_{i:02d}", data["StdOut"])
        for i in range(1, 4):
            self.assertIn(f"ERR_LINE_{i:02d}", data["StdErr"])

    def test_Gate1ビルドタイムアウト時に標準出力とJSONレポートdetailsへ直前ビルド出力末尾が記録されること(self) -> None:
        # Arrange: 最小ローカルリポジトリに verify_loop.ps1 とタイムアウト再現用スタブソリューションを配置
        wt_dir = self._create_minimal_local_repo("gate1_timeout_repo")
        wt_tools = wt_dir / "tools"
        wt_tools.mkdir(parents=True, exist_ok=True)
        wt_script = wt_tools / "verify_loop.ps1"
        shutil.copy2(VERIFY_LOOP, wt_script)

        # SDK 解決や NuGet 復元を伴わない最小 MSBuild プロジェクトで 20 行出力後にハングさせる
        project_guid = "{11111111-1111-1111-1111-111111111111}"
        sln_content = (
            "Microsoft Visual Studio Solution File, Format Version 12.00\r\n"
            "# Visual Studio Version 17\r\n"
            f'Project("{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}") = "StubBuild", "StubBuild.csproj", "{project_guid}"\r\n'
            "EndProject\r\n"
            "Global\r\n"
            "\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n"
            "\t\tDebug|Any CPU = Debug|Any CPU\r\n"
            "\tEndGlobalSection\r\n"
            "\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n"
            f"\t\t{project_guid}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\r\n"
            f"\t\t{project_guid}.Debug|Any CPU.Build.0 = Debug|Any CPU\r\n"
            "\tEndGlobalSection\r\n"
            "EndGlobal\r\n"
        )
        (wt_dir / "AudioEffector.sln").write_text(sln_content, encoding="utf-8")

        message_lines = "\n".join(
            f'    <Message Importance="high" Text="BUILD_PROGRESS_LINE_{i:02d}" />'
            for i in range(1, 21)
        )
        csproj_content = (
            '<Project DefaultTargets="Build" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">\n'
            '  <Target Name="Restore" />\n'
            '  <Target Name="Build">\n'
            f"{message_lines}\n"
            '    <Exec Command="powershell -NoProfile -Command Start-Sleep -Seconds 30" />\n'
            "  </Target>\n"
            "</Project>\n"
        )
        (wt_dir / "StubBuild.csproj").write_text(csproj_content, encoding="utf-8")

        json_out = self.base_dir / "build_timeout_report.json"

        # Act: Gate 1 のタイムアウトを発生させ、標準出力と JSON レポートを検証
        # 高負荷時でも dotnet build 起動と 20 行出力完了後にハング箇所でタイムアウトするよう 12 秒を確保する
        run_res = _run_ps1_file(
            wt_script,
            [
                "-NoBuildLock",
                "-SkipSpecSync",
                "-SkipLicenseSync",
                "-BuildTimeoutSeconds",
                "12",
                "-JsonOut",
                str(json_out),
            ],
            cwd=wt_dir,
            timeout=60,
        )

        # Assert
        self.assertEqual(run_res.returncode, 1, msg=run_res.stdout + "\n" + run_res.stderr)
        self.assertIn("ビルドがタイムアウトしました (12秒超過)", run_res.stdout)
        self.assertIn("BUILD_PROGRESS_LINE_20", run_res.stdout)

        self.assertTrue(json_out.is_file(), msg=f"JSON レポートが生成されていません: {json_out}")
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertFalse(report["overall_passed"])
        self.assertEqual(report["exit_code"], 1)
        self.assertTrue(report["cleanup_succeeded"])

        build_gates = [g for g in report["gates"] if g["name"] == "build"]
        self.assertEqual(len(build_gates), 1)
        build_gate = build_gates[0]
        self.assertEqual(build_gate["status"], "FAILED")
        self.assertEqual(build_gate["error_count"], 1)

        details = build_gate["details"]
        self.assertGreater(len(details), 0, msg="タイムアウト時の build.details が空です。")
        self.assertLessEqual(len(details), 15, msg=f"build.details が末尾 15 行制限を超えています: {len(details)}")
        joined_details = "\n".join(details)
        self.assertIn("BUILD_PROGRESS_LINE_20", joined_details)
        self.assertIn("BUILD_PROGRESS_LINE_07", joined_details)
        self.assertNotIn("BUILD_PROGRESS_LINE_01", joined_details)
        self.assertFalse((wt_dir / ".agent_build").exists(), ".agent_build ディレクトリが残留しています。")

    def test_InvokeCommitMessageGateがコミット0件と正常コミットと違反コミットとスキップ分岐を正しく判定すること(self) -> None:
        # Arrange: 独立サンドボックスリポジトリを作成し tools/check_commit_messages.py を配置
        commit_repo = self.base_dir / "commit_gate_repo"
        commit_repo.mkdir(parents=True, exist_ok=True)
        _run_git(["init", "-b", "develop"], cwd=commit_repo)
        _run_git(["config", "user.email", "test@example.com"], cwd=commit_repo)
        _run_git(["config", "user.name", "Test User"], cwd=commit_repo)

        tools_dst = commit_repo / "tools"
        tools_dst.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_commit_messages.py", tools_dst / "check_commit_messages.py")
        (commit_repo / "README.md").write_text("init\n", encoding="utf-8")
        _run_git(["add", "."], cwd=commit_repo)
        _run_git(["commit", "-m", "chore: initial"], cwd=commit_repo)
        base_sha = _run_git(["rev-parse", "HEAD"], cwd=commit_repo).stdout.strip()
        _run_git(["checkout", "-b", "feat/483-gate-test"], cwd=commit_repo)

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "New-GateResult", "Invoke-CommitMessageGate"],
        )
        escaped_repo = str(commit_repo).replace("'", "''")
        escaped_ok_file = str(commit_repo / "ok.txt").replace("'", "''")
        escaped_ng_file = str(commit_repo / "ng.txt").replace("'", "''")

        # Act 1〜3 を 1 回の PowerShell 起動（AST パース 1 回）で順次実行
        ps_all = loader + f"""
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# Act 1: 対象コミット 0 件 -> PASS
$rZero = Invoke-CommitMessageGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_sha}' -Full

# Act 2: 正常コミット追加 -> PASS
[System.IO.File]::WriteAllText('{escaped_ok_file}', "ok`n", $utf8NoBom)
& git -c core.autocrlf=false -C '{escaped_repo}' add ok.txt
if ($LASTEXITCODE -ne 0) {{ throw "git add ok.txt failed" }}
& git -C '{escaped_repo}' commit -m "feat: ✨ #483 コミット規約ゲートを追加する" | Out-Null
if ($LASTEXITCODE -ne 0) {{ throw "git commit ok.txt failed" }}
$rOk = Invoke-CommitMessageGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_sha}' -Full

# Act 3: 違反コミット追加 -> FAIL（-SkipCommitMessageCheck のみで SKIP、-Full 併用で強制実行 FAIL）
[System.IO.File]::WriteAllText('{escaped_ng_file}', "ng`n", $utf8NoBom)
& git -c core.autocrlf=false -C '{escaped_repo}' add ng.txt
if ($LASTEXITCODE -ne 0) {{ throw "git add ng.txt failed" }}
& git -C '{escaped_repo}' commit -m "Feat: #483 Invalid English commit" | Out-Null
if ($LASTEXITCODE -ne 0) {{ throw "git commit ng.txt failed" }}
$rSkip = Invoke-CommitMessageGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_sha}' -SkipCommitMessageCheck
$rFullOverride = Invoke-CommitMessageGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_sha}' -Full -SkipCommitMessageCheck

[PSCustomObject]@{{
    zero          = $rZero
    ok            = $rOk
    skip_only     = $rSkip
    full_override = $rFullOverride
}} | ConvertTo-Json -Depth 6
"""
        res_all = _run_ps_command(ps_all, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res_all.returncode, 0, msg=res_all.stdout + "\n" + res_all.stderr)
        all_data = json.loads(res_all.stdout)

        data_zero = all_data["zero"]
        self.assertTrue(data_zero["Passed"])
        self.assertEqual(data_zero["GateResult"]["status"], "PASSED")
        self.assertEqual(data_zero["Report"]["checked_count"], 0)

        data_ok = all_data["ok"]
        self.assertTrue(data_ok["Passed"])
        self.assertEqual(data_ok["GateResult"]["status"], "PASSED")
        self.assertEqual(data_ok["Report"]["checked_count"], 1)

        self.assertTrue(all_data["skip_only"]["Passed"])
        self.assertEqual(all_data["skip_only"]["GateResult"]["status"], "SKIPPED")
        self.assertFalse(all_data["full_override"]["Passed"])
        self.assertEqual(all_data["full_override"]["GateResult"]["status"], "FAILED")
        self.assertGreaterEqual(all_data["full_override"]["GateResult"]["error_count"], 1)

    def test_InvokeExternalCommandがStreamProgressとHeartbeatで進捗出力しつつStdOutとStdErrを完全回収すること(self) -> None:
        # Arrange: stdout/stderr への行出力と未改行テキスト＋スリープを行うスクリプトを 1 秒ハートビート付きで実行
        # 高負荷で先行行の読み取り・$lastProgressMs 更新が遅延しても確実に 1 回以上ハートビートが出力されるよう 3.0 秒待機する
        loader = _ps_loader_snippet(VERIFY_LOOP, ["Stop-ProcessTree", "Invoke-ExternalCommand"])
        result_json = self.base_dir / "stream_progress_result.json"
        py_payload = (
            "import sys, time; "
            "print('OUT_STREAM_01', flush=True); "
            "print('ERR_STREAM_01', file=sys.stderr, flush=True); "
            "sys.stderr.write('PENDING_TASK_HINT ... '); sys.stderr.flush(); "
            "time.sleep(3.0); "
            "print('done', file=sys.stderr, flush=True); "
            "print('OUT_STREAM_02', flush=True)"
        )
        escaped_repo = str(REPO_ROOT).replace("'", "''")
        escaped_json = str(result_json).replace("'", "''")
        ps_script = loader + f"""
$res = Invoke-ExternalCommand -FilePath 'python' -ArgumentList @('-u', '-c', "{py_payload}") -WorkingDirectory '{escaped_repo}' -TimeoutSeconds 15 -StreamProgress -HeartbeatIntervalSeconds 1
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_json}', ($res | ConvertTo-Json -Depth 4), $utf8NoBom)
"""
        # Act
        res = _run_ps_command(ps_script, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        self.assertTrue(result_json.is_file(), msg=f"結果 JSON が生成されていません: {result_json}")
        data = json.loads(result_json.read_text(encoding="utf-8"))

        # Assert: 既存の StdOut / StdErr 回収挙動が完全に維持されていること
        self.assertEqual(data["ExitCode"], 0)
        self.assertFalse(data["TimedOut"])
        self.assertFalse(data["StartFailed"])
        self.assertIn("OUT_STREAM_01", data["StdOut"])
        self.assertIn("OUT_STREAM_02", data["StdOut"])
        self.assertIn("ERR_STREAM_01", data["StdErr"])
        self.assertIn("PENDING_TASK_HINT ... done", data["StdErr"])

        # Assert: コンソールへ進捗行およびスリープ中のハートビートが出力されていること
        self.assertIn("[PROGRESS] OUT_STREAM_01", res.stdout)
        self.assertIn("[PROGRESS] ERR_STREAM_01", res.stdout)
        self.assertIn("[PROGRESS] 実行中...", res.stdout)
        self.assertIn("PENDING_TASK_HINT", res.stdout)

    def test_InvokePythonToolsTestGateが非バッファ引数と進捗出力で合格しタイムアウト時に直前出力末尾をdetailsへ記録すること(self) -> None:
        # Arrange
        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "New-GateResult", "Invoke-PythonToolsTestGate"],
        )

        # Case 1: 正常合格（-u 付与・Ran N tests パース・進捗＆ハートビート出力）
        pass_repo = self.base_dir / "py_gate_pass_repo"
        pass_tests_dir = pass_repo / "tools" / "tests"
        pass_tests_dir.mkdir(parents=True, exist_ok=True)
        (pass_tests_dir / "test_sample_pass.py").write_text(
            "import time, unittest\n\n"
            "class SamplePassTests(unittest.TestCase):\n"
            "    def test_01_fast(self):\n"
            "        self.assertEqual(1 + 1, 2)\n\n"
            "    def test_02_slow_with_heartbeat(self):\n"
            "        time.sleep(3.0)\n"
            "        self.assertTrue(True)\n",
            encoding="utf-8",
        )
        # Case 2 用リポジトリ: タイムアウト時に直前出力末尾（最大 20 行）が details に記録され停止テストを特定できること
        timeout_repo = self.base_dir / "py_gate_timeout_repo"
        timeout_tests_dir = timeout_repo / "tools" / "tests"
        timeout_tests_dir.mkdir(parents=True, exist_ok=True)
        fast_methods = "\n".join(
            f"    def test_{i:02d}_fast(self):\n        self.assertTrue(True)\n"
            for i in range(1, 26)
        )
        (timeout_tests_dir / "test_sample_timeout.py").write_text(
            "import time, unittest\n\n"
            "class SampleTimeoutTests(unittest.TestCase):\n"
            f"{fast_methods}\n"
            "    def test_99_hang(self):\n"
            "        time.sleep(30)\n",
            encoding="utf-8",
        )

        # Case 3 用リポジトリ: スキップ分岐（tools/tests 不在・非 -Full で tools/ 変更なし）
        empty_repo = self.base_dir / "py_gate_empty_repo"
        empty_repo.mkdir(parents=True, exist_ok=True)

        # Act: Case 1〜3 を 1 回の PowerShell 起動（AST パース 1 回）で順次実行
        all_json = self.base_dir / "py_gate_all.json"
        ps_all = loader + f"""
$rPass    = Invoke-PythonToolsTestGate -RepoRootPath '{str(pass_repo).replace("'", "''")}' -ChangedFiles @('tools/verify_loop.ps1') -TimeoutSeconds 20 -StreamProgress $true -HeartbeatIntervalSeconds 1
Write-Host "=== CASE1_END ==="
$rTimeout = Invoke-PythonToolsTestGate -RepoRootPath '{str(timeout_repo).replace("'", "''")}' -Full -TimeoutSeconds 5 -StreamProgress $true -HeartbeatIntervalSeconds 1
$rMissing = Invoke-PythonToolsTestGate -RepoRootPath '{str(empty_repo).replace("'", "''")}' -Full
$rNoTools = Invoke-PythonToolsTestGate -RepoRootPath '{str(pass_repo).replace("'", "''")}' -ChangedFiles @('README.md')
$payload = [PSCustomObject]@{{
    pass_case   = $rPass
    timeout     = $rTimeout
    missing_dir = $rMissing
    no_tools    = $rNoTools
}}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{str(all_json).replace("'", "''")}', ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_all = _run_ps_command(ps_all, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res_all.returncode, 0, msg=res_all.stdout + "\n" + res_all.stderr)
        all_data = json.loads(all_json.read_text(encoding="utf-8"))

        # Assert Case 1（区切りマーカーより前の Case 1 単独出力を検証し、Case 2 の出力混在を防ぐ）
        self.assertIn("=== CASE1_END ===", res_all.stdout)
        case1_stdout = res_all.stdout.split("=== CASE1_END ===", 1)[0]
        pass_data = all_data["pass_case"]
        self.assertTrue(pass_data["Passed"])
        self.assertFalse(pass_data["TimedOut"])
        self.assertEqual(pass_data["RanCount"], 2)
        self.assertEqual(pass_data["GateResult"]["name"], "python_tools_test")
        self.assertEqual(pass_data["GateResult"]["status"], "PASSED")
        self.assertIn("-B -u -m unittest discover -s tools/tests -v", pass_data["Command"])
        self.assertIn("実行: 2件", pass_data["GateResult"]["summary"])
        self.assertIn("[PROGRESS]", case1_stdout)
        self.assertIn("test_01_fast", case1_stdout)
        self.assertIn("実行中...", case1_stdout)

        # Assert Case 2
        timeout_data = all_data["timeout"]
        self.assertFalse(timeout_data["Passed"])
        self.assertTrue(timeout_data["TimedOut"])
        self.assertEqual(timeout_data["GateResult"]["status"], "FAILED")
        self.assertEqual(timeout_data["GateResult"]["error_count"], 1)
        self.assertIn("5秒超過", timeout_data["GateResult"]["summary"])
        details = timeout_data["GateResult"]["details"]
        self.assertGreater(len(details), 0, msg="タイムアウト時の python_tools_test.details が空です。")
        self.assertLessEqual(len(details), 20, msg=f"details が末尾 20 行制限を超えています: {len(details)}")
        joined_details = "\n".join(details)
        self.assertIn("test_99_hang", joined_details)
        self.assertIn("test_25_fast", joined_details)
        self.assertNotIn("test_01_fast", joined_details)

        # Assert Case 3
        self.assertTrue(all_data["missing_dir"]["Passed"])
        self.assertEqual(all_data["missing_dir"]["GateResult"]["status"], "SKIPPED")
        self.assertTrue(all_data["no_tools"]["Passed"])
        self.assertEqual(all_data["no_tools"]["GateResult"]["status"], "SKIPPED")

    def test_InvokeDddArchitectureGateがスキップとFull強制および違反検出を正しく処理すること(self) -> None:
        # Arrange: サンドボックス Git リポジトリに check_ddd_architecture.py を配置
        repo_dir = self._create_minimal_local_repo("ddd_gate_repo")
        tools_dir = repo_dir / "tools"
        tools_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_ddd_architecture.py", tools_dir / "check_ddd_architecture.py")

        clean_domain = repo_dir / "AudioEffector.Domain" / "Entities" / "SampleEntity.cs"
        clean_domain.parent.mkdir(parents=True, exist_ok=True)
        clean_domain.write_text("public sealed class SampleEntity { public string Name { get; } = \"\"; }\n", encoding="utf-8")
        _run_git(["add", "."], cwd=repo_dir)
        _run_git(["commit", "-m", "feat: add clean entity"], cwd=repo_dir)
        base_commit = _run_git(["rev-parse", "HEAD"], cwd=repo_dir).stdout.strip()

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "New-GateResult", "Invoke-DddArchitectureGate"],
        )
        out_json = self.base_dir / "ddd_gate_cases.json"
        escaped_repo = str(repo_dir).replace("'", "''")
        escaped_json = str(out_json).replace("'", "''")

        # Act 1: 非 -Full のスキップ（-SkipDddCheck / 対象外ファイルのみ）および -Full 強制合格を検証
        ps_pass = loader + f"""
$rSkipFlag   = Invoke-DddArchitectureGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('AudioEffector.Domain/Entities/SampleEntity.cs') -SkipDddCheck
$rSkipNoFile = Invoke-DddArchitectureGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('README.md')
$rFullForce  = Invoke-DddArchitectureGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('README.md') -SkipDddCheck -Full
$payload = [PSCustomObject]@{{
    skip_flag    = $rSkipFlag
    skip_no_file = $rSkipNoFile
    full_force   = $rFullForce
}}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_json}', ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_pass = _run_ps_command(ps_pass, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res_pass.returncode, 0, msg=res_pass.stdout + "\n" + res_pass.stderr)
        pass_data = json.loads(out_json.read_text(encoding="utf-8"))

        # Assert 1
        self.assertTrue(pass_data["skip_flag"]["Passed"])
        self.assertEqual(pass_data["skip_flag"]["GateResult"]["status"], "SKIPPED")
        self.assertTrue(pass_data["skip_no_file"]["Passed"])
        self.assertEqual(pass_data["skip_no_file"]["GateResult"]["status"], "SKIPPED")
        self.assertTrue(pass_data["full_force"]["Passed"])
        self.assertEqual(pass_data["full_force"]["GateResult"]["name"], "ddd_architecture")
        self.assertEqual(pass_data["full_force"]["GateResult"]["status"], "PASSED")
        self.assertEqual(pass_data["full_force"]["Report"]["blocking_count"], 0)

        # Act 2: Domain 層に新規違反を追加 -> 差分増加で FAIL
        clean_domain.write_text("public sealed class SampleEntity : INotifyPropertyChanged { }\n", encoding="utf-8")
        fail_json = self.base_dir / "ddd_gate_fail.json"
        escaped_fail_json = str(fail_json).replace("'", "''")
        ps_fail = loader + f"""
$rFail = Invoke-DddArchitectureGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('AudioEffector.Domain/Entities/SampleEntity.cs')
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_fail_json}', ($rFail | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_fail = _run_ps_command(ps_fail, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res_fail.returncode, 0, msg=res_fail.stdout + "\n" + res_fail.stderr)
        fail_data = json.loads(fail_json.read_text(encoding="utf-8"))

        # Assert 2
        self.assertFalse(fail_data["Passed"])
        self.assertEqual(fail_data["GateResult"]["status"], "FAILED")
        self.assertEqual(fail_data["GateResult"]["error_count"], 1)
        self.assertEqual(fail_data["Report"]["blocking_count"], 1)
        self.assertTrue(any("DOMAIN_UI_DEPENDENCY" in d for d in fail_data["GateResult"]["details"]))

        # Act 3: 破損ベースライン JSON 時に StrictMode 例外でクラッシュせず FAILED を返すこと + 21件超の省略案内
        (tools_dir / "ddd_architecture_baseline.json").write_text("{ broken json", encoding="utf-8")
        broken_json = self.base_dir / "ddd_gate_broken.json"
        escaped_broken_json = str(broken_json).replace("'", "''")
        ps_broken = loader + f"""
$rBroken = Invoke-DddArchitectureGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -Full
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_broken_json}', ($rBroken | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_broken = _run_ps_command(ps_broken, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res_broken.returncode, 0, msg=res_broken.stdout + "\n" + res_broken.stderr)
        broken_data = json.loads(broken_json.read_text(encoding="utf-8"))
        self.assertFalse(broken_data["Passed"])
        self.assertEqual(broken_data["GateResult"]["status"], "FAILED")
        self.assertFalse(broken_data["Report"]["baseline_used"])

        # Act 4: 22 件の違反時に details が先頭 20 件＋省略件数案内（他 2 件省略）を含むこと
        (tools_dir / "ddd_architecture_baseline.json").unlink()
        many_lines = "\n".join(f"    public ObservableCollection<int> P{i} {{ get; }} = new();" for i in range(22))
        clean_domain.write_text(f"public sealed class SampleEntity\n{{\n{many_lines}\n}}\n", encoding="utf-8")
        many_json = self.base_dir / "ddd_gate_many.json"
        escaped_many_json = str(many_json).replace("'", "''")
        ps_many = loader + f"""
$rMany = Invoke-DddArchitectureGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -Full
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_many_json}', ($rMany | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_many = _run_ps_command(ps_many, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res_many.returncode, 0, msg=res_many.stdout + "\n" + res_many.stderr)
        many_data = json.loads(many_json.read_text(encoding="utf-8"))
        self.assertFalse(many_data["Passed"])
        self.assertEqual(many_data["GateResult"]["error_count"], 22)
        self.assertEqual(len(many_data["GateResult"]["details"]), 21)
        self.assertIn("他 2 件省略", many_data["GateResult"]["details"][-1])

    def test_InvokeUseCaseMappingGateがスキップとFull強制および陳腐化参照と未記載追加を正しく処理すること(self) -> None:
        # Arrange: サンドボックス Git リポジトリに check_usecase_app_mapping.py と依存モジュールを配置
        repo_dir = self._create_minimal_local_repo("uc_gate_repo")
        tools_dir = repo_dir / "tools"
        tools_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_ddd_architecture.py", tools_dir / "check_ddd_architecture.py")
        shutil.copy2(REPO_ROOT / "tools" / "check_usecase_app_mapping.py", tools_dir / "check_usecase_app_mapping.py")

        svc_file = repo_dir / "AudioEffector.Application" / "ApplicationServices" / "SampleApplicationService.cs"
        svc_file.parent.mkdir(parents=True, exist_ok=True)
        svc_file.write_text(
            "namespace AudioEffector.Application.ApplicationServices;\n"
            "public sealed class SampleApplicationService\n"
            "{\n"
            "    public void ExecuteAsync() { }\n"
            "}\n",
            encoding="utf-8",
        )
        uc_file = repo_dir / "設計" / "基本設計" / "ユースケース" / "01_サンプル.md"
        uc_file.parent.mkdir(parents=True, exist_ok=True)
        uc_file.write_text(
            "# サンプル\n\n- 実行: `SampleApplicationService.ExecuteAsync`\n",
            encoding="utf-8",
        )
        _run_git(["add", "."], cwd=repo_dir)
        _run_git(["commit", "-m", "feat: add sample usecase"], cwd=repo_dir)
        base_commit = _run_git(["rev-parse", "HEAD"], cwd=repo_dir).stdout.strip()

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "New-GateResult", "Invoke-UseCaseMappingGate"],
        )
        out_json = self.base_dir / "uc_gate_cases.json"
        escaped_repo = str(repo_dir).replace("'", "''")
        escaped_json = str(out_json).replace("'", "''")

        # Act 1: スキップ（-SkipUseCaseMappingCheck / 対象外ファイルのみ）および -Full 強制合格を検証
        ps_pass = loader + f"""
$rSkipFlag   = Invoke-UseCaseMappingGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('AudioEffector.Application/ApplicationServices/SampleApplicationService.cs') -SkipUseCaseMappingCheck
$rSkipNoFile = Invoke-UseCaseMappingGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('README.md')
$rFullForce  = Invoke-UseCaseMappingGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('README.md') -SkipUseCaseMappingCheck -Full
$payload = [PSCustomObject]@{{
    skip_flag    = $rSkipFlag
    skip_no_file = $rSkipNoFile
    full_force   = $rFullForce
}}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_json}', ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_pass = _run_ps_command(ps_pass, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res_pass.returncode, 0, msg=res_pass.stdout + "\n" + res_pass.stderr)
        pass_data = json.loads(out_json.read_text(encoding="utf-8"))

        # Assert 1
        self.assertTrue(pass_data["skip_flag"]["Passed"])
        self.assertEqual(pass_data["skip_flag"]["GateResult"]["status"], "SKIPPED")
        self.assertTrue(pass_data["skip_no_file"]["Passed"])
        self.assertEqual(pass_data["skip_no_file"]["GateResult"]["status"], "SKIPPED")
        self.assertTrue(pass_data["full_force"]["Passed"])
        self.assertEqual(pass_data["full_force"]["GateResult"]["name"], "usecase_app_mapping")
        self.assertEqual(pass_data["full_force"]["GateResult"]["status"], "PASSED")
        self.assertEqual(pass_data["full_force"]["Report"]["blocking_count"], 0)

        # Act 2: 未記載公開メソッドを追加 + 仕様書へ存在しないメソッドを追記 -> FAIL
        svc_file.write_text(
            "namespace AudioEffector.Application.ApplicationServices;\n"
            "public sealed class SampleApplicationService\n"
            "{\n"
            "    public void ExecuteAsync() { }\n"
            "    public void UndocumentedAsync() { }\n"
            "}\n",
            encoding="utf-8",
        )
        uc_file.write_text(
            "# サンプル\n\n- 実行: `SampleApplicationService.ExecuteAsync`\n- 旧: `SampleApplicationService.RemovedMethod`\n",
            encoding="utf-8",
        )
        fail_json = self.base_dir / "uc_gate_fail.json"
        escaped_fail_json = str(fail_json).replace("'", "''")
        ps_fail = loader + f"""
$rFail = Invoke-UseCaseMappingGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('設計/基本設計/ユースケース/01_サンプル.md')
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_fail_json}', ($rFail | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_fail = _run_ps_command(ps_fail, cwd=REPO_ROOT, timeout=30)
        self.assertEqual(res_fail.returncode, 0, msg=res_fail.stdout + "\n" + res_fail.stderr)
        fail_data = json.loads(fail_json.read_text(encoding="utf-8"))

        # Assert 2
        self.assertFalse(fail_data["Passed"])
        self.assertEqual(fail_data["GateResult"]["status"], "FAILED")
        self.assertEqual(fail_data["GateResult"]["error_count"], 2)
        self.assertEqual(fail_data["Report"]["stale_spec_reference_count"], 1)
        self.assertEqual(fail_data["Report"]["undocumented_method_count"], 1)
        joined = "\n".join(fail_data["GateResult"]["details"])
        self.assertIn("STALE_SPEC_REFERENCE", joined)
        self.assertIn("UNDOCUMENTED_PUBLIC_METHOD", joined)

    def test_InvokeCanonGuardGateがスキップとFull強制および無断改変と整合違反を正しく処理すること(self) -> None:
        # Arrange: サンドボックス Git リポジトリに check_canon_guard.py と原典を配置
        repo_dir = self._create_minimal_local_repo("canon_gate_repo")
        tools_dir = repo_dir / "tools"
        tools_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_canon_guard.py", tools_dir / "check_canon_guard.py")

        canon_index = repo_dir / "設計" / "原典" / "index.md"
        canon_index.parent.mkdir(parents=True, exist_ok=True)
        canon_index.write_text("# 原典\n- [憲法](共通/00_プロジェクト憲法.md)\n", encoding="utf-8")

        canon_const = repo_dir / "設計" / "原典" / "共通" / "00_プロジェクト憲法.md"
        canon_const.parent.mkdir(parents=True, exist_ok=True)
        canon_const.write_text(
            "# 原典：プロジェクト憲法\n- **[CN-APP-001] 正常要件**\n- **[CN-APP-INV-001]** 正常不変条件\n",
            encoding="utf-8",
        )
        _run_git(["add", "."], cwd=repo_dir)
        _run_git(["commit", "-m", "docs: add initial canon"], cwd=repo_dir)
        base_commit = _run_git(["rev-parse", "HEAD"], cwd=repo_dir).stdout.strip()

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "New-GateResult", "Invoke-CanonGuardGate"],
        )
        escaped_repo = str(repo_dir).replace("'", "''")
        escaped_canon = str(canon_const).replace("'", "''")
        out_json = self.base_dir / "canon_gate_cases.json"
        escaped_json = str(out_json).replace("'", "''")

        # Act 1〜3 を 1 回の PowerShell 起動で順次検証:
        #  1) 非-Full で原典ドラフト・異本のみ変更 -> SKIPPED
        #  2) -Full で原典未変更・正常原典 -> PASSED (validate_executed=True)
        #  3) 非-Full で 設計/原典/ を無断改変 -> FAILED (unauthorized_canon_edit=True)
        ps_all = loader + f"""
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$rSkipDraftAndVariant = Invoke-CanonGuardGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('設計/原典_draft/rfc.md', '設計/基本設計/機能仕様/サンプル.md')
$rFullPass            = Invoke-CanonGuardGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('README.md') -Full

[System.IO.File]::WriteAllText('{escaped_canon}', "# 憲法`n- **[CN-APP-001] 無断改変**`n", $utf8NoBom)
$rUnauthorizedFail    = Invoke-CanonGuardGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -ChangedFiles @('設計/原典/共通/00_プロジェクト憲法.md')

$payload = [PSCustomObject]@{{
    skip_draft_variant = $rSkipDraftAndVariant
    full_pass          = $rFullPass
    unauthorized_fail  = $rUnauthorizedFail
}}
[System.IO.File]::WriteAllText('{escaped_json}', ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_all = _run_ps_command(ps_all, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res_all.returncode, 0, msg=res_all.stdout + "\n" + res_all.stderr)
        data = json.loads(out_json.read_text(encoding="utf-8"))

        # Assert 1: ドラフト・異本のみ変更時は SKIPPED
        self.assertTrue(data["skip_draft_variant"]["Passed"])
        self.assertEqual(data["skip_draft_variant"]["GateResult"]["name"], "canon_guard")
        self.assertEqual(data["skip_draft_variant"]["GateResult"]["status"], "SKIPPED")

        # Assert 2: -Full 正常系は PASSED かつ --validate が実行されること
        self.assertTrue(data["full_pass"]["Passed"])
        self.assertEqual(data["full_pass"]["GateResult"]["status"], "PASSED")
        self.assertTrue(data["full_pass"]["Report"]["validate_executed"])
        self.assertFalse(data["full_pass"]["Report"]["unauthorized_canon_edit"])
        self.assertEqual(data["full_pass"]["Report"]["validation_error_count"], 0)
        self.assertEqual(data["full_pass"]["Report"]["unique_requirement_ids"], 2)

        # Assert 3: 設計/原典/ の無断改変で FAILED かつガイドが含まれること
        self.assertFalse(data["unauthorized_fail"]["Passed"])
        self.assertEqual(data["unauthorized_fail"]["GateResult"]["status"], "FAILED")
        self.assertTrue(data["unauthorized_fail"]["Report"]["unauthorized_canon_edit"])
        self.assertIn("設計/原典/共通/00_プロジェクト憲法.md", data["unauthorized_fail"]["Report"]["changed_canon_files"])
        unauth_details = "\n".join(data["unauthorized_fail"]["GateResult"]["details"])
        self.assertIn("UNAUTHORIZED_CANON_EDIT", unauth_details)
        self.assertIn("設計/原典_draft/", unauth_details)

        # Act 4: 原典差分なしでもベース時点に 2 桁 ID 書式違反と逆向きリンクがある状態で -Full -> FAILED
        canon_const.write_text(
            "# 憲法\n- **[CN-APP-INV-01]** 2桁違反\n- [逆リンク](../../基本設計/機能仕様/sample.md)\n",
            encoding="utf-8",
        )
        _run_git(["add", "設計/原典/共通/00_プロジェクト憲法.md"], cwd=repo_dir)
        _run_git(["commit", "-m", "docs: commit invalid canon as base"], cwd=repo_dir)
        invalid_base = _run_git(["rev-parse", "HEAD"], cwd=repo_dir).stdout.strip()

        val_fail_json = self.base_dir / "canon_gate_val_fail.json"
        escaped_val_fail_json = str(val_fail_json).replace("'", "''")
        ps_val_fail = loader + f"""
$rValFail = Invoke-CanonGuardGate -RepoRootPath '{escaped_repo}' -BaseCommit '{invalid_base}' -ChangedFiles @() -Full
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_val_fail_json}', ($rValFail | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_val_fail = _run_ps_command(ps_val_fail, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res_val_fail.returncode, 0, msg=res_val_fail.stdout + "\n" + res_val_fail.stderr)
        val_fail = json.loads(val_fail_json.read_text(encoding="utf-8"))

        # Assert 4
        self.assertFalse(val_fail["Passed"])
        self.assertEqual(val_fail["GateResult"]["status"], "FAILED")
        self.assertFalse(val_fail["Report"]["unauthorized_canon_edit"])
        self.assertEqual(val_fail["Report"]["validation_error_count"], 2)
        val_details = "\n".join(val_fail["GateResult"]["details"])
        self.assertIn("CANON_ID_FORMAT_VIOLATION", val_details)
        self.assertIn("CANON_REVERSE_LINK_VIOLATION", val_details)

        # Act 5: git mv 設計/原典/... -> 設計/原典_draft/...（ステージ済み・コミット済み）で
        # Get-ChangedFiles が移動元を返し、非 -Full の Invoke-CanonGuardGate が SKIPPED にならず FAILED でブロックすること
        mv_repo = self._create_minimal_local_repo("canon_mv_gate_repo")
        mv_tools = mv_repo / "tools"
        mv_tools.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_canon_guard.py", mv_tools / "check_canon_guard.py")
        mv_canon = mv_repo / "設計" / "原典" / "共通" / "00_プロジェクト憲法.md"
        mv_canon.parent.mkdir(parents=True, exist_ok=True)
        mv_canon.write_text("# 原典：プロジェクト憲法\n- **[CN-APP-001] 正常**\n", encoding="utf-8")
        mv_draft_dir = mv_repo / "設計" / "原典_draft"
        mv_draft_dir.mkdir(parents=True, exist_ok=True)
        (mv_draft_dir / "README.md").write_text("# ドラフト\n", encoding="utf-8")
        _run_git(["add", "."], cwd=mv_repo)
        _run_git(["commit", "-m", "docs: add canon for mv test"], cwd=mv_repo)
        mv_base = _run_git(["rev-parse", "HEAD"], cwd=mv_repo).stdout.strip()

        _run_git(
            ["mv", "設計/原典/共通/00_プロジェクト憲法.md", "設計/原典_draft/00_プロジェクト憲法.md"],
            cwd=mv_repo,
        )

        mv_loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "Get-ChangedFiles", "New-GateResult", "Invoke-CanonGuardGate"],
        )
        escaped_mv_repo = str(mv_repo).replace("'", "''")
        mv_json = self.base_dir / "canon_gate_mv.json"
        escaped_mv_json = str(mv_json).replace("'", "''")
        ps_mv = mv_loader + f"""
$repoRoot = '{escaped_mv_repo}'
$cfStaged = Get-ChangedFiles -BaseCommit '{mv_base}'
$rStaged  = Invoke-CanonGuardGate -RepoRootPath $repoRoot -BaseCommit '{mv_base}' -ChangedFiles @($cfStaged.Files)

& git -C $repoRoot commit -m 'docs: unauthorized git mv canon to draft' | Out-Null
if ($LASTEXITCODE -ne 0) {{ throw "git commit mv failed" }}

$cfCommitted = Get-ChangedFiles -BaseCommit '{mv_base}'
$rCommitted  = Invoke-CanonGuardGate -RepoRootPath $repoRoot -BaseCommit '{mv_base}' -ChangedFiles @($cfCommitted.Files)

$payload = [PSCustomObject]@{{
    staged_files    = @($cfStaged.Files)
    staged_gate     = $rStaged
    committed_files = @($cfCommitted.Files)
    committed_gate  = $rCommitted
}}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText('{escaped_mv_json}', ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        res_mv = _run_ps_command(ps_mv, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res_mv.returncode, 0, msg=res_mv.stdout + "\n" + res_mv.stderr)
        mv_data = json.loads(mv_json.read_text(encoding="utf-8"))

        # Assert 5 (ステージ済み・コミット済み双方で移動元 設計/原典/... が検出され Gate 10 が FAILED となること)
        self.assertIn("設計/原典/共通/00_プロジェクト憲法.md", mv_data["staged_files"])
        self.assertFalse(mv_data["staged_gate"]["Passed"])
        self.assertEqual(mv_data["staged_gate"]["GateResult"]["status"], "FAILED")
        self.assertTrue(mv_data["staged_gate"]["Report"]["unauthorized_canon_edit"])

        self.assertIn("設計/原典/共通/00_プロジェクト憲法.md", mv_data["committed_files"])
        self.assertFalse(mv_data["committed_gate"]["Passed"])
        self.assertEqual(mv_data["committed_gate"]["GateResult"]["status"], "FAILED")
        self.assertTrue(mv_data["committed_gate"]["Report"]["unauthorized_canon_edit"])

    def test_InvokeTestTraitsCheckが正常系とTrait違反検知時の異常系を正しく処理すること(self) -> None:
        # Arrange: サンドボックスに check_test_traits.py と正常なテストクラスを配置
        repo_dir = self.base_dir / "traits_gate_repo"
        tools_dir = repo_dir / "tools"
        tools_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_test_traits.py", tools_dir / "check_test_traits.py")

        unit_test_file = repo_dir / "AudioEffector.Domain.Tests" / "Entities" / "SampleTests.cs"
        unit_test_file.parent.mkdir(parents=True, exist_ok=True)
        unit_test_file.write_text(
            "using Xunit;\n"
            "[Trait(\"Category\", \"Unit\")]\n"
            "public sealed class SampleTests\n"
            "{\n"
            "    [Fact]\n"
            "    public void Test_Ok() { }\n"
            "}\n",
            encoding="utf-8",
        )

        missing_script_repo = self.base_dir / "traits_missing_script_repo"
        missing_script_repo.mkdir(parents=True, exist_ok=True)

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "Invoke-TestTraitsCheck"],
        )
        escaped_repo = str(repo_dir).replace("'", "''")
        escaped_missing_repo = str(missing_script_repo).replace("'", "''")
        missing_trait_file = repo_dir / "AudioEffector.Domain.Tests" / "Entities" / "MissingTraitTests.cs"
        escaped_missing_trait_file = str(missing_trait_file).replace("'", "''")
        out_json = self.base_dir / "traits_gate_cases.json"
        escaped_json = str(out_json).replace("'", "''")

        ps_script = loader + f"""
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# Case 1: 全テストクラスに Trait 付与済み -> PASS
$rPass = Invoke-TestTraitsCheck -RepoRootPath '{escaped_repo}'

# Case 2: Trait 未付与テストクラスを追加 -> FAIL
$missingSrc = @"
using Xunit;
public sealed class MissingTraitTests
{{
    [Fact]
    public void Test_WithoutTrait() {{ }}
}}
"@
[System.IO.File]::WriteAllText('{escaped_missing_trait_file}', $missingSrc, $utf8NoBom)
$rFail = Invoke-TestTraitsCheck -RepoRootPath '{escaped_repo}'

# Case 3: check_test_traits.py 不在 -> FAIL
$rNoScript = Invoke-TestTraitsCheck -RepoRootPath '{escaped_missing_repo}'

$payload = [PSCustomObject]@{{
    pass_case = $rPass
    fail_case = $rFail
    no_script = $rNoScript
}}
[System.IO.File]::WriteAllText('{escaped_json}', ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        # Act
        res = _run_ps_command(ps_script, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        data = json.loads(out_json.read_text(encoding="utf-8"))

        # Assert Case 1 (正常系)
        pass_case = data["pass_case"]
        self.assertTrue(pass_case["Passed"])
        self.assertEqual(pass_case["ErrorCount"], 0)
        self.assertTrue(pass_case["Report"]["passed"])
        self.assertEqual(pass_case["Report"]["test_classes"], 1)
        self.assertEqual(pass_case["Report"]["unit_classes"], 1)
        self.assertEqual(pass_case["Report"]["violation_count"], 0)

        # Assert Case 2 (Trait 未付与違反)
        fail_case = data["fail_case"]
        self.assertFalse(fail_case["Passed"])
        self.assertEqual(fail_case["ErrorCount"], 1)
        self.assertFalse(fail_case["Report"]["passed"])
        self.assertEqual(fail_case["Report"]["violation_count"], 1)
        fail_details = "\n".join(fail_case["Details"])
        self.assertIn("missing_category", fail_details)
        self.assertIn("MissingTraitTests", fail_details)

        # Assert Case 3 (スクリプト不在)
        self.assertFalse(data["no_script"]["Passed"])
        self.assertEqual(data["no_script"]["ErrorCount"], 1)

    def test_InvokeSpecSyncGateがtoc_error_countとoutside_spec_link_count内訳表示およびREADMEとAGENTS単独変更トリガーを正しく処理すること(self) -> None:
        # Arrange: サンドボックス Git リポジトリに check_spec_sync.py と最小設計・README・AGENTS を配置
        repo_dir = self._create_minimal_local_repo("spec_sync_gate_repo")
        tools_dir = repo_dir / "tools"
        tools_dir.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO_ROOT / "tools" / "check_spec_sync.py", tools_dir / "check_spec_sync.py")

        (repo_dir / "設計").mkdir(parents=True, exist_ok=True)
        (repo_dir / "設計" / "spec_map.json").write_text(
            json.dumps({"ignore_patterns": ["**"], "mappings": []}, ensure_ascii=False),
            encoding="utf-8",
        )
        (repo_dir / "設計" / "index.md").write_text("# 設計トップ\n", encoding="utf-8")
        (repo_dir / "設計" / "toc.yml").write_text("- name: トップ\n  href: index.md\n", encoding="utf-8")
        (repo_dir / "README.md").write_text("# README\n- [設計](設計/index.md)\n", encoding="utf-8")
        (repo_dir / "AGENTS.md").write_text("# AGENTS\n- [設計](設計/index.md)\n", encoding="utf-8")
        _run_git(["add", "."], cwd=repo_dir)
        _run_git(["commit", "-m", "docs: add initial spec and root docs"], cwd=repo_dir)
        base_commit = _run_git(["rev-parse", "HEAD"], cwd=repo_dir).stdout.strip()

        loader = _ps_loader_snippet(
            VERIFY_LOOP,
            ["Stop-ProcessTree", "Invoke-ExternalCommand", "New-GateResult", "Invoke-SpecSyncGate"],
        )
        escaped_repo = str(repo_dir).replace("'", "''")
        escaped_readme = str(repo_dir / "README.md").replace("'", "''")
        escaped_agents = str(repo_dir / "AGENTS.md").replace("'", "''")
        escaped_notes = str(repo_dir / "notes.txt").replace("'", "''")
        escaped_toc = str(repo_dir / "設計" / "toc.yml").replace("'", "''")
        escaped_spec_index = str(repo_dir / "設計" / "index.md").replace("'", "''")
        out_json = self.base_dir / "spec_sync_gate_cases.json"
        escaped_json = str(out_json).replace("'", "''")

        ps_script = loader + f"""
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# Case 1: 非 -Full で無関係ファイルのみ変更 -> --validate 未起動で PASS
[System.IO.File]::WriteAllText('{escaped_notes}', "memo`n", $utf8NoBom)
$rUnrelated = Invoke-SpecSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}'
Remove-Item -LiteralPath '{escaped_notes}' -Force

# Case 2: 非 -Full でルート README.md 単独変更（リンク切れあり） -> --validate 自動起動で FAIL
[System.IO.File]::WriteAllText('{escaped_readme}', "# README`n- [壊れ](設計/不存在_readme.md)`n", $utf8NoBom)
$rReadmeTrigger = Invoke-SpecSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}'
& git -C '{escaped_repo}' checkout -- README.md
if ($LASTEXITCODE -ne 0) {{ throw "git checkout README.md failed" }}

# Case 3: 非 -Full でルート AGENTS.md 単独変更（リンク切れあり） -> --validate 自動起動で FAIL
[System.IO.File]::WriteAllText('{escaped_agents}', "# AGENTS`n- [壊れ](設計/不存在_agents.md)`n", $utf8NoBom)
$rAgentsTrigger = Invoke-SpecSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}'
& git -C '{escaped_repo}' checkout -- AGENTS.md
if ($LASTEXITCODE -ne 0) {{ throw "git checkout AGENTS.md failed" }}

# Case 4: toc_error_count=2（不存在+重複）および outside_spec_link_count=1 -> 失敗サマリに両内訳が表示されること
$badToc = "- name: トップ1`n  href: index.md`n- name: トップ重複`n  href: ./index.md`n- name: 不存在`n  href: 不存在.md`n"
[System.IO.File]::WriteAllText('{escaped_toc}', $badToc, $utf8NoBom)
[System.IO.File]::WriteAllText('{escaped_spec_index}', "# 設計トップ`n- [外部参照](../README.md)`n", $utf8NoBom)
$rBreakdownFail = Invoke-SpecSyncGate -RepoRootPath '{escaped_repo}' -BaseCommit '{base_commit}' -Full

$payload = [PSCustomObject]@{{
    unrelated      = $rUnrelated
    readme_trigger = $rReadmeTrigger
    agents_trigger = $rAgentsTrigger
    breakdown_fail = $rBreakdownFail
}}
[System.IO.File]::WriteAllText('{escaped_json}', ($payload | ConvertTo-Json -Depth 6), $utf8NoBom)
"""
        # Act
        res = _run_ps_command(ps_script, cwd=REPO_ROOT, timeout=60)
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        data = json.loads(out_json.read_text(encoding="utf-8"))

        # Assert Case 1: 無関係ファイルのみでは --validate 未起動
        self.assertTrue(data["unrelated"]["Passed"])
        self.assertFalse(data["unrelated"]["ValidateExecuted"])
        self.assertEqual(data["unrelated"]["GateResult"]["status"], "PASSED")

        # Assert Case 2: README.md 単独変更で --validate 自動起動しリンク切れを検知
        readme_res = data["readme_trigger"]
        self.assertFalse(readme_res["Passed"])
        self.assertTrue(readme_res["ValidateExecuted"])
        self.assertEqual(readme_res["GateResult"]["status"], "FAILED")
        self.assertEqual(readme_res["Report"]["broken_link_count"], 1)
        self.assertIn("README.md", "\n".join(readme_res["GateResult"]["details"]))

        # Assert Case 3: AGENTS.md 単独変更で --validate 自動起動しリンク切れを検知
        agents_res = data["agents_trigger"]
        self.assertFalse(agents_res["Passed"])
        self.assertTrue(agents_res["ValidateExecuted"])
        self.assertEqual(agents_res["GateResult"]["status"], "FAILED")
        self.assertEqual(agents_res["Report"]["broken_link_count"], 1)
        self.assertIn("AGENTS.md", "\n".join(agents_res["GateResult"]["details"]))

        # Assert Case 4: toc_error_count および outside_spec_link_count の内訳がサマリと詳細に表示されること
        bd_res = data["breakdown_fail"]
        self.assertFalse(bd_res["Passed"])
        self.assertTrue(bd_res["ValidateExecuted"])
        self.assertEqual(bd_res["GateResult"]["status"], "FAILED")
        self.assertEqual(bd_res["Report"]["toc_error_count"], 2)
        self.assertEqual(bd_res["Report"]["outside_spec_link_count"], 1)
        self.assertEqual(bd_res["GateResult"]["error_count"], 3)
        summary = bd_res["GateResult"]["summary"]
        self.assertIn("toc_error_count", summary)
        self.assertIn("2件", summary)
        self.assertIn("outside_spec_link_count", summary)
        self.assertIn("1件", summary)
        details_text = "\n".join(bd_res["GateResult"]["details"])
        self.assertIn("設計/toc.yml", details_text)
        self.assertIn("../README.md", details_text)

    def test_Gate5タイムアウト時に子孫プロセスツリーが強制終了されagent_buildが残留しないこと(self) -> None:
        # Arrange: .agent_build に読取専用ファイルを生成するスタブビルドと、
        # 孫 python プロセスを起動してハングする Gate 5 テストを配置する
        wt_dir = self._create_minimal_local_repo("gate5_timeout_repo")
        wt_tools = wt_dir / "tools"
        wt_tests = wt_tools / "tests"
        wt_tests.mkdir(parents=True, exist_ok=True)
        wt_script = wt_tools / "verify_loop.ps1"
        shutil.copy2(VERIFY_LOOP, wt_script)

        project_guid = "{22222222-2222-2222-2222-222222222222}"
        sln_content = (
            "Microsoft Visual Studio Solution File, Format Version 12.00\r\n"
            "# Visual Studio Version 17\r\n"
            f'Project("{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}") = "StubBuild", "StubBuild.csproj", "{project_guid}"\r\n'
            "EndProject\r\n"
            "Global\r\n"
            "\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n"
            "\t\tDebug|Any CPU = Debug|Any CPU\r\n"
            "\tEndGlobalSection\r\n"
            "\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n"
            f"\t\t{project_guid}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\r\n"
            f"\t\t{project_guid}.Debug|Any CPU.Build.0 = Debug|Any CPU\r\n"
            "\tEndGlobalSection\r\n"
            "EndGlobal\r\n"
        )
        (wt_dir / "AudioEffector.sln").write_text(sln_content, encoding="utf-8")

        csproj_content = (
            '<Project DefaultTargets="Build" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">\n'
            '  <Target Name="Restore" />\n'
            '  <Target Name="Build">\n'
            '    <MakeDir Directories="$(ArtifactsPath)\\nested" />\n'
            '    <WriteLinesToFile File="$(ArtifactsPath)\\nested\\stub.dll" Lines="dummy" Overwrite="true" />\n'
            '    <Exec Command="attrib +R &quot;$(ArtifactsPath)\\nested\\stub.dll&quot;" />\n'
            "  </Target>\n"
            '  <Target Name="VSTest" />\n'
            "</Project>\n"
        )
        (wt_dir / "StubBuild.csproj").write_text(csproj_content, encoding="utf-8")

        pid_file = self.base_dir / "gate5_grandchild_pid.txt"
        tmp_pid_file = self.base_dir / "gate5_grandchild_pid.txt.tmp"
        escaped_pid_file = str(pid_file).replace("\\", "\\\\")
        escaped_tmp_pid_file = str(tmp_pid_file).replace("\\", "\\\\")
        (wt_tests / "test_hang_with_child.py").write_text(
            "import os, subprocess, sys, time, unittest\n\n"
            "class HangWithChildTests(unittest.TestCase):\n"
            "    def test_01_spawn_grandchild_and_hang(self):\n"
            "        child = subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(60)'])\n"
            f"        with open('{escaped_tmp_pid_file}', 'w', encoding='utf-8') as f:\n"
            "            f.write(str(child.pid))\n"
            "            f.flush()\n"
            "            os.fsync(f.fileno())\n"
            f"        os.replace('{escaped_tmp_pid_file}', '{escaped_pid_file}')\n"
            "        print('HANG_CHILD_SPAWNED', flush=True)\n"
            "        time.sleep(60)\n",
            encoding="utf-8",
        )

        # tools/ 変更をコミットして非 -Full でも Gate 5 を確実に起動する
        _run_git(["add", "."], cwd=wt_dir)
        _run_git(["commit", "-m", "test: add gate5 hang stub"], cwd=wt_dir)

        json_out = self.base_dir / "gate5_timeout_report.json"
        grandchild_pid = 0
        try:
            # Act
            run_res = _run_ps1_file(
                wt_script,
                [
                    "-NoBuildLock",
                    "-SkipSpecSync",
                    "-SkipLicenseSync",
                    "-SkipCommitMessageCheck",
                    "-SkipDddCheck",
                    "-SkipUseCaseMappingCheck",
                    "-PythonTestTimeoutSeconds",
                    "5",
                    "-JsonOut",
                    str(json_out),
                ],
                cwd=wt_dir,
                timeout=60,
            )

            # Assert: 全体 FAIL / Gate 5 タイムアウト
            self.assertEqual(run_res.returncode, 1, msg=run_res.stdout + "\n" + run_res.stderr)
            self.assertTrue(json_out.is_file(), msg=f"JSON レポートが生成されていません: {json_out}")
            report = json.loads(json_out.read_text(encoding="utf-8"))
            self.assertFalse(report["overall_passed"])
            self.assertEqual(report["exit_code"], 1)
            self.assertTrue(report["cleanup_succeeded"], msg="cleanup_succeeded が true ではありません。")

            py_gates = [g for g in report["gates"] if g["name"] == "python_tools_test"]
            self.assertEqual(len(py_gates), 1)
            py_gate = py_gates[0]
            self.assertEqual(py_gate["status"], "FAILED")
            self.assertEqual(py_gate["error_count"], 1)
            self.assertIn("5秒超過", py_gate["summary"])
            self.assertIn("プロセスツリーを強制終了", py_gate["summary"])
            self.assertTrue(
                any("test_hang_with_child" in line or "test_01_spawn_grandchild_and_hang" in line for line in py_gate["details"]),
                msg=f"details に停止テスト名が含まれていません: {py_gate['details']}",
            )

            # Assert: 孫プロセスが残存していないこと
            self.assertTrue(pid_file.is_file(), "孫プロセス PID ファイルが生成されていません。")
            grandchild_pid = int(pid_file.read_text(encoding="utf-8").strip())
            deadline = time.monotonic() + 5.0
            while time.monotonic() < deadline and _is_pid_alive(grandchild_pid):
                time.sleep(0.1)
            self.assertFalse(_is_pid_alive(grandchild_pid), f"Gate 5 タイムアウト後に孫プロセス (PID={grandchild_pid}) が残存しています。")

            # Assert: .agent_build ディレクトリ（読取専用ファイル含む）が残留していないこと
            self.assertFalse((wt_dir / ".agent_build").exists(), ".agent_build ディレクトリが残留しています。")
        finally:
            if grandchild_pid > 0 and _is_pid_alive(grandchild_pid):
                subprocess.run(
                    ["taskkill", "/PID", str(grandchild_pid), "/T", "/F"],
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    check=False,
                )

    def test_StopProcessTreeが子孫プロセスを終了しRemoveAgentBuildDirが読取専用ファイルと空ルートを削除すること(self) -> None:
        # Arrange: 親子孫の Python プロセスツリーを起動
        pid_file = self.base_dir / "tree_grandchild_pid.txt"
        tmp_pid_file = self.base_dir / "tree_grandchild_pid.txt.tmp"
        escaped_pid_file = str(pid_file).replace("\\", "\\\\")
        escaped_tmp_pid_file = str(tmp_pid_file).replace("\\", "\\\\")
        parent_code = (
            "import os, subprocess, sys, time\n"
            "c = subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(60)'])\n"
            f"with open('{escaped_tmp_pid_file}', 'w', encoding='utf-8') as f:\n"
            "    f.write(str(c.pid))\n"
            "    f.flush()\n"
            "    os.fsync(f.fileno())\n"
            f"os.replace('{escaped_tmp_pid_file}', '{escaped_pid_file}')\n"
            "time.sleep(60)\n"
        )
        parent_proc = subprocess.Popen([sys.executable, "-c", parent_code])
        grandchild_pid = 0
        try:
            loaded_pid = _wait_for_pid_file(pid_file, timeout_sec=10.0)
            self.assertIsNotNone(loaded_pid, "孫プロセス PID の記録に失敗しました。")
            assert loaded_pid is not None
            grandchild_pid = loaded_pid
            self.assertTrue(_is_pid_alive(parent_proc.pid))
            self.assertTrue(_is_pid_alive(grandchild_pid))

            # Arrange: 読取専用ファイルを含む .agent_build/run_test を作成
            build_root = self.base_dir / "cleanup_root" / ".agent_build"
            run_dir = build_root / "run_test_01"
            ro_file = run_dir / "nested" / "readonly.dll"
            ro_file.parent.mkdir(parents=True, exist_ok=True)
            ro_file.write_text("locked-ro", encoding="utf-8")
            os.chmod(ro_file, 0o444)

            loader = _ps_loader_snippet(VERIFY_LOOP, ["Stop-ProcessTree", "Remove-AgentBuildDir"])
            ps_script = loader + f"""
Stop-ProcessTree -ProcessId {parent_proc.pid}
$removed = Remove-AgentBuildDir -RunDirToRemove '{str(run_dir).replace("'", "''")}' -RootDirToPrune '{str(build_root).replace("'", "''")}'
$removedEmpty = Remove-AgentBuildDir -RunDirToRemove '' -RootDirToPrune ''
[PSCustomObject]@{{
    removed       = $removed
    removed_empty = $removedEmpty
}} | ConvertTo-Json -Compress
"""
            # Act
            res = _run_ps_command(ps_script, cwd=REPO_ROOT, timeout=30)
            self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
            payload = json.loads(res.stdout)

            # Assert
            self.assertFalse(_is_pid_alive(parent_proc.pid), "親プロセスが残存しています。")
            self.assertFalse(_is_pid_alive(grandchild_pid), "孫プロセスが残存しています。")
            self.assertTrue(payload["removed"])
            self.assertTrue(payload["removed_empty"])
            self.assertFalse(run_dir.exists())
            self.assertFalse(build_root.exists())
        finally:
            if parent_proc.poll() is None:
                subprocess.run(
                    ["taskkill", "/PID", str(parent_proc.pid), "/T", "/F"],
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    check=False,
                )
            try:
                parent_proc.wait(timeout=5)
            except (subprocess.TimeoutExpired, OSError):
                pass
            if grandchild_pid > 0 and _is_pid_alive(grandchild_pid):
                subprocess.run(
                    ["taskkill", "/PID", str(grandchild_pid), "/T", "/F"],
                    stdout=subprocess.DEVNULL,
                    stderr=subprocess.DEVNULL,
                    check=False,
                )

    def test_StopProcessTreeとRemoveAgentBuildDirがLASTEXITCODEを保全し相対パスとスラッシュ区切りを安全に処理すること(self) -> None:
        # Arrange: 相対パス・スラッシュ区切りパスで削除対象ディレクトリを作成
        parent_root = self.base_dir / "rel_cleanup_root"
        run_dir = parent_root / ".agent_build" / "run_rel"
        nested_file = run_dir / "sub" / "artifact.bin"
        nested_file.parent.mkdir(parents=True, exist_ok=True)
        nested_file.write_text("rel", encoding="utf-8")
        os.chmod(nested_file, 0o444)

        loader = _ps_loader_snippet(VERIFY_LOOP, ["Stop-ProcessTree", "Remove-AgentBuildDir"])
        ps_script = loader + f"""
Set-Location -LiteralPath '{str(parent_root).replace("'", "''")}'
$global:LASTEXITCODE = 0
Stop-ProcessTree -ProcessId 999999 -WaitExitTimeoutMs 0
$ecAfterStop = $global:LASTEXITCODE
$removedRel = Remove-AgentBuildDir -RunDirToRemove '.agent_build/run_rel' -RootDirToPrune '.agent_build'
$ecAfterRemove = $global:LASTEXITCODE
[PSCustomObject]@{{
    ec_after_stop   = $ecAfterStop
    ec_after_remove = $ecAfterRemove
    removed_rel     = $removedRel
}} | ConvertTo-Json -Compress
"""
        # Act
        res = _run_ps_command(ps_script, cwd=REPO_ROOT, timeout=30)

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        payload = json.loads(res.stdout)
        self.assertEqual(payload["ec_after_stop"], 0)
        self.assertEqual(payload["ec_after_remove"], 0)
        self.assertTrue(payload["removed_rel"])
        self.assertFalse(run_dir.exists())
        self.assertFalse((parent_root / ".agent_build").exists())

    def test_PowerShellSessionがタイムアウト再起動後にAST関数を再ロードしPushLocation残存を復元すること(self) -> None:
        # Arrange: 専用セッションへ AST 関数をプリロード
        session = PowerShellSession()
        other_dir = self.base_dir / "ps_other_dir"
        other_dir.mkdir(parents=True, exist_ok=True)
        try:
            session.preload_ast_functions(VERIFY_LOOP, ["Test-IsGitWorktree"])

            # Act 1: タイムアウトを起こして常駐プロセスを再起動させ、プリロード済み関数が引き続き呼べることを検証
            with self.assertRaises(subprocess.TimeoutExpired):
                session.run_command("Start-Sleep -Seconds 10", cwd=self.base_dir, timeout=1)

            escaped_base = str(self.base_dir).replace("'", "''")
            after_restart = session.run_command(
                f"Test-IsGitWorktree -RepoPath '{escaped_base}' | ConvertTo-Json -Compress",
                cwd=self.base_dir,
                timeout=30,
            )
            self.assertEqual(after_restart.returncode, 0, msg=after_restart.stdout + "\n" + after_restart.stderr)
            self.assertEqual(after_restart.stdout.strip(), "false")

            # Act 2: スクリプト内で Push-Location を残したまま終了しても次回カレントディレクトリが汚染されないこと
            before_loc = session.run_command("(Get-Location).ProviderPath", cwd=None, timeout=30)
            self.assertEqual(before_loc.returncode, 0, msg=before_loc.stdout + "\n" + before_loc.stderr)
            escaped_other = str(other_dir).replace("'", "''")
            push_res = session.run_command(
                f"Push-Location -LiteralPath '{escaped_other}'",
                cwd=self.base_dir,
                timeout=30,
            )
            self.assertEqual(push_res.returncode, 0, msg=push_res.stdout + "\n" + push_res.stderr)

            after_loc = session.run_command("(Get-Location).ProviderPath", cwd=None, timeout=30)
            self.assertEqual(after_loc.returncode, 0, msg=after_loc.stdout + "\n" + after_loc.stderr)
            self.assertEqual(Path(after_loc.stdout.strip()).resolve(), Path(before_loc.stdout.strip()).resolve())
            self.assertNotEqual(Path(after_loc.stdout.strip()).resolve(), other_dir.resolve())
        finally:
            session.close()

    def test_RemoveAgentBuildDirがDetailedでリトライ削除と他並列実行保護およびロック残存診断を厳密判定すること(self) -> None:
        loader = _ps_loader_snippet(VERIFY_LOOP, ["Remove-AgentBuildDir"])

        # Case 1: 他並列実行ディレクトリ (run_99999_11223344) が共存する場合、
        # 自実行 (run_12345_abcdef01, ReadOnly 含む) のみ削除し、他実行は保持して Succeeded=True を返すこと
        build_root_parallel = self.base_dir / "parallel_cleanup" / ".agent_build"
        my_run = build_root_parallel / "run_12345_abcdef01"
        other_run = build_root_parallel / "run_99999_11223344"
        my_ro = my_run / "bin" / "app.dll"
        my_ro.parent.mkdir(parents=True, exist_ok=True)
        my_ro.write_text("mine", encoding="utf-8")
        os.chmod(my_ro, 0o444)
        other_file = other_run / "bin" / "other.dll"
        other_file.parent.mkdir(parents=True, exist_ok=True)
        other_file.write_text("other", encoding="utf-8")

        # Case 1b: 親 .agent_build/ に run_* 以外の残存 (bin/) のみある場合、NonRunEntries に記録して誤削除しないこと
        build_root_nonrun = self.base_dir / "nonrun_cleanup" / ".agent_build"
        nonrun_bin = build_root_nonrun / "bin"
        nonrun_bin.mkdir(parents=True, exist_ok=True)
        (nonrun_bin / "manual.dll").write_text("manual", encoding="utf-8")

        # Case 2: 別プロセスがファイルハンドルを保持して削除不能な場合、
        # リトライ後に Succeeded=False・ResidualPaths・Diagnostics を返し、非 Detailed も false を返すこと
        build_root_locked = self.base_dir / "locked_cleanup" / ".agent_build"
        locked_run = build_root_locked / "run_54321_deadbeef"
        locked_file = locked_run / "locked.bin"
        locked_file.parent.mkdir(parents=True, exist_ok=True)
        locked_file.write_text("locked", encoding="utf-8")
        ready_flag = self.base_dir / "file_lock_ready.flag"
        lock_code = (
            "import pathlib, sys; "
            "f = open(sys.argv[1], 'r+b'); "
            "pathlib.Path(sys.argv[2]).write_text('ready', encoding='utf-8'); "
            "sys.stdin.read(); "
            "f.close()"
        )
        lock_proc = subprocess.Popen(
            [sys.executable, "-c", lock_code, str(locked_file), str(ready_flag)],
            stdin=subprocess.PIPE,
        )
        try:
            self.assertTrue(_wait_for_file(ready_flag, timeout_sec=10.0), "ファイルロック保持プロセスの起動に失敗しました。")

            ps_script = loader + f"""
$global:LASTEXITCODE = 0
$rParallel = Remove-AgentBuildDir -RunDirToRemove '{str(my_run).replace("'", "''")}' -RootDirToPrune '{str(build_root_parallel).replace("'", "''")}' -MaxAttempts 2 -Detailed
$rNonRun = Remove-AgentBuildDir -RunDirToRemove '' -RootDirToPrune '{str(build_root_nonrun).replace("'", "''")}' -MaxAttempts 2 -Detailed
$rLockedDetailed = Remove-AgentBuildDir -RunDirToRemove '{str(locked_run).replace("'", "''")}' -RootDirToPrune '{str(build_root_locked).replace("'", "''")}' -MaxAttempts 2 -Detailed
$rLockedBool = Remove-AgentBuildDir -RunDirToRemove '{str(locked_run).replace("'", "''")}' -RootDirToPrune '{str(build_root_locked).replace("'", "''")}' -MaxAttempts 2
$ecAfter = $global:LASTEXITCODE
[PSCustomObject]@{{
    parallel        = $rParallel
    non_run         = $rNonRun
    locked_detailed = $rLockedDetailed
    locked_bool     = $rLockedBool
    ec_after        = $ecAfter
}} | ConvertTo-Json -Depth 5
"""
            res = _run_ps_command(ps_script, cwd=REPO_ROOT, timeout=30)
            self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
            payload = json.loads(res.stdout)

            # Assert Case 1
            p_res = payload["parallel"]
            self.assertTrue(p_res["Succeeded"])
            self.assertTrue(p_res["RunDirRemoved"])
            self.assertFalse(p_res["RunDirExists"])
            self.assertTrue(p_res["RootDirExists"])
            self.assertFalse(p_res["RootEmptyResidual"])
            self.assertIn("run_99999_11223344", p_res["OtherRunDirs"])
            self.assertFalse(my_run.exists())
            self.assertTrue(other_file.is_file())

            # Assert Case 1b
            nr_res = payload["non_run"]
            self.assertTrue(nr_res["Succeeded"])
            self.assertTrue(nr_res["RootDirExists"])
            self.assertIn("bin", nr_res["NonRunEntries"])
            self.assertTrue((nonrun_bin / "manual.dll").is_file())

            # Assert Case 2
            l_res = payload["locked_detailed"]
            self.assertFalse(l_res["Succeeded"])
            self.assertFalse(l_res["RunDirRemoved"])
            self.assertTrue(l_res["RunDirExists"])
            self.assertEqual(l_res["AttemptsUsed"], 2)
            self.assertTrue(any("locked.bin" in p for p in l_res["ResidualPaths"]), msg=f"ResidualPaths={l_res['ResidualPaths']}")
            self.assertTrue(any("2 回試行" in d for d in l_res["Diagnostics"]), msg=f"Diagnostics={l_res['Diagnostics']}")
            self.assertFalse(payload["locked_bool"])
            self.assertEqual(payload["ec_after"], 0)
        finally:
            if lock_proc.stdin is not None and not lock_proc.stdin.closed:
                lock_proc.stdin.close()
            if lock_proc.poll() is None:
                try:
                    lock_proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    lock_proc.kill()
                    lock_proc.wait(timeout=10)

        # Case 3: ロック解放後に再実行するとリトライ削除が成功しルートディレクトリも消えること
        cleanup_res = _run_ps_command(
            loader
            + f"""
$rClean = Remove-AgentBuildDir -RunDirToRemove '{str(locked_run).replace("'", "''")}' -RootDirToPrune '{str(build_root_locked).replace("'", "''")}' -Detailed
$rClean | ConvertTo-Json -Depth 4
""",
            cwd=REPO_ROOT,
            timeout=30,
        )
        self.assertEqual(cleanup_res.returncode, 0, msg=cleanup_res.stdout + "\n" + cleanup_res.stderr)
        clean_payload = json.loads(cleanup_res.stdout)
        self.assertTrue(clean_payload["Succeeded"])
        self.assertFalse(clean_payload["RunDirExists"])
        self.assertFalse(clean_payload["RootDirExists"])
        self.assertFalse(build_root_locked.exists())

    def test_verify_loopがagent_build残存時にcleanup_succeeded_falseと診断ログを出力しクリーンアップ済み表示を出さないこと(self) -> None:
        # Arrange: 空の .agent_build/ を別プロセスの CWD としてロックし、削除不能状態を確実に再現する
        wt_dir = self._create_minimal_local_repo("cleanup_fail_repo")
        wt_tools = wt_dir / "tools"
        wt_tools.mkdir(parents=True, exist_ok=True)
        wt_script = wt_tools / "verify_loop.ps1"
        shutil.copy2(VERIFY_LOOP, wt_script)

        build_root = wt_dir / ".agent_build"
        build_root.mkdir(parents=True, exist_ok=True)
        ready_flag = self.base_dir / "cwd_lock_ready.flag"
        holder_code = (
            "import pathlib, sys; "
            "pathlib.Path(sys.argv[1]).write_text('ready', encoding='utf-8'); "
            "sys.stdin.read()"
        )
        holder_proc = subprocess.Popen(
            [sys.executable, "-c", holder_code, str(ready_flag)],
            cwd=str(build_root),
            stdin=subprocess.PIPE,
        )
        json_out = self.base_dir / "cleanup_fail_report.json"
        try:
            self.assertTrue(_wait_for_file(ready_flag, timeout_sec=10.0), "CWD ロックプロセスの起動に失敗しました。")

            # Act: Preflight 失敗経由で finally クリーンアップを高速実行
            run_res = _run_ps1_file(
                wt_script,
                ["-Full", "-TestFilter", "DummyFilter", "-JsonOut", str(json_out)],
                cwd=wt_dir,
                timeout=60,
            )

            # Assert: cleanup_succeeded=false・診断ログ出力・非残留表示が出ないこと
            self.assertEqual(run_res.returncode, 1, msg=run_res.stdout + "\n" + run_res.stderr)
            self.assertIn("cleanup_succeeded: false", run_res.stdout)
            self.assertIn("[RESIDUAL]", run_res.stdout)
            self.assertIn("[DIAG]", run_res.stdout)
            self.assertNotIn(".agent_build クリーンアップ済み", run_res.stdout)

            self.assertTrue(json_out.is_file(), msg=f"JSON レポートが生成されていません: {json_out}")
            report = json.loads(json_out.read_text(encoding="utf-8"))
            self.assertFalse(report["overall_passed"])
            self.assertEqual(report["exit_code"], 1)
            self.assertFalse(report["cleanup_succeeded"])
            self.assertTrue(
                any(".agent_build" in p for p in report["cleanup_residual_paths"]),
                msg=f"cleanup_residual_paths={report.get('cleanup_residual_paths')}",
            )
            self.assertGreater(len(report["cleanup_diagnostics"]), 0)
        finally:
            if holder_proc.stdin is not None and not holder_proc.stdin.closed:
                holder_proc.stdin.close()
            if holder_proc.poll() is None:
                try:
                    holder_proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    holder_proc.kill()
                    holder_proc.wait(timeout=10)
            if build_root.exists():
                shutil.rmtree(build_root, ignore_errors=True)

        # Act 2: 親 .agent_build/ に run_* 以外の残存 (bin/) のみがある場合、
        # コンソールへ [WARN] が出力されサマリに「run_* 以外の残存: 1件」が含まれて誤表示されないこと
        nonrun_bin = build_root / "bin"
        nonrun_bin.mkdir(parents=True, exist_ok=True)
        (nonrun_bin / "manual.dll").write_text("manual", encoding="utf-8")
        json_nonrun = self.base_dir / "cleanup_nonrun_report.json"
        try:
            res_nonrun = _run_ps1_file(
                wt_script,
                ["-Full", "-TestFilter", "DummyFilter", "-JsonOut", str(json_nonrun)],
                cwd=wt_dir,
                timeout=60,
            )
            self.assertEqual(res_nonrun.returncode, 1, msg=res_nonrun.stdout + "\n" + res_nonrun.stderr)
            self.assertIn("[WARN]", res_nonrun.stdout)
            self.assertIn("run_* 以外の残存", res_nonrun.stdout)
            self.assertNotIn("/ .agent_build クリーンアップ済み", res_nonrun.stdout)
            self.assertTrue((nonrun_bin / "manual.dll").is_file())
            rep_nonrun = json.loads(json_nonrun.read_text(encoding="utf-8"))
            self.assertTrue(rep_nonrun["cleanup_succeeded"])
        finally:
            if build_root.exists():
                shutil.rmtree(build_root, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()
