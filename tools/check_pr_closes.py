#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
PR 本文の Closes #<Issue番号> 記載自動チェックスクリプト (PR Closes Checker)
.agents/rules/issue_pr_rules.md Section 2.2 に定められた PR 本文の Issue 紐づけ規約
（`Closes #<Issue番号>` の必須記載、または明示免除 `No-Issue: <理由>`）を
機械検証する軽量 CLI ツール。

使用法:
  python tools/check_pr_closes.py --env PR_BODY
  python tools/check_pr_closes.py --file pr_body.md
  python tools/check_pr_closes.py --body "Closes #123"
  type pr_body.md | python tools/check_pr_closes.py

主なオプション:
  --file PATH     PR 本文ファイルから UTF-8 で読み込む（`-` は標準入力）
  --env VAR       指定された環境変数から PR 本文を読み込む
  --body TEXT     単体テキストを直接指定して検証する
  --json          構造化 JSON 形式で出力する
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
from pathlib import Path
from typing import Any, Dict, List, Optional, Sequence

if sys.platform == "win32":
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass


# 行頭の Closes #<正整数> を検出する（CommonMark 準拠で先頭スペース 0〜3 個、大文字小文字は許容、#0 や #123abc は除外）
CLOSES_LINE_RE = re.compile(r"^ {0,3}Closes\s+#([1-9]\d*)\b(.*)$", re.IGNORECASE)
# 同一行内の追加 Issue 番号参照（`Closes #123, #456` / `Closes #123, Closes #456`）を警告検知する
EXTRA_ISSUE_REF_RE = re.compile(r"#([1-9]\d*)\b")
# 同一行内の代替キーワード（Resolves / Fixes）をヒント・警告提示用に検出する
ALT_KEYWORD_LINE_RE = re.compile(r"^ {0,3}(Resolves|Fixes)\s+#([1-9]\d*)\b", re.IGNORECASE)
# 明示免除行（No-Issue: <非空理由>）
NO_ISSUE_LINE_RE = re.compile(r"^ {0,3}No-Issue\s*:\s*(.*?)\s*$", re.IGNORECASE)
# プレースホルダー（例: `<理由>` / `＜理由＞` / `<reason>`）
PLACEHOLDER_ONLY_RE = re.compile(r"^(?:<[^>]*>|＜[^＞]*＞)$")
# 実質的な文字（英数字または日本語）
MEANINGFUL_CHAR_RE = re.compile(r"[0-9A-Za-z\u3040-\u309F\u30A0-\u30FF\u4E00-\u9FFF\u3400-\u4DBF]")
# フェンスドコードブロックの開始・終了（CommonMark 準拠で先頭スペース 0〜3 個）
FENCE_OPEN_RE = re.compile(r"^ {0,3}(`{3,}|~{3,})(.*)$")


def strip_markdown_non_prose(text: str) -> str:
    """HTML コメントおよびフェンスドコードブロックを除去した本文を返す（行番号は維持）。"""
    cleaned = text.lstrip("\ufeff")
    output_lines: List[str] = []

    in_fence = False
    fence_char = ""
    fence_len = 0
    in_comment = False

    for line in cleaned.splitlines():
        if in_fence:
            close_pattern = rf"^ {{0,3}}{re.escape(fence_char)}{{{fence_len},}}[ \t]*$"
            if re.match(close_pattern, line):
                in_fence = False
                fence_char = ""
                fence_len = 0
            output_lines.append("")
            continue

        if not in_comment:
            open_match = FENCE_OPEN_RE.match(line)
            if open_match:
                marker = open_match.group(1)
                info = open_match.group(2)
                # バッククォートフェンスの info string にバッククォートがある場合はインラインコード
                if not (marker[0] == "`" and "`" in info):
                    in_fence = True
                    fence_char = marker[0]
                    fence_len = len(marker)
                    output_lines.append("")
                    continue

        # 同一行内の HTML コメントを順次除去する（複数行コメントにも追従）
        result_parts: List[str] = []
        pos = 0
        line_len = len(line)
        while pos < line_len:
            if in_comment:
                end_idx = line.find("-->", pos)
                if end_idx == -1:
                    break
                in_comment = False
                pos = end_idx + 3
            else:
                start_idx = line.find("<!--", pos)
                if start_idx == -1:
                    result_parts.append(line[pos:])
                    break
                result_parts.append(line[pos:start_idx])
                in_comment = True
                pos = start_idx + 4

        output_lines.append("".join(result_parts))

    return "\n".join(output_lines)


def _is_valid_exempt_reason(reason: str) -> bool:
    """`No-Issue:` に続く免除理由が実質的な非空テキストか判定する。"""
    stripped = reason.strip()
    if not stripped:
        return False
    if PLACEHOLDER_ONLY_RE.match(stripped):
        return False
    return bool(MEANINGFUL_CHAR_RE.search(stripped))


def validate_pr_body(body: Optional[str]) -> Dict[str, Any]:
    """PR 本文を検証し、判定結果辞書を返す。"""
    text = "" if body is None else body
    prose = strip_markdown_non_prose(text)

    issues: List[int] = []
    seen_issues: set[int] = set()
    warnings: List[str] = []
    errors: List[str] = []
    alt_keyword_hits: List[str] = []
    exempt_reasons: List[str] = []
    invalid_exempt_lines: List[int] = []

    for line_no, line in enumerate(prose.splitlines(), start=1):
        closes_match = CLOSES_LINE_RE.match(line)
        if closes_match:
            issue_num = int(closes_match.group(1))
            if issue_num not in seen_issues:
                seen_issues.add(issue_num)
                issues.append(issue_num)

            trailing = closes_match.group(2)
            extra_refs = EXTRA_ISSUE_REF_RE.findall(trailing)
            if extra_refs:
                if re.search(r"\bCloses\s+#[1-9]\d*\b", trailing, re.IGNORECASE):
                    warnings.append(
                        f"L{line_no}: 1 行に複数の `Closes #N` が記載されています。"
                        "可読性・自動検証精度のため 1 行 1 件での記載を推奨します。"
                    )
                else:
                    warnings.append(
                        f"L{line_no}: `Closes #{issue_num}` と同一行に別の Issue 参照 "
                        f"({', '.join('#' + n for n in extra_refs)}) があります。"
                        "GitHub はキーワード省略分を自動クローズしないため、1 行 1 件で `Closes #N` を列挙してください。"
                    )
            continue

        alt_match = ALT_KEYWORD_LINE_RE.match(line)
        if alt_match:
            alt_keyword_hits.append(f"L{line_no}: {alt_match.group(1)} #{alt_match.group(2)}")
            continue

        no_issue_match = NO_ISSUE_LINE_RE.match(line)
        if no_issue_match:
            reason = no_issue_match.group(1).strip()
            if _is_valid_exempt_reason(reason):
                exempt_reasons.append(reason)
            else:
                invalid_exempt_lines.append(line_no)

    if issues:
        if alt_keyword_hits:
            warnings.append(
                "代替キーワードが混在しています ("
                + ", ".join(alt_keyword_hits)
                + ")。本リポジトリでは `Closes #<Issue番号>` に統一してください。"
            )
        return {
            "status": "PASS",
            "exempt": False,
            "issues": issues,
            "exempt_reason": "",
            "warnings": warnings,
            "errors": errors,
        }

    if exempt_reasons:
        if alt_keyword_hits:
            warnings.append(
                "`No-Issue:` 免除と代替キーワードが混在しています ("
                + ", ".join(alt_keyword_hits)
                + ")。Issue をクローズする場合は `Closes #<Issue番号>` へ統一してください。"
            )
        return {
            "status": "PASS",
            "exempt": True,
            "issues": [],
            "exempt_reason": exempt_reasons[0],
            "warnings": warnings,
            "errors": errors,
        }

    if not text.strip():
        errors.append(
            "PR 本文が空です。`Closes #<Issue番号>`（1 行 1 件）または "
            "免除理由 `No-Issue: <理由>` を記載してください。"
        )
    else:
        errors.append(
            "有効な `Closes #<Issue番号>` 行（コードブロック・HTML コメント外）が見つかりません。"
            "解決対象 Issue を 1 行 1 件で `Closes #<Issue番号>` と記載するか、"
            "Issue をクローズしない特別な PR の場合は `No-Issue: <理由>` を明記してください。"
        )
        if invalid_exempt_lines:
            line_list = ", ".join(f"L{n}" for n in invalid_exempt_lines)
            errors.append(
                f"`No-Issue:` の免除理由が空またはプレースホルダーのままです ({line_list})。"
                "具体的な理由を記載してください。"
            )
        if alt_keyword_hits:
            errors.append(
                "代替キーワードが検出されました ("
                + ", ".join(alt_keyword_hits)
                + ")。本リポジトリでは `Closes #<Issue番号>` に統一してください。"
            )

    return {
        "status": "FAIL",
        "exempt": False,
        "issues": [],
        "exempt_reason": "",
        "warnings": warnings,
        "errors": errors,
    }


def _read_body_from_args(args: argparse.Namespace) -> str:
    """CLI 引数から PR 本文文字列を取得する。"""
    if args.body is not None:
        return args.body
    if args.env is not None:
        return os.environ.get(args.env, "")
    if args.file is not None:
        if args.file == "-":
            return sys.stdin.read()
        return Path(args.file).read_text(encoding="utf-8")
    return sys.stdin.read()


def _format_text_result(result: Dict[str, Any]) -> str:
    """判定結果を人間可読テキストへ整形する。"""
    lines: List[str] = []
    if result["status"] == "PASS":
        if result["exempt"]:
            lines.append(f"[PASS] No-Issue 免除が有効です: {result['exempt_reason']}")
        else:
            issue_list = ", ".join(f"#{n}" for n in result["issues"])
            lines.append(f"[PASS] 有効な Closes 指定を確認しました: {issue_list}")
    else:
        lines.append("[FAIL] PR 本文の Closes #<Issue番号> チェックに失敗しました。")
        for err in result["errors"]:
            lines.append(f"  - ERROR: {err}")

    for warn in result["warnings"]:
        lines.append(f"  - WARN: {warn}")

    return "\n".join(lines)


def build_parser() -> argparse.ArgumentParser:
    """CLI 引数パーサーを構築する。"""
    parser = argparse.ArgumentParser(
        description="PR 本文に有効な `Closes #<Issue番号>` または `No-Issue: <理由>` が含まれるか検証します。"
    )
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--file", help="PR 本文ファイルパス（`-` は標準入力）")
    source.add_argument("--env", help="PR 本文を格納した環境変数名（CI 連携推奨）")
    source.add_argument("--body", help="PR 本文文字列を直接指定")
    parser.add_argument("--json", action="store_true", help="構造化 JSON 形式で出力する")
    return parser


def main(argv: Optional[Sequence[str]] = None) -> int:
    """CLI エントリーポイント。"""
    parser = build_parser()
    args = parser.parse_args(argv)

    try:
        body = _read_body_from_args(args)
    except (OSError, UnicodeDecodeError) as exc:
        err_result: Dict[str, Any] = {
            "status": "FAIL",
            "exempt": False,
            "issues": [],
            "exempt_reason": "",
            "warnings": [],
            "errors": [f"PR 本文の読み込みに失敗しました: {exc}"],
        }
        if args.json:
            print(json.dumps(err_result, ensure_ascii=False, indent=2))
        else:
            print(_format_text_result(err_result), file=sys.stderr)
        return 1

    result = validate_pr_body(body)
    if args.json:
        print(json.dumps(result, ensure_ascii=False, indent=2))
    else:
        stream = sys.stdout if result["status"] == "PASS" else sys.stderr
        print(_format_text_result(result), file=stream)

    return 0 if result["status"] == "PASS" else 1


if __name__ == "__main__":
    raise SystemExit(main())
