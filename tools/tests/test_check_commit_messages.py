#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_commit_messages.py の単体テスト。"""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
TOOLS_DIR = REPO_ROOT / "tools"
SCRIPT_PATH = TOOLS_DIR / "check_commit_messages.py"

if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_commit_messages as sut  # noqa: E402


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


def _run_cli(args: list[str], cwd: Path = REPO_ROOT) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, "-B", str(SCRIPT_PATH), *args],
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )


class CheckCommitMessagesUnitTests(unittest.TestCase):
    """validate_commit_message の正常系・異常系・境界系テスト。"""

    def test_許可Type7種が小文字かつ日本語SubjectとIssue番号付きでPASSすること(self) -> None:
        # Arrange
        cases = [
            "feat: ✨ #483 コミット規約チェッカーを追加する",
            "fix: 🐛 #483 コミット判定の不具合を修正する",
            "docs: 📝 #483 ルール文書へ検証手順を追記する",
            "style: 🎨 #483 コードフォーマットを整形する",
            "refactor: ♻️ #483 検証ロジックを整理する",
            "test: ✅ #483 単体テストを追加する",
            "chore: 🔧 #483 検証設定を更新する",
        ]

        # Act & Assert
        for msg in cases:
            with self.subTest(msg=msg):
                res = sut.validate_commit_message(msg)
                self.assertEqual(res["status"], "PASS", msg=res)
                self.assertEqual(res["errors"], [])
                self.assertEqual(res["warnings"], [])
                self.assertEqual(res["issues"], ["#483"])

    def test_Emojiなしでも小文字TypeとIssue番号と日本語SubjectでPASSすること(self) -> None:
        # Arrange & Act
        res = sut.validate_commit_message("feat: #12 プレイリスト一覧の並び替え機能を追加する")

        # Assert
        self.assertEqual(res["status"], "PASS", msg=res)
        self.assertEqual(res["emoji"], "")
        self.assertEqual(res["issues"], ["#12"])
        self.assertEqual(res["subject"], "プレイリスト一覧の並び替え機能を追加する")

    def test_MergeおよびRevertコミットは規約免除でEXEMPTになること(self) -> None:
        # Arrange
        cases = [
            "Merge branch 'epic/371-loop-foundation-improvements-r3' into feat/483-commit-message-checker",
            "Merge pull request #485 from taketonnbo/feat/483-commit-message-checker",
            'Revert "feat: ✨ #483 コミット規約チェッカーを追加する"',
        ]

        # Act & Assert
        for msg in cases:
            with self.subTest(msg=msg):
                res = sut.validate_commit_message(msg, require_issue=True, strict=True)
                self.assertTrue(res["exempt"])
                self.assertEqual(res["status"], "EXEMPT")
                self.assertEqual(res["errors"], [])
                self.assertEqual(res["warnings"], [])

    def test_先頭大文字のTypeがUPPERCASE_TYPEエラーとして検出されること(self) -> None:
        # Arrange
        cases = [
            "Feat: ✨ #470 機能を追加する",
            "Test: ✅ #470 単体テストを追加する",
            "Docs: 📝 #470 ドキュメントを更新する",
            "FIX: 🐛 #470 不具合を修正する",
        ]

        # Act & Assert
        for msg in cases:
            with self.subTest(msg=msg):
                res = sut.validate_commit_message(msg)
                self.assertEqual(res["status"], "FAIL")
                codes = [e["code"] for e in res["errors"]]
                self.assertIn("UPPERCASE_TYPE", codes)

    def test_未許可Typeとフォーマット不正がエラーになること(self) -> None:
        # Arrange & Act
        res_unknown = sut.validate_commit_message("update: #483 スクリプトを更新する")
        res_invalid = sut.validate_commit_message("#483 コミットメッセージ形式なし")

        # Assert
        self.assertEqual(res_unknown["status"], "FAIL")
        self.assertIn("INVALID_TYPE", [e["code"] for e in res_unknown["errors"]])
        self.assertEqual(res_invalid["status"], "FAIL")
        self.assertIn("INVALID_FORMAT", [e["code"] for e in res_invalid["errors"]])

    def test_コロン直後のスペース欠落がエラーになること(self) -> None:
        # Arrange & Act
        res = sut.validate_commit_message("feat:#483 コミット規約チェッカーを追加する")

        # Assert
        self.assertEqual(res["status"], "FAIL")
        self.assertIn("MISSING_SPACE_AFTER_COLON", [e["code"] for e in res["errors"]])

    def test_空Subjectおよび空メッセージがエラーになること(self) -> None:
        # Arrange & Act
        res_empty_msg = sut.validate_commit_message("   \n  ")
        res_empty_subj = sut.validate_commit_message("feat: ✨ #483")

        # Assert
        self.assertEqual(res_empty_msg["status"], "FAIL")
        self.assertIn("EMPTY_MESSAGE", [e["code"] for e in res_empty_msg["errors"]])
        self.assertEqual(res_empty_subj["status"], "FAIL")
        self.assertIn("EMPTY_SUBJECT", [e["code"] for e in res_empty_subj["errors"]])

    def test_英語のみのSubjectがENGLISH_ONLY_SUBJECTエラーになること(self) -> None:
        # Arrange & Act
        res = sut.validate_commit_message("feat: ✨ #470 Add commit message checker tool")

        # Assert
        self.assertEqual(res["status"], "FAIL")
        self.assertIn("ENGLISH_ONLY_SUBJECT", [e["code"] for e in res["errors"]])

    def test_Issue番号欠落は通常WARNとなりrequire_issue指定時はFAILになること(self) -> None:
        # Arrange
        msg = "docs: 📝 READMEの記述を整理する"

        # Act
        res_normal = sut.validate_commit_message(msg)
        res_req = sut.validate_commit_message(msg, require_issue=True)
        res_strict = sut.validate_commit_message(msg, strict=True)

        # Assert
        self.assertEqual(res_normal["status"], "WARN")
        self.assertEqual(res_normal["errors"], [])
        self.assertIn("MISSING_ISSUE_NUMBER", [w["code"] for w in res_normal["warnings"]])

        self.assertEqual(res_req["status"], "FAIL")
        self.assertIn("MISSING_ISSUE_NUMBER", [e["code"] for e in res_req["errors"]])

        self.assertEqual(res_strict["status"], "FAIL")
        self.assertIn("MISSING_ISSUE_NUMBER", [e["code"] for e in res_strict["errors"]])

    def test_Subject文字数超過が警告となり境界値50文字はPASSすること(self) -> None:
        # Arrange
        subj_50 = "あ" * 50
        subj_51 = "あ" * 51

        # Act
        res_50 = sut.validate_commit_message(f"feat: #483 {subj_50}")
        res_51 = sut.validate_commit_message(f"feat: #483 {subj_51}")
        res_51_strict = sut.validate_commit_message(f"feat: #483 {subj_51}", strict=True)

        # Assert
        self.assertEqual(res_50["status"], "PASS")
        self.assertEqual(res_50["warnings"], [])

        self.assertEqual(res_51["status"], "WARN")
        self.assertIn("SUBJECT_TOO_LONG", [w["code"] for w in res_51["warnings"]])

        self.assertEqual(res_51_strict["status"], "FAIL")
        self.assertIn("SUBJECT_TOO_LONG", [e["code"] for e in res_51_strict["errors"]])


class CheckCommitMessagesCliTests(unittest.TestCase):
    """CLI（--message / --file / --base / --json / --prefer-origin-base）の統合テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_commit_msg_test_")
        self.base_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _init_repo(self, path: Path) -> None:
        path.mkdir(parents=True, exist_ok=True)
        _run_git(["init", "-b", "develop"], cwd=path)
        _run_git(["config", "user.email", "test@example.com"], cwd=path)
        _run_git(["config", "user.name", "Test User"], cwd=path)

    def test_messageモードとjson出力の構造が正しく返ること(self) -> None:
        # Act
        ok_res = _run_cli(["--message", "feat: ✨ #483 コミット規約チェッカーを追加する", "--json"])
        ng_res = _run_cli(["--message", "Feat: ✨ #483 Add checker", "--json"])

        # Assert
        self.assertEqual(ok_res.returncode, 0, msg=ok_res.stdout + ok_res.stderr)
        ok_data = json.loads(ok_res.stdout)
        self.assertTrue(ok_data["passed"])
        self.assertEqual(ok_data["mode"], "message")
        self.assertEqual(ok_data["checked_count"], 1)
        self.assertEqual(ok_data["error_count"], 0)

        self.assertEqual(ng_res.returncode, 1, msg=ng_res.stdout + ng_res.stderr)
        ng_data = json.loads(ng_res.stdout)
        self.assertFalse(ng_data["passed"])
        self.assertEqual(ng_data["failed_count"], 1)
        codes = [e["code"] for e in ng_data["results"][0]["errors"]]
        self.assertIn("UPPERCASE_TYPE", codes)
        self.assertIn("ENGLISH_ONLY_SUBJECT", codes)

    def test_fileモードでGitコメント行を除外して検証できること(self) -> None:
        # Arrange
        msg_file = self.base_dir / "COMMIT_EDITMSG"
        msg_file.write_text(
            "# Please enter the commit message\n\n"
            "fix: 🐛 #483 コミット判定の境界条件を修正する\n\n"
            "詳細説明ボディ行\n"
            "# Changes to be committed:\n",
            encoding="utf-8",
        )

        # Act
        res = _run_cli(["--file", str(msg_file), "--json"])

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertEqual(data["results"][0]["header"], "fix: 🐛 #483 コミット判定の境界条件を修正する")

    def test_fileモードおよび単体検証でUTF8_BOM付きメッセージを正常に検証できること(self) -> None:
        # Arrange: PowerShell 5.1 等が生成する UTF-8 BOM 付きファイルと BOM 先頭文字列
        bom_file = self.base_dir / "COMMIT_EDITMSG_BOM"
        bom_file.write_bytes("\ufefffeat: ✨ #483 UTF-8 BOM付きメッセージを検証する\r\n".encode("utf-8"))

        # Act
        cli_res = _run_cli(["--file", str(bom_file), "--json"])
        unit_res = sut.validate_commit_message("\ufefffeat: ✨ #483 UTF-8 BOM付きメッセージを検証する")

        # Assert
        self.assertEqual(cli_res.returncode, 0, msg=cli_res.stdout + cli_res.stderr)
        cli_data = json.loads(cli_res.stdout)
        self.assertTrue(cli_data["passed"])
        self.assertEqual(cli_data["results"][0]["header"], "feat: ✨ #483 UTF-8 BOM付きメッセージを検証する")
        self.assertEqual(unit_res["status"], "PASS")
        self.assertEqual(unit_res["header"], "feat: ✨ #483 UTF-8 BOM付きメッセージを検証する")

    def test_baseモードで対象コミット0件と正常コミットと違反コミットを正しく判定すること(self) -> None:
        # Arrange
        repo = self.base_dir / "repo"
        self._init_repo(repo)
        (repo / "README.md").write_text("init\n", encoding="utf-8")
        _run_git(["add", "."], cwd=repo)
        _run_git(["commit", "-m", "chore: initial commit"], cwd=repo)
        _run_git(["checkout", "-b", "feat/483-test"], cwd=repo)

        # Act 1: コミット 0 件（未コミット状態）は PASS
        res_zero = _run_cli(["--base", "develop", "--repo-root", str(repo), "--json"])
        self.assertEqual(res_zero.returncode, 0, msg=res_zero.stdout + res_zero.stderr)
        data_zero = json.loads(res_zero.stdout)
        self.assertTrue(data_zero["passed"])
        self.assertEqual(data_zero["checked_count"], 0)

        # Act 2: 正常コミット 1 件追加 -> PASS
        (repo / "a.txt").write_text("a\n", encoding="utf-8")
        _run_git(["add", "a.txt"], cwd=repo)
        _run_git(["commit", "-m", "feat: ✨ #483 自動チェッカーを実装する"], cwd=repo)
        res_pass = _run_cli(["--base", "develop", "--repo-root", str(repo), "--json"])
        self.assertEqual(res_pass.returncode, 0, msg=res_pass.stdout + res_pass.stderr)
        data_pass = json.loads(res_pass.stdout)
        self.assertTrue(data_pass["passed"])
        self.assertEqual(data_pass["checked_count"], 1)

        # Act 3: 違反コミット追加 -> FAIL
        (repo / "b.txt").write_text("b\n", encoding="utf-8")
        _run_git(["add", "b.txt"], cwd=repo)
        _run_git(["commit", "-m", "Feat: #483 Add invalid commit"], cwd=repo)
        res_fail = _run_cli(["--base", "develop", "--repo-root", str(repo), "--json"])
        self.assertEqual(res_fail.returncode, 1, msg=res_fail.stdout + res_fail.stderr)
        data_fail = json.loads(res_fail.stdout)
        self.assertFalse(data_fail["passed"])
        self.assertEqual(data_fail["checked_count"], 2)
        self.assertEqual(data_fail["failed_count"], 1)

    def test_prefer_origin_baseでorigin側ブランチを優先解決すること(self) -> None:
        # Arrange: origin/develop がローカル develop より 1 コミット進んだ構成を作る
        origin = self.base_dir / "origin.git"
        _run_git(["init", "--bare", str(origin)], cwd=self.base_dir)
        work = self.base_dir / "work"
        self._init_repo(work)
        _run_git(["remote", "add", "origin", str(origin)], cwd=work)

        (work / "base.txt").write_text("1\n", encoding="utf-8")
        _run_git(["add", "."], cwd=work)
        _run_git(["commit", "-m", "chore: initial"], cwd=work)
        _run_git(["push", "-u", "origin", "develop"], cwd=work)

        # ローカル develop を古い位置に残したまま、origin/develop だけ 1 コミット（意図的に英語）進める
        _run_git(["checkout", "-b", "tmp-advance"], cwd=work)
        (work / "adv.txt").write_text("2\n", encoding="utf-8")
        _run_git(["add", "."], cwd=work)
        _run_git(["commit", "-m", "Feat: old commit already on origin"], cwd=work)
        _run_git(["push", "origin", "tmp-advance:develop"], cwd=work)
        _run_git(["fetch", "origin"], cwd=work)

        # origin/develop から作業ブランチを切る
        _run_git(["checkout", "-b", "feat/483-origin-test", "origin/develop"], cwd=work)
        (work / "feat.txt").write_text("3\n", encoding="utf-8")
        _run_git(["add", "."], cwd=work)
        _run_git(["commit", "-m", "feat: ✨ #483 機能を追加する"], cwd=work)

        # Act: --prefer-origin-base ありなら origin/develop..HEAD のみ検証して PASS
        res = _run_cli(
            ["--base", "develop", "--prefer-origin-base", "--repo-root", str(work), "--json"]
        )

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertEqual(data["resolved_base_ref"], "origin/develop")
        self.assertEqual(data["checked_count"], 1)
        self.assertTrue(data["passed"])


if __name__ == "__main__":
    unittest.main()
