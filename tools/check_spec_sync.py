#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
仕様書同期チェックスクリプト (Spec Sync Checker)
Audio Effector プロジェクトにおいて、ソースコード変更に対応する設計仕様書（設計/）の
更新漏れを機械的に検出・一覧化するツール。

使用法:
  python tools/check_spec_sync.py [options]

主なオプション:
  --base REF         比較対象のベースブランチ/コミット (デフォルト: develop)
  --files FILE ...   git diff の代わりに指定ファイル一覧で該当仕様書を逆引きする
  --include-working  未コミット差分（staged/unstaged/untracked）も含める (デフォルト: 有効)
  --committed-only   コミット済み差分（base...HEAD）のみを対象とする
  --validate         設計/spec_map.json 内の仕様書パス実在チェックおよび Markdown 相対リンク切れ検証を実行する
  --check-links      設計/ および .agents/ 配下の Markdown 相対リンク切れ検証のみ実行する
  --link-dirs DIR .. Markdown リンク切れ検証の対象ディレクトリを指定する (デフォルト: 設計 .agents)
  --repo-root PATH   検証対象のリポジトリルートを指定する (デフォルト: スクリプト親ディレクトリ)
  --strict           未更新の Primary 仕様書がある場合に終了コード 1 を返す
  --markdown         Issue / PR 本文に貼り付け可能な Markdown 形式で出力する
  --json             JSON 形式で出力する
"""

from __future__ import annotations

import argparse
import fnmatch
import json
import re
import subprocess
import sys
import urllib.parse
from pathlib import Path
from typing import Any, Dict, List, Optional, Sequence, Set, Tuple

if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass


REPO_ROOT = Path(__file__).resolve().parent.parent
SPEC_MAP_PATH = REPO_ROOT / "設計" / "spec_map.json"
DEFAULT_LINK_CHECK_DIRS: Tuple[str, ...] = ("設計", ".agents")
# CLDD 権限分離: 確定済み原典（設計/原典/）とドラフト領域（設計/原典_draft/）は
# エージェントによる自動同期義務（Primary/Related 仕様書同期）の対象外とする。
# （ただし 設計/原典/ 配下の Markdown 相対リンク切れ検証 --validate / --check-links 対象には含める）
CANON_SYNC_EXCLUDED_DIRS: Tuple[str, ...] = ("設計/原典", "設計/原典_draft")

_FENCE_RE = re.compile(r"^ {0,3}(`{3,}|~{3,})(.*)$")
_INLINE_CODE_RE = re.compile(r"(`+)(?!`)(.+?)(?<!`)\1(?!`)")
_MARKDOWN_LINK_RE = re.compile(r"\[[^\]]*\]\(([^()\n]*(?:\([^()\n]*\)[^()\n]*)*)\)")
_LINK_TITLE_RE = re.compile(r'\s+(?:"[^"]*"|\'[^\']*\'|\([^)]*\))\s*$')
_PLACEHOLDER_RE = re.compile(r"<[^<>]+>")
_SCHEME_RE = re.compile(r"^[a-zA-Z][a-zA-Z0-9+.-]+:")


def normalize_path(path_str: str) -> str:
    """パス区切りをスラッシュへ正規化し、先頭の ./ を除去する。"""
    normalized = path_str.strip().replace("\\", "/")
    while normalized.startswith("./"):
        normalized = normalized[2:]
    return normalized


def is_canon_sync_excluded(path_str: str) -> bool:
    """確定済み原典（設計/原典/）または原典ドラフト（設計/原典_draft/）配下か判定する。"""
    norm = normalize_path(path_str)
    return any(norm == d or norm.startswith(f"{d}/") for d in CANON_SYNC_EXCLUDED_DIRS)


def match_pattern(file_path: str, pattern: str) -> bool:
    """グロブパターン（** を含む）に対してパスが一致するか判定する。"""
    norm_path = normalize_path(file_path)
    norm_pattern = normalize_path(pattern)

    if "**" in norm_pattern:
        # 簡易的な ** 対応: ディレクトリプレフィックス一致 + 末尾ワイルドカード
        prefix, _, suffix = norm_pattern.partition("**")
        if prefix and not norm_path.startswith(prefix):
            return False
        remainder = norm_path[len(prefix):]
        suffix = suffix.lstrip("/")
        if not suffix:
            return True
        if fnmatch.fnmatch(remainder, suffix):
            return True
        parts = remainder.split("/")
        for i in range(len(parts)):
            if fnmatch.fnmatch("/".join(parts[i:]), suffix):
                return True
        return False

    return fnmatch.fnmatch(norm_path, norm_pattern)


def matches_entry(file_path: str, entry: Dict[str, Any]) -> bool:
    """ファイルパスがマッピングエントリの code_patterns に一致し、exclude_patterns に一致しないか判定する。"""
    patterns = entry.get("code_patterns") or []
    excludes = entry.get("exclude_patterns") or []
    return (
        any(match_pattern(file_path, pat) for pat in patterns)
        and not any(match_pattern(file_path, pat) for pat in excludes)
    )


def load_spec_map(path: Path) -> Dict[str, Any]:
    """spec_map.json を読み込む。"""
    if not path.exists():
        print(f"[ERROR] spec_map.json が見つかりません: {path}", file=sys.stderr)
        sys.exit(2)
    with path.open("r", encoding="utf-8") as f:
        return json.load(f)


def run_git(args: List[str], repo_root: Optional[Path] = None) -> Tuple[int, List[str]]:
    """git コマンドを UTF-8 で実行し、出力行リストを返す。"""
    root = (repo_root or REPO_ROOT).resolve()
    cmd = ["git", "-c", "core.quotepath=false", *args]
    proc = subprocess.run(
        cmd,
        cwd=str(root),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    lines = [normalize_path(line) for line in proc.stdout.splitlines() if line.strip()]
    return proc.returncode, lines


def collect_changed_files(
    base_ref: str,
    include_working: bool,
    repo_root: Optional[Path] = None,
) -> List[str]:
    """base_ref...HEAD および必要に応じて作業ツリーの差分ファイル一覧を取得する。"""
    changed: Set[str] = set()

    rc, diff_lines = run_git(["diff", "--name-only", f"{base_ref}...HEAD"], repo_root=repo_root)
    if rc == 0:
        changed.update(diff_lines)
    else:
        # origin/<base> フォールバック
        rc_origin, origin_lines = run_git(["diff", "--name-only", f"origin/{base_ref}...HEAD"], repo_root=repo_root)
        if rc_origin == 0:
            changed.update(origin_lines)

    if include_working:
        for git_args in (
            ["diff", "--name-only", "--cached"],
            ["diff", "--name-only"],
            ["ls-files", "--others", "--exclude-standard"],
        ):
            rc_w, lines_w = run_git(git_args, repo_root=repo_root)
            if rc_w == 0:
                changed.update(lines_w)

    return sorted(changed)


def validate_spec_map(
    spec_map: Dict[str, Any],
    repo_root: Optional[Path] = None,
) -> List[str]:
    """spec_map.json に定義された全仕様書ファイルが実在するか検証する。"""
    root = (repo_root or REPO_ROOT).resolve()
    missing: List[str] = []
    seen: Set[str] = set()

    for entry in spec_map.get("mappings", []):
        for key in ("primary_specs", "related_specs"):
            for spec_path in entry.get(key, []):
                norm = normalize_path(spec_path)
                if norm in seen:
                    continue
                seen.add(norm)
                if not (root / norm).exists():
                    missing.append(norm)

    return sorted(missing)


def extract_local_link_target(raw_target: str) -> Optional[str]:
    """Markdown リンクのターゲット文字列から検証対象のローカル相対パスを抽出する。

    外部 URL・ページ内アンカー・file:// スキーム・テンプレート内プレースホルダー等は None を返す。
    """
    target = raw_target.strip()
    if not target:
        return None

    # オプションのリンクタイトル（"title" / 'title' / (title)）を除去
    target = _LINK_TITLE_RE.sub("", target).strip()
    if not target:
        return None

    # テンプレート内のプレースホルダー表記（例: <機能名>.md, <画面名>, <Issue番号>）を除外
    if _PLACEHOLDER_RE.search(target):
        return None

    # ページ内アンカーのみ・プロトコル相対 URL・スキーム付き URL（http/https/mailto/file 等）を除外
    if target.startswith("#") or target.startswith("//"):
        return None
    if _SCHEME_RE.match(target):
        return None

    # アンカー (#...) およびクエリ (?...) を除去
    path_part = target.split("#", 1)[0].split("?", 1)[0].strip()
    if not path_part:
        return None

    decoded = urllib.parse.unquote(path_part).strip()
    if not decoded:
        return None

    return decoded


def validate_markdown_links(
    repo_root: Optional[Path] = None,
    target_dirs: Optional[Sequence[str]] = None,
) -> List[Dict[str, Any]]:
    """対象ディレクトリ配下の Markdown ファイル内のローカル相対リンク切れを検証する。

    フェンスドコードブロック・インラインコード・外部 URL・アンカーのみ・プレースホルダーは除外する。
    リンク切れがある場合は source_file / line / target / resolved_path を含む辞書リストを返す。
    """
    root = (repo_root or REPO_ROOT).resolve()
    dirs = list(target_dirs) if target_dirs is not None else list(DEFAULT_LINK_CHECK_DIRS)

    md_files: List[Path] = []
    seen_files: Set[Path] = set()
    for dir_entry in dirs:
        norm_dir = normalize_path(dir_entry)
        if not norm_dir:
            continue
        candidate = (root / norm_dir).resolve()
        if not candidate.exists():
            continue
        if candidate.is_file():
            if candidate.suffix.lower() == ".md" and candidate not in seen_files:
                seen_files.add(candidate)
                md_files.append(candidate)
        else:
            for md_path in sorted(candidate.rglob("*.md")):
                resolved_md = md_path.resolve()
                if resolved_md not in seen_files:
                    seen_files.add(resolved_md)
                    md_files.append(resolved_md)

    broken_links: List[Dict[str, Any]] = []

    for md_path in sorted(md_files):
        text = md_path.read_text(encoding="utf-8", errors="replace")
        in_fence = False
        fence_char = ""
        fence_len = 0

        for lineno, line in enumerate(text.splitlines(), start=1):
            m_fence = _FENCE_RE.match(line)
            if m_fence:
                seq = m_fence.group(1)
                rest = m_fence.group(2)
                if not in_fence:
                    # CommonMark: バッククォートフェンスの情報文字列にバッククォートを含む場合はフェンス開始ではない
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

            # インラインコード内の記述を除外（複数バッククォート対応）
            cleaned_line = _INLINE_CODE_RE.sub("", line)

            for match in _MARKDOWN_LINK_RE.finditer(cleaned_line):
                raw_target = match.group(1)
                local_path = extract_local_link_target(raw_target)
                if local_path is None:
                    continue

                if local_path.startswith("/"):
                    resolved_target = (root / local_path.lstrip("/")).resolve()
                else:
                    resolved_target = (md_path.parent / local_path).resolve()

                try:
                    exists = resolved_target.exists()
                except OSError:
                    exists = False

                if not exists:
                    try:
                        source_rel = md_path.relative_to(root).as_posix()
                    except ValueError:
                        source_rel = md_path.as_posix()
                    try:
                        resolved_rel = resolved_target.relative_to(root).as_posix()
                    except ValueError:
                        resolved_rel = resolved_target.as_posix()

                    broken_links.append({
                        "source_file": source_rel,
                        "line": lineno,
                        "target": raw_target.strip(),
                        "resolved_path": resolved_rel,
                    })

    broken_links.sort(key=lambda item: (item["source_file"], item["line"], item["target"]))
    return broken_links


def analyze_changes(
    changed_files: List[str],
    spec_map: Dict[str, Any],
) -> Dict[str, Any]:
    """変更ファイル一覧と spec_map を照合し、更新済み・未更新の仕様書を分類する。"""
    ignore_patterns = spec_map.get("ignore_patterns", [])
    mappings = spec_map.get("mappings", [])

    updated_specs = {
        f for f in changed_files
        if f.startswith("設計/") and not is_canon_sync_excluded(f)
    }
    code_files = [
        f for f in changed_files
        if not any(match_pattern(f, pat) for pat in ignore_patterns)
    ]

    matched_entries: List[Dict[str, Any]] = []
    unmapped_code_files: List[str] = []

    primary_to_triggers: Dict[str, Set[str]] = {}
    related_to_triggers: Dict[str, Set[str]] = {}

    for code_file in code_files:
        file_matched = False
        for entry in mappings:
            if matches_entry(code_file, entry):
                file_matched = True
                for spec in entry.get("primary_specs", []):
                    norm_spec = normalize_path(spec)
                    if not is_canon_sync_excluded(norm_spec):
                        primary_to_triggers.setdefault(norm_spec, set()).add(code_file)
                for spec in entry.get("related_specs", []):
                    norm_spec = normalize_path(spec)
                    if not is_canon_sync_excluded(norm_spec):
                        related_to_triggers.setdefault(norm_spec, set()).add(code_file)
        if not file_matched:
            unmapped_code_files.append(code_file)

    for entry in mappings:
        triggers = [
            f for f in code_files
            if matches_entry(f, entry)
        ]
        if triggers:
            matched_entries.append({
                "id": entry.get("id", ""),
                "name": entry.get("name", ""),
                "triggered_by": sorted(triggers),
                "primary_specs": [
                    normalize_path(s)
                    for s in entry.get("primary_specs", [])
                    if not is_canon_sync_excluded(s)
                ],
                "related_specs": [
                    normalize_path(s)
                    for s in entry.get("related_specs", [])
                    if not is_canon_sync_excluded(s)
                ],
            })

    # Primary に含まれる仕様書は Related から除外
    for spec in list(related_to_triggers.keys()):
        if spec in primary_to_triggers:
            del related_to_triggers[spec]

    primary_updated = sorted(s for s in primary_to_triggers if s in updated_specs)
    primary_missing = sorted(s for s in primary_to_triggers if s not in updated_specs)
    related_updated = sorted(s for s in related_to_triggers if s in updated_specs)
    related_missing = sorted(s for s in related_to_triggers if s not in updated_specs)

    return {
        "changed_files": changed_files,
        "code_files": code_files,
        "updated_specs": sorted(updated_specs),
        "matched_entries": matched_entries,
        "unmapped_code_files": sorted(unmapped_code_files),
        "primary_updated": [
            {"spec": s, "triggered_by": sorted(primary_to_triggers[s])}
            for s in primary_updated
        ],
        "primary_missing": [
            {"spec": s, "triggered_by": sorted(primary_to_triggers[s])}
            for s in primary_missing
        ],
        "related_updated": [
            {"spec": s, "triggered_by": sorted(related_to_triggers[s])}
            for s in related_updated
        ],
        "related_missing": [
            {"spec": s, "triggered_by": sorted(related_to_triggers[s])}
            for s in related_missing
        ],
    }


def print_text_report(result: Dict[str, Any], base_label: str) -> None:
    """人間・エージェント向けのテキスト形式で結果を出力する。"""
    print("=" * 72)
    print(f"仕様書同期チェック結果 (対象: {base_label})")
    print("=" * 72)
    print(f"変更コードファイル数 : {len(result['code_files'])}")
    print(f"更新済み仕様書数     : {len(result['updated_specs'])}")
    print()

    if not result["code_files"]:
        print("[OK] 仕様書同期の対象となるコード変更はありません。")
        return

    if result["primary_updated"]:
        print("[OK] 更新済みの主要仕様書 (Primary):")
        for item in result["primary_updated"]:
            print(f"  - {item['spec']}")
        print()

    if result["primary_missing"]:
        print("[WARN] 未更新の主要仕様書 (Primary - 必ず影響有無を確認してください):")
        for item in result["primary_missing"]:
            triggers = ", ".join(item["triggered_by"])
            print(f"  - {item['spec']}")
            print(f"      トリガー: {triggers}")
        print()

    if result["related_updated"]:
        print("[OK] 更新済みの関連仕様書 (Related):")
        for item in result["related_updated"]:
            print(f"  - {item['spec']}")
        print()

    if result["related_missing"]:
        print("[INFO] 未更新の関連仕様書 (Related - 仕様・境界変更時のみ確認):")
        for item in result["related_missing"]:
            triggers = ", ".join(item["triggered_by"])
            print(f"  - {item['spec']}")
            print(f"      トリガー: {triggers}")
        print()

    if result["unmapped_code_files"]:
        print("[INFO] spec_map.json 未登録の変更コードファイル:")
        for f in result["unmapped_code_files"]:
            print(f"  - {f}")
        print("  ※ 新規画面・新規機能の場合は 設計/spec_map.json への登録を検討してください。")
        print()

    if not result["primary_missing"]:
        print("[OK] 主要仕様書 (Primary) の更新漏れは検出されませんでした。")


def print_markdown_report(result: Dict[str, Any]) -> None:
    """Issue / PR 本文へ貼り付け可能な Markdown 形式で出力する。"""
    print("### 更新対象の仕様書 / 仕様書同期結果")
    if not result["primary_updated"] and not result["primary_missing"] and not result["related_updated"]:
        print("- なし（仕様変更を伴わない内部変更のため）")
        return

    for item in result["primary_updated"]:
        print(f"- [x] `{item['spec']}`（更新済み）")
    for item in result["primary_missing"]:
        print(f"- [ ] `{item['spec']}`（要確認・更新または不要理由を記載）")
    for item in result["related_updated"]:
        print(f"- [x] `{item['spec']}`（関連・更新済み）")
    if result["related_missing"]:
        print("- 関連仕様書（影響時のみ確認）:")
        for item in result["related_missing"]:
            print(f"  - `{item['spec']}`")


def main() -> int:
    parser = argparse.ArgumentParser(
        description="ソースコード変更に対応する設計仕様書（設計/）の更新漏れをチェックします。"
    )
    parser.add_argument(
        "--base",
        default="develop",
        help="git diff の比較ベースブランチ/コミット (デフォルト: develop)",
    )
    parser.add_argument(
        "--files",
        nargs="+",
        help="git diff の代わりに検査対象のファイルパスを直接指定する",
    )
    parser.add_argument(
        "--committed-only",
        action="store_true",
        help="作業ツリーの未コミット差分を含めず base...HEAD のみ検査する",
    )
    parser.add_argument(
        "--validate",
        action="store_true",
        help="設計/spec_map.json の仕様書パス実在チェックおよび Markdown 相対リンク切れ検証を実行する",
    )
    parser.add_argument(
        "--check-links",
        action="store_true",
        help="設計/ および .agents/ 配下の Markdown 相対リンク切れ検証のみ実行する",
    )
    parser.add_argument(
        "--link-dirs",
        nargs="+",
        default=None,
        help="Markdown リンク切れ検証の対象ディレクトリを指定する (デフォルト: 設計 .agents)",
    )
    parser.add_argument(
        "--repo-root",
        default=None,
        help="検証対象のリポジトリルートを指定する (デフォルト: スクリプト親ディレクトリ)",
    )
    parser.add_argument(
        "--strict",
        action="store_true",
        help="未更新の主要仕様書 (Primary) がある場合に終了コード 1 を返す",
    )
    parser.add_argument(
        "--markdown",
        action="store_true",
        help="Issue / PR 本文用の Markdown チェックリスト形式で出力する",
    )
    parser.add_argument(
        "--json",
        action="store_true",
        help="結果を JSON 形式で出力する",
    )

    args = parser.parse_args()
    repo_root = Path(args.repo_root).resolve() if args.repo_root else REPO_ROOT
    spec_map_path = repo_root / "設計" / "spec_map.json" if args.repo_root else SPEC_MAP_PATH
    target_dirs = args.link_dirs if args.link_dirs is not None else list(DEFAULT_LINK_CHECK_DIRS)

    if args.check_links and not args.validate:
        broken_links = validate_markdown_links(repo_root=repo_root, target_dirs=target_dirs)
        is_valid = len(broken_links) == 0
        if args.json:
            print(
                json.dumps(
                    {
                        "valid": is_valid,
                        "target_dirs": [normalize_path(d) for d in target_dirs],
                        "broken_link_count": len(broken_links),
                        "broken_links": broken_links,
                    },
                    ensure_ascii=False,
                    indent=2,
                )
            )
        elif broken_links:
            print(f"[ERROR] Markdown 相対リンク切れが {len(broken_links)} 件検出されました:")
            for item in broken_links:
                print(f"  - {item['source_file']}:{item['line']} -> {item['target']} (解決先: {item['resolved_path']})")
        else:
            print(f"[OK] Markdown 相対リンク切れは検出されませんでした (対象: {', '.join(target_dirs)})。")
        return 0 if is_valid else 1

    spec_map = load_spec_map(spec_map_path)

    if args.validate:
        missing = validate_spec_map(spec_map, repo_root=repo_root)
        broken_links = validate_markdown_links(repo_root=repo_root, target_dirs=target_dirs)
        is_valid = len(missing) == 0 and len(broken_links) == 0
        if args.json:
            print(
                json.dumps(
                    {
                        "valid": is_valid,
                        "missing_specs": missing,
                        "target_dirs": [normalize_path(d) for d in target_dirs],
                        "broken_link_count": len(broken_links),
                        "broken_links": broken_links,
                    },
                    ensure_ascii=False,
                    indent=2,
                )
            )
        else:
            if missing:
                print("[ERROR] spec_map.json に存在しない仕様書パスが含まれています:")
                for m in missing:
                    print(f"  - {m}")
            else:
                print(
                    f"[OK] spec_map.json の全マッピング ({len(spec_map.get('mappings', []))} 件) の仕様書パスが実在します。"
                )
            if broken_links:
                print(f"[ERROR] Markdown 相対リンク切れが {len(broken_links)} 件検出されました:")
                for item in broken_links:
                    print(
                        f"  - {item['source_file']}:{item['line']} -> {item['target']} (解決先: {item['resolved_path']})"
                    )
            else:
                print(f"[OK] Markdown 相対リンク切れは検出されませんでした (対象: {', '.join(target_dirs)})。")
        return 0 if is_valid else 1

    if args.files:
        changed_files = sorted({normalize_path(f) for f in args.files})
        base_label = f"指定ファイル ({len(changed_files)} 件)"
    else:
        changed_files = collect_changed_files(
            args.base,
            include_working=not args.committed_only,
            repo_root=repo_root,
        )
        base_label = f"{args.base}...HEAD" + (" + 作業ツリー" if not args.committed_only else "")

    result = analyze_changes(changed_files, spec_map)

    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
    elif args.markdown:
        print_markdown_report(result)
    else:
        print_text_report(result, base_label)

    if args.strict and result["primary_missing"]:
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
