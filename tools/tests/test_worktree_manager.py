#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/worktree_manager.ps1 の Epic 統合検証用ワークツリー (-EpicNumber) および排他・境界テスト。"""

from __future__ import annotations

import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

_TESTS_DIR = str(Path(__file__).resolve().parent)
if _TESTS_DIR not in sys.path:
    sys.path.insert(0, _TESTS_DIR)
from _ps_session import PowerShellSession

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
WORKTREE_MANAGER = REPO_ROOT / "tools" / "worktree_manager.ps1"

_SHARED_PS_SESSION: PowerShellSession | None = None


def _cleanup_shared_ps_session(session: PowerShellSession) -> None:
    global _SHARED_PS_SESSION
    session.close()
    if _SHARED_PS_SESSION is session:
        _SHARED_PS_SESSION = None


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


def _run_ps1(script_path: Path, args: list[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    assert _SHARED_PS_SESSION is not None
    return _SHARED_PS_SESSION.run_ps1_file(script_path, args, cwd=cwd)


def _create_sandbox_repo(base_dir: Path) -> tuple[Path, Path]:
    """bare リモート (origin) と develop ブランチを持つローカル作業リポジトリを構築する。"""
    origin_dir = base_dir / "origin.git"
    work_dir = base_dir / "repo"

    _run_git(["init", "--bare", str(origin_dir)], cwd=base_dir)
    _run_git(["clone", str(origin_dir), str(work_dir)], cwd=base_dir)
    _run_git(["config", "user.name", "Test User"], cwd=work_dir)
    _run_git(["config", "user.email", "test@example.com"], cwd=work_dir)
    _run_git(["checkout", "-b", "develop"], cwd=work_dir)

    (work_dir / ".gitignore").write_text(".agent_worktrees/\n.agent_build/\n.agent_logs/\n", encoding="utf-8")
    (work_dir / "app.txt").write_text("line1\nline2\n", encoding="utf-8")
    _run_git(["add", "."], cwd=work_dir)
    _run_git(["commit", "-m", "chore: initial commit"], cwd=work_dir)
    _run_git(["push", "-u", "origin", "develop"], cwd=work_dir)

    return origin_dir, work_dir


class WorktreeManagerEpicTests(unittest.TestCase):
    """tools/worktree_manager.ps1 の -EpicNumber サポートおよび親リポジトリ非干渉検証テスト。"""

    @classmethod
    def setUpClass(cls) -> None:
        global _SHARED_PS_SESSION
        session = PowerShellSession()
        _SHARED_PS_SESSION = session
        cls.addClassCleanup(_cleanup_shared_ps_session, session)

        tpl_tmp = tempfile.TemporaryDirectory(prefix="ae_wt_epic_tpl_")
        cls.addClassCleanup(tpl_tmp.cleanup)
        cls._tpl_tmp = tpl_tmp
        cls._tpl_origin, cls._tpl_repo = _create_sandbox_repo(Path(tpl_tmp.name))

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_wt_epic_test_")
        self.base_dir = Path(self._tmp.name)
        self.origin_dir = self.base_dir / "origin.git"
        self.repo_dir = self.base_dir / "repo"
        shutil.copytree(self._tpl_origin, self.origin_dir)
        shutil.copytree(self._tpl_repo, self.repo_dir)
        _run_git(["remote", "set-url", "origin", str(self.origin_dir)], cwd=self.repo_dir)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def test_Epic統合ワークツリーの新規作成と一覧および削除が親リポジトリへ干渉せず動作すること(self) -> None:
        # Arrange: 親リポジトリは別ブランチで未コミット変更を持つ状態にする
        _run_git(["checkout", "-b", "feat/900-parent-other-session"], cwd=self.repo_dir)
        (self.repo_dir / "app.txt").write_text("parent-dirty-change\n", encoding="utf-8")
        (self.repo_dir / "untracked.txt").write_text("keep-me\n", encoding="utf-8")

        # Act 1: -EpicNumber 指定で .agent_worktrees/epic-371 を新規作成
        create_res = _run_ps1(
            WORKTREE_MANAGER,
            [
                "-Action", "create",
                "-EpicNumber", "371",
                "-BranchName", "epic/371-loop-foundation",
                "-BaseBranch", "develop",
                "-Json",
            ],
            cwd=self.repo_dir,
        )

        # Assert 1: 正常作成され、親リポジトリのブランチ・未コミット変更が維持されていること
        self.assertEqual(create_res.returncode, 0, msg=create_res.stdout + "\n" + create_res.stderr)
        payload = json.loads(create_res.stdout)
        self.assertEqual(payload["status"], "CREATED")
        self.assertEqual(payload["kind"], "epic")
        self.assertEqual(payload["name"], "epic-371")
        self.assertIsNone(payload["issue_number"])
        self.assertEqual(payload["epic_number"], 371)
        self.assertEqual(payload["branch"], "epic/371-loop-foundation")
        self.assertEqual(payload["base_ref"], "origin/develop")
        wt_path = Path(payload["worktree_path"])
        self.assertEqual(wt_path.name, "epic-371")
        self.assertTrue(wt_path.is_dir())

        parent_branch = _run_git(["rev-parse", "--abbrev-ref", "HEAD"], cwd=self.repo_dir).stdout.strip()
        self.assertEqual(parent_branch, "feat/900-parent-other-session")
        self.assertEqual((self.repo_dir / "app.txt").read_text(encoding="utf-8"), "parent-dirty-change\n")
        self.assertTrue((self.repo_dir / "untracked.txt").is_file())

        # Act 2: list で kind=epic / epic_number=371 として列挙されること
        list_res = _run_ps1(WORKTREE_MANAGER, ["-Action", "list", "-Json"], cwd=self.repo_dir)
        self.assertEqual(list_res.returncode, 0, msg=list_res.stdout + "\n" + list_res.stderr)
        list_payload = json.loads(list_res.stdout)
        self.assertEqual(list_payload["active_count"], 1)
        self.assertEqual(list_payload["worktrees"][0]["kind"], "epic")
        self.assertEqual(list_payload["worktrees"][0]["name"], "epic-371")
        self.assertEqual(list_payload["worktrees"][0]["epic_number"], 371)
        self.assertIsNone(list_payload["worktrees"][0]["issue_number"])

        # 非 JSON 出力でも epic-371 が正しく表示されること
        list_text_res = _run_ps1(WORKTREE_MANAGER, ["-Action", "list"], cwd=self.repo_dir)
        self.assertEqual(list_text_res.returncode, 0)
        self.assertIn("epic-371", list_text_res.stdout)

        # Arrange 3: ワークツリー内に .agent_build と未追跡ログを作成
        (wt_path / ".agent_build").mkdir(parents=True, exist_ok=True)
        (wt_path / ".agent_build" / "temp.dll").write_text("bin", encoding="utf-8")
        (wt_path / ".agent_logs").mkdir(parents=True, exist_ok=True)
        (wt_path / ".agent_logs" / "verify_epic_final.json").write_text("{}", encoding="utf-8")

        # Act 3: -EpicNumber 指定で remove -Force 削除
        rm_res = _run_ps1(
            WORKTREE_MANAGER,
            ["-Action", "remove", "-EpicNumber", "371", "-Force", "-Json"],
            cwd=self.repo_dir,
        )

        # Assert 3: 削除成功・.agent_build 削除済み・親リポジトリは依然無傷
        self.assertEqual(rm_res.returncode, 0, msg=rm_res.stdout + "\n" + rm_res.stderr)
        rm_payload = json.loads(rm_res.stdout)
        self.assertEqual(rm_payload["status"], "REMOVED")
        self.assertEqual(rm_payload["kind"], "epic")
        self.assertEqual(rm_payload["name"], "epic-371")
        self.assertEqual(rm_payload["epic_number"], 371)
        self.assertTrue(rm_payload["removed_agent_build"])
        self.assertEqual(rm_payload["active_count"], 0)
        self.assertFalse(wt_path.exists())
        self.assertEqual((self.repo_dir / "app.txt").read_text(encoding="utf-8"), "parent-dirty-change\n")

    def test_既存Epic統合ブランチをUseExistingBranchで一時ワークツリー作成し削除できること(self) -> None:
        # Arrange: 別クローンから epic/371-r5 を作成・Push し、親リポジトリは別ブランチ滞在のまま branch -f で参照作成
        pusher = self.base_dir / "pusher"
        _run_git(["clone", "-b", "develop", str(self.origin_dir), str(pusher)], cwd=self.base_dir)
        _run_git(["config", "user.name", "Other Dev"], cwd=pusher)
        _run_git(["config", "user.email", "other@example.com"], cwd=pusher)
        _run_git(["checkout", "-b", "epic/371-r5"], cwd=pusher)
        (pusher / "epic_work.txt").write_text("merged child work\n", encoding="utf-8")
        _run_git(["add", "epic_work.txt"], cwd=pusher)
        _run_git(["commit", "-m", "feat: #551 epic child merged"], cwd=pusher)
        _run_git(["push", "-u", "origin", "epic/371-r5"], cwd=pusher)

        _run_git(["fetch", "origin", "--prune"], cwd=self.repo_dir)
        _run_git(["branch", "-f", "epic/371-r5", "origin/epic/371-r5"], cwd=self.repo_dir)

        # Act: 親リポジトリは develop のまま、一時 Epic ワークツリーで epic/371-r5 をチェックアウト
        create_res = _run_ps1(
            WORKTREE_MANAGER,
            [
                "-Action", "create",
                "-EpicNumber", "371",
                "-BranchName", "epic/371-r5",
                "-UseExistingBranch",
                "-Json",
            ],
            cwd=self.repo_dir,
        )

        # Assert
        self.assertEqual(create_res.returncode, 0, msg=create_res.stdout + "\n" + create_res.stderr)
        payload = json.loads(create_res.stdout)
        self.assertEqual(payload["status"], "CREATED")
        self.assertIsNone(payload["base_ref"])
        wt_path = Path(payload["worktree_path"])
        self.assertTrue((wt_path / "epic_work.txt").is_file())
        self.assertEqual(
            _run_git(["rev-parse", "--abbrev-ref", "HEAD"], cwd=self.repo_dir).stdout.strip(),
            "develop",
        )

    def test_Epicブランチ名規約違反とパラメータ排他エラーが正しく拒否されること(self) -> None:
        # Arrange & Act 1: Epic 用に不適切なブランチ名
        bad_branch_res = _run_ps1(
            WORKTREE_MANAGER,
            [
                "-Action", "create",
                "-EpicNumber", "371",
                "-BranchName", "feat/371-wrong-prefix",
                "-Json",
            ],
            cwd=self.repo_dir,
        )
        self.assertEqual(bad_branch_res.returncode, 1)
        self.assertEqual(json.loads(bad_branch_res.stdout)["status"], "ERROR")

        # Act 2: -IssueNumber と -EpicNumber の同時指定は拒否されること
        both_res = _run_ps1(
            WORKTREE_MANAGER,
            [
                "-Action", "create",
                "-IssueNumber", "551",
                "-EpicNumber", "371",
                "-BranchName", "epic/371-both",
                "-Json",
            ],
            cwd=self.repo_dir,
        )
        self.assertEqual(both_res.returncode, 1)
        self.assertEqual(json.loads(both_res.stdout)["status"], "ERROR")

        # Act 3: create / remove で両方未指定は拒否されること
        for action in ("create", "remove"):
            missing_res = _run_ps1(
                WORKTREE_MANAGER,
                ["-Action", action, "-Json"],
                cwd=self.repo_dir,
            )
            self.assertEqual(missing_res.returncode, 1)
            self.assertEqual(json.loads(missing_res.stdout)["status"], "ERROR")

    def test_IssueとEpicワークツリー合算でMaxParallel上限ガードおよびpruneが正常動作すること(self) -> None:
        # Arrange: Issue 2 件 + Epic 1 件で上限 3 に到達させる
        for issue_no in (551, 552):
            res = _run_ps1(
                WORKTREE_MANAGER,
                [
                    "-Action", "create",
                    "-IssueNumber", str(issue_no),
                    "-BranchName", f"feat/{issue_no}-task",
                    "-Json",
                ],
                cwd=self.repo_dir,
            )
            self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)

        epic_res = _run_ps1(
            WORKTREE_MANAGER,
            [
                "-Action", "create",
                "-EpicNumber", "371",
                "-BranchName", "epic/371-verify",
                "-Json",
            ],
            cwd=self.repo_dir,
        )
        self.assertEqual(epic_res.returncode, 0, msg=epic_res.stdout + "\n" + epic_res.stderr)
        epic_wt = Path(json.loads(epic_res.stdout)["worktree_path"])

        # Act 1: 4 件目は上限 3 で拒否されること
        overflow_res = _run_ps1(
            WORKTREE_MANAGER,
            [
                "-Action", "create",
                "-IssueNumber", "553",
                "-BranchName", "feat/553-overflow",
                "-Json",
            ],
            cwd=self.repo_dir,
        )
        self.assertEqual(overflow_res.returncode, 1)
        self.assertEqual(json.loads(overflow_res.stdout)["status"], "ERROR")

        # Arrange 2: 稼働中 epic-371 の .agent_build と孤立 epic-999 ディレクトリを作成
        (epic_wt / ".agent_build").mkdir(parents=True, exist_ok=True)
        (epic_wt / ".agent_build" / "active.dll").write_text("bin", encoding="utf-8")
        orphan_epic = self.repo_dir / ".agent_worktrees" / "epic-999"
        orphan_epic.mkdir(parents=True, exist_ok=True)
        (orphan_epic / "stale.txt").write_text("stale", encoding="utf-8")

        # Act 2: 既定 prune で孤立 epic-999 は削除され、稼働中 epic-371 の .agent_build は保護されること
        prune_res = _run_ps1(WORKTREE_MANAGER, ["-Action", "prune", "-Json"], cwd=self.repo_dir)
        self.assertEqual(prune_res.returncode, 0, msg=prune_res.stdout + "\n" + prune_res.stderr)
        self.assertFalse(orphan_epic.exists())
        self.assertTrue((epic_wt / ".agent_build").exists())

    def test_未許可Typeブランチ名指定時に許可Type一覧を含むエラーメッセージが返ること(self) -> None:
        # Arrange & Act: 未許可 Type (perf/) を指定してワークツリー作成を試行
        res = _run_ps1(
            WORKTREE_MANAGER,
            [
                "-Action", "create",
                "-IssueNumber", "579",
                "-BranchName", "perf/579-preblurred-tab-background",
                "-Json",
            ],
            cwd=self.repo_dir,
        )

        # Assert: 規約違反で拒否され、エラーメッセージに許可 Type 一覧が含まれること
        self.assertEqual(res.returncode, 1, msg=res.stdout + "\n" + res.stderr)
        payload = json.loads(res.stdout)
        self.assertEqual(payload["status"], "ERROR")
        self.assertIn("perf/579-preblurred-tab-background", payload["message"])
        self.assertIn("feat|fix|docs|style|refactor|test|chore|feature", payload["message"])


if __name__ == "__main__":
    unittest.main()
