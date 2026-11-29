#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_equivalence.py の単体テスト。"""

from __future__ import annotations

import sys
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
TOOLS_DIR = REPO_ROOT / "tools"

if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import check_equivalence as sut  # noqa: E402


def _write_text(path: Path, content: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(content, encoding="utf-8")
    return path


class CSharpParserRecordTests(unittest.TestCase):
    """CSharpParser の record プライマリコンストラクタ解析テスト。"""

    def test_sealed_recordのプライマリコンストラクタからプロパティが抽出されること(self) -> None:
        # Arrange
        source = """
namespace AudioEffector.Domain.Entities;

public sealed record TransferFailedItem(string Title, string Reason, int RetryCount);
"""
        with tempfile.TemporaryDirectory() as tmp:
            cs_path = _write_text(Path(tmp) / "TransferFailedItem.cs", source)

            # Act
            classes = sut.CSharpParser.parse_file(cs_path)

        # Assert
        self.assertEqual(len(classes), 1)
        rec = classes[0]
        self.assertEqual(rec.name, "TransferFailedItem")
        self.assertEqual(rec.namespace, "AudioEffector.Domain.Entities")
        self.assertIn("Title", rec.members)
        self.assertEqual(rec.members["Title"].data_type, "string")
        self.assertIn("Reason", rec.members)
        self.assertEqual(rec.members["Reason"].data_type, "string")
        self.assertIn("RetryCount", rec.members)
        self.assertEqual(rec.members["RetryCount"].data_type, "int")

    def test_readonly_record_structおよびabstract_recordが抽出されること(self) -> None:
        # Arrange
        source = """
namespace AudioEffector.Application.Common;

public readonly record struct FftComplex(float X, float Y);
public abstract record BaseTransferRecord(string Id);
"""
        with tempfile.TemporaryDirectory() as tmp:
            cs_path = _write_text(Path(tmp) / "Records.cs", source)

            # Act
            classes = sut.CSharpParser.parse_file(cs_path)

        # Assert
        by_name = {c.name: c for c in classes}
        self.assertIn("FftComplex", by_name)
        self.assertEqual(set(by_name["FftComplex"].members.keys()), {"X", "Y"})
        self.assertEqual(by_name["FftComplex"].members["X"].data_type, "float")

        self.assertIn("BaseTransferRecord", by_name)
        self.assertEqual(set(by_name["BaseTransferRecord"].members.keys()), {"Id"})
        self.assertEqual(by_name["BaseTransferRecord"].members["Id"].data_type, "string")

    def test_デフォルト値付きプライマリコンストラクタでプロパティ名と型が誤抽出されないこと(self) -> None:
        # Arrange
        source = """
namespace AudioEffector.Domain.Entities;

public sealed record TransferFailedItem(
    string TrackTitle,
    string OperationLabel = "転送",
    int Count = 0,
    string Note = "a, b (c)",
    bool IsRetryable = true
);
"""
        with tempfile.TemporaryDirectory() as tmp:
            cs_path = _write_text(Path(tmp) / "TransferFailedItem.cs", source)

            # Act
            classes = sut.CSharpParser.parse_file(cs_path)

        # Assert
        self.assertEqual(len(classes), 1)
        members = classes[0].members
        self.assertEqual(
            set(members.keys()),
            {"TrackTitle", "OperationLabel", "Count", "Note", "IsRetryable"},
        )
        self.assertEqual(members["TrackTitle"].data_type, "string")
        self.assertEqual(members["OperationLabel"].data_type, "string")
        self.assertEqual(members["Count"].data_type, "int")
        self.assertEqual(members["Note"].data_type, "string")
        self.assertEqual(members["IsRetryable"].data_type, "bool")

    def test_複数行かつネストジェネリクスとタプル型を含むrecordが正しく抽出されること(self) -> None:
        # Arrange
        source = """
namespace AudioEffector.Application.Models;

public sealed record ComplexTransferItem(
    IReadOnlyList<(string A, string B)> Items,
    Dictionary<string, List<int>>? Metadata = null,
    string Summary = "ok"
) : BaseItem(Summary)
{
    public bool HasItems => Items.Count > 0;
}
"""
        with tempfile.TemporaryDirectory() as tmp:
            cs_path = _write_text(Path(tmp) / "ComplexTransferItem.cs", source)

            # Act
            classes = sut.CSharpParser.parse_file(cs_path)

        # Assert
        self.assertEqual(len(classes), 1)
        rec = classes[0]
        self.assertEqual(rec.base_classes, ["BaseItem"])
        self.assertEqual(
            set(rec.members.keys()),
            {"Items", "Metadata", "Summary", "HasItems"},
        )
        self.assertEqual(rec.members["Items"].data_type, "IReadOnlyList<(string A, string B)>")
        self.assertEqual(rec.members["Metadata"].data_type, "Dictionary<string, List<int>>?")
        self.assertEqual(rec.members["Summary"].data_type, "string")
        self.assertEqual(rec.members["HasItems"].data_type, "bool")

    def test_属性付きパラメータを含むrecordが正しく抽出されること(self) -> None:
        # Arrange
        source = """
namespace AudioEffector.Infrastructure.Dto;

public sealed record TaggedRecord(
    [property: JsonPropertyName("user_name")] string Name,
    [Required, MaxLength(50)] string DisplayLabel = "既定"
);
"""
        with tempfile.TemporaryDirectory() as tmp:
            cs_path = _write_text(Path(tmp) / "TaggedRecord.cs", source)

            # Act
            classes = sut.CSharpParser.parse_file(cs_path)

        # Assert
        self.assertEqual(len(classes), 1)
        members = classes[0].members
        self.assertEqual(set(members.keys()), {"Name", "DisplayLabel"})
        self.assertEqual(members["Name"].data_type, "string")
        self.assertEqual(members["DisplayLabel"].data_type, "string")

    def test_セミコロン終端のrecordが後続型のメンバーを誤取り込みしないこと(self) -> None:
        # Arrange
        source = """
namespace AudioEffector.Domain.Entities;

public sealed record FirstItem(string FirstName);

public sealed record SecondItem(int SecondCount)
{
    public string OnlyInSecond { get; init; } = "";
}
"""
        with tempfile.TemporaryDirectory() as tmp:
            cs_path = _write_text(Path(tmp) / "TwoRecords.cs", source)

            # Act
            classes = sut.CSharpParser.parse_file(cs_path)

        # Assert
        by_name = {c.name: c for c in classes}
        self.assertEqual(set(by_name["FirstItem"].members.keys()), {"FirstName"})
        self.assertNotIn("OnlyInSecond", by_name["FirstItem"].members)
        self.assertEqual(set(by_name["SecondItem"].members.keys()), {"SecondCount", "OnlyInSecond"})

    def test_ジェネリックrecordとwhere制約が正しく解析されること(self) -> None:
        # Arrange
        source = """
namespace AudioEffector.Application.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount = 0) where T : class;
"""
        with tempfile.TemporaryDirectory() as tmp:
            cs_path = _write_text(Path(tmp) / "PagedResult.cs", source)

            # Act
            classes = sut.CSharpParser.parse_file(cs_path)

        # Assert
        self.assertEqual(len(classes), 1)
        rec = classes[0]
        self.assertEqual(rec.name, "PagedResult")
        self.assertEqual(rec.base_classes, [])
        self.assertEqual(set(rec.members.keys()), {"Items", "TotalCount"})
        self.assertEqual(rec.members["Items"].data_type, "IReadOnlyList<T>")
        self.assertEqual(rec.members["TotalCount"].data_type, "int")


class XamlParserRootInfoTests(unittest.TestCase):
    """XamlParser.parse_root_info のルート要素・x:Class 判定テスト。"""

    def test_WindowとUserControlのルート要素とxClassが抽出されること(self) -> None:
        # Arrange
        cases = [
            (
                '<!-- header -->\n<Window x:Class="AudioEffector.Presentation.Views.DeviceManagerDialog" Title="Test"></Window>',
                ("Window", "DeviceManagerDialog"),
            ),
            (
                '<?xml version="1.0" encoding="utf-8"?>\n<UserControl x:Class="AudioEffector.Presentation.Views.AlbumDetailView"></UserControl>',
                ("UserControl", "AlbumDetailView"),
            ),
            (
                '<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"></ResourceDictionary>',
                ("ResourceDictionary", ""),
            ),
        ]

        # Act & Assert
        for xaml, expected in cases:
            with self.subTest(expected=expected):
                self.assertEqual(sut.XamlParser.parse_root_info(xaml), expected)


class EquivalenceAuditorModalWindowScopeTests(unittest.TestCase):
    """EquivalenceAuditor の XAML バインディング検証およびモーダル Window スコープ判定テスト。"""

    def _create_base_workspace(self, root: Path) -> None:
        _write_text(
            root / "AudioEffector" / "Presentation" / "ViewModels" / "MainViewModel.cs",
            """
namespace AudioEffector.Presentation.ViewModels;

public class MainViewModel
{
    public bool IsSelectionMode { get; set; }
    public ICommand PlayTrackCommand { get; }
    public ICommand PlayFromQueueCommand { get; }
}
""",
        )

    def test_sealed_recordプロパティへのXAMLバインディングが未解決WARNにならないこと(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._create_base_workspace(root)
            _write_text(
                root / "AudioEffector.Domain" / "Entities" / "TransferFailedItem.cs",
                """
namespace AudioEffector.Domain.Entities;

public sealed record TransferFailedItem(
    string TrackTitle,
    string OperationLabel = "転送",
    IReadOnlyList<(string Key, string Value)>? Metadata = null
);
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "TransferResultDialog.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.TransferResultDialog">
    <StackPanel>
        <TextBlock Text="{Binding TrackTitle}" />
        <TextBlock Text="{Binding OperationLabel}" />
        <ItemsControl ItemsSource="{Binding Metadata}" />
    </StackPanel>
</Window>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_xaml_bindings()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(warns, [], msg=warns)
        self.assertTrue(any(r.status == "PASS" for r in results))

    def test_MainWindowのAncestorType_WindowでMainViewModelに存在しないプロパティがWARN検知されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._create_base_workspace(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "MainWindow.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.MainWindow" x:Name="MainWindowRoot">
    <StackPanel>
        <Button Command="{Binding DataContext.PlayTrackCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
        <Button Command="{Binding DataContext.MissingMainCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
    </StackPanel>
</Window>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_xaml_bindings()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(len(warns), 1, msg=warns)
        self.assertEqual(warns[0].category, "XAML Binding Scope")
        self.assertIn("MainViewModel", warns[0].message)
        self.assertIn("MissingMainCommand", warns[0].message)

    def test_UserControlのAncestorType_WindowおよびMainWindowRootでMainViewModelに存在しないプロパティがWARN検知されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._create_base_workspace(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "LibraryView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.LibraryView">
    <StackPanel>
        <CheckBox IsChecked="{Binding DataContext.IsSelectionMode, RelativeSource={RelativeSource AncestorType=Window}}" />
        <Button Command="{Binding DataContext.UnknownViaAncestor, RelativeSource={RelativeSource AncestorType=Window}}" />
        <Button Command="{Binding DataContext.UnknownViaElementName, ElementName=MainWindowRoot}" />
    </StackPanel>
</UserControl>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_xaml_bindings()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(len(warns), 2, msg=warns)
        messages = "\n".join(w.message for w in warns)
        self.assertIn("UnknownViaAncestor", messages)
        self.assertIn("UnknownViaElementName", messages)
        self.assertTrue(all("MainViewModel" in w.message for w in warns))

    def test_独立モーダルWindowのAncestorType_Windowが対応ViewModelのコマンドを誤検知せず未定義プロパティはWARN検知すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._create_base_workspace(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "ViewModels" / "DeviceManagerViewModel.cs",
                """
namespace AudioEffector.Presentation.ViewModels;

public class DeviceManagerViewModel
{
    public ICommand DeleteAlbumCommand { get; }
    public ICommand DeleteTrackCommand { get; }
}
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "DeviceManagerDialog.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.DeviceManagerDialog">
    <StackPanel>
        <Button Command="{Binding DataContext.DeleteAlbumCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
        <Button Command="{Binding DataContext.DeleteTrackCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
    </StackPanel>
</Window>
""",
            )

            # Act (正常ケース: 誤検知なし)
            auditor_ok = sut.EquivalenceAuditor(root)
            results_ok = auditor_ok.verify_xaml_bindings()

            # Arrange (異常ケース: 実在しないプロパティを追加)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "DeviceManagerDialog.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.DeviceManagerDialog">
    <StackPanel>
        <Button Command="{Binding DataContext.DeleteAlbumCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
        <Button Command="{Binding DataContext.NonExistentDialogCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
    </StackPanel>
</Window>
""",
            )

            # Act (異常ケース)
            auditor_ng = sut.EquivalenceAuditor(root)
            results_ng = auditor_ng.verify_xaml_bindings()

        # Assert
        self.assertEqual([r for r in results_ok if r.status == "WARN"], [], msg=results_ok)

        warns_ng = [r for r in results_ng if r.status == "WARN"]
        self.assertEqual(len(warns_ng), 1, msg=warns_ng)
        self.assertEqual(warns_ng[0].category, "XAML Binding Scope")
        self.assertIn("DeviceManagerViewModel", warns_ng[0].message)
        self.assertIn("NonExistentDialogCommand", warns_ng[0].message)

    def test_命名規約によるモーダルWindowのViewModel推論と2段階プロパティチェーン検証が機能すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._create_base_workspace(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "ViewModels" / "CustomExportViewModel.cs",
                """
namespace AudioEffector.Presentation.ViewModels;

public sealed record ExportOptionsRecord(string Format = "FLAC");

public class CustomExportViewModel
{
    public ExportOptionsRecord ExportOptions { get; }
}
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "CustomExportDialog.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.CustomExportDialog">
    <StackPanel>
        <TextBlock Text="{Binding DataContext.ExportOptions.Format, RelativeSource={RelativeSource AncestorType=Window}}" />
        <TextBlock Text="{Binding DataContext.ExportOptions.MissingNestedProp, RelativeSource={RelativeSource AncestorType=Window}}" />
    </StackPanel>
</Window>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_xaml_bindings()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(len(warns), 1, msg=warns)
        self.assertEqual(warns[0].category, "XAML Binding Scope")
        self.assertIn("ExportOptionsRecord", warns[0].message)
        self.assertIn("MissingNestedProp", warns[0].message)

    def test_ViewModel未特定のモーダルWindowでは既知ViewModelメンバーを許容しつつ未定義プロパティはWARN検知すること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._create_base_workspace(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "ViewModels" / "SpecialDialogViewModel.cs",
                """
namespace AudioEffector.Presentation.ViewModels;

public class SpecialDialogViewModel
{
    public ICommand ConfirmTransferCommand { get; }
}
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "AdHocModalDialog.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.AdHocModalDialog">
    <StackPanel>
        <Button Command="{Binding DataContext.ConfirmTransferCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
        <Button Command="{Binding DataContext.CompletelyUnknownCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
    </StackPanel>
</Window>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_xaml_bindings()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(len(warns), 1, msg=warns)
        self.assertEqual(warns[0].category, "XAML Binding Scope")
        self.assertIn("CompletelyUnknownCommand", warns[0].message)

    def test_MiniPlayerWindowなどMainViewModelにマッピングされた独立WindowはMainViewModelで厳格検証されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._create_base_workspace(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "ViewModels" / "DeviceManagerViewModel.cs",
                """
namespace AudioEffector.Presentation.ViewModels;

public class DeviceManagerViewModel
{
    public ICommand DeleteAlbumCommand { get; }
}
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "MiniPlayerWindow.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.MiniPlayerWindow">
    <StackPanel>
        <Button Command="{Binding DataContext.PlayFromQueueCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
        <Button Command="{Binding DataContext.DeleteAlbumCommand, RelativeSource={RelativeSource AncestorType=Window}}" />
    </StackPanel>
</Window>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_xaml_bindings()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(len(warns), 1, msg=warns)
        self.assertIn("MainViewModel", warns[0].message)
        self.assertIn("DeleteAlbumCommand", warns[0].message)


if __name__ == "__main__":
    unittest.main()
