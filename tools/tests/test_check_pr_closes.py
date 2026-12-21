#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""`tools/check_pr_closes.py` の単体テストおよび関連運用ファイルの整合テスト。"""

from __future__ import annotations

import io
import json
import os
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest import mock

TOOLS_DIR = Path(__file__).resolve().parent.parent
REPO_ROOT = TOOLS_DIR.parent
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_pr_closes  # noqa: E402

PR_TEMPLATE_PATH = REPO_ROOT / ".github" / "PULL_REQUEST_TEMPLATE.md"
PR_BODY_WORKFLOW_PATH = REPO_ROOT / ".github" / "workflows" / "pr-body-check.yml"


class CheckPrClosesTests(unittest.TestCase):
    """`validate_pr_body` および `strip_markdown_non_prose` の単体テスト。"""

    def test_単一のCloses行がある場合はPASSすること(self) -> None:
        # Arrange
        body = "Closes #1184\n\n## 概要\nテスト変更"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "PASS")
        self.assertFalse(result["exempt"])
        self.assertEqual(result["issues"], [1184])
        self.assertEqual(result["warnings"], [])
        self.assertEqual(result["errors"], [])

    def test_複数のCloses行とEpic統合PR形式の場合は全件抽出してPASSすること(self) -> None:
        # Arrange
        body = (
            "Closes #1185\n"
            "Closes #1183\n"
            "Closes #1184\n"
            "Closes #1184\n\n"
            "- 継続改善親Epic: #371（参照のみ）\n"
        )

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "PASS")
        self.assertEqual(result["issues"], [1185, 1183, 1184])
        self.assertEqual(result["warnings"], [])

    def test_先頭インデントや大小文字混在のCloses行もPASSすること(self) -> None:
        # Arrange
        body = "  closes #42\n\tCLOSES #99\n"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "PASS")
        self.assertEqual(result["issues"], [42, 99])

    def test_HTMLコメント直後にCloses行がある場合はPASSすること(self) -> None:
        # Arrange
        body = "<!-- 必須: 1行1件 --> Closes #77\n"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "PASS")
        self.assertEqual(result["issues"], [77])

    def test_同一行に複数のIssue参照がある場合はPASSしつつ警告を出すこと(self) -> None:
        # Arrange
        result_omit = check_pr_closes.validate_pr_body("Closes #10, #11\n")
        result_repeat = check_pr_closes.validate_pr_body("Closes #10, Closes #11\n")

        # Assert
        self.assertEqual(result_omit["status"], "PASS")
        self.assertEqual(result_omit["issues"], [10])
        self.assertEqual(len(result_omit["warnings"]), 1)
        self.assertIn("#11", result_omit["warnings"][0])
        self.assertEqual(result_repeat["status"], "PASS")
        self.assertEqual(len(result_repeat["warnings"]), 1)
        self.assertIn("1 行 1 件", result_repeat["warnings"][0])

    def test_理由付きNoIssue行がある場合は免除PASSすること(self) -> None:
        # Arrange
        body = "No-Issue: 緊急リリースホットフィックス（後続で事後記録予定）\n\n## 概要\n障害復旧"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "PASS")
        self.assertTrue(result["exempt"])
        self.assertEqual(result["issues"], [])
        self.assertIn("緊急リリースホットフィックス", result["exempt_reason"])

    def test_本文が空またはNoneの場合はFAILすること(self) -> None:
        # Arrange & Act & Assert
        for empty in ("", "   \n\t\n", None):
            result = check_pr_closes.validate_pr_body(empty)
            self.assertEqual(result["status"], "FAIL")
            self.assertTrue(result["errors"])

    def test_Closes未記載の場合はFAILすること(self) -> None:
        # Arrange
        body = "## 概要\n#1184 を参照しただけの PR 本文\n"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "FAIL")
        self.assertEqual(result["issues"], [])

    def test_プレースホルダーのCloses行はFAILすること(self) -> None:
        # Arrange
        body = "Closes #<Issue番号>\n\n## 概要\n未編集テンプレート"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "FAIL")

    def test_HTMLコメント内のCloses行とNoIssue行は無効となりFAILすること(self) -> None:
        # Arrange
        body = (
            "<!--\n"
            "Closes #123\n"
            "No-Issue: コメント内の免除\n"
            "-->\n"
            "## 概要\n本文のみ\n"
        )

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "FAIL")

    def test_バッククォートおよびチルダのコードブロック内Closes行はFAILすること(self) -> None:
        # Arrange
        body_backtick = "```markdown\nCloses #123\n```\n"
        body_tilde = "~~~\nCloses #456\n~~~\n"

        # Act & Assert
        self.assertEqual(check_pr_closes.validate_pr_body(body_backtick)["status"], "FAIL")
        self.assertEqual(check_pr_closes.validate_pr_body(body_tilde)["status"], "FAIL")

    def test_コードブロック終了後のCloses行は有効にPASSすること(self) -> None:
        # Arrange
        body = "```html\n<!-- unclosed comment inside code block\n```\nCloses #88\n"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "PASS")
        self.assertEqual(result["issues"], [88])

    def test_HTMLコメント内のフェンス記号が後続Closes行を無効化しないこと(self) -> None:
        # Arrange
        body = "<!--\n```markdown\nexample\n-->\nCloses #55\n"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "PASS")
        self.assertEqual(result["issues"], [55])

    def test_インラインバッククォート内のCloses表記は誤検知しないこと(self) -> None:
        # Arrange
        body = "`Closes #123` の形式で記載してください。\n"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "FAIL")

    def test_理由なしおよびプレースホルダーのNoIssue行はFAILすること(self) -> None:
        # Arrange
        cases = (
            "No-Issue:\n",
            "No-Issue:   \n",
            "No-Issue: <理由>\n",
            "No-Issue: ---\n",
        )

        # Act & Assert
        for body in cases:
            with self.subTest(body=body):
                result = check_pr_closes.validate_pr_body(body)
                self.assertEqual(result["status"], "FAIL")
                self.assertTrue(any("No-Issue:" in err for err in result["errors"]))

    def test_ResolvesやFixesのみの場合はFAILし統一ヒントを出すこと(self) -> None:
        # Arrange
        body = "Resolves #1184\n"

        # Act
        result = check_pr_closes.validate_pr_body(body)

        # Assert
        self.assertEqual(result["status"], "FAIL")
        self.assertTrue(any("Resolves #1184" in err for err in result["errors"]))

    def test_ゼロや英字連結のIssue番号はFAILすること(self) -> None:
        # Arrange & Act & Assert
        self.assertEqual(check_pr_closes.validate_pr_body("Closes #0\n")["status"], "FAIL")
        self.assertEqual(check_pr_closes.validate_pr_body("Closes #12abc\n")["status"], "FAIL")

    def test_CLIがenvとfileとbodyとjsonで正しく動作すること(self) -> None:
        # Arrange
        stdout_env = io.StringIO()
        with mock.patch.dict(os.environ, {"TEST_PR_BODY": "Closes #1184\n"}, clear=False):
            with redirect_stdout(stdout_env):
                code_env = check_pr_closes.main(["--env", "TEST_PR_BODY", "--json"])
        self.assertEqual(code_env, 0)
        self.assertEqual(json.loads(stdout_env.getvalue())["issues"], [1184])

        with tempfile.TemporaryDirectory() as tmpdir:
            body_file = Path(tmpdir) / "pr.md"
            body_file.write_text("\ufeff## 概要\n本文のみ\n", encoding="utf-8")
            stderr_file = io.StringIO()
            with redirect_stderr(stderr_file):
                code_file = check_pr_closes.main(["--file", str(body_file)])
            self.assertEqual(code_file, 1)
            self.assertIn("[FAIL]", stderr_file.getvalue())

        stdout_body = io.StringIO()
        with redirect_stdout(stdout_body):
            code_body = check_pr_closes.main(["--body", "No-Issue: テスト免除"])
        self.assertEqual(code_body, 0)
        self.assertIn("[PASS]", stdout_body.getvalue())


class PrTemplateAndWorkflowTests(unittest.TestCase):
    """PR テンプレートと GitHub Actions ワークフローの基本整合テスト。"""

    def test_PRテンプレートが未編集状態ではcheck_pr_closesでFAILすること(self) -> None:
        # Arrange
        self.assertTrue(PR_TEMPLATE_PATH.is_file(), f"{PR_TEMPLATE_PATH} が存在しません。")
        text = PR_TEMPLATE_PATH.read_text(encoding="utf-8")

        # Act
        result = check_pr_closes.validate_pr_body(text)

        # Assert
        self.assertEqual(result["status"], "FAIL")
        self.assertIn("Closes #<Issue番号>", text)
        self.assertIn("No-Issue: <理由>", text)
        self.assertIn("THIRD-PARTY-NOTICES.md", text)

    def test_pr_body_checkワークフローが安全なenv渡しで構成されていること(self) -> None:
        # Arrange
        self.assertTrue(PR_BODY_WORKFLOW_PATH.is_file(), f"{PR_BODY_WORKFLOW_PATH} が存在しません。")
        text = PR_BODY_WORKFLOW_PATH.read_text(encoding="utf-8")

        # Assert
        self.assertNotIn("\t", text)
        self.assertIn("pull_request:", text)
        self.assertIn("edited", text)
        self.assertIn("PR_BODY: ${{ github.event.pull_request.body }}", text)
        self.assertIn("tools/check_pr_closes.py --env PR_BODY", text)
        # run: ブロック内で PR 本文を直接シェル展開していないこと
        run_lines = [line for line in text.splitlines() if "python" in line]
        for line in run_lines:
            self.assertNotIn("github.event.pull_request.body", line)

        # PyYAML が導入されている環境では完全パースも検証する
        try:
            import yaml  # type: ignore[import-not-found]
        except ModuleNotFoundError:
            yaml = None
        if yaml is not None:
            parsed = yaml.safe_load(text)
            self.assertIsInstance(parsed, dict)
            self.assertIn("jobs", parsed)


if __name__ == "__main__":
    unittest.main()
