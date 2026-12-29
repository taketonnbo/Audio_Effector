#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
DDD・レイヤー境界 静的自動検証スクリプト (DDD Architecture Checker)

Audio Effector の 4 層アーキテクチャ（Domain / Application / Infrastructure / Presentation）における
DDD 逸脱・レイヤー境界違反を静的解析で機械検証する CLI ツール。

検証ルール:
  1. DOMAIN_UI_DEPENDENCY (AudioEffector.Domain/**/*.cs)
     - INotifyPropertyChanged / ObservableCollection / System.Windows
  2. DOMAIN_SERIALIZATION_DEPENDENCY (AudioEffector.Domain/**/*.cs)
     - System.Text.Json / [JsonIgnore] / SchemaVersion
  3. DOMAIN_EXTERNAL_LAYER_DEPENDENCY (AudioEffector.Domain/**/*.cs)
     - AudioEffector.Application / AudioEffector.Infrastructure / TagLib
  4. PRESENTATION_INFRASTRUCTURE_DEPENDENCY (AudioEffector/Presentation/ViewModels/**/*.cs)
     - using AudioEffector.Infrastructure / TagLib. / new Json*Repository
  5. PRESENTATION_REPOSITORY_DEPENDENCY (AudioEffector/Presentation/ViewModels/**/*.cs)
     - I*Repository（ApplicationService 経由を強制し ViewModel からの直接リポジトリ依存を禁止）

使用法:
  python tools/check_ddd_architecture.py --base origin/develop [options]
  python tools/check_ddd_architecture.py --strict-all [options]
  python tools/check_ddd_architecture.py --update-baseline [options]

主なオプション:
  --base REF              比較ベースブランチ/コミット (差分増加ブロックモード)
  --prefer-origin-base    --base 解決時にローカルより origin/<base> を優先する
  --strict-all            全量ゼロ違反モード (既存ベースラインを含め 1 件でも違反があれば失敗)
  --baseline PATH         ベースライン JSON パス (既定: tools/ddd_architecture_baseline.json)
  --no-baseline           ベースラインファイルを使用しない
  --update-baseline       現在の違反件数でベースラインファイルを更新する
  --files FILE ...        検証対象の相対ファイルパスを明示指定する
  --repo-root PATH        対象リポジトリルート (テスト用、省略時は自動解決)
  --json                  構造化 JSON 形式で出力する
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Dict, Iterable, List, Optional, Sequence, Tuple

if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass


DEFAULT_REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_BASELINE_REL_PATH = "tools/ddd_architecture_baseline.json"
BASELINE_SCHEMA_VERSION = "1.0"

EXCLUDED_DIR_NAMES = frozenset({"bin", "obj", ".git", ".agent_build", ".agent_worktrees"})


@dataclass(frozen=True)
class PatternRule:
    """個別正規表現パターン定義。"""

    label: str
    regex: re.Pattern[str]


@dataclass(frozen=True)
class ArchitectureRule:
    """レイヤー境界ルール定義。"""

    rule_id: str
    description: str
    target_prefixes: Tuple[str, ...]
    patterns: Tuple[PatternRule, ...]


RULES: Tuple[ArchitectureRule, ...] = (
    ArchitectureRule(
        rule_id="DOMAIN_UI_DEPENDENCY",
        description="Domain 層での UI 関心事（INotifyPropertyChanged / ObservableCollection / System.Windows）依存禁止",
        target_prefixes=("AudioEffector.Domain/",),
        patterns=(
            PatternRule("INotifyPropertyChanged", re.compile(r"\bINotifyPropertyChanged\b")),
            PatternRule("ObservableCollection", re.compile(r"\bObservableCollection\b")),
            PatternRule("System.Windows", re.compile(r"\bSystem\.Windows\b")),
        ),
    ),
    ArchitectureRule(
        rule_id="DOMAIN_SERIALIZATION_DEPENDENCY",
        description="Domain 層でのシリアライズ・永続化関心事（System.Text.Json / JsonIgnore / SchemaVersion）依存禁止",
        target_prefixes=("AudioEffector.Domain/",),
        patterns=(
            PatternRule("System.Text.Json", re.compile(r"\bSystem\.Text\.Json\b")),
            PatternRule("JsonIgnore", re.compile(r"\bJsonIgnore\b")),
            PatternRule("SchemaVersion", re.compile(r"\bSchemaVersion\b")),
        ),
    ),
    ArchitectureRule(
        rule_id="DOMAIN_EXTERNAL_LAYER_DEPENDENCY",
        description="Domain 層からの外部レイヤー（Application / Infrastructure / TagLib）依存禁止",
        target_prefixes=("AudioEffector.Domain/",),
        patterns=(
            PatternRule("AudioEffector.Application", re.compile(r"\bAudioEffector\.Application\b")),
            PatternRule("AudioEffector.Infrastructure", re.compile(r"\bAudioEffector\.Infrastructure\b")),
            PatternRule("TagLib", re.compile(r"\bTagLib\b")),
        ),
    ),
    ArchitectureRule(
        rule_id="PRESENTATION_INFRASTRUCTURE_DEPENDENCY",
        description="Presentation 層（ViewModels）からの Infrastructure / TagLib / Json*Repository 直接依存禁止",
        target_prefixes=("AudioEffector/Presentation/ViewModels/",),
        patterns=(
            PatternRule("using AudioEffector.Infrastructure", re.compile(r"\busing\s+AudioEffector\.Infrastructure\b")),
            PatternRule("TagLib.", re.compile(r"\bTagLib\s*\.")),
            PatternRule(
                "new Json*Repository",
                re.compile(r"\bnew\s+(?:[A-Za-z_][A-Za-z0-9_]*\.)*Json[A-Za-z0-9_]*Repository\b"),
            ),
        ),
    ),
    ArchitectureRule(
        rule_id="PRESENTATION_REPOSITORY_DEPENDENCY",
        description="Presentation 層（ViewModels）からのドメインリポジトリ（I*Repository）直接依存禁止",
        target_prefixes=("AudioEffector/Presentation/ViewModels/",),
        patterns=(
            PatternRule("I*Repository", re.compile(r"\bI[A-Z][A-Za-z0-9_]*Repository\b")),
        ),
    ),
)

RULES_BY_ID: Dict[str, ArchitectureRule] = {r.rule_id: r for r in RULES}


def normalize_rel_path(path_str: str) -> str:
    """相対パスを POSIX スラッシュ区切りに正規化する。"""
    cleaned = path_str.strip().replace("\\", "/")
    while cleaned.startswith("./"):
        cleaned = cleaned[2:]
    return cleaned


def is_excluded_path(rel_path: str) -> bool:
    """bin/obj 等のビルド生成物ディレクトリ配下かを判定する。"""
    parts = normalize_rel_path(rel_path).split("/")
    return any(part in EXCLUDED_DIR_NAMES for part in parts[:-1])


def applicable_rules_for_file(rel_path: str) -> List[ArchitectureRule]:
    """指定ファイルに適用されるルール一覧を返す。"""
    norm = normalize_rel_path(rel_path)
    if not norm.lower().endswith(".cs") or is_excluded_path(norm):
        return []
    matched: List[ArchitectureRule] = []
    for rule in RULES:
        if any(norm.startswith(prefix) for prefix in rule.target_prefixes):
            matched.append(rule)
    return matched


def _strip_interpolation_expr(source: str, start: int, close_braces: int, out: List[str]) -> int:
    """補間文字列内のコード式 `{...}` を再帰走査し、コードを残しつつ内包文字列・コメントを空白化する。"""
    n = len(source)
    i = start
    brace_depth = 0
    while i < n:
        # 閉じ波括弧（ネスト外で close_braces 個連続した場合に式終了）
        if brace_depth == 0 and source[i:i + close_braces] == "}" * close_braces:
            out.append(" " * close_braces)
            return i + close_braces

        ch = source[i]
        if ch == "{":
            brace_depth += 1
            out.append(ch)
            i += 1
            continue
        if ch == "}":
            if brace_depth > 0:
                brace_depth -= 1
            out.append(ch)
            i += 1
            continue

        consumed = _consume_comment_or_string(source, i, out)
        if consumed > i:
            i = consumed
            continue

        out.append(ch)
        i += 1
    return i


def _consume_comment_or_string(source: str, i: int, out: List[str]) -> int:
    """位置 i から始まる C# コメント・文字列・文字リテラルを空白化して終了位置を返す。非該当時は i を返す。"""
    n = len(source)
    ch = source[i]
    nxt = source[i + 1] if i + 1 < n else ""

    # 1. 単一行コメント // ...
    if ch == "/" and nxt == "/":
        out.append("  ")
        i += 2
        while i < n and source[i] not in ("\r", "\n"):
            out.append(" ")
            i += 1
        return i

    # 2. ブロックコメント /* ... */
    if ch == "/" and nxt == "*":
        out.append("  ")
        i += 2
        while i < n:
            if source[i] == "*" and i + 1 < n and source[i + 1] == "/":
                out.append("  ")
                i += 2
                break
            out.append(source[i] if source[i] in ("\r", "\n") else " ")
            i += 1
        return i

    # 3. C# 11+ 生文字列リテラル（"""...""" および $"""...""" / $$"""..."""）
    if ch == "$" or ch == '"':
        j = i
        dollar_count = 0
        while j < n and source[j] == "$":
            dollar_count += 1
            j += 1
        quote_start = j
        while j < n and source[j] == '"':
            j += 1
        quote_count = j - quote_start
        if quote_count >= 3:
            out.append(" " * (j - i))
            i = j
            close_quotes = '"' * quote_count
            while i < n:
                if source[i:i + quote_count] == close_quotes:
                    out.append(" " * quote_count)
                    return i + quote_count
                if dollar_count > 0 and source[i] == "{":
                    # 連続する '{' の個数を数える
                    k = i
                    while k < n and source[k] == "{":
                        k += 1
                    run_len = k - i
                    if run_len >= dollar_count:
                        # 補間式の開始（余剰の '{' はリテラル扱い）
                        out.append(" " * run_len)
                        i = _strip_interpolation_expr(source, k, dollar_count, out)
                        continue
                    out.append(" " * run_len)
                    i = k
                    continue
                out.append(source[i] if source[i] in ("\r", "\n") else " ")
                i += 1
            return i

    # 4. 逐語的補間文字列 (@$"..." / $@"...")
    if i + 2 < n and source[i:i + 3] in ('@$"', '$@"'):
        out.append("   ")
        i += 3
        while i < n:
            c = source[i]
            if c == '"':
                if i + 1 < n and source[i + 1] == '"':
                    out.append("  ")
                    i += 2
                    continue
                out.append(" ")
                return i + 1
            if c == "{":
                if i + 1 < n and source[i + 1] == "{":
                    out.append("  ")
                    i += 2
                    continue
                out.append(" ")
                i = _strip_interpolation_expr(source, i + 1, 1, out)
                continue
            if c == "}" and i + 1 < n and source[i + 1] == "}":
                out.append("  ")
                i += 2
                continue
            out.append(c if c in ("\r", "\n") else " ")
            i += 1
        return i

    # 5. 通常補間文字列 ($"...")
    if ch == "$" and nxt == '"':
        out.append("  ")
        i += 2
        while i < n:
            c = source[i]
            if c == "\\":
                out.append(" ")
                i += 1
                if i < n:
                    out.append(source[i] if source[i] in ("\r", "\n") else " ")
                    i += 1
                continue
            if c == '"':
                out.append(" ")
                return i + 1
            if c == "{":
                if i + 1 < n and source[i + 1] == "{":
                    out.append("  ")
                    i += 2
                    continue
                out.append(" ")
                i = _strip_interpolation_expr(source, i + 1, 1, out)
                continue
            if c == "}" and i + 1 < n and source[i + 1] == "}":
                out.append("  ")
                i += 2
                continue
            out.append(c if c in ("\r", "\n") else " ")
            i += 1
        return i

    # 6. 逐語的文字列 (@"...")
    if ch == "@" and nxt == '"':
        out.append("  ")
        i += 2
        while i < n:
            c = source[i]
            if c == '"':
                if i + 1 < n and source[i + 1] == '"':
                    out.append("  ")
                    i += 2
                    continue
                out.append(" ")
                return i + 1
            out.append(c if c in ("\r", "\n") else " ")
            i += 1
        return i

    # 7. 通常文字列 ("...")
    if ch == '"':
        out.append(" ")
        i += 1
        while i < n:
            c = source[i]
            if c == "\\":
                out.append(" ")
                i += 1
                if i < n:
                    out.append(source[i] if source[i] in ("\r", "\n") else " ")
                    i += 1
                continue
            if c == '"':
                out.append(" ")
                return i + 1
            out.append(c if c in ("\r", "\n") else " ")
            i += 1
        return i

    # 8. 文字リテラル ('...')
    if ch == "'":
        out.append(" ")
        i += 1
        while i < n:
            c = source[i]
            if c == "\\":
                out.append(" ")
                i += 1
                if i < n:
                    out.append(source[i] if source[i] in ("\r", "\n") else " ")
                    i += 1
                continue
            if c == "'":
                out.append(" ")
                return i + 1
            out.append(c if c in ("\r", "\n") else " ")
            i += 1
        return i

    return i


def strip_csharp_comments_and_strings(source: str) -> str:
    """C# のコメントおよび文字列リテラルの中身を空白に置換し、補間式内コードと行番号を保持した文字列を返す。"""
    out: List[str] = []
    n = len(source)
    i = 0
    while i < n:
        consumed = _consume_comment_or_string(source, i, out)
        if consumed > i:
            i = consumed
            continue
        out.append(source[i])
        i += 1
    return "".join(out)


def scan_source_text(rel_path: str, source_text: str) -> List[Dict[str, Any]]:
    """単一 C# ソースコード文字列に対して DDD・レイヤー境界違反を抽出する。"""
    rules = applicable_rules_for_file(rel_path)
    if not rules:
        return []

    norm = normalize_rel_path(rel_path)
    cleaned_source = source_text.lstrip("\ufeff")
    stripped_source = strip_csharp_comments_and_strings(cleaned_source)

    raw_lines = cleaned_source.splitlines()
    stripped_lines = stripped_source.splitlines()

    violations: List[Dict[str, Any]] = []
    for idx, stripped_line in enumerate(stripped_lines):
        if not stripped_line.strip():
            continue
        raw_line = raw_lines[idx] if idx < len(raw_lines) else ""
        line_no = idx + 1
        for rule in rules:
            matched_labels: List[str] = []
            for pat in rule.patterns:
                if pat.regex.search(stripped_line):
                    matched_labels.append(pat.label)
            if matched_labels:
                violations.append(
                    {
                        "file": norm,
                        "line": line_no,
                        "rule_id": rule.rule_id,
                        "patterns": matched_labels,
                        "snippet": raw_line.strip(),
                    }
                )
    return violations


def collect_target_files(repo_root: Path, explicit_files: Optional[Sequence[str]] = None) -> List[str]:
    """検証対象となる C# ファイルの相対パス一覧を収集する。"""
    if explicit_files is not None:
        result: List[str] = []
        seen = set()
        for f in explicit_files:
            norm = normalize_rel_path(f)
            if norm not in seen and applicable_rules_for_file(norm):
                full_path = repo_root / norm
                if full_path.is_file():
                    result.append(norm)
                    seen.add(norm)
        return sorted(result)

    prefixes = sorted({p for r in RULES for p in r.target_prefixes})
    found: List[str] = []
    seen = set()
    for prefix in prefixes:
        base_dir = repo_root / prefix.rstrip("/")
        if not base_dir.is_dir():
            continue
        for cs_path in base_dir.rglob("*.cs"):
            try:
                rel = normalize_rel_path(str(cs_path.relative_to(repo_root)))
            except ValueError:
                continue
            if rel not in seen and applicable_rules_for_file(rel):
                found.append(rel)
                seen.add(rel)
    return sorted(found)


def scan_repository(repo_root: Path, explicit_files: Optional[Sequence[str]] = None) -> Tuple[List[str], List[Dict[str, Any]]]:
    """リポジトリ内の対象ファイルを走査して違反一覧を返す。"""
    target_files = collect_target_files(repo_root, explicit_files=explicit_files)
    violations: List[Dict[str, Any]] = []
    for rel in target_files:
        full_path = repo_root / rel
        try:
            text = full_path.read_text(encoding="utf-8-sig", errors="replace")
        except OSError:
            continue
        violations.extend(scan_source_text(rel, text))
    return target_files, violations


def count_violations_by_key(violations: Iterable[Dict[str, Any]]) -> Counter[Tuple[str, str]]:
    """(file, rule_id) ごとの違反件数を集計する。"""
    counts: Counter[Tuple[str, str]] = Counter()
    for v in violations:
        counts[(v["file"], v["rule_id"])] += 1
    return counts


def _run_git(args: Sequence[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["git", *args],
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )


def resolve_base_commit(repo_root: Path, base_ref: str, prefer_origin_base: bool = False) -> Tuple[Optional[str], Optional[str], Optional[str]]:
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

    # merge-base が取れない場合は解決済みコミットをそのまま返す
    return resolved_commit, resolved_ref, None


def get_changed_files_from_base(repo_root: Path, base_commit: str) -> Tuple[Optional[List[str]], Optional[str]]:
    """base_commit 以降で変更・追加されたファイル一覧（作業ツリー含む）を取得する。"""
    changed: set[str] = set()

    diff_res = _run_git(["-c", "core.quotepath=false", "diff", "--name-only", f"{base_commit}..HEAD"], cwd=repo_root)
    if diff_res.returncode != 0:
        err_text = (diff_res.stderr + " " + diff_res.stdout).strip()
        return None, f"ベースコミット '{base_commit}' からの差分取得に失敗しました: {err_text}"
    for line in diff_res.stdout.splitlines():
        norm = normalize_rel_path(line)
        if norm:
            changed.add(norm)

    for cmd in (
        ["-c", "core.quotepath=false", "diff", "--name-only", "--cached"],
        ["-c", "core.quotepath=false", "diff", "--name-only"],
        ["-c", "core.quotepath=false", "ls-files", "--others", "--exclude-standard"],
    ):
        res = _run_git(cmd, cwd=repo_root)
        if res.returncode == 0:
            for line in res.stdout.splitlines():
                norm = normalize_rel_path(line)
                if norm:
                    changed.add(norm)

    return sorted(changed), None


def read_file_at_commit(repo_root: Path, commit: str, rel_path: str) -> Optional[str]:
    """指定コミット時点のファイル内容を取得する。存在しない場合は None。"""
    norm = normalize_rel_path(rel_path)
    res = _run_git(["show", f"{commit}:{norm}"], cwd=repo_root)
    if res.returncode != 0:
        return None
    return res.stdout


def load_baseline(baseline_path: Path) -> Tuple[Optional[Dict[Tuple[str, str], int]], Optional[str]]:
    """ベースライン JSON を読み込む。(entries_map, error_message)"""
    if not baseline_path.is_file():
        return None, None

    try:
        data = json.loads(baseline_path.read_text(encoding="utf-8-sig"))
    except Exception as ex:
        return None, f"ベースラインファイル '{baseline_path}' の読み込みに失敗しました: {ex}"

    raw_entries = data.get("entries")
    if not isinstance(raw_entries, list):
        return None, f"ベースラインファイル '{baseline_path}' に 'entries' 配列がありません。"

    entries: Dict[Tuple[str, str], int] = {}
    for item in raw_entries:
        if not isinstance(item, dict):
            return None, f"ベースラインファイル '{baseline_path}' のエントリ形式が不正です。"
        f = normalize_rel_path(str(item.get("file", "")))
        r = str(item.get("rule_id", "")).strip()
        c = item.get("count")
        if not f or not r or isinstance(c, bool) or not isinstance(c, int) or c < 0:
            return None, f"ベースラインファイル '{baseline_path}' に不正なエントリが含まれています: {item}"
        if r not in RULES_BY_ID:
            return None, f"ベースラインファイル '{baseline_path}' に未知の rule_id '{r}' が含まれています。"
        if (f, r) in entries:
            return None, f"ベースラインファイル '{baseline_path}' に重複エントリ ({f}, {r}) が含まれています。"
        entries[(f, r)] = c
    return entries, None


def save_baseline(baseline_path: Path, counts: Counter[Tuple[str, str]]) -> Dict[str, Any]:
    """現在の違反件数からベースライン JSON を生成・保存する。"""
    entries = [
        {"file": f, "rule_id": r, "count": int(c)}
        for (f, r), c in sorted(counts.items(), key=lambda kv: (kv[0][0], kv[0][1]))
        if c > 0
    ]
    payload: Dict[str, Any] = {
        "$schema_version": BASELINE_SCHEMA_VERSION,
        "description": "DDD・レイヤー境界チェックの既存違反ベースライン（ラチェット管理用）。新規違反の追加をブロックし、是正完了に合わせて段階的に縮小する。",
        "total_violations": sum(e["count"] for e in entries),
        "entries": entries,
    }
    baseline_path.parent.mkdir(parents=True, exist_ok=True)
    baseline_path.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return payload


def _build_report(
    *,
    passed: bool,
    mode: str,
    summary: str,
    scanned_file_count: int,
    all_violations: List[Dict[str, Any]],
    error_message: str = "",
    resolved_base_ref: str = "",
    resolved_base_commit: str = "",
    baseline_used: bool = False,
    baseline_total: int = 0,
    checked_diff_files: Optional[List[str]] = None,
    blocking_violations: Optional[List[Dict[str, Any]]] = None,
    blocking_count: Optional[int] = None,
    ratchet_candidates: Optional[List[Dict[str, Any]]] = None,
    warnings: Optional[List[str]] = None,
) -> Dict[str, Any]:
    """正常系・異常系で共通の 16 キー構造化レポート辞書を生成する。"""
    b_violations = blocking_violations if blocking_violations is not None else []
    b_count = blocking_count if blocking_count is not None else len(b_violations)
    return {
        "passed": passed,
        "mode": mode,
        "error_message": error_message,
        "resolved_base_ref": resolved_base_ref,
        "resolved_base_commit": resolved_base_commit,
        "baseline_used": baseline_used,
        "baseline_total": baseline_total,
        "scanned_file_count": scanned_file_count,
        "checked_diff_files": checked_diff_files if checked_diff_files is not None else [],
        "total_violations": len(all_violations),
        "blocking_count": b_count,
        "blocking_violations": b_violations,
        "ratchet_candidates": ratchet_candidates if ratchet_candidates is not None else [],
        "warnings": warnings if warnings is not None else [],
        "all_violations": all_violations,
        "summary": summary,
    }


def run_check(
    *,
    repo_root: Path,
    base_ref: Optional[str] = None,
    prefer_origin_base: bool = False,
    strict_all: bool = False,
    baseline_path: Optional[Path] = None,
    use_baseline: bool = True,
    explicit_files: Optional[Sequence[str]] = None,
) -> Dict[str, Any]:
    """DDD・レイヤー境界検証を実行して構造化レポートを返す。"""
    mode = "strict_all" if strict_all else ("diff" if base_ref else "baseline")

    target_files, current_violations = scan_repository(repo_root, explicit_files=explicit_files)
    current_counts = count_violations_by_key(current_violations)

    blocking_violations: List[Dict[str, Any]] = []
    ratchet_candidates: List[Dict[str, Any]] = []
    warnings: List[str] = []
    error_message = ""
    resolved_base_ref = ""
    resolved_base_commit = ""
    checked_diff_files: List[str] = []
    baseline_used = False
    baseline_total = 0

    # 1. 全量ゼロ違反モード
    if strict_all:
        for v in current_violations:
            blocking_violations.append({**v, "reason": "strict_all"})
    else:
        # 2. ベースライン照合（ファイル存在時）
        baseline_map: Optional[Dict[Tuple[str, str], int]] = None
        if use_baseline and baseline_path is not None and baseline_path.is_file():
            baseline_map, bl_err = load_baseline(baseline_path)
            if bl_err:
                return _build_report(
                    passed=False,
                    mode=mode,
                    summary=bl_err,
                    scanned_file_count=len(target_files),
                    all_violations=current_violations,
                    error_message=bl_err,
                    blocking_count=1,
                )
            if baseline_map is not None:
                baseline_used = True
                baseline_total = sum(baseline_map.values())

        # 3. --base 指定時の差分増加チェック
        diff_exceeded_keys: Dict[Tuple[str, str], Tuple[int, int]] = {}
        if base_ref:
            mb_commit, res_ref, res_err = resolve_base_commit(
                repo_root, base_ref, prefer_origin_base=prefer_origin_base
            )
            if res_err or not mb_commit:
                err_msg = res_err or f"比較元 '{base_ref}' の解決に失敗しました。"
                return _build_report(
                    passed=False,
                    mode=mode,
                    summary=err_msg,
                    scanned_file_count=len(target_files),
                    all_violations=current_violations,
                    error_message=err_msg,
                    baseline_used=baseline_used,
                    baseline_total=baseline_total,
                    blocking_count=1,
                )
            resolved_base_commit = mb_commit
            resolved_base_ref = res_ref or base_ref

            if explicit_files is not None:
                candidate_diff_files = [normalize_rel_path(f) for f in explicit_files if applicable_rules_for_file(f)]
            else:
                changed_all, diff_err = get_changed_files_from_base(repo_root, resolved_base_commit)
                if diff_err or changed_all is None:
                    err_msg = diff_err or "変更ファイルの取得に失敗しました。"
                    return _build_report(
                        passed=False,
                        mode=mode,
                        summary=err_msg,
                        scanned_file_count=len(target_files),
                        all_violations=current_violations,
                        error_message=err_msg,
                        resolved_base_ref=resolved_base_ref,
                        resolved_base_commit=resolved_base_commit,
                        baseline_used=baseline_used,
                        baseline_total=baseline_total,
                        blocking_count=1,
                    )
                candidate_diff_files = [f for f in changed_all if applicable_rules_for_file(f)]

            checked_diff_files = sorted(candidate_diff_files)

            for rel in checked_diff_files:
                base_text = read_file_at_commit(repo_root, resolved_base_commit, rel)
                base_violations = scan_source_text(rel, base_text) if base_text is not None else []
                base_counts = count_violations_by_key(base_violations)

                cur_file_violations = [v for v in current_violations if v["file"] == rel]
                cur_file_counts = count_violations_by_key(cur_file_violations)

                for key, cur_cnt in cur_file_counts.items():
                    base_cnt = base_counts.get(key, 0)
                    if cur_cnt > base_cnt:
                        diff_exceeded_keys[key] = (base_cnt, cur_cnt)

        # 4. ベースライン超過 & ラチェット判定
        baseline_exceeded_keys: Dict[Tuple[str, str], Tuple[int, int]] = {}
        if baseline_map is not None:
            # 対象ファイルが explicit_files に絞られている場合は、その範囲のみで判定
            scoped_files = set(target_files)
            for key, cur_cnt in current_counts.items():
                allowed = baseline_map.get(key, 0)
                if cur_cnt > allowed:
                    baseline_exceeded_keys[key] = (allowed, cur_cnt)

            # ラチェット（ベースラインより減少したエントリの検出）
            if explicit_files is None:
                for (f, r), allowed in sorted(baseline_map.items()):
                    cur_cnt = current_counts.get((f, r), 0)
                    if cur_cnt < allowed:
                        ratchet_candidates.append(
                            {
                                "file": f,
                                "rule_id": r,
                                "baseline_count": allowed,
                                "current_count": cur_cnt,
                                "reduced_by": allowed - cur_cnt,
                            }
                        )
            else:
                for (f, r), allowed in sorted(baseline_map.items()):
                    if f in scoped_files:
                        cur_cnt = current_counts.get((f, r), 0)
                        if cur_cnt < allowed:
                            ratchet_candidates.append(
                                {
                                    "file": f,
                                    "rule_id": r,
                                    "baseline_count": allowed,
                                    "current_count": cur_cnt,
                                    "reduced_by": allowed - cur_cnt,
                                }
                            )
        elif not base_ref:
            # ベースラインも --base も未指定の場合は全量をブロック対象とする
            for key, cur_cnt in current_counts.items():
                if cur_cnt > 0:
                    baseline_exceeded_keys[key] = (0, cur_cnt)

        # 5. ブロック対象違反の詳細リストを構築
        blocked_keys = set(diff_exceeded_keys.keys()) | set(baseline_exceeded_keys.keys())
        for v in current_violations:
            key = (v["file"], v["rule_id"])
            if key in blocked_keys:
                reasons: List[str] = []
                if key in diff_exceeded_keys:
                    b_cnt, c_cnt = diff_exceeded_keys[key]
                    reasons.append(f"diff_increased({b_cnt}->{c_cnt})")
                if key in baseline_exceeded_keys:
                    a_cnt, c_cnt = baseline_exceeded_keys[key]
                    reasons.append(f"baseline_exceeded({a_cnt}->{c_cnt})")
                blocking_violations.append({**v, "reason": ", ".join(reasons)})

        if ratchet_candidates:
            total_reduced = sum(item["reduced_by"] for item in ratchet_candidates)
            warnings.append(
                f"既存ベースラインより違反が {total_reduced} 件減少しました（{len(ratchet_candidates)} エントリ）。"
                " `python tools/check_ddd_architecture.py --update-baseline` でベースライン縮小を推奨します。"
            )

    passed = len(blocking_violations) == 0 and not error_message
    if passed:
        if strict_all:
            summary = f"DDD・アーキテクチャ境界検証合格 (strict-all, 対象: {len(target_files)}件, 違反: 0件)。"
        elif baseline_used:
            summary = (
                f"DDD・アーキテクチャ境界検証合格 (新規/超過違反: 0件, 既存ベースライン内: {len(current_violations)}/{baseline_total}件, "
                f"縮小候補: {len(ratchet_candidates)}件)。"
            )
        else:
            summary = (
                f"DDD・アーキテクチャ境界検証合格 (差分増加違反: 0件, 検証対象差分: {len(checked_diff_files)}件, "
                f"既存違反合計: {len(current_violations)}件)。"
            )
    else:
        summary = (
            f"DDD・アーキテクチャ境界違反を検出しました (ブロック対象: {len(blocking_violations)}件, "
            f"リポジトリ合計: {len(current_violations)}件)。"
        )

    return _build_report(
        passed=passed,
        mode=mode,
        summary=summary,
        scanned_file_count=len(target_files),
        all_violations=current_violations,
        error_message=error_message,
        resolved_base_ref=resolved_base_ref,
        resolved_base_commit=resolved_base_commit,
        baseline_used=baseline_used,
        baseline_total=baseline_total,
        checked_diff_files=checked_diff_files,
        blocking_violations=blocking_violations,
        ratchet_candidates=ratchet_candidates,
        warnings=warnings,
    )


def _format_human_report(report: Dict[str, Any]) -> str:
    lines: List[str] = []
    status = "PASS" if report["passed"] else "FAIL"
    lines.append(f"[{status}] {report['summary']}")
    if report.get("error_message"):
        lines.append(f"  ERROR: {report['error_message']}")

    for v in report.get("blocking_violations", []):
        pats = ", ".join(v.get("patterns", []))
        lines.append(
            f"  [VIOLATION] {v['file']}:{v['line']} [{v['rule_id']}] ({pats}) [{v.get('reason', '')}] -> {v['snippet']}"
        )

    for w in report.get("warnings", []):
        lines.append(f"  [WARN] {w}")

    for rc in report.get("ratchet_candidates", []):
        lines.append(
            f"  [RATCHET] {rc['file']} [{rc['rule_id']}]: {rc['baseline_count']} -> {rc['current_count']} (-{rc['reduced_by']})"
        )

    return "\n".join(lines)


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="DDD・レイヤー境界 静的自動検証スクリプト (Audio Effector)"
    )
    parser.add_argument("--base", dest="base_ref", default=None, help="比較ベースブランチまたはコミット (差分増加ブロックモード)")
    parser.add_argument("--prefer-origin-base", action="store_true", help="--base 解決時に origin/<base> を優先する")
    parser.add_argument("--strict-all", action="store_true", help="既存違反を含め 1 件でもあれば失敗とする全量ゼロ違反モード")
    parser.add_argument(
        "--baseline",
        dest="baseline_path",
        default=None,
        help=f"ベースライン JSON ファイルパス (既定: {DEFAULT_BASELINE_REL_PATH})",
    )
    parser.add_argument("--no-baseline", action="store_true", help="ベースラインファイルを使用しない")
    parser.add_argument("--update-baseline", action="store_true", help="現在の違反件数でベースラインファイルを更新する")
    parser.add_argument("--files", nargs="*", default=None, help="検証対象の相対ファイルパス一覧")
    parser.add_argument("--repo-root", dest="repo_root", default=None, help="対象リポジトリルート (省略時は自動解決)")
    parser.add_argument("--json", dest="as_json", action="store_true", help="構造化 JSON 形式で出力する")
    return parser


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = build_arg_parser()
    args = parser.parse_args(argv)

    repo_root = Path(args.repo_root).resolve() if args.repo_root else DEFAULT_REPO_ROOT
    if args.baseline_path:
        bl_path = Path(args.baseline_path)
        if not bl_path.is_absolute():
            bl_path = (repo_root / bl_path).resolve()
    else:
        bl_path = repo_root / DEFAULT_BASELINE_REL_PATH

    if args.update_baseline:
        _, violations = scan_repository(repo_root)
        counts = count_violations_by_key(violations)
        payload = save_baseline(bl_path, counts)
        if args.as_json:
            print(json.dumps({"updated": True, "baseline_path": str(bl_path), **payload}, ensure_ascii=False, indent=2))
        else:
            print(
                f"ベースラインを更新しました: {bl_path} "
                f"(エントリ: {len(payload['entries'])}件, 合計違反数: {payload['total_violations']}件)"
            )
        return 0

    report = run_check(
        repo_root=repo_root,
        base_ref=args.base_ref,
        prefer_origin_base=args.prefer_origin_base,
        strict_all=args.strict_all,
        baseline_path=bl_path,
        use_baseline=not args.no_baseline,
        explicit_files=args.files,
    )

    if args.as_json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        print(_format_human_report(report))

    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
