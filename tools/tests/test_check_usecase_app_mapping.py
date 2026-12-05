#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_usecase_app_mapping.py の単体テスト。"""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
TOOLS_DIR = REPO_ROOT / "tools"
SCRIPT_PATH = TOOLS_DIR / "check_usecase_app_mapping.py"

if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_usecase_app_mapping as checker  # noqa: E402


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


class CheckUseCaseAppMappingTests(unittest.TestCase):
    """ユースケース仕様書 ⇔ アプリケーション層対応チェッカーの単体テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_uc_map_test_")
        self.repo_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write(self, rel_path: str, content: str) -> Path:
        full = self.repo_dir / rel_path
        full.parent.mkdir(parents=True, exist_ok=True)
        full.write_text(content, encoding="utf-8")
        return full

    def test_正常な1対1対応およびUI完結表記が合格すること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Application/ApplicationServices/SampleApplicationService.cs",
            "namespace AudioEffector.Application.ApplicationServices;\n"
            "public sealed class SampleApplicationService\n"
            "{\n"
            "    public SampleApplicationService() { }\n"
            "    public Task PlayAsync(string id) => Task.CompletedTask;\n"
            "    public void Stop() { }\n"
            "    public void Dispose() { }\n"
            "    private void InternalHelper() { }\n"
            "    private sealed class NestedDto\n"
            "    {\n"
            "        public string ToEntity() => \"\";\n"
            "    }\n"
            "}\n",
        )
        self._write(
            "設計/ユースケース/01_サンプル.md",
            "# サンプルユースケース\n\n"
            "| 操作 | 対応API |\n"
            "| :--- | :--- |\n"
            "| 再生する | `SampleApplicationService.PlayAsync` |\n"
            "| 停止する | `SampleApplicationService.Stop()` |\n"
            "| 画面を閉じる | UI 完結（プレゼンテーション層のみ） |\n"
            "```csharp\n"
            "// フェンスコードブロック内の `SampleApplicationService.NotCheckedInFence` は無視する\n"
            "```\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertTrue(report["passed"], msg=report)
        self.assertEqual(report["total_public_methods"], 2)
        self.assertEqual(report["documented_public_methods"], 2)
        self.assertEqual(report["stale_spec_reference_count"], 0)
        self.assertEqual(report["undocumented_method_count"], 0)
        self.assertEqual(report["blocking_count"], 0)

    def test_ジェネリック制約や値タプル戻り値やキーワード引数を持つメソッドを正しく抽出しネスト型は除外すること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Application/ApplicationServices/AdvancedApplicationService.cs",
            "namespace AudioEffector.Application.ApplicationServices;\n"
            "public sealed class AdvancedApplicationService\n"
            "{\n"
            "    public AdvancedApplicationService(string seed) { }\n"
            "    public (int A, int B) TupleProperty { get; }\n"
            "    public T Load<T>(string key) where T : class => default!;\n"
            "    public T? Parse<T>(string key) where T : struct => null;\n"
            "    public void Apply(object @record) { }\n"
            "    public (bool Ok, string Msg) Evaluate(string input) => (true, input);\n"
            "    public (bool Ok, string Msg)? TryEvaluate(string input) => null;\n"
            "    public readonly record struct InternalRow(int Id)\n"
            "    {\n"
            "        public string Format() => Id.ToString();\n"
            "    }\n"
            "}\n",
        )
        self._write(
            "AudioEffector.Application/ApplicationServices/IAdvancedService.cs",
            "namespace AudioEffector.Application.ApplicationServices;\n"
            "public interface IAdvancedService\n"
            "{\n"
            "    (bool Ok, string Msg) Check(string key);\n"
            "    T Resolve<T>(string key) where T : class;\n"
            "}\n",
        )
        self._write(
            "設計/ユースケース/01_高度API.md",
            "# 高度 API\n\n"
            "- `AdvancedApplicationService.Load`\n"
            "- `AdvancedApplicationService.Parse`\n"
            "- `AdvancedApplicationService.Apply`\n"
            "- `AdvancedApplicationService.Evaluate`\n"
            "- `AdvancedApplicationService.TryEvaluate`\n"
            "- `IAdvancedService.Check`\n"
            "- `IAdvancedService.Resolve`\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, strict_all=True)

        # Assert
        self.assertTrue(report["passed"], msg=report)
        self.assertEqual(report["total_public_methods"], 5)
        self.assertEqual(report["documented_public_methods"], 5)
        self.assertEqual(report["stale_spec_reference_count"], 0)
        self.assertEqual(report["undocumented_method_count"], 0)
        self.assertEqual(report["blocking_count"], 0)

    def test_仕様書に存在しないメソッドやサービス名が記載されている場合に即エラーとなること(self) -> None:
        # Arrange
        self._write(
            "AudioEffector.Application/ApplicationServices/AudioApplicationService.cs",
            "namespace AudioEffector.Application.ApplicationServices\n"
            "{\n"
            "    public sealed class AudioApplicationService\n"
            "    {\n"
            "        public void PlayTrack() { }\n"
            "    }\n"
            "}\n",
        )
        self._write(
            "設計/ユースケース/01_楽曲再生.md",
            "# 再生\n\n"
            "- 実在: `AudioApplicationService.PlayTrack`\n"
            "- 削除済みメソッド: `AudioApplicationService.LegacyRemovedMethod`\n"
            "- 存在しないサービス: `GhostApplicationService.DoSomething`\n",
        )

        # Act
        report = checker.run_check(repo_root=self.repo_dir, use_baseline=False)

        # Assert
        self.assertFalse(report["passed"])
        self.assertEqual(report["stale_spec_reference_count"], 2)
        self.assertEqual(report["undocumented_method_count"], 0)
        self.assertEqual(report["blocking_count"], 2)
        stale_targets = {(x["service"], x["method"]) for x in report["stale_spec_references"]}
        self.assertEqual(
            stale_targets,
            {
                ("AudioApplicationService", "LegacyRemovedMethod"),
                ("GhostApplicationService", "DoSomething"),
            },
        )

    def test_ベースラインによる新規未記載ブロックとラチェット縮小候補およびstrict_all動作(self) -> None:
        # Arrange: 既存未記載メソッド LegacyMethod を持つ状態でベースラインを作成
        self._write(
            "AudioEffector.Application/ApplicationServices/LibraryApplicationService.cs",
            "namespace AudioEffector.Application.ApplicationServices;\n"
            "public sealed class LibraryApplicationService\n"
            "{\n"
            "    public void DocumentedMethod() { }\n"
            "    public void LegacyMethod() { }\n"
            "}\n",
        )
        self._write(
            "設計/ユースケース/02_ライブラリ.md",
            "# ライブラリ\n\n- 実行: `LibraryApplicationService.DocumentedMethod`\n",
        )

        upd_res = _run_cli(["--repo-root", str(self.repo_dir), "--update-baseline", "--json"], cwd=self.repo_dir)
        self.assertEqual(upd_res.returncode, 0, msg=upd_res.stdout + upd_res.stderr)
        upd_data = json.loads(upd_res.stdout)
        self.assertEqual(upd_data["total_undocumented"], 1)

        # Act 1: ベースライン通り -> PASS
        ok_res = _run_cli(["--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(ok_res.returncode, 0, msg=ok_res.stdout + ok_res.stderr)
        ok_data = json.loads(ok_res.stdout)
        self.assertTrue(ok_data["passed"])
        self.assertTrue(ok_data["baseline_used"])
        self.assertEqual(ok_data["baseline_total"], 1)
        self.assertEqual(len(ok_data["ratchet_candidates"]), 0)

        # Act 2: --strict-all はベースラインがあっても失敗する
        strict_res = _run_cli(["--repo-root", str(self.repo_dir), "--strict-all", "--json"], cwd=self.repo_dir)
        self.assertEqual(strict_res.returncode, 1)
        strict_data = json.loads(strict_res.stdout)
        self.assertFalse(strict_data["passed"])
        self.assertEqual(strict_data["blocking_count"], 1)

        # Act 3: 新規未記載メソッドを追加 -> ベースライン外なので FAIL
        self._write(
            "AudioEffector.Application/ApplicationServices/LibraryApplicationService.cs",
            "namespace AudioEffector.Application.ApplicationServices;\n"
            "public sealed class LibraryApplicationService\n"
            "{\n"
            "    public void DocumentedMethod() { }\n"
            "    public void LegacyMethod() { }\n"
            "    public void NewUndocumentedMethod() { }\n"
            "}\n",
        )
        new_res = _run_cli(["--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(new_res.returncode, 1)
        new_data = json.loads(new_res.stdout)
        self.assertFalse(new_data["passed"])
        self.assertEqual(new_data["blocking_count"], 1)
        self.assertEqual(new_data["blocking_issues"][0]["method"], "NewUndocumentedMethod")
        self.assertEqual(new_data["blocking_issues"][0]["blocking_reason"], "not_in_baseline")

        # Act 4: LegacyMethod と NewUndocumentedMethod を仕様書へ記載 -> PASS かつラチェット縮小候補 1 件
        self._write(
            "設計/ユースケース/02_ライブラリ.md",
            "# ライブラリ\n\n"
            "- `LibraryApplicationService.DocumentedMethod`\n"
            "- `LibraryApplicationService.LegacyMethod`\n"
            "- `LibraryApplicationService.NewUndocumentedMethod`\n",
        )
        dec_res = _run_cli(["--repo-root", str(self.repo_dir), "--json"], cwd=self.repo_dir)
        self.assertEqual(dec_res.returncode, 0, msg=dec_res.stdout + dec_res.stderr)
        dec_data = json.loads(dec_res.stdout)
        self.assertTrue(dec_data["passed"])
        self.assertEqual(dec_data["ratchet_candidates"], [{"service": "LibraryApplicationService", "method": "LegacyMethod"}])
        self.assertGreaterEqual(len(dec_data["warnings"]), 1)

    def test_破損ベースラインJSONや重複エントリを安全にエラー報告すること(self) -> None:
        # Case 1: 破損 JSON
        broken = self._write("tools/usecase_app_mapping_baseline.json", "{ invalid json")
        rep = checker.run_check(repo_root=self.repo_dir, baseline_path=broken)
        self.assertFalse(rep["passed"])
        self.assertNotEqual(rep["error_message"], "")

        # Case 2: 重複エントリ
        dup = self._write(
            "tools/dup_baseline.json",
            json.dumps(
                {
                    "entries": [
                        {"service": "AudioApplicationService", "method": "PlayTrack"},
                        {"service": "AudioApplicationService", "method": "PlayTrack"},
                    ]
                }
            ),
        )
        entries, err = checker.load_baseline(dup)
        self.assertIsNone(entries)
        self.assertIsNotNone(err)

    def test_実リポジトリでベースライン内検証が合格し陳腐化参照が0件であること(self) -> None:
        # Act
        res = _run_cli(["--repo-root", str(REPO_ROOT), "--json"], cwd=REPO_ROOT)

        # Assert
        self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertTrue(data["baseline_used"])
        self.assertEqual(data["stale_spec_reference_count"], 0)
        self.assertEqual(data["blocking_count"], 0)
        self.assertGreater(data["total_public_methods"], 0)


if __name__ == "__main__":
    unittest.main()
