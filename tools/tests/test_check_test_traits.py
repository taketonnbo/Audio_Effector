#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_test_traits.py の単体テスト。"""

from __future__ import annotations

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

TOOLS_DIR = Path(__file__).resolve().parent.parent
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_test_traits as ctt  # noqa: E402


class CheckTestTraitsUnitTests(unittest.TestCase):
    """C# テストクラスの Category Trait 解析・検証テスト。"""

    def test_valid_class_level_unit_and_integration(self) -> None:
        source = """
namespace AudioEffector.Domain.Tests.Entities;

[Trait("Category", "Unit")]
public sealed class TrackTests
{
    [Fact]
    public void サンプル_正常系_期待値()
    {
    }

    [Theory]
    [InlineData(1)]
    public void サンプル_理論_期待値(int x)
    {
    }
}

[Trait("Category", "Integration")]
public class PersistenceTests
{
    [Fact(DisplayName = "結合")]
    public void 結合テスト_正常系_保存できる()
    {
    }
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Entities/TrackTests.cs", source)
        self.assertEqual(violations, [])
        self.assertEqual(stats["test_classes"], 2)
        self.assertEqual(stats["unit_classes"], 1)
        self.assertEqual(stats["integration_classes"], 1)
        self.assertEqual(stats["test_methods"], 3)

    def test_missing_class_and_method_trait_reports_violation(self) -> None:
        source = """
namespace AudioEffector.Domain.Tests.Entities;

public class MissingTraitTests
{
    [Fact]
    public void テスト1() { }
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Entities/MissingTraitTests.cs", source)
        self.assertEqual(stats["test_classes"], 1)
        self.assertEqual(len(violations), 1)
        self.assertEqual(violations[0].code, "missing_category")
        self.assertEqual(violations[0].class_name, "MissingTraitTests")

    def test_method_level_mixed_class_valid_when_all_methods_tagged(self) -> None:
        source = """
namespace AudioEffector.Tests.Presentation.ViewModels;

public class MixedTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void 単体ケース() { }

    [Theory]
    [InlineData(1)]
    [Trait("Category", "Integration")]
    public void 結合ケース(int v) { }
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Tests/Presentation/ViewModels/MixedTests.cs", source)
        self.assertEqual(violations, [])
        self.assertEqual(stats["method_level_classes"], 1)
        self.assertEqual(stats["test_methods"], 2)

    def test_method_level_mixed_class_missing_one_method_reports_violation(self) -> None:
        source = """
namespace AudioEffector.Tests.Presentation.ViewModels;

public class PartialMixedTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void 単体ケース() { }

    [Fact]
    public void 未付与ケース() { }
}
"""
        _, violations = ctt.validate_test_file("AudioEffector.Tests/Presentation/ViewModels/PartialMixedTests.cs", source)
        self.assertEqual(len(violations), 1)
        self.assertEqual(violations[0].code, "missing_category")
        self.assertEqual(violations[0].method_name, "未付与ケース")

    def test_invalid_category_value_reports_violation(self) -> None:
        source = """
namespace AudioEffector.Domain.Tests.Entities;

[Trait("Category", "E2E")]
public class InvalidCategoryTests
{
    [Fact]
    public void テスト1() { }
}
"""
        _, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Entities/InvalidCategoryTests.cs", source)
        self.assertEqual(len(violations), 1)
        self.assertEqual(violations[0].code, "invalid_category")

    def test_duplicate_category_on_class_and_method_reports_violation(self) -> None:
        source = """
namespace AudioEffector.Domain.Tests.Entities;

[Trait("Category", "Unit")]
public class DuplicateTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void 重複ケース() { }
}
"""
        _, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Entities/DuplicateTests.cs", source)
        self.assertEqual(len(violations), 1)
        self.assertEqual(violations[0].code, "duplicate_category")
        self.assertEqual(violations[0].method_name, "重複ケース")

    def test_helper_class_without_facts_is_ignored(self) -> None:
        source = """
namespace AudioEffector.Tests.Presentation.Helpers;

public static class WpfStaTestHelper
{
    public static void Run(Action action) => action();
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Tests/Presentation/Helpers/WpfStaTestHelper.cs", source)
        self.assertEqual(violations, [])
        self.assertEqual(stats["test_classes"], 0)

    def test_comments_and_strings_do_not_cause_false_positives(self) -> None:
        source = '''
namespace AudioEffector.Domain.Tests.Entities;

// [Trait("Category", "Invalid")]
/*
[Fact]
public class CommentedOutTests { }
*/
[Trait("Category", "Unit")]
public class CommentSafeTests
{
    private const string Dummy = """
        // [Fact]
        [Trait("Category", "Bad")]
        """;

    [Fact]
    public void 文字列含有テスト()
    {
        var text = "// [Trait(\\"Category\\", \\"Wrong\\")]";
        Assert.NotNull(text);
    }
}
'''
        stats, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Entities/CommentSafeTests.cs", source)
        self.assertEqual(violations, [])
        self.assertEqual(stats["unit_classes"], 1)
        self.assertEqual(stats["test_methods"], 1)

    def test_block_namespace_and_nested_test_class(self) -> None:
        source = """
namespace AudioEffector.Application.Tests.Services
{
    public class OuterFixture
    {
        [Trait("Category", "Unit")]
        public class NestedTests
        {
            [Fact]
            public void ネストテスト() => Assert.True(true);
        }
    }
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Application.Tests/Services/OuterFixture.cs", source)
        self.assertEqual(violations, [])
        self.assertEqual(stats["test_classes"], 1)
        self.assertEqual(stats["unit_classes"], 1)
        self.assertEqual(stats["test_methods"], 1)

    def test_is_test_source_path_filters_correctly(self) -> None:
        self.assertTrue(ctt.is_test_source_path("AudioEffector.Domain.Tests/Entities/TrackTests.cs"))
        self.assertTrue(ctt.is_test_source_path("AudioEffector.Tests\\Presentation\\MainWindowTests.cs"))
        self.assertFalse(ctt.is_test_source_path("AudioEffector.Domain/Entities/Track.cs"))
        self.assertFalse(ctt.is_test_source_path("AudioEffector.Tests/obj/Debug/net10.0-windows/App.g.cs"))
        self.assertFalse(ctt.is_test_source_path("AudioEffector.Tests/bin/Debug/Foo.cs"))
        self.assertFalse(ctt.is_test_source_path("tools/check_test_traits.py"))

    def test_generic_where_class_constraint_is_not_misread_as_class_declaration(self) -> None:
        source = """
namespace AudioEffector.Domain.Tests.Services;

public class GenericConstraintTests
{
    [Theory]
    [InlineData("a")]
    public void ジェネリック制約テスト<T, U>(string x) where T : class where U : struct
    {
    }
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Services/GenericConstraintTests.cs", source)
        self.assertEqual(stats["test_classes"], 1)
        self.assertEqual(stats["test_methods"], 1)
        self.assertEqual(len(violations), 1)
        self.assertEqual(violations[0].code, "missing_category")
        self.assertEqual(violations[0].class_name, "GenericConstraintTests")

    def test_attribute_string_literal_mentioning_fact_or_trait_is_not_misdetected(self) -> None:
        source = """
namespace AudioEffector.Domain.Tests.Helpers;

public class HelperWithObsolete
{
    [Obsolete("Use Fact() or Trait(\\"Category\\", \\"Invalid\\") instead")]
    public void HelperMethod() { }
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Helpers/HelperWithObsolete.cs", source)
        self.assertEqual(stats["test_classes"], 0)
        self.assertEqual(violations, [])

    def test_mixed_valid_and_invalid_class_traits_does_not_increment_unit_count(self) -> None:
        source = """
namespace AudioEffector.Domain.Tests.Entities;

[Trait("Category", "Unit")]
[Trait("Category", "Bad")]
public class MixedValidInvalidClassTests
{
    [Fact]
    public void テスト1() { }
}
"""
        stats, violations = ctt.validate_test_file("AudioEffector.Domain.Tests/Entities/MixedValidInvalidClassTests.cs", source)
        self.assertEqual(stats["unit_classes"], 0)
        self.assertEqual(stats["integration_classes"], 0)
        codes = sorted(v.code for v in violations)
        self.assertEqual(codes, ["duplicate_category", "invalid_category"])


class CheckTestTraitsCliTests(unittest.TestCase):
    """CLI 実行（--all / --base / --files / --json）の結合テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="ae_trait_test_")
        self.repo = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _git(self, *args: str) -> None:
        res = subprocess.run(
            ["git", *args],
            cwd=str(self.repo),
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        if res.returncode != 0:
            raise AssertionError(f"git {args} failed: {res.stderr}")

    def test_cli_all_and_files_and_json_output(self) -> None:
        valid_file = self.repo / "AudioEffector.Domain.Tests" / "Entities" / "OkTests.cs"
        valid_file.parent.mkdir(parents=True, exist_ok=True)
        valid_file.write_text(
            '[Trait("Category", "Unit")]\npublic class OkTests { [Fact] public void T1() {} }\n',
            encoding="utf-8",
        )

        invalid_file = self.repo / "AudioEffector.Tests" / "Presentation" / "NgTests.cs"
        invalid_file.parent.mkdir(parents=True, exist_ok=True)
        invalid_file.write_text(
            "public class NgTests { [Fact] public void T1() {} }\n",
            encoding="utf-8",
        )

        # --files で valid のみ -> 終了コード 0
        res_ok = subprocess.run(
            [
                sys.executable,
                str(TOOLS_DIR / "check_test_traits.py"),
                "--repo-root",
                str(self.repo),
                "--files",
                "AudioEffector.Domain.Tests/Entities/OkTests.cs",
                "--json",
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        self.assertEqual(res_ok.returncode, 0, res_ok.stdout + res_ok.stderr)
        data_ok = json.loads(res_ok.stdout)
        self.assertTrue(data_ok["passed"])
        self.assertEqual(data_ok["summary"]["unit_classes"], 1)

        # --all -> invalid を検知して終了コード 1
        res_all = subprocess.run(
            [
                sys.executable,
                str(TOOLS_DIR / "check_test_traits.py"),
                "--repo-root",
                str(self.repo),
                "--all",
                "--json",
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        self.assertEqual(res_all.returncode, 1, res_all.stdout + res_all.stderr)
        data_all = json.loads(res_all.stdout)
        self.assertFalse(data_all["passed"])
        self.assertEqual(data_all["summary"]["violation_count"], 1)
        self.assertEqual(data_all["violations"][0]["code"], "missing_category")

    def test_cli_base_diff_mode_checks_only_changed_test_files(self) -> None:
        self._git("init", "-b", "develop")
        self._git("config", "user.email", "test@example.com")
        self._git("config", "user.name", "Test User")

        old_untagged = self.repo / "AudioEffector.Domain.Tests" / "OldTests.cs"
        old_untagged.parent.mkdir(parents=True, exist_ok=True)
        old_untagged.write_text("public class OldTests { [Fact] public void Old() {} }\n", encoding="utf-8")
        self._git("add", ".")
        self._git("commit", "-m", "chore: initial")

        # 新ブランチで新規テストを追加（Trait あり）
        self._git("checkout", "-b", "feat/new-test")
        new_tagged = self.repo / "AudioEffector.Domain.Tests" / "NewTests.cs"
        new_tagged.write_text(
            '[Trait("Category", "Unit")]\npublic class NewTests { [Fact] public void New1() {} }\n',
            encoding="utf-8",
        )

        res = subprocess.run(
            [
                sys.executable,
                str(TOOLS_DIR / "check_test_traits.py"),
                "--repo-root",
                str(self.repo),
                "--base",
                "develop",
                "--json",
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
        )
        self.assertEqual(res.returncode, 0, res.stdout + res.stderr)
        data = json.loads(res.stdout)
        self.assertTrue(data["passed"])
        self.assertEqual(data["mode"], "diff")
        self.assertEqual(data["summary"]["scanned_files"], 1)
        self.assertEqual(data["summary"]["unit_classes"], 1)


if __name__ == "__main__":
    unittest.main()
