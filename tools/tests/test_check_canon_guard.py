#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_canon_guard.py の単体テストおよび CLI 結合テスト。"""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

TOOLS_DIR = Path(__file__).resolve().parent.parent
REPO_ROOT = TOOLS_DIR.parent
SCRIPT_PATH = TOOLS_DIR / "check_canon_guard.py"

if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_canon_guard  # noqa: E402


def _run_git(args: list[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    result = subprocess.run(
        ["git", "-c", "core.quotepath=false", *args],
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


def _run_cli(args: list[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, "-B", str(SCRIPT_PATH), *args],
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )


class CanonGuardPathAndPatternTests(unittest.TestCase):
    """パス判定・要件 ID 正規表現の単体テスト。"""

    def test_is_canon_pathが確定済み原典のみを判定しドラフトや異本を誤判定しないこと(self) -> None:
        # Arrange & Act & Assert
        for expected_true in (
            "設計/原典",
            "設計/原典/index.md",
            "設計/原典/共通/00_プロジェクト憲法.md",
            "設計/原典/機能要件/02_再生キュー.md",
            "./設計\\原典\\共通\\01_ドメインルール.md",
        ):
            with self.subTest(path=expected_true):
                self.assertTrue(check_canon_guard.is_canon_path(expected_true))

        for expected_false in (
            "設計/原典_draft",
            "設計/原典_draft/README.md",
            "設計/原典_draft/機能要件/01_draft.md",
            "設計/基本設計/機能仕様/再生キュー.md",
            "設計/詳細設計/機能別/再生キュー.md",
            "設計/基本設計/画面設計/再生操作/再生操作UI仕様書.md",
            "設計/index.md",
            "tools/check_canon_guard.py",
        ):
            with self.subTest(path=expected_false):
                self.assertFalse(check_canon_guard.is_canon_path(expected_false))

    def test_is_forbidden_variant_pathが全異本ディレクトリを判定し原典内を許可すること(self) -> None:
        # Arrange & Act & Assert
        for forbidden in (
            "設計/基本設計",
            "設計/基本設計/機能仕様/01.md",
            "設計/基本設計/画面設計/設定/設定UI仕様書.md",
            "設計/基本設計/ユースケース/01_楽曲再生・再生制御.md",
            "設計/基本設計/主要オブジェクト/01_楽曲_Track.md",
            "設計/基本設計/デザインシステム/01_デザイントークン仕様書.md",
            "設計/詳細設計",
            "設計/詳細設計/アーキテクチャ/全体.md",
            "設計/詳細設計/機能別/再生キュー.md",
            "設計/詳細設計/非機能設計/00_共通パフォーマンス設計方針.md",
        ):
            with self.subTest(path=forbidden):
                self.assertTrue(check_canon_guard.is_forbidden_variant_path(forbidden))

        for allowed in (
            "設計/原典/index.md",
            "設計/原典/共通/00_プロジェクト憲法.md",
            "設計/原典/機能要件/02_再生キュー.md",
            "設計/index.md",
        ):
            with self.subTest(path=allowed):
                self.assertFalse(check_canon_guard.is_forbidden_variant_path(allowed))

    def test_要件ID正規表現が3桁統一書式のみ許可すること(self) -> None:
        # Arrange & Act & Assert
        for valid_id in ("CN-PQ-001", "CN-PQ-INV-001", "CN-APP-012", "CN-STAT-INV-099", "CN-EQ2-003"):
            with self.subTest(valid_id=valid_id):
                self.assertIsNotNone(check_canon_guard.CANON_ID_STRICT_RE.match(valid_id))

        for invalid_id in (
            "CN-PQ-INV-01",
            "CN-PQ-01",
            "CN-PQ-1",
            "CN-PQ-0001",
            "CN-PQ-INV-0001",
            "CN-A-001",
            "CN-ABCDEFG-001",
            "CN-pq-001",
            "CN-PQ-inv-001",
            "CN-PQ-001A",
        ):
            with self.subTest(invalid_id=invalid_id):
                self.assertIsNone(check_canon_guard.CANON_ID_STRICT_RE.match(invalid_id))


class CanonGuardDiffCliTests(unittest.TestCase):
    """Git 差分による原典無断改変検知・--allow-canon-edit の結合テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_canon_diff_")
        self.repo_dir = Path(self._tmp.name) / "repo"
        self.repo_dir.mkdir(parents=True, exist_ok=True)
        _run_git(["init", "-b", "develop"], cwd=self.repo_dir)
        _run_git(["config", "user.name", "Test User"], cwd=self.repo_dir)
        _run_git(["config", "user.email", "test@example.com"], cwd=self.repo_dir)

        self._write(
            "設計/原典/index.md",
            "# 原典インデックス\n- [憲法](共通/00_プロジェクト憲法.md)\n",
        )
        self._write(
            "設計/原典/共通/00_プロジェクト憲法.md",
            "# 憲法\n- **[CN-APP-001] 要件**\n- **[CN-APP-INV-001]** 不変条件\n",
        )
        self._write("設計/原典_draft/README.md", "# ドラフト置き場\n")
        self._write("設計/基本設計/機能仕様/サンプル.md", "# 機能仕様\n")
        _run_git(["add", "."], cwd=self.repo_dir)
        _run_git(["commit", "-m", "chore: initial canon"], cwd=self.repo_dir)
        _run_git(["checkout", "-b", "feat/test-work"], cwd=self.repo_dir)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write(self, rel_path: str, content: str) -> Path:
        path = self.repo_dir / rel_path
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def test_設計原典未変更時は終了コード0でPASSすること(self) -> None:
        # Act
        res = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertEqual(data["changed_canon_count"], 0)
        self.assertFalse(data["unauthorized_canon_edit"])

    def test_設計原典_draftや異本のみの変更では終了コード0でPASSすること(self) -> None:
        # Arrange: ドラフトおよび各異本へ変更・新規追加（コミット済み＋未コミット）
        self._write("設計/原典_draft/機能要件/99_新規案.md", "# ドラフト\n- **[CN-NEW-001]** 案\n")
        self._write("設計/基本設計/機能仕様/新規.md", "# 基本設計\n")
        self._write("設計/詳細設計/機能別/新規詳細.md", "# 詳細設計\n")
        self._write("設計/基本設計/機能仕様/サンプル.md", "# 機能仕様（更新）\n")
        self._write("設計/基本設計/画面設計/サンプル/UI.md", "# UI\n")
        _run_git(["add", "."], cwd=self.repo_dir)
        _run_git(["commit", "-m", "docs: update draft and variants"], cwd=self.repo_dir)
        # 未追跡のドラフトも追加
        self._write("設計/原典_draft/rfc_proposal.md", "# RFC\n")

        # Act
        res = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertEqual(data["changed_canon_count"], 0)
        self.assertFalse(data["unauthorized_canon_edit"])
        self.assertGreaterEqual(data["changed_file_count"], 6)

    def test_設計原典の変更が未追跡・未ステージ・ステージ済み・コミット済み・削除すべて終了コード1でブロックされること(self) -> None:
        # Case 1: 未追跡ファイルの新規追加
        untracked = self._write("設計/原典/機能要件/01_新規.md", "# 新規\n- **[CN-NEW-001]** 要件\n")
        res_untracked = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(res_untracked.returncode, 1, msg=res_untracked.stdout + res_untracked.stderr)
        d_untracked = json.loads(res_untracked.stdout)
        self.assertFalse(d_untracked["passed"])
        self.assertTrue(d_untracked["unauthorized_canon_edit"])
        self.assertEqual([c["path"] for c in d_untracked["changed_canon_files"]], ["設計/原典/機能要件/01_新規.md"])
        self.assertIn("設計/原典_draft/", d_untracked["guidance"])

        # --committed-only 時は未追跡ファイルを除外して PASS
        res_committed_only = _run_cli(
            ["--base", "develop", "--committed-only", "--repo-root", str(self.repo_dir), "--json"],
            cwd=self.repo_dir,
        )
        self.assertEqual(res_committed_only.returncode, 0, msg=res_committed_only.stdout + res_committed_only.stderr)

        # Case 2: ステージ済み追加
        _run_git(["add", "設計/原典/機能要件/01_新規.md"], cwd=self.repo_dir)
        res_staged = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(res_staged.returncode, 1)
        self.assertTrue(json.loads(res_staged.stdout)["unauthorized_canon_edit"])

        # Case 3: コミット済み追加
        _run_git(["commit", "-m", "docs: unauthorized add"], cwd=self.repo_dir)
        res_committed = _run_cli(
            ["--base", "develop", "--committed-only", "--repo-root", str(self.repo_dir), "--json"],
            cwd=self.repo_dir,
        )
        self.assertEqual(res_committed.returncode, 1)
        self.assertTrue(json.loads(res_committed.stdout)["unauthorized_canon_edit"])

        # テキスト出力にガイド文言が含まれることも確認
        res_text = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir)], cwd=self.repo_dir)
        self.assertEqual(res_text.returncode, 1)
        self.assertIn("設計/原典_draft/", res_text.stdout)
        self.assertIn("RFC", res_text.stdout)

        # ブランチをリセットして Case 4: 未ステージ更新と Case 5: 削除を検証
        _run_git(["reset", "--hard", "develop"], cwd=self.repo_dir)
        self.assertFalse(untracked.exists())

        # Case 4: 未ステージ更新
        canon_file = self.repo_dir / "設計/原典/共通/00_プロジェクト憲法.md"
        canon_file.write_text(canon_file.read_text(encoding="utf-8") + "- **[CN-APP-002]** 追記\n", encoding="utf-8")
        res_modified = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(res_modified.returncode, 1)
        self.assertEqual([c["path"] for c in json.loads(res_modified.stdout)["changed_canon_files"]], ["設計/原典/共通/00_プロジェクト憲法.md"])

        # Case 5: コミット済み削除
        _run_git(["checkout", "--", "設計/原典/共通/00_プロジェクト憲法.md"], cwd=self.repo_dir)
        _run_git(["rm", "設計/原典/共通/00_プロジェクト憲法.md"], cwd=self.repo_dir)
        _run_git(["commit", "-m", "docs: unauthorized delete"], cwd=self.repo_dir)
        res_deleted = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(res_deleted.returncode, 1)
        d_deleted = json.loads(res_deleted.stdout)
        self.assertEqual(d_deleted["changed_canon_files"][0]["status"], "D")
        self.assertEqual(d_deleted["changed_canon_files"][0]["path"], "設計/原典/共通/00_プロジェクト憲法.md")

        # Case 6: git mv で設計/原典/ から 設計/原典_draft/ へリネーム移動（ステージ済み・コミット済み双方）
        _run_git(["reset", "--hard", "develop"], cwd=self.repo_dir)
        _run_git(
            ["mv", "設計/原典/共通/00_プロジェクト憲法.md", "設計/原典_draft/00_プロジェクト憲法.md"],
            cwd=self.repo_dir,
        )
        res_mv_staged = _run_cli(["--base", "develop", "--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(res_mv_staged.returncode, 1, msg=res_mv_staged.stdout + res_mv_staged.stderr)
        d_mv_staged = json.loads(res_mv_staged.stdout)
        self.assertTrue(d_mv_staged["unauthorized_canon_edit"])
        self.assertEqual(d_mv_staged["changed_canon_files"][0]["status"], "D")
        self.assertEqual(d_mv_staged["changed_canon_files"][0]["path"], "設計/原典/共通/00_プロジェクト憲法.md")

        _run_git(["commit", "-m", "docs: unauthorized rename move"], cwd=self.repo_dir)
        res_mv_committed = _run_cli(
            ["--base", "develop", "--committed-only", "--repo-root", str(self.repo_dir), "--json"],
            cwd=self.repo_dir,
        )
        self.assertEqual(res_mv_committed.returncode, 1, msg=res_mv_committed.stdout + res_mv_committed.stderr)
        d_mv_committed = json.loads(res_mv_committed.stdout)
        self.assertTrue(d_mv_committed["unauthorized_canon_edit"])
        self.assertEqual(d_mv_committed["changed_canon_files"][0]["status"], "D")
        self.assertEqual(d_mv_committed["changed_canon_files"][0]["path"], "設計/原典/共通/00_プロジェクト憲法.md")

    def test_allow_canon_edit指定時は原典変更が許可されvalidate併用時は整合違反を引き続き検知すること(self) -> None:
        # Arrange: 原典へ正常な要件を追記
        self._write(
            "設計/原典/機能要件/01_テスト機能.md",
            "# 原典：テスト機能\n- **[CN-TST-001] 正常要件**\n- **[CN-TST-INV-001]** 正常不変条件\n",
        )

        # Act 1: --allow-canon-edit のみ -> PASS
        res_allow = _run_cli(
            ["--base", "develop", "--allow-canon-edit", "--validate", "--repo-root", str(self.repo_dir), "--json"],
            cwd=self.repo_dir,
        )
        self.assertEqual(res_allow.returncode, 0, msg=res_allow.stdout + res_allow.stderr)
        data_allow = json.loads(res_allow.stdout)
        self.assertTrue(data_allow["passed"])
        self.assertTrue(data_allow["allow_canon_edit"])
        self.assertFalse(data_allow["unauthorized_canon_edit"])
        self.assertEqual(data_allow["changed_canon_count"], 1)
        self.assertEqual(data_allow["validation_error_count"], 0)
        self.assertGreaterEqual(len(data_allow["warnings"]), 1)

        # Act 2: 原典へ 2 桁 ID 違反を混入して --allow-canon-edit --validate -> 整合検証で FAIL
        self._write(
            "設計/原典/機能要件/01_テスト機能.md",
            "# 原典：テスト機能\n- **[CN-TST-INV-01]** 2桁違反\n",
        )
        res_invalid = _run_cli(
            ["--base", "develop", "--allow-canon-edit", "--validate", "--repo-root", str(self.repo_dir), "--json"],
            cwd=self.repo_dir,
        )
        self.assertEqual(res_invalid.returncode, 1, msg=res_invalid.stdout + res_invalid.stderr)
        data_invalid = json.loads(res_invalid.stdout)
        self.assertFalse(data_invalid["passed"])
        self.assertFalse(data_invalid["unauthorized_canon_edit"])
        self.assertEqual(data_invalid["validation_error_count"], 1)
        self.assertEqual(data_invalid["validation_errors"][0]["rule_id"], "CANON_ID_FORMAT_VIOLATION")


class CanonGuardValidateCliTests(unittest.TestCase):
    """--validate による原典 ID 書式・重複・逆向きリンク・階層規約検証のテスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_canon_val_")
        self.root = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write(self, rel_path: str, content: str) -> Path:
        path = self.root / rel_path
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def test_正常な原典構成と原典内相互リンクおよびコード内表記がPASSすること(self) -> None:
        # Arrange
        self._write(
            "設計/原典/index.md",
            "\n".join([
                "# 原典インデックス",
                "- 書式説明: `CN-<AREA>-NNN` / `[CN-PQ-INV-01]`",
                "- [憲法](共通/00_プロジェクト憲法.md)",
                "- [再生キュー](機能要件/02_再生キュー.md)",
            ]) + "\n",
        )
        self._write(
            "設計/原典/共通/00_プロジェクト憲法.md",
            "\n".join([
                "# 原典：プロジェクト憲法",
                "- **[CN-APP-001] 起動要件**",
                "- **[CN-APP-INV-001]** ファイル非破壊",
                "```markdown",
                "- **[CN-APP-INV-01]** コードブロック内の例示は無視される",
                "[異本リンク例](../../基本設計/機能仕様/sample.md)",
                "```",
            ]) + "\n",
        )
        self._write(
            "設計/原典/機能要件/02_再生キュー.md",
            "\n".join([
                "# 原典：再生キュー",
                "- 参照: [憲法](../共通/00_プロジェクト憲法.md)",
                "- 外部リンク: [Example](https://example.com/spec)",
                "- ページ内アンカー: [不変条件](#invariants)",
                "- **[CN-PQ-001] 追加要件**",
                "- **[CN-PQ-INV-001]** 空キュー安全動作",
            ]) + "\n",
        )

        # Act
        res = _run_cli(["--validate", "--repo-root", str(self.root), "--json"], cwd=self.root)

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertEqual(data["mode"], "validate")
        self.assertFalse(data["diff_executed"])
        self.assertTrue(data["validate_executed"])
        self.assertEqual(data["scanned_file_count"], 3)
        self.assertEqual(data["total_requirement_ids"], 4)
        self.assertEqual(data["unique_requirement_ids"], 4)
        self.assertEqual(data["validation_error_count"], 0)

    def test_3桁ID書式違反が検出されること(self) -> None:
        # Arrange
        self._write("設計/原典/index.md", "# 原典\n")
        self._write(
            "設計/原典/機能要件/02_再生キュー.md",
            "\n".join([
                "# 原典：再生キュー",
                "- **[CN-PQ-001] 正常**",
                "- **[CN-PQ-INV-01]** 2桁INV違反",
                "- **[CN-PQ-02]** 2桁通常違反",
                "- **[CN-pq-003]** 小文字違反",
                "- **[CN-PQ-0004]** 4桁違反",
                "- **[CN-A-005]** 1文字AREA違反",
            ]) + "\n",
        )

        # Act
        res = _run_cli(["--validate", "--repo-root", str(self.root), "--json"], cwd=self.root)

        # Assert
        self.assertEqual(res.returncode, 1, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertFalse(data["passed"])
        self.assertEqual(data["validation_error_count"], 5)
        bad_ids = [e["requirement_id"] for e in data["validation_errors"]]
        self.assertEqual(
            bad_ids,
            ["CN-PQ-INV-01", "CN-PQ-02", "CN-pq-003", "CN-PQ-0004", "CN-A-005"],
        )
        self.assertTrue(all(e["rule_id"] == "CANON_ID_FORMAT_VIOLATION" for e in data["validation_errors"]))

    def test_同一ファイル内および複数ファイル横断での重複要件IDが検出されること(self) -> None:
        # Arrange
        self._write("設計/原典/index.md", "# 原典\n")
        self._write(
            "設計/原典/共通/00_プロジェクト憲法.md",
            "# 憲法\n- **[CN-APP-001] 1件目**\n- **[CN-APP-001] 同一ファイル重複**\n",
        )
        self._write(
            "設計/原典/機能要件/01_機能.md",
            "# 機能\n- **[CN-APP-001] 別ファイル重複**\n- **[CN-PLY-001] 正常**\n",
        )

        # Act
        res = _run_cli(["--validate", "--repo-root", str(self.root), "--json"], cwd=self.root)

        # Assert
        self.assertEqual(res.returncode, 1, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertFalse(data["passed"])
        dup_errors = [e for e in data["validation_errors"] if e["rule_id"] == "CANON_ID_DUPLICATE"]
        self.assertEqual(len(dup_errors), 2)
        self.assertEqual(dup_errors[0]["file"], "設計/原典/共通/00_プロジェクト憲法.md")
        self.assertEqual(dup_errors[0]["line"], 3)
        self.assertEqual(dup_errors[1]["file"], "設計/原典/機能要件/01_機能.md")
        self.assertEqual(dup_errors[1]["line"], 2)
        self.assertEqual(dup_errors[1]["first_occurrence"], "設計/原典/共通/00_プロジェクト憲法.md:2")

    def test_原典から全異本ディレクトリへの逆向きリンクが検出されること(self) -> None:
        # Arrange
        self._write("設計/原典/index.md", "# 原典\n")
        self._write(
            "設計/原典/機能要件/02_再生キュー.md",
            "\n".join([
                "# 再生キュー",
                "- **[CN-PQ-001] 要件**",
                "- [基本設計（機能仕様）](../../基本設計/機能仕様/再生キュー機能仕様書.md)",
                "- [基本設計（画面設計）](../../基本設計/画面設計/再生操作/再生操作UI仕様書.md)",
                "- [基本設計（ユースケース）](../../基本設計/ユースケース/01_楽曲再生・再生制御.md)",
                "- [基本設計（主要オブジェクト）](../../基本設計/主要オブジェクト/04_再生キュー_PlayQueue.md)",
                "- [基本設計（デザインシステム）](../../基本設計/デザインシステム/01_デザイントークン仕様書.md)",
                "- [詳細設計（機能別）](../../詳細設計/機能別/再生キュー.md#sec1)",
                "- [詳細設計（非機能設計）](../../詳細設計/非機能設計/00_共通パフォーマンス設計方針.md)",
                "- [ルート相対](/設計/詳細設計/機能別/再生キュー.md)",
            ]) + "\n",
        )

        # Act
        res = _run_cli(["--validate", "--repo-root", str(self.root), "--json"], cwd=self.root)

        # Assert
        self.assertEqual(res.returncode, 1, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertFalse(data["passed"])
        rev_errors = [e for e in data["validation_errors"] if e["rule_id"] == "CANON_REVERSE_LINK_VIOLATION"]
        self.assertEqual(len(rev_errors), 8)

    def test_設計原典直下のindex以外の配置と未許可サブディレクトリ配置が検出されること(self) -> None:
        # Arrange
        self._write("設計/原典/index.md", "# 原典\n")
        self._write("設計/原典/直下NG.md", "# 直下配置違反\n")
        self._write("設計/原典/その他/未許可.md", "# サブディレクトリ違反\n")
        self._write("設計/原典/共通/00_プロジェクト憲法.md", "# OK\n- **[CN-APP-001]** OK\n")

        # Act
        res = _run_cli(["--validate", "--repo-root", str(self.root), "--json"], cwd=self.root)

        # Assert
        self.assertEqual(res.returncode, 1, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertFalse(data["passed"])
        hier_errors = [e for e in data["validation_errors"] if e["rule_id"] == "CANON_HIERARCHY_VIOLATION"]
        self.assertEqual(len(hier_errors), 2)
        self.assertEqual(
            sorted(e["file"] for e in hier_errors),
            ["設計/原典/その他/未許可.md", "設計/原典/直下NG.md"],
        )

    def test_実リポジトリの確定済み原典に対してvalidateが終了コード0でPASSすること(self) -> None:
        # Act
        res = _run_cli(["--validate", "--repo-root", str(REPO_ROOT), "--json"], cwd=REPO_ROOT)

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertGreaterEqual(data["scanned_file_count"], 14)
        self.assertGreater(data["unique_requirement_ids"], 0)
        self.assertEqual(data["total_requirement_ids"], data["unique_requirement_ids"])
        self.assertEqual(data["validation_error_count"], 0)

    def test_角括弧なしの裸CNトークンによる書式違反および重複IDが検出されること(self) -> None:
        # Arrange
        self._write("設計/原典/index.md", "# 原典\n- コード内例示: `CN-PQ-INV-01` / `CN-<AREA>-NNN`\n")
        self._write(
            "設計/原典/機能要件/02_再生キュー.md",
            "\n".join([
                "# 原典：再生キュー",
                "- **[CN-PQ-001] 正常要件**",
                "- **CN-PQ-INV-01** 角括弧抜けかつ2桁違反",
                "- 通常文中の CN-TST-02 参照も書式違反として検知",
                "- 角括弧抜けで既存IDと重複する CN-PQ-001 記載",
                "- 外部URL内のトークンは非誤検知: [Ref](https://example.com/CN-PQ-01)",
            ]) + "\n",
        )

        # Act
        res = _run_cli(["--validate", "--repo-root", str(self.root), "--json"], cwd=self.root)

        # Assert
        self.assertEqual(res.returncode, 1, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertFalse(data["passed"])
        fmt_errors = [e for e in data["validation_errors"] if e["rule_id"] == "CANON_ID_FORMAT_VIOLATION"]
        dup_errors = [e for e in data["validation_errors"] if e["rule_id"] == "CANON_ID_DUPLICATE"]
        self.assertEqual([e["requirement_id"] for e in fmt_errors], ["CN-PQ-INV-01", "CN-TST-02"])
        self.assertEqual(len(dup_errors), 1)
        self.assertEqual(dup_errors[0]["requirement_id"], "CN-PQ-001")
        self.assertEqual(dup_errors[0]["line"], 5)

    def test_CommonMark角括弧囲みURLおよび参照スタイルリンク定義による逆向きリンクが検出されプレースホルダーは誤検知しないこと(self) -> None:
        # Arrange
        self._write("設計/原典/index.md", "# 原典\n")
        self._write(
            "設計/原典/機能要件/02_再生キュー.md",
            "\n".join([
                "# 原典：再生キュー",
                "- **[CN-PQ-001] 要件**",
                "- [角括弧URL逆リンク](<../../基本設計/機能仕様/sample.md>)",
                "- [角括弧スペース付きURL逆リンク](<../../基本設計/画面設計/再生操作/UI 仕様書.md>)",
                "- [角括弧原典内リンク](<../共通/00_プロジェクト憲法.md>)",
                "- [プレースホルダー1](<機能名>.md)",
                "- [プレースホルダー2](<画面名>)",
                "- [プレースホルダー3](../../基本設計/機能仕様/<機能名>.md)",
                "- [外部角括弧URL](<https://example.com/機能仕様/sample.md>)",
                "",
                "[ref1]: ../../詳細設計/機能別/再生キュー.md",
                "[ref2]: <../../基本設計/機能仕様/再生キュー 仕様.md>",
                "[ref3]: ..\\..\\基本設計\\ユースケース\\01_楽曲再生・再生制御.md",
                "[ref_ok]: ../共通/00_プロジェクト憲法.md",
            ]) + "\n",
        )

        # Act
        res = _run_cli(["--validate", "--repo-root", str(self.root), "--json"], cwd=self.root)

        # Assert
        self.assertEqual(res.returncode, 1, msg=res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertFalse(data["passed"])
        rev_errors = [e for e in data["validation_errors"] if e["rule_id"] == "CANON_REVERSE_LINK_VIOLATION"]
        self.assertEqual(len(rev_errors), 5, msg=f"検出結果: {rev_errors}")
        resolved_paths = sorted(e["resolved_path"] for e in rev_errors)
        self.assertEqual(
            resolved_paths,
            sorted([
                "設計/基本設計/機能仕様/sample.md",
                "設計/基本設計/画面設計/再生操作/UI 仕様書.md",
                "設計/詳細設計/機能別/再生キュー.md",
                "設計/基本設計/機能仕様/再生キュー 仕様.md",
                "設計/基本設計/ユースケース/01_楽曲再生・再生制御.md",
            ]),
        )


if __name__ == "__main__":
    unittest.main()
