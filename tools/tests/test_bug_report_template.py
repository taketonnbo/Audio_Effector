#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""`.github/ISSUE_TEMPLATE/bug_report.yml` の構文および必須項目を検証する単体テスト。

PyYAML が未導入の標準 Python 環境でも動作するよう、インデント・構造・必須フィールド・
GitHub Issue Forms 規約を標準ライブラリのみで機械検証する。
PyYAML が利用可能な環境（CI 等）では `yaml.safe_load` による完全パース検証も追加実行する。
"""

from __future__ import annotations

import re
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
TEMPLATE_PATH = REPO_ROOT / ".github" / "ISSUE_TEMPLATE" / "bug_report.yml"
ISSUE_PR_RULES_PATH = REPO_ROOT / ".agents" / "rules" / "issue_pr_rules.md"

VALID_FIELD_TYPES = {"markdown", "input", "dropdown", "textarea", "checkboxes"}


def _parse_body_items(text: str) -> list[dict[str, str]]:
    """`body:` 配下の各フォーム要素から `type` / `id` / `label` を抽出する簡易パーサー。"""
    lines = text.splitlines()
    in_body = False
    items: list[dict[str, str]] = []
    current: dict[str, str] | None = None
    in_block_scalar = False
    block_indent = 0

    for line in lines:
        stripped = line.strip()
        if not in_body:
            if line == "body:":
                in_body = True
            continue

        if not stripped:
            continue

        indent = len(line) - len(line.lstrip(" "))
        if in_block_scalar:
            if indent > block_indent:
                continue
            in_block_scalar = False

        if re.match(r"^  - type:\s*(\S+)\s*$", line):
            field_type = re.match(r"^  - type:\s*(\S+)\s*$", line).group(1)  # type: ignore[union-attr]
            current = {"type": field_type}
            items.append(current)
            continue

        if current is None:
            continue

        id_match = re.match(r"^    id:\s*(\S+)\s*$", line)
        if id_match:
            current["id"] = id_match.group(1)
            continue

        label_match = re.match(r"^      label:\s*(.+?)\s*$", line)
        if label_match:
            current["label"] = label_match.group(1).strip('"\'')
            continue

        if re.match(r"^\s+[a-z_]+:\s*\|\s*$", line):
            in_block_scalar = True
            block_indent = indent

    return items


class BugReportTemplateTests(unittest.TestCase):
    """GitHub Issue Forms バグ報告テンプレートおよび関連ルールの検証テスト。"""

    def test_テンプレートがUTF8で読込可能かつタブ混入がなく基本構文が妥当であること(self) -> None:
        # Arrange
        self.assertTrue(TEMPLATE_PATH.is_file(), f"{TEMPLATE_PATH} が存在しません。")
        raw = TEMPLATE_PATH.read_bytes()

        # Act
        text = raw.decode("utf-8")
        lines = text.splitlines()

        # Assert
        self.assertNotIn("\t", text, "YAML テンプレート内にタブ文字が混入しています。")
        for key in ("name:", "description:", "title:", "labels:", "body:"):
            self.assertTrue(
                any(line.startswith(key) for line in lines),
                f"必須トップレベルキー `{key}` が見つかりません。",
            )
        self.assertRegex(text, r'(?m)^labels:\s*\["bug"\]\s*$')

        # プレーンスカラー値の中にマッピング区切り誤認の原因となる ": " がないことを検証
        in_block_scalar = False
        block_indent = 0
        for line_no, line in enumerate(lines, start=1):
            stripped = line.strip()
            if not stripped or stripped.startswith("#"):
                continue
            indent = len(line) - len(line.lstrip(" "))
            if in_block_scalar:
                if indent > block_indent:
                    continue
                in_block_scalar = False
            if re.match(r"^\s+[a-z_]+:\s*\|\s*$", line):
                in_block_scalar = True
                block_indent = indent
                continue
            kv_match = re.match(r"^\s*(?:-\s+)?[a-z_]+:\s+(.+)$", line)
            if kv_match:
                val = kv_match.group(1).strip()
                if not (
                    (val.startswith('"') and val.endswith('"'))
                    or (val.startswith("'") and val.endswith("'"))
                    or (val.startswith("[") and val.endswith("]"))
                ):
                    self.assertNotIn(
                        ": ",
                        val,
                        f"L{line_no}: クォートされていない YAML スカラー値に ': ' が含まれています: {line}",
                    )

        # PyYAML が導入されている環境では完全パースも検証する
        try:
            import yaml  # type: ignore[import-not-found]
        except ModuleNotFoundError:
            yaml = None
        if yaml is not None:
            parsed = yaml.safe_load(text)
            self.assertIsInstance(parsed, dict)
            self.assertIsInstance(parsed.get("body"), list)
            self.assertGreater(len(parsed["body"]), 0)

    def test_全フォーム要素のtypeが有効かつ入力要素のidが一意であること(self) -> None:
        # Arrange
        text = TEMPLATE_PATH.read_text(encoding="utf-8")

        # Act
        items = _parse_body_items(text)

        # Assert
        self.assertGreaterEqual(len(items), 10, "フォーム要素数が想定より少ないです。")
        seen_ids: set[str] = set()
        for item in items:
            field_type = item["type"]
            self.assertIn(field_type, VALID_FIELD_TYPES, f"不正なフォーム要素 type: {field_type}")
            if field_type != "markdown":
                field_id = item.get("id", "")
                self.assertTrue(field_id, f"type={field_type} の要素に id がありません。")
                self.assertNotIn(field_id, seen_ids, f"フォーム要素 id が重複しています: {field_id}")
                seen_ids.add(field_id)
                self.assertTrue(item.get("label"), f"id={field_id} の要素に attributes.label がありません。")

    def test_5セクション構成およびシステムテスト必須フィールドが網羅されていること(self) -> None:
        # Arrange
        text = TEMPLATE_PATH.read_text(encoding="utf-8")
        items = _parse_body_items(text)
        labels = [item.get("label", "") for item in items]
        ids = {item.get("id", "") for item in items}

        # Act & Assert: 5セクション見出し準拠
        for expected_section in (
            "1. 概要 (Overview)",
            "2. 実装内容 (Implementation Details)",
            "3. 期待される動作 (Expected Behavior)",
            "4. 更新対象の仕様書 (Target Specs)",
            "5. 関連Issue (Related Issues)",
        ):
            self.assertIn(expected_section, labels, f"5セクション項目 `{expected_section}` が不足しています。")

        # 必須メタ・再現・環境・エビデンス ID の網羅確認
        for expected_id in (
            "scenario_id",
            "canon_ids",
            "severity",
            "frequency",
            "overview",
            "implementation_details",
            "expected_behavior",
            "environment",
            "evidence",
            "target_specs",
            "related_issues",
        ):
            self.assertIn(expected_id, ids, f"フォーム要素 id `{expected_id}` が不足しています。")

        # 必須キーワードの網羅確認
        for keyword in (
            "ST-PL-001",
            "CN-PL-001",
            "Critical",
            "High",
            "Medium",
            "Low",
            "再現手順",
            "DPI",
            "音声出力デバイス",
            "コミット SHA",
            "PNG",
            "NLog",
            "BindingError",
        ):
            self.assertIn(keyword, text, f"必須項目キーワード `{keyword}` がテンプレートに含まれていません。")

    def test_issue_pr_rulesにシステムテスト由来の運用ルールが記載されていること(self) -> None:
        # Arrange
        text = ISSUE_PR_RULES_PATH.read_text(encoding="utf-8")

        # Act & Assert
        for required_phrase in (
            "## 4. システムテスト由来のバグ管理・備考トリアージ・回帰確認運用",
            "### 4.1 システムテストサイクルごとの親 Epic 運用",
            "### 4.2 `report.md`「気づいた点・備考（Observations / Notes）」のトリアージ基準",
            "### 4.3 バグ修正 PR マージ後の回帰確認・クローズフロー",
            "bug_report.yml",
            "GitHub Sub-issues",
            "file_bug",
            "ux_improvement",
            "spec_check",
            "note_only",
        ):
            self.assertIn(required_phrase, text, f"issue_pr_rules.md に `{required_phrase}` が記載されていません。")


if __name__ == "__main__":
    unittest.main()
