#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
コミットメッセージ規約自動チェックスクリプト (Commit Message Checker)
.agents/rules/git_operation_rules.md に定められた Semantic Commit Message 規約
（小文字 Type・任意 Emoji・Issue 番号・日本語現在形 Subject・Merge/Revert 免除）を
機械検証する CLI ツール。

使用法:
  python tools/check_commit_messages.py --base origin/develop [options]
  python tools/check_commit_messages.py --message "feat: ✨ #483 コミット規約チェッカーを追加する" [options]
  python tools/check_commit_messages.py --file .git/COMMIT_EDITMSG [options]

主なオプション:
  --base REF                比較ベースブランチ/コミット (base..HEAD の全コミットを検証)
  --prefer-origin-base      --base 解決時にローカルより origin/<base> を優先する
  --message TEXT            単体コミットメッセージを検証する
  --file PATH               コミットメッセージファイルから読み込んで検証する
  --require-issue           Issue 番号 (#<数字>) 欠落を警告ではなくエラー扱いにする
  --strict                  警告もエラー扱いに昇格して終了コード 1 を返す
  --max-subject-length N    Subject 目安文字数の警告しきい値 (既定: 50)
  --repo-root PATH          対象 Git リポジトリルート (テスト用、省略時は自動解決)
  --json                    構造化 JSON 形式で出力する
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path
from typing import Any, Dict, List, Optional, Sequence, Tuple

if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass


DEFAULT_REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_MAX_SUBJECT_LENGTH = 50

ALLOWED_TYPES: Tuple[str, ...] = (
    "feat",
    "fix",
    "docs",
    "style",
    "refactor",
    "test",
    "chore",
)
ALLOWED_TYPES_SET = frozenset(ALLOWED_TYPES)

EXEMPT_PREFIX_RE = re.compile(r"^(?:Merge\b|Revert\b)")
# Type + ":" の先頭構造（大文字小文字・コロン後スペース有無を個別に診断するため広めに捕捉）
HEADER_PREFIX_RE = re.compile(r"^(?P<type>[A-Za-z]+):(?P<sep>\s*)(?P<rest>.*)$")
ISSUE_NUMBER_RE = re.compile(r"#\d+")
LEADING_ISSUE_RE = re.compile(r"^(?:#\d+(?:\s*,\s*#\d+)*)\s*")
JAPANESE_CHAR_RE = re.compile(r"[\u3040-\u309F\u30A0-\u30FF\uFF66-\uFF9F\u4E00-\u9FFF\u3400-\u4DBF]")
ASCII_LETTER_RE = re.compile(r"[A-Za-z]")


def _is_emoji_or_symbol_token(token: str) -> bool:
    """トークンが先頭 Emoji（絵文字・装飾記号シーケンス）として扱えるか判定する。"""
    if not token:
        return False
    # 英数字・日本語・#・括弧等で構成される通常語は Emoji ではない
    if ASCII_LETTER_RE.search(token) or JAPANESE_CHAR_RE.search(token):
        return False
    if token.startswith("#"):
        return False
    if any(ch.isdigit() for ch in token):
        # キーキャップ絵文字（1️⃣ 等、U+20E3 を含む場合）のみ例外許可
        if "\u20e3" not in token:
            return False
    # 非 ASCII 記号・絵文字コードポイントを 1 つ以上含むこと
    return any(ord(ch) > 0x7F for ch in token)


def extract_first_message_line(text: str, strip_git_comments: bool = False) -> str:
    """メッセージ本文から検証対象の 1 行目（ヘッダー行）を抽出する。"""
    cleaned = text.lstrip("\ufeff")
    for raw_line in cleaned.splitlines():
        line = raw_line.rstrip("\r\n").lstrip("\ufeff")
        if strip_git_comments and line.lstrip().startswith("#"):
            continue
        if line.strip():
            return line.strip()
    return ""


def validate_commit_message(
    message: str,
    *,
    commit_sha: str = "",
    require_issue: bool = False,
    strict: bool = False,
    max_subject_length: int = DEFAULT_MAX_SUBJECT_LENGTH,
    strip_git_comments: bool = False,
) -> Dict[str, Any]:
    """単一コミットメッセージを git_operation_rules.md に照合して検証結果を返す。"""
    header = extract_first_message_line(message, strip_git_comments=strip_git_comments)
    errors: List[Dict[str, str]] = []
    warnings: List[Dict[str, str]] = []

    result: Dict[str, Any] = {
        "sha": commit_sha,
        "header": header,
        "status": "PASS",
        "exempt": False,
        "type": "",
        "emoji": "",
        "issues": [],
        "subject": "",
        "subject_length": 0,
        "errors": errors,
        "warnings": warnings,
    }

    if not header:
        errors.append({
            "code": "EMPTY_MESSAGE",
            "message": "コミットメッセージが空です。",
        })
        result["status"] = "FAIL"
        return result

    # Merge / Revert コミットは git_operation_rules.md §4.1 により規約免除
    if EXEMPT_PREFIX_RE.match(header):
        result["exempt"] = True
        result["status"] = "EXEMPT"
        return result

    match = HEADER_PREFIX_RE.match(header)
    if not match:
        errors.append({
            "code": "INVALID_FORMAT",
            "message": (
                "コミットメッセージは '<Type>: [<Emoji>] [#<Issue番号>] <日本語Subject>' 形式で記述してください"
                f"（許可 Type: {', '.join(ALLOWED_TYPES)}）。"
            ),
        })
        result["status"] = "FAIL"
        return result

    raw_type = match.group("type")
    sep = match.group("sep")
    rest = match.group("rest").strip()
    result["type"] = raw_type

    # 1. Type チェック（小文字の許可 Type 必須）
    if raw_type not in ALLOWED_TYPES_SET:
        if raw_type.lower() in ALLOWED_TYPES_SET:
            errors.append({
                "code": "UPPERCASE_TYPE",
                "message": f"Type '{raw_type}:' は小文字で '{raw_type.lower()}:' と記述してください。",
            })
        else:
            errors.append({
                "code": "INVALID_TYPE",
                "message": (
                    f"未許可の Type '{raw_type}:' です。"
                    f"許可 Type ({', '.join(ALLOWED_TYPES)}) を小文字で指定してください。"
                ),
            })

    # 2. コロン後の半角スペースチェック
    if not sep:
        errors.append({
            "code": "MISSING_SPACE_AFTER_COLON",
            "message": "Type のコロン ':' の直後に半角スペースを入れてください。",
        })

    # 3. 任意 Emoji・Issue 番号・Subject の抽出
    remaining = rest
    if remaining:
        parts = remaining.split(None, 1)
        if _is_emoji_or_symbol_token(parts[0]):
            result["emoji"] = parts[0]
            remaining = parts[1].strip() if len(parts) > 1 else ""

    issues = ISSUE_NUMBER_RE.findall(rest)
    result["issues"] = issues

    # 先頭の #<番号> を除いた残りを Subject として扱う
    subject = LEADING_ISSUE_RE.sub("", remaining).strip()
    result["subject"] = subject
    result["subject_length"] = len(subject)

    # 4. Subject チェック
    if not subject:
        errors.append({
            "code": "EMPTY_SUBJECT",
            "message": "Subject（変更内容の説明）が空です。日本語現在形で具体的に記述してください。",
        })
    else:
        has_japanese = bool(JAPANESE_CHAR_RE.search(subject))
        has_ascii_alpha = bool(ASCII_LETTER_RE.search(subject))
        if not has_japanese and has_ascii_alpha:
            errors.append({
                "code": "ENGLISH_ONLY_SUBJECT",
                "message": f"Subject '{subject}' が英語のみで記述されています。日本語現在形で記述してください。",
            })
        if max_subject_length > 0 and len(subject) > max_subject_length:
            warnings.append({
                "code": "SUBJECT_TOO_LONG",
                "message": (
                    f"Subject が {len(subject)} 文字あり、目安上限 ({max_subject_length} 文字 / "
                    "規約目安 20〜30 文字) を超過しています。"
                ),
            })

    # 5. Issue 番号チェック
    if not issues:
        issue_entry = {
            "code": "MISSING_ISSUE_NUMBER",
            "message": "Issue 番号 (#<番号>) が記載されていません（Issue に紐づく場合は記載を強く推奨）。",
        }
        if require_issue:
            errors.append(issue_entry)
        else:
            warnings.append(issue_entry)

    # strict モードでは警告もエラーへ昇格
    if strict and warnings:
        errors.extend(warnings)
        result["warnings"] = []

    result["status"] = "FAIL" if errors else ("WARN" if result["warnings"] else "PASS")
    return result


def run_git(args: Sequence[str], repo_root: Path) -> Tuple[int, str, str]:
    """git コマンドを UTF-8 で安全に実行する。"""
    cmd = ["git", "-c", "core.quotepath=false", *args]
    try:
        proc = subprocess.run(
            cmd,
            cwd=str(repo_root),
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=30,
            check=False,
        )
        return proc.returncode, proc.stdout, proc.stderr
    except (OSError, subprocess.TimeoutExpired) as exc:
        return 1, "", str(exc)


def resolve_base_ref(
    base_ref: str,
    repo_root: Path,
    *,
    prefer_origin_base: bool = False,
) -> Optional[str]:
    """比較ベース参照（ローカルまたは origin/<base>）を解決する。"""
    candidates: List[str] = []
    if prefer_origin_base and not base_ref.startswith("origin/"):
        candidates.append(f"origin/{base_ref}")
        candidates.append(base_ref)
    else:
        candidates.append(base_ref)
        if not base_ref.startswith("origin/"):
            candidates.append(f"origin/{base_ref}")

    for cand in candidates:
        rc, out, _ = run_git(["rev-parse", "--verify", "--quiet", f"{cand}^{{commit}}"], repo_root)
        if rc == 0 and out.strip():
            return cand
    return None


def get_commits_in_range(base_ref: str, repo_root: Path) -> Tuple[bool, List[Tuple[str, str]], str]:
    """base_ref..HEAD の (sha, subject) 一覧を取得する。"""
    rc, out, err = run_git(
        ["log", "--format=%H%x1f%s%x1e", f"{base_ref}..HEAD"],
        repo_root,
    )
    if rc != 0:
        return False, [], err.strip() or f"git log {base_ref}..HEAD に失敗しました (exit={rc})"

    commits: List[Tuple[str, str]] = []
    for record in out.split("\x1e"):
        rec = record.strip("\r\n")
        if not rec:
            continue
        if "\x1f" not in rec:
            continue
        sha, subject = rec.split("\x1f", 1)
        commits.append((sha.strip(), subject.strip()))
    return True, commits, ""


def build_report(
    mode: str,
    results: List[Dict[str, Any]],
    *,
    base_ref: str = "",
    resolved_base_ref: str = "",
    strict: bool = False,
    require_issue: bool = False,
    error_message: str = "",
) -> Dict[str, Any]:
    """検証結果サマリレポートを構築する。"""
    error_count = sum(len(r["errors"]) for r in results)
    warning_count = sum(len(r["warnings"]) for r in results)
    failed_commits = sum(1 for r in results if r["status"] == "FAIL")
    exempt_count = sum(1 for r in results if r["exempt"])
    passed = (not error_message) and (failed_commits == 0)

    return {
        "mode": mode,
        "base_ref": base_ref,
        "resolved_base_ref": resolved_base_ref,
        "strict": strict,
        "require_issue": require_issue,
        "passed": passed,
        "checked_count": len(results),
        "exempt_count": exempt_count,
        "failed_count": failed_commits,
        "error_count": error_count,
        "warning_count": warning_count,
        "error_message": error_message,
        "results": results,
    }


def format_text_report(report: Dict[str, Any]) -> str:
    """人間可読なテキスト形式でレポートを整形する。"""
    lines: List[str] = []
    if report["error_message"]:
        lines.append(f"[FAIL] {report['error_message']}")
        return "\n".join(lines)

    if report["mode"] == "base":
        lines.append(
            f"コミットメッセージ規約チェック (範囲: {report['resolved_base_ref']}..HEAD, "
            f"対象: {report['checked_count']}件, 免除: {report['exempt_count']}件)"
        )
    else:
        lines.append(f"コミットメッセージ規約チェック (モード: {report['mode']})")

    if report["checked_count"] == 0:
        lines.append("  [PASS] 検証対象コミットは 0 件です。")
        return "\n".join(lines)

    for item in report["results"]:
        sha_prefix = f"{item['sha'][:7]} " if item["sha"] else ""
        status = item["status"]
        lines.append(f"  [{status}] {sha_prefix}{item['header']}")
        for err in item["errors"]:
            lines.append(f"    - [ERROR:{err['code']}] {err['message']}")
        for warn in item["warnings"]:
            lines.append(f"    - [WARN:{warn['code']}] {warn['message']}")

    summary_tag = "PASS" if report["passed"] else "FAIL"
    lines.append(
        f"最終判定: {summary_tag} (エラー: {report['error_count']}件, 警告: {report['warning_count']}件)"
    )
    return "\n".join(lines)


def parse_args(argv: Optional[Sequence[str]] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="git_operation_rules.md に準拠したコミットメッセージ規約自動チェッカー",
    )
    mode_group = parser.add_mutually_exclusive_group(required=True)
    mode_group.add_argument(
        "--base",
        help="比較ベースブランチまたはコミット SHA (base..HEAD の全コミットを検証)",
    )
    mode_group.add_argument(
        "--message",
        help="単体コミットメッセージ文字列を検証する",
    )
    mode_group.add_argument(
        "--file",
        help="コミットメッセージファイルを読み込んで検証する (commit-msg フック相当)",
    )
    parser.add_argument(
        "--prefer-origin-base",
        action="store_true",
        help="--base 解決時にローカルブランチより origin/<base> を優先する",
    )
    parser.add_argument(
        "--require-issue",
        action="store_true",
        help="Issue 番号 (#<番号>) 欠落を警告ではなくエラー扱いにする",
    )
    parser.add_argument(
        "--strict",
        action="store_true",
        help="警告もエラー扱いに昇格する厳格モード",
    )
    parser.add_argument(
        "--max-subject-length",
        type=int,
        default=DEFAULT_MAX_SUBJECT_LENGTH,
        help=f"Subject 目安文字数の警告しきい値 (既定: {DEFAULT_MAX_SUBJECT_LENGTH})",
    )
    parser.add_argument(
        "--repo-root",
        default=str(DEFAULT_REPO_ROOT),
        help="対象 Git リポジトリルートパス (省略時は自動解決)",
    )
    parser.add_argument(
        "--json",
        action="store_true",
        help="検証結果を JSON 形式で出力する",
    )
    return parser.parse_args(argv)


def main(argv: Optional[Sequence[str]] = None) -> int:
    args = parse_args(argv)
    repo_root = Path(args.repo_root).resolve()

    if args.message is not None:
        res = validate_commit_message(
            args.message,
            require_issue=args.require_issue,
            strict=args.strict,
            max_subject_length=args.max_subject_length,
        )
        report = build_report(
            "message",
            [res],
            strict=args.strict,
            require_issue=args.require_issue,
        )
    elif args.file is not None:
        msg_path = Path(args.file)
        if not msg_path.is_file():
            report = build_report(
                "file",
                [],
                strict=args.strict,
                require_issue=args.require_issue,
                error_message=f"指定されたメッセージファイルが見つかりません: {args.file}",
            )
        else:
            content = msg_path.read_text(encoding="utf-8-sig", errors="replace")
            res = validate_commit_message(
                content,
                require_issue=args.require_issue,
                strict=args.strict,
                max_subject_length=args.max_subject_length,
                strip_git_comments=True,
            )
            report = build_report(
                "file",
                [res],
                strict=args.strict,
                require_issue=args.require_issue,
            )
    else:
        resolved = resolve_base_ref(
            args.base,
            repo_root,
            prefer_origin_base=args.prefer_origin_base,
        )
        if not resolved:
            report = build_report(
                "base",
                [],
                base_ref=args.base,
                strict=args.strict,
                require_issue=args.require_issue,
                error_message=f"比較ベース参照 '{args.base}' を解決できませんでした。",
            )
        else:
            ok, commits, err = get_commits_in_range(resolved, repo_root)
            if not ok:
                report = build_report(
                    "base",
                    [],
                    base_ref=args.base,
                    resolved_base_ref=resolved,
                    strict=args.strict,
                    require_issue=args.require_issue,
                    error_message=err,
                )
            else:
                results = [
                    validate_commit_message(
                        subject,
                        commit_sha=sha,
                        require_issue=args.require_issue,
                        strict=args.strict,
                        max_subject_length=args.max_subject_length,
                    )
                    for sha, subject in commits
                ]
                report = build_report(
                    "base",
                    results,
                    base_ref=args.base,
                    resolved_base_ref=resolved,
                    strict=args.strict,
                    require_issue=args.require_issue,
                )

    if args.json:
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        print(format_text_report(report))

    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
