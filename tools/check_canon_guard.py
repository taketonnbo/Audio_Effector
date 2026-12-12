#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
原典（Canon）保護・整合検証スクリプト (Canon Guard Checker)

CLDD（校合駆動開発）において、確定済み原典（設計/原典/）の不可侵性と
機械的整合性をシステムレベルで保証する CLI ツール。

主な検証内容:
  1. 無断改変検知（デフォルト実行）:
     - --base <REF>（既定: develop）との差分（コミット済み＋未コミット作業ツリー）から
       設計/原典/** の追加・変更・削除を検出し、終了コード 1 でブロックする。
     - 設計/原典_draft/ や異本（設計/基本設計/・設計/詳細設計/・現行 設計/機能仕様/ 等）の
       変更はブロック対象外。
     - 人間が意図的に原典を編集・確定する PR や検証用に --allow-canon-edit で明示許可可能。
  2. 原典フォーマット・ID・構造整合検証（--validate）:
     - 要件 ID 書式（^CN-[A-Z0-9]{2,6}-(?:INV-)?[0-9]{3}$）・全ファイル横断重複 0 件
     - 依存方向（逆向きリンク禁止）: 設計/原典/ から異本ディレクトリへの相対リンク禁止
       （設計/原典/ 内の相互リンクは許可）
     - ディレクトリ階層規約: 設計/原典/ 直下は index.md のみ、本体は 共通/ または 機能要件/ 配下

使用法:
  python tools/check_canon_guard.py [options]
  python tools/check_canon_guard.py --base origin/develop --validate
  python tools/check_canon_guard.py --validate
  python tools/check_canon_guard.py --base origin/develop --allow-canon-edit --validate

主なオプション:
  --base REF              比較対象のベースブランチ/コミット (既定: develop。--validate 単独時は省略)
  --prefer-origin-base    --base 解決時にローカルより origin/<base> を優先する
  --committed-only        作業ツリーの未コミット差分を含めず base...HEAD のみ検査する
  --allow-canon-edit      設計/原典/ の変更を明示オプトインで許可する（人間による確定作業専用）
  --validate              設計/原典/ の要件 ID 書式・重複・逆向きリンク・階層規約を検証する
  --files FILE ...        git diff の代わりに差分対象ファイルパスを直接指定する
  --repo-root PATH        検証対象のリポジトリルートを指定する (省略時は自動解決)
  --json                  構造化 JSON 形式で出力する
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import urllib.parse
from pathlib import Path
from typing import Any, Dict, List, Optional, Sequence, Tuple

if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass


DEFAULT_REPO_ROOT = Path(__file__).resolve().parent.parent
CANON_DIR_NAME = "設計/原典"
CANON_DIR_PREFIX = "設計/原典/"
ALLOWED_CANON_SUBDIRS: Tuple[str, ...] = ("共通", "機能要件")
FORBIDDEN_VARIANT_PREFIXES: Tuple[str, ...] = (
    "設計/基本設計/",
    "設計/詳細設計/",
    "設計/機能仕様/",
    "設計/画面設計/",
    "設計/ユースケース/",
    "設計/主要オブジェクト/",
    "設計/デザインシステム/",
)

CANON_EDIT_GUIDANCE = (
    "原典（設計/原典/）は人間のみ編集可。"
    "変更が必要な場合は 設計/原典_draft/ または Issue で RFC 提案すること"
    "（人間による意図的な編集・確定作業時のみ --allow-canon-edit を使用）。"
)

CANON_ID_STRICT_RE = re.compile(r"^CN-[A-Z0-9]{2,6}-(?:INV-)?[0-9]{3}$")
CANON_ID_CANDIDATE_RE = re.compile(r"\[([Cc][Nn]-[^\[\]\r\n]*)\]")
CANON_ID_BARE_CANDIDATE_RE = re.compile(r"(?<![A-Za-z0-9_\[\-/])([Cc][Nn]-[A-Za-z0-9_-]+)")

_FENCE_RE = re.compile(r"^ {0,3}(`{3,}|~{3,})(.*)$")
_INLINE_CODE_RE = re.compile(r"(`+)(?!`)(.+?)(?<!`)\1(?!`)")
_MARKDOWN_LINK_RE = re.compile(r"\[[^\]]*\]\(([^()\n]*(?:\([^()\n]*\)[^()\n]*)*)\)")
_REF_LINK_DEF_RE = re.compile(r"^ {0,3}\[([^\]]+)\]:\s*(<[^>\r\n]+>|\S+)")
_LINK_TITLE_RE = re.compile(r'\s+(?:"[^"]*"|\'[^\']*\'|\([^)]*\))\s*$')
_PLACEHOLDER_RE = re.compile(r"<[^<>]+>")
_SCHEME_RE = re.compile(r"^[a-zA-Z][a-zA-Z0-9+.-]+:")


def normalize_path(path_str: str) -> str:
    """パス区切りを POSIX スラッシュへ正規化し、先頭の ./ を除去する。"""
    normalized = path_str.strip().replace("\\", "/")
    while normalized.startswith("./"):
        normalized = normalized[2:]
    return normalized


def is_canon_path(rel_path: str) -> bool:
    """指定の相対パスが確定済み原典（設計/原典/**）配下か判定する。

    設計/原典_draft/** などの別ディレクトリは誤マッチしないよう厳密判定する。
    """
    norm = normalize_path(rel_path)
    return norm == CANON_DIR_NAME or norm.startswith(CANON_DIR_PREFIX)


def is_forbidden_variant_path(rel_path: str) -> bool:
    """指定の相対パスが逆向きリンク禁止対象の異本ディレクトリ配下か判定する。"""
    norm = normalize_path(rel_path)
    for prefix in FORBIDDEN_VARIANT_PREFIXES:
        bare = prefix.rstrip("/")
        if norm == bare or norm.startswith(prefix):
            return True
    return False


def _run_git(args: Sequence[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    """git コマンドを UTF-8・core.quotepath=false で実行する。"""
    return subprocess.run(
        ["git", "-c", "core.quotepath=false", *args],
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )


def resolve_base_commit(
    repo_root: Path,
    base_ref: str,
    prefer_origin_base: bool = False,
) -> Tuple[Optional[str], Optional[str], Optional[str]]:
    """比較元 ref からマージベースコミットを解決する。(merge_base, resolved_ref, error_message)"""
    trimmed = base_ref.strip()
    if not trimmed:
        return None, None, "--base には空でないブランチ名またはコミットを指定してください。"

    if trimmed.startswith("refs/remotes/origin/"):
        normalized = "origin/" + trimmed[len("refs/remotes/origin/"):]
    elif trimmed.startswith("refs/heads/"):
        normalized = trimmed[len("refs/heads/"):]
    else:
        normalized = trimmed

    candidates: List[Tuple[str, str]] = []
    if not normalized.startswith("origin/"):
        if prefer_origin_base:
            candidates.append((f"origin/{normalized}", f"origin/{normalized}^{{commit}}"))
            candidates.append((normalized, f"{normalized}^{{commit}}"))
        else:
            candidates.append((normalized, f"{normalized}^{{commit}}"))
            candidates.append((f"origin/{normalized}", f"origin/{normalized}^{{commit}}"))
    else:
        candidates.append((normalized, f"{normalized}^{{commit}}"))

    resolved_commit: Optional[str] = None
    resolved_ref: Optional[str] = None
    last_err = ""
    for name, spec in candidates:
        res = _run_git(["rev-parse", "--verify", "--quiet", spec], cwd=repo_root)
        if res.returncode == 0 and res.stdout.strip():
            resolved_commit = res.stdout.strip().splitlines()[0].strip()
            resolved_ref = name
            break
        err_text = (res.stderr + " " + res.stdout).strip()
        if err_text:
            last_err = err_text

    if not resolved_commit or not resolved_ref:
        detail = f" ({last_err})" if last_err else ""
        return None, None, f"比較元 '{base_ref}' を解決できませんでした。{detail}"

    mb_res = _run_git(["merge-base", resolved_commit, "HEAD"], cwd=repo_root)
    if mb_res.returncode == 0 and mb_res.stdout.strip():
        merge_base = mb_res.stdout.strip().splitlines()[0].strip()
        return merge_base, resolved_ref, None

    return resolved_commit, resolved_ref, None


def _parse_name_status_lines(stdout: str) -> List[Tuple[str, str]]:
    """git diff --name-status --no-renames の出力行を (status, path) ペアへ変換する。"""
    entries: List[Tuple[str, str]] = []
    for raw_line in stdout.splitlines():
        line = raw_line.strip()
        if not line:
            continue
        parts = line.split("\t")
        if len(parts) < 2:
            continue
        status = parts[0].strip()[:1] or "M"
        path = normalize_path(parts[1])
        if path:
            entries.append((status, path))
    return entries


def collect_changed_entries(
    repo_root: Path,
    base_commit: str,
    include_working: bool = True,
) -> Tuple[Optional[List[Dict[str, Any]]], Optional[str]]:
    """base_commit 以降および作業ツリーの変更ファイル一覧（ステータス付き）を収集する。"""
    by_path: Dict[str, Dict[str, Any]] = {}

    def _record(path: str, status: str, source: str) -> None:
        existing = by_path.get(path)
        if existing is None:
            by_path[path] = {
                "path": path,
                "status": status,
                "sources": [source],
            }
        else:
            if source not in existing["sources"]:
                existing["sources"].append(source)
            # 削除・追加などより強い変更種別を優先反映する（未コミット側の最新状態を尊重）
            if source in ("unstaged", "staged", "untracked"):
                existing["status"] = status

    diff_res = _run_git(["diff", "--name-status", "--no-renames", f"{base_commit}..HEAD"], cwd=repo_root)
    if diff_res.returncode != 0:
        err_text = (diff_res.stderr + " " + diff_res.stdout).strip()
        return None, f"ベースコミット '{base_commit}' からの差分取得に失敗しました: {err_text}"
    for status, path in _parse_name_status_lines(diff_res.stdout):
        _record(path, status, "committed")

    if include_working:
        staged_res = _run_git(["diff", "--name-status", "--no-renames", "--cached"], cwd=repo_root)
        if staged_res.returncode != 0:
            err_text = (staged_res.stderr + " " + staged_res.stdout).strip()
            return None, f"ステージ済み差分の取得に失敗しました: {err_text}"
        for status, path in _parse_name_status_lines(staged_res.stdout):
            _record(path, status, "staged")

        unstaged_res = _run_git(["diff", "--name-status", "--no-renames"], cwd=repo_root)
        if unstaged_res.returncode != 0:
            err_text = (unstaged_res.stderr + " " + unstaged_res.stdout).strip()
            return None, f"未ステージ差分の取得に失敗しました: {err_text}"
        for status, path in _parse_name_status_lines(unstaged_res.stdout):
            _record(path, status, "unstaged")

        untracked_res = _run_git(["ls-files", "--others", "--exclude-standard"], cwd=repo_root)
        if untracked_res.returncode != 0:
            err_text = (untracked_res.stderr + " " + untracked_res.stdout).strip()
            return None, f"未追跡ファイルの取得に失敗しました: {err_text}"
        for raw_line in untracked_res.stdout.splitlines():
            path = normalize_path(raw_line)
            if path:
                _record(path, "A", "untracked")

    result = [by_path[k] for k in sorted(by_path.keys())]
    return result, None


def extract_local_link_target(raw_target: str) -> Optional[str]:
    """Markdown リンクターゲットからローカル相対パスを抽出する。外部 URL やアンカーのみは None。"""
    target = raw_target.strip()
    if not target:
        return None

    target = _LINK_TITLE_RE.sub("", target).strip()
    if not target:
        return None

    # CommonMark の角括弧囲み URL（例: <../../機能仕様/sample.md>, <../../機能仕様/スペース あり.md>）は、
    # 内部にパス区切りまたはドットを含む実パス相当であれば外側 <> を除去して検証対象とする。
    # 一方、<機能名>・<画面名>.md のようなテンプレートプレースホルダーは後続の _PLACEHOLDER_RE で除外する。
    if (
        target.startswith("<")
        and target.endswith(">")
        and "<" not in target[1:-1]
        and ">" not in target[1:-1]
    ):
        inner = target[1:-1].strip()
        if any(ch in inner for ch in ("/", "\\", ".")):
            target = inner

    if _PLACEHOLDER_RE.search(target):
        return None

    if target.startswith("#") or target.startswith("//"):
        return None
    if _SCHEME_RE.match(target):
        return None

    path_part = target.split("#", 1)[0].split("?", 1)[0].strip()
    if not path_part:
        return None

    decoded = urllib.parse.unquote(path_part).strip().replace("\\", "/")
    if not decoded:
        return None

    return decoded


def extract_requirement_id_candidates(cleaned_line: str) -> List[str]:
    """コード除去済みの 1 行から角括弧付きおよび裸の CN-... 要件 ID 候補を出現順に抽出する。"""
    found: List[Tuple[int, str]] = []
    masked_chars = list(cleaned_line)

    for m_bracket in CANON_ID_CANDIDATE_RE.finditer(cleaned_line):
        found.append((m_bracket.start(), m_bracket.group(1)))
        for idx in range(m_bracket.start(), m_bracket.end()):
            masked_chars[idx] = " "

    masked_line = "".join(masked_chars)
    for m_bare in CANON_ID_BARE_CANDIDATE_RE.finditer(masked_line):
        found.append((m_bare.start(), m_bare.group(1)))

    found.sort(key=lambda item: item[0])
    return [candidate for _, candidate in found]


def extract_markdown_link_targets(cleaned_line: str) -> List[str]:
    """コード除去済みの 1 行からインラインリンクおよび参照スタイルリンク定義のターゲット一覧を抽出する。"""
    targets: List[str] = [m.group(1) for m in _MARKDOWN_LINK_RE.finditer(cleaned_line)]
    m_ref = _REF_LINK_DEF_RE.match(cleaned_line)
    if m_ref:
        targets.append(m_ref.group(2))
    return targets


def iter_non_code_lines(text: str) -> List[Tuple[int, str]]:
    """フェンスドコードブロックを除外し、インラインコードを除去した (行番号, 行テキスト) 一覧を返す。"""
    result: List[Tuple[int, str]] = []
    in_fence = False
    fence_char = ""
    fence_len = 0

    for lineno, line in enumerate(text.splitlines(), start=1):
        m_fence = _FENCE_RE.match(line)
        if m_fence:
            seq = m_fence.group(1)
            rest = m_fence.group(2)
            if not in_fence:
                if seq[0] == "`" and "`" in rest:
                    pass
                else:
                    in_fence = True
                    fence_char = seq[0]
                    fence_len = len(seq)
                    continue
            elif seq[0] == fence_char and len(seq) >= fence_len and rest.strip() == "":
                in_fence = False
                fence_char = ""
                fence_len = 0
                continue

        if in_fence:
            continue

        cleaned_line = _INLINE_CODE_RE.sub("", line)
        result.append((lineno, cleaned_line))

    return result


def validate_canon_directory(repo_root: Path) -> Dict[str, Any]:
    """設計/原典/ 配下の階層規約・要件 ID 書式/重複・逆向きリンク禁止を検証する。"""
    root = repo_root.resolve()
    canon_root = (root / "設計" / "原典").resolve()

    errors: List[Dict[str, Any]] = []
    if not canon_root.is_dir():
        errors.append({
            "rule_id": "CANON_DIR_MISSING",
            "file": CANON_DIR_NAME,
            "line": 0,
            "message": f"原典ディレクトリ '{CANON_DIR_NAME}' が存在しません。",
        })
        return {
            "scanned_file_count": 0,
            "total_requirement_ids": 0,
            "unique_requirement_ids": 0,
            "errors": errors,
        }

    md_files = sorted(
        (p.resolve() for p in canon_root.rglob("*") if p.is_file() and p.suffix.lower() == ".md"),
        key=lambda p: p.relative_to(root).as_posix(),
    )

    id_occurrences: Dict[str, List[Tuple[str, int]]] = {}
    total_valid_id_occurrences = 0

    for md_path in md_files:
        rel_file = md_path.relative_to(root).as_posix()
        rel_under_canon = md_path.relative_to(canon_root).as_posix()
        parts = rel_under_canon.split("/")

        # 1. ディレクトリ階層規約検証
        if len(parts) == 1:
            if parts[0].lower() != "index.md":
                errors.append({
                    "rule_id": "CANON_HIERARCHY_VIOLATION",
                    "file": rel_file,
                    "line": 0,
                    "message": (
                        f"'{CANON_DIR_PREFIX}' 直下には index.md 以外の Markdown を配置できません。"
                        f"本体は '{CANON_DIR_PREFIX}共通/' または '{CANON_DIR_PREFIX}機能要件/' 配下へ配置してください。"
                    ),
                })
        elif parts[0] not in ALLOWED_CANON_SUBDIRS:
            errors.append({
                "rule_id": "CANON_HIERARCHY_VIOLATION",
                "file": rel_file,
                "line": 0,
                "message": (
                    f"未許可のサブディレクトリ '{parts[0]}/' 配下に原典ファイルが配置されています。"
                    f"本体は '{CANON_DIR_PREFIX}共通/' または '{CANON_DIR_PREFIX}機能要件/' 配下へ配置してください。"
                ),
            })

        text = md_path.read_text(encoding="utf-8-sig", errors="replace")
        for lineno, cleaned_line in iter_non_code_lines(text):
            # 2. 要件 ID 書式検証および出現収集（角括弧付きおよび裸の CN-... トークン双方を検査）
            for candidate_id in extract_requirement_id_candidates(cleaned_line):
                if not CANON_ID_STRICT_RE.match(candidate_id):
                    errors.append({
                        "rule_id": "CANON_ID_FORMAT_VIOLATION",
                        "file": rel_file,
                        "line": lineno,
                        "requirement_id": candidate_id,
                        "message": (
                            f"要件 ID '[{candidate_id}]' が規約書式 "
                            f"(^CN-[A-Z0-9]{{2,6}}-(?:INV-)?[0-9]{{3}}$) に違反しています。"
                        ),
                    })
                else:
                    total_valid_id_occurrences += 1
                    id_occurrences.setdefault(candidate_id, []).append((rel_file, lineno))

            # 3. 依存方向（逆向きリンク禁止）検証（インラインリンク＋参照スタイルリンク定義）
            for raw_target in extract_markdown_link_targets(cleaned_line):
                local_path = extract_local_link_target(raw_target)
                if local_path is None:
                    continue

                if local_path.startswith("/"):
                    resolved_target = (root / local_path.lstrip("/")).resolve()
                else:
                    resolved_target = (md_path.parent / local_path).resolve()

                try:
                    resolved_rel = resolved_target.relative_to(root).as_posix()
                except ValueError:
                    continue

                if is_forbidden_variant_path(resolved_rel):
                    errors.append({
                        "rule_id": "CANON_REVERSE_LINK_VIOLATION",
                        "file": rel_file,
                        "line": lineno,
                        "target": raw_target.strip(),
                        "resolved_path": resolved_rel,
                        "message": (
                            f"原典から異本への逆向きリンクは禁止されています: "
                            f"'{raw_target.strip()}' -> '{resolved_rel}'"
                        ),
                    })

    # 4. 全ファイル横断での要件 ID 重複検証
    for req_id in sorted(id_occurrences.keys()):
        locs = id_occurrences[req_id]
        if len(locs) > 1:
            first_file, first_line = locs[0]
            for dup_file, dup_line in locs[1:]:
                errors.append({
                    "rule_id": "CANON_ID_DUPLICATE",
                    "file": dup_file,
                    "line": dup_line,
                    "requirement_id": req_id,
                    "first_occurrence": f"{first_file}:{first_line}",
                    "message": (
                        f"要件 ID '[{req_id}]' が重複しています "
                        f"(初回出現: {first_file}:{first_line})。"
                    ),
                })

    errors.sort(key=lambda item: (item["file"], int(item["line"]), item["rule_id"], item["message"]))
    return {
        "scanned_file_count": len(md_files),
        "total_requirement_ids": total_valid_id_occurrences,
        "unique_requirement_ids": len(id_occurrences),
        "errors": errors,
    }


def _build_report(
    *,
    passed: bool,
    mode: str,
    summary: str,
    error_message: str = "",
    resolved_base_ref: str = "",
    resolved_base_commit: str = "",
    allow_canon_edit: bool = False,
    committed_only: bool = False,
    diff_executed: bool = False,
    validate_executed: bool = False,
    changed_file_count: int = 0,
    changed_canon_files: Optional[List[Dict[str, Any]]] = None,
    unauthorized_canon_edit: bool = False,
    scanned_file_count: int = 0,
    total_requirement_ids: int = 0,
    unique_requirement_ids: int = 0,
    validation_errors: Optional[List[Dict[str, Any]]] = None,
    warnings: Optional[List[str]] = None,
    guidance: str = "",
) -> Dict[str, Any]:
    """正常系・異常系で共通の構造化レポート辞書を生成する。"""
    c_files = changed_canon_files if changed_canon_files is not None else []
    v_errors = validation_errors if validation_errors is not None else []
    warns = warnings if warnings is not None else []
    blocking_count = (len(c_files) if unauthorized_canon_edit else 0) + len(v_errors)
    if not passed and blocking_count == 0:
        blocking_count = 1
    return {
        "passed": passed,
        "mode": mode,
        "error_message": error_message,
        "resolved_base_ref": resolved_base_ref,
        "resolved_base_commit": resolved_base_commit,
        "allow_canon_edit": allow_canon_edit,
        "committed_only": committed_only,
        "diff_executed": diff_executed,
        "validate_executed": validate_executed,
        "changed_file_count": changed_file_count,
        "changed_canon_count": len(c_files),
        "changed_canon_files": c_files,
        "unauthorized_canon_edit": unauthorized_canon_edit,
        "scanned_file_count": scanned_file_count,
        "total_requirement_ids": total_requirement_ids,
        "unique_requirement_ids": unique_requirement_ids,
        "validation_error_count": len(v_errors),
        "validation_errors": v_errors,
        "blocking_count": blocking_count,
        "warnings": warns,
        "guidance": guidance,
        "summary": summary,
    }


def run_check(
    *,
    repo_root: Path,
    base_ref: Optional[str] = "develop",
    prefer_origin_base: bool = False,
    committed_only: bool = False,
    allow_canon_edit: bool = False,
    run_diff_check: bool = True,
    run_validate: bool = False,
    explicit_files: Optional[Sequence[str]] = None,
) -> Dict[str, Any]:
    """原典保護（無断改変検知）および整合検証を実行し、構造化レポートを返す。"""
    if run_diff_check and run_validate:
        mode = "diff+validate"
    elif run_validate:
        mode = "validate"
    else:
        mode = "diff"

    resolved_base_ref = ""
    resolved_base_commit = ""
    changed_entries: List[Dict[str, Any]] = []
    changed_canon_files: List[Dict[str, Any]] = []
    unauthorized_canon_edit = False
    warnings: List[str] = []
    guidance = ""

    if run_diff_check:
        if explicit_files is not None:
            unique_paths = sorted({normalize_path(f) for f in explicit_files if normalize_path(f)})
            changed_entries = [
                {"path": p, "status": "M", "sources": ["explicit"]}
                for p in unique_paths
            ]
        else:
            effective_base = base_ref if base_ref is not None else "develop"
            merge_base, res_ref, resolve_err = resolve_base_commit(
                repo_root=repo_root,
                base_ref=effective_base,
                prefer_origin_base=prefer_origin_base,
            )
            if resolve_err or not merge_base or not res_ref:
                err_msg = resolve_err or f"比較元 '{effective_base}' を解決できませんでした。"
                return _build_report(
                    passed=False,
                    mode=mode,
                    error_message=err_msg,
                    allow_canon_edit=allow_canon_edit,
                    committed_only=committed_only,
                    diff_executed=run_diff_check,
                    validate_executed=run_validate,
                    summary=f"原典保護検証の前提解決に失敗しました: {err_msg}",
                )
            resolved_base_ref = res_ref
            resolved_base_commit = merge_base

            entries, diff_err = collect_changed_entries(
                repo_root=repo_root,
                base_commit=merge_base,
                include_working=not committed_only,
            )
            if diff_err or entries is None:
                err_msg = diff_err or "差分ファイル一覧の取得に失敗しました。"
                return _build_report(
                    passed=False,
                    mode=mode,
                    error_message=err_msg,
                    resolved_base_ref=resolved_base_ref,
                    resolved_base_commit=resolved_base_commit,
                    allow_canon_edit=allow_canon_edit,
                    committed_only=committed_only,
                    diff_executed=run_diff_check,
                    validate_executed=run_validate,
                    summary=f"原典保護検証の差分取得に失敗しました: {err_msg}",
                )
            changed_entries = entries

        changed_canon_files = [e for e in changed_entries if is_canon_path(e["path"])]
        if changed_canon_files:
            if allow_canon_edit:
                warnings.append(
                    f"--allow-canon-edit 指定により {CANON_DIR_PREFIX} 配下の変更 {len(changed_canon_files)} 件を明示許可しました。"
                )
            else:
                unauthorized_canon_edit = True
                guidance = CANON_EDIT_GUIDANCE

    scanned_file_count = 0
    total_requirement_ids = 0
    unique_requirement_ids = 0
    validation_errors: List[Dict[str, Any]] = []

    if run_validate:
        val_result = validate_canon_directory(repo_root)
        scanned_file_count = val_result["scanned_file_count"]
        total_requirement_ids = val_result["total_requirement_ids"]
        unique_requirement_ids = val_result["unique_requirement_ids"]
        validation_errors = val_result["errors"]

    passed = (not unauthorized_canon_edit) and (len(validation_errors) == 0)

    summary_parts: List[str] = []
    if run_diff_check:
        if unauthorized_canon_edit:
            summary_parts.append(f"原典無断改変検出: {len(changed_canon_files)}件")
        elif changed_canon_files and allow_canon_edit:
            summary_parts.append(f"原典変更明示許可: {len(changed_canon_files)}件")
        else:
            summary_parts.append("原典無断改変: 0件")
    if run_validate:
        summary_parts.append(
            f"原典整合検証(ファイル: {scanned_file_count}件, 要件ID: {unique_requirement_ids}件, 違反: {len(validation_errors)}件)"
        )

    prefix = "原典保護・整合検証合格" if passed else "原典保護・整合検証に失敗しました"
    summary = f"{prefix} ({' / '.join(summary_parts)})。"

    return _build_report(
        passed=passed,
        mode=mode,
        resolved_base_ref=resolved_base_ref,
        resolved_base_commit=resolved_base_commit,
        allow_canon_edit=allow_canon_edit,
        committed_only=committed_only,
        diff_executed=run_diff_check,
        validate_executed=run_validate,
        changed_file_count=len(changed_entries),
        changed_canon_files=changed_canon_files,
        unauthorized_canon_edit=unauthorized_canon_edit,
        scanned_file_count=scanned_file_count,
        total_requirement_ids=total_requirement_ids,
        unique_requirement_ids=unique_requirement_ids,
        validation_errors=validation_errors,
        warnings=warnings,
        guidance=guidance,
        summary=summary,
    )


def print_text_report(report: Dict[str, Any]) -> None:
    """人間・エージェント向けのテキスト形式で検証結果を出力する。"""
    print("=" * 72)
    print(f"原典（Canon）保護・整合検証結果 (モード: {report['mode']})")
    print("=" * 72)

    if report["error_message"]:
        print(f"[ERROR] {report['error_message']}")
        return

    if report["diff_executed"]:
        if report["resolved_base_ref"]:
            scope = "base...HEAD のみ" if report["committed_only"] else "base...HEAD + 作業ツリー"
            print(f"比較ベース         : {report['resolved_base_ref']} ({report['resolved_base_commit'][:12]}) [{scope}]")
        print(f"原典変更ファイル数 : {report['changed_canon_count']}件")

        if report["unauthorized_canon_edit"]:
            print()
            print(f"[FAIL] 確定済み原典（{CANON_DIR_PREFIX}）への無断改変を検出しました:")
            for item in report["changed_canon_files"]:
                sources = ",".join(item.get("sources", []))
                print(f"  - [{item['status']}] {item['path']} ({sources})")
            print()
            print(f"[GUIDE] {report['guidance']}")
        elif report["changed_canon_files"] and report["allow_canon_edit"]:
            print()
            print(f"[WARN] --allow-canon-edit 指定により以下の原典変更を明示許可しました:")
            for item in report["changed_canon_files"]:
                print(f"  - [{item['status']}] {item['path']}")
        else:
            print(f"[OK] 確定済み原典（{CANON_DIR_PREFIX}）への変更はありません。")

    if report["validate_executed"]:
        if report["diff_executed"]:
            print()
        print(f"検証対象原典ファイル数 : {report['scanned_file_count']}件")
        print(f"検出要件 ID 数         : {report['total_requirement_ids']}件 (一意: {report['unique_requirement_ids']}件)")
        print(f"整合検証エラー数       : {report['validation_error_count']}件")

        if report["validation_errors"]:
            print()
            print("[FAIL] 原典整合検証で以下の違反を検出しました:")
            for err in report["validation_errors"]:
                loc = f"{err['file']}:{err['line']}" if err.get("line", 0) > 0 else err["file"]
                print(f"  - [{err['rule_id']}] {loc} -> {err['message']}")
        else:
            print("[OK] 要件 ID 書式・重複・逆向きリンク禁止・階層規約のすべてに適合しています。")

    print()
    status_label = "PASS" if report["passed"] else "FAIL"
    print(f"[{status_label}] {report['summary']}")


def build_arg_parser() -> argparse.ArgumentParser:
    """CLI 引数パーサーを構築する。"""
    parser = argparse.ArgumentParser(
        description="確定済み原典（設計/原典/）の無断改変検知およびフォーマット・ID・構造整合検証を行います。"
    )
    parser.add_argument(
        "--base",
        default=None,
        help="git diff の比較ベースブランチ/コミット (既定: develop。--validate 単独指定時は差分チェックを省略)",
    )
    parser.add_argument(
        "--prefer-origin-base",
        action="store_true",
        help="--base 解決時にローカルブランチより origin/<base> を優先する",
    )
    parser.add_argument(
        "--committed-only",
        action="store_true",
        help="作業ツリーの未コミット差分を含めず base...HEAD のみ検査する",
    )
    parser.add_argument(
        "--allow-canon-edit",
        action="store_true",
        help="人間による意図的な原典編集・確定作業のため、設計/原典/ の変更を明示オプトインで許可する",
    )
    parser.add_argument(
        "--validate",
        action="store_true",
        help="設計/原典/ 配下の要件 ID 書式・重複・逆向きリンク禁止・ディレクトリ階層規約を検証する",
    )
    parser.add_argument(
        "--files",
        nargs="+",
        default=None,
        help="git diff の代わりに差分検査対象の相対ファイルパスを直接指定する",
    )
    parser.add_argument(
        "--repo-root",
        default=None,
        help="検証対象のリポジトリルートを指定する (省略時はスクリプト親ディレクトリ)",
    )
    parser.add_argument(
        "--json",
        action="store_true",
        help="構造化 JSON 形式で結果を出力する",
    )
    return parser


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = build_arg_parser()
    args = parser.parse_args(argv)

    repo_root = Path(args.repo_root).resolve() if args.repo_root else DEFAULT_REPO_ROOT

    # --validate 単独指定時は差分チェックを省略し整合検証のみ実行。
    # --base / --files / --allow-canon-edit / --committed-only / --prefer-origin-base 併用時は両方実行。
    run_validate = bool(args.validate)
    run_diff_check = (
        (not run_validate)
        or (args.base is not None)
        or (args.files is not None)
        or bool(args.allow_canon_edit)
        or bool(args.committed_only)
        or bool(args.prefer_origin_base)
    )
    effective_base = args.base if args.base is not None else "develop"

    report = run_check(
        repo_root=repo_root,
        base_ref=effective_base,
        prefer_origin_base=bool(args.prefer_origin_base),
        committed_only=bool(args.committed_only),
        allow_canon_edit=bool(args.allow_canon_edit),
        run_diff_check=run_diff_check,
        run_validate=run_validate,
        explicit_files=args.files,
    )

    if args.json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        print_text_report(report)

    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
