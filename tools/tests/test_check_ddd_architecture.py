#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_ddd_architecture.py の単体テスト。"""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
TOOLS_DIR = REPO_ROOT / "tools"
SCRIPT_PATH = TOOLS_DIR / "check_ddd_architecture.py"

if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_ddd_architecture as checker  # noqa: E402


def _run_git(args: list[str], cwd: Path) -> subprocess.CompletedProcess[str]:
    res = subprocess.run(
        ["git", *args],
        cwd=str(cwd),
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        check=False,
    )
    if res.returncode != 0:
        raise AssertionError(f"git {' '.join(args)} failed:\nSTDOUT:\n{res.stdout}\nSTDERR:\n{res.stderr}")
    return res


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


class CheckDddArchitectureUnitTests(unittest.TestCase):
    """静的解析ルール・コメント除去・差分モード・ラチェット動作の単体テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_ddd_test_")
        self.repo_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write(self, rel_path: str, content: str) -> Path:
        full = self.repo_dir / rel_path
        full.parent.mkdir(parents=True, exist_ok=True)
        full.write_text(content, encoding="utf-8")
        return full

    def _init_git_repo(self) -> None:
        _run_git(["init", "-b", "develop"], cwd=self.repo_dir)
        _run_git(["config", "user.name", "Test User"], cwd=self.repo_dir)
        _run_git(["config", "user.email", "test@example.com"], cwd=self.repo_dir)

    def test_正常なDomainとPresentationコードでは違反が0件であること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Domain/Entities/CleanTrack.cs",
            "namespace AudioEffector.Domain.Entities;\n"
            "public sealed class CleanTrack\n"
            "{\n"
            "    public string Title { get; }\n"
            "    public CleanTrack(string title) => Title = title;\n"
            "}\n",
        )
        self._write(
            "AudioEffector/Presentation/ViewModels/CleanViewModel.cs",
            "using AudioEffector.Application.ApplicationServices;\n"
            "using AudioEffector.Domain.Entities;\n"
            "namespace AudioEffector.Presentation.ViewModels;\n"
            "public sealed class CleanViewModel { }\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertTrue(report["passed"])
        self.assertEqual(report["total_violations"], 0)
        self.assertEqual(report["blocking_count"], 0)
        self.assertEqual(report["scanned_file_count"], 2)

    def test_コメントと文字列リテラル内の禁止語は誤検知しないこと(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Domain/Entities/CommentOnly.cs",
            "// INotifyPropertyChanged ObservableCollection System.Windows\n"
            "/* System.Text.Json [JsonIgnore] SchemaVersion\n"
            "   AudioEffector.Infrastructure TagLib */\n"
            "namespace AudioEffector.Domain.Entities;\n"
            "public sealed class CommentOnly\n"
            "{\n"
            '    public const string Note1 = "INotifyPropertyChanged System.Text.Json";\n'
            '    public const string Note2 = @"AudioEffector.Application TagLib";\n'
            "}\n",
        )
        self._write(
            "AudioEffector/Presentation/ViewModels/CommentOnlyViewModel.cs",
            "// using AudioEffector.Infrastructure;\n"
            'public sealed class CommentOnlyViewModel { public string S = "TagLib.File new JsonTrackRepository()"; }\n',
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertTrue(report["passed"], msg=report)
        self.assertEqual(report["total_violations"], 0)

    def test_Domain層のUI依存をすべて検知できること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Domain/Entities/UiLeak.cs",
            "using System.Collections.ObjectModel;\n"
            "using System.ComponentModel;\n"
            "using System.Windows.Media;\n"
            "public class UiLeak : INotifyPropertyChanged\n"
            "{\n"
            "    public ObservableCollection<string> Items { get; } = new();\n"
            "}\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertFalse(report["passed"])
        self.assertEqual(report["blocking_count"], 3)
        rule_ids = {v["rule_id"] for v in report["blocking_violations"]}
        self.assertEqual(rule_ids, {"DOMAIN_UI_DEPENDENCY"})
        patterns = {p for v in report["blocking_violations"] for p in v["patterns"]}
        self.assertEqual(patterns, {"System.Windows", "INotifyPropertyChanged", "ObservableCollection"})

    def test_Domain層のシリアライズ依存をすべて検知できること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Domain/Entities/SerializationLeak.cs",
            "using System.Text.Json.Serialization;\n"
            "public class SerializationLeak\n"
            "{\n"
            "    public int SchemaVersion { get; set; } = 1;\n"
            "    [JsonIgnore]\n"
            "    public string Temp { get; set; } = string.Empty;\n"
            "}\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertFalse(report["passed"])
        self.assertEqual(report["blocking_count"], 3)
        rule_ids = {v["rule_id"] for v in report["blocking_violations"]}
        self.assertEqual(rule_ids, {"DOMAIN_SERIALIZATION_DEPENDENCY"})
        patterns = {p for v in report["blocking_violations"] for p in v["patterns"]}
        self.assertEqual(patterns, {"System.Text.Json", "SchemaVersion", "JsonIgnore"})

    def test_Domain層の外部レイヤー依存をすべて検知できること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Domain/Services/ExternalLeak.cs",
            "using AudioEffector.Application.Common;\n"
            "using AudioEffector.Infrastructure.Library;\n"
            "public class ExternalLeak\n"
            "{\n"
            "    public void Read(string p) { using var f = TagLib.File.Create(p); }\n"
            "}\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertFalse(report["passed"])
        self.assertEqual(report["blocking_count"], 3)
        rule_ids = {v["rule_id"] for v in report["blocking_violations"]}
        self.assertEqual(rule_ids, {"DOMAIN_EXTERNAL_LAYER_DEPENDENCY"})
        patterns = {p for v in report["blocking_violations"] for p in v["patterns"]}
        self.assertEqual(patterns, {"AudioEffector.Application", "AudioEffector.Infrastructure", "TagLib"})

    def test_Presentation層のInfrastructure直接依存をすべて検知できること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector/Presentation/ViewModels/LeakyViewModel.cs",
            "using AudioEffector.Infrastructure.Repository;\n"
            "public class LeakyViewModel\n"
            "{\n"
            "    public void Load(string p)\n"
            "    {\n"
            "        var repo = new JsonTrackRepository();\n"
            "        using var f = TagLib.File.Create(p);\n"
            "    }\n"
            "}\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertFalse(report["passed"])
        self.assertEqual(report["blocking_count"], 3)
        rule_ids = {v["rule_id"] for v in report["blocking_violations"]}
        self.assertEqual(rule_ids, {"PRESENTATION_INFRASTRUCTURE_DEPENDENCY"})
        patterns = {p for v in report["blocking_violations"] for p in v["patterns"]}
        self.assertEqual(patterns, {"using AudioEffector.Infrastructure", "new Json*Repository", "TagLib."})

    def test_binとobj配下の生成ファイルは対象外であること(self) -> None:
        # Arrange
        self._write("AudioEffector.Domain/obj/Debug/Generated.cs", "public class G : INotifyPropertyChanged { }\n")
        self._write("AudioEffector.Domain/bin/Debug/Generated.cs", "using System.Text.Json;\n")

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertTrue(report["passed"])
        self.assertEqual(report["scanned_file_count"], 0)

    def test_差分モードで既存違反の維持は許可し新規違反増加をブロックすること(self) -> None:
        # Arrange: base コミットに既存違反 1 件を持つリポジトリを作成
        self._init_git_repo()
        self._write(
            "AudioEffector.Domain/Entities/Legacy.cs",
            "public class Legacy : INotifyPropertyChanged\n"
            "{\n"
            "    public string Name { get; set; } = string.Empty;\n"
            "}\n",
        )
        _run_git(["add", "."], cwd=self.repo_dir)
        _run_git(["commit", "-m", "chore: initial"], cwd=self.repo_dir)
        _run_git(["checkout", "-b", "feat/test-diff"], cwd=self.repo_dir)

        # Act 1: 違反を増やさない編集 -> PASS
        self._write(
            "AudioEffector.Domain/Entities/Legacy.cs",
            "public class Legacy : INotifyPropertyChanged\n"
            "{\n"
            "    public string Name { get; set; } = string.Empty;\n"
            "    public int Count { get; set; }\n"
            "}\n",
        )
        res_pass = checker.run_check(repo_root=self.repo_dir, base_ref="develop", use_baseline=False)

        # Assert 1
        self.assertTrue(res_pass["passed"], msg=res_pass)
        self.assertEqual(res_pass["blocking_count"], 0)
        self.assertEqual(res_pass["total_violations"], 1)

        # Act 2: 既存ファイルに新規違反を追加 -> FAIL
        self._write(
            "AudioEffector.Domain/Entities/Legacy.cs",
            "public class Legacy : INotifyPropertyChanged\n"
            "{\n"
            "    public ObservableCollection<string> Tags { get; } = new();\n"
            "}\n",
        )
        res_fail = checker.run_check(repo_root=self.repo_dir, base_ref="develop", use_baseline=False)

        # Assert 2
        self.assertFalse(res_fail["passed"])
        self.assertEqual(res_fail["blocking_count"], 2)
        self.assertTrue(all("diff_increased(1->2)" in v["reason"] for v in res_fail["blocking_violations"]))

        # Act 3: 新規ファイルに違反を追加 -> FAIL
        self._write(
            "AudioEffector/Presentation/ViewModels/NewBadViewModel.cs",
            "using AudioEffector.Infrastructure.Library;\npublic class NewBadViewModel { }\n",
        )
        res_new_fail = checker.run_check(repo_root=self.repo_dir, base_ref="develop", use_baseline=False)
        self.assertFalse(res_new_fail["passed"])
        new_vm_violations = [
            v for v in res_new_fail["blocking_violations"]
            if v["file"] == "AudioEffector/Presentation/ViewModels/NewBadViewModel.cs"
        ]
        self.assertEqual(len(new_vm_violations), 1)
        self.assertIn("diff_increased(0->1)", new_vm_violations[0]["reason"])

    def test_ベースライン管理とラチェット通知および更新が正しく動作すること(self) -> None:
        # Arrange: 既存違反 2 件をベースラインとして記録
        self._write(
            "AudioEffector.Domain/Entities/Legacy.cs",
            "public class Legacy : INotifyPropertyChanged\n"
            "{\n"
            "    public ObservableCollection<string> Items { get; } = new();\n"
            "}\n",
        )
        bl_path = self.repo_dir / "tools" / "ddd_architecture_baseline.json"
        upd_res = _run_cli(["--repo-root", str(self.repo_dir), "--update-baseline", "--json"], cwd=self.repo_dir)
        self.assertEqual(upd_res.returncode, 0, msg=upd_res.stdout + upd_res.stderr)
        upd_data = json.loads(upd_res.stdout)
        self.assertTrue(upd_data["updated"])
        self.assertEqual(upd_data["total_violations"], 2)
        self.assertTrue(bl_path.is_file())

        # Act 1: ベースラインと同数 -> PASS・縮小候補 0 件
        chk_same = _run_cli(["--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(chk_same.returncode, 0, msg=chk_same.stdout + chk_same.stderr)
        same_data = json.loads(chk_same.stdout)
        self.assertTrue(same_data["passed"])
        self.assertEqual(len(same_data["ratchet_candidates"]), 0)

        # Act 2: 違反が 3 件に増加 -> FAIL (exit code 1)
        self._write(
            "AudioEffector.Domain/Entities/Legacy.cs",
            "using System.Windows;\n"
            "public class Legacy : INotifyPropertyChanged\n"
            "{\n"
            "    public ObservableCollection<string> Items { get; } = new();\n"
            "}\n",
        )
        chk_inc = _run_cli(["--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(chk_inc.returncode, 1)
        inc_data = json.loads(chk_inc.stdout)
        self.assertFalse(inc_data["passed"])
        self.assertEqual(inc_data["blocking_count"], 3)
        self.assertIn("baseline_exceeded(2->3)", inc_data["blocking_violations"][0]["reason"])

        # Act 3: 違反が 1 件に減少 -> PASS かつラチェット縮小候補を通知
        self._write(
            "AudioEffector.Domain/Entities/Legacy.cs",
            "public class Legacy : INotifyPropertyChanged { }\n",
        )
        chk_dec = _run_cli(["--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(chk_dec.returncode, 0, msg=chk_dec.stdout + chk_dec.stderr)
        dec_data = json.loads(chk_dec.stdout)
        self.assertTrue(dec_data["passed"])
        self.assertEqual(len(dec_data["ratchet_candidates"]), 1)
        self.assertEqual(dec_data["ratchet_candidates"][0]["baseline_count"], 2)
        self.assertEqual(dec_data["ratchet_candidates"][0]["current_count"], 1)
        self.assertEqual(dec_data["ratchet_candidates"][0]["reduced_by"], 1)
        self.assertGreaterEqual(len(dec_data["warnings"]), 1)

        # Act 4: --strict-all はベースラインがあっても失敗する
        chk_strict = _run_cli(["--repo-root", str(self.repo_dir), "--strict-all", "--json"], cwd=self.repo_dir)
        self.assertEqual(chk_strict.returncode, 1)
        strict_data = json.loads(chk_strict.stdout)
        self.assertFalse(strict_data["passed"])
        self.assertEqual(strict_data["mode"], "strict_all")

    def test_実リポジトリでベースライン内検証が合格すること(self) -> None:
        # Act: 実際の Audio Effector リポジトリで実行し、現行ベースライン内で合格することを確認
        res = _run_cli(["--repo-root", str(REPO_ROOT), "--json"], cwd=REPO_ROOT)

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertTrue(data["baseline_used"])
        self.assertEqual(data["blocking_count"], 0)


if __name__ == "__main__":
    unittest.main()
