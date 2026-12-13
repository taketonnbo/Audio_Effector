#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""tools/check_equivalence.py の単体テスト。"""

from __future__ import annotations

import json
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


class ViewModelMappingsAndMockupConsistencyTests(unittest.TestCase):
    """VIEW_MODEL_MAPPINGS と MockupRenderer/captures.json の現行コードベース整合テスト。"""

    def test_VIEW_MODEL_MAPPINGSからPlaylistTracksViewが削除されFavoritesViewが登録されていること(self) -> None:
        # Arrange
        mappings = sut.EquivalenceAuditor.VIEW_MODEL_MAPPINGS

        # Assert
        self.assertNotIn("PlaylistTracksView", mappings)
        self.assertEqual(mappings.get("FavoritesView"), "FavoritesViewModel")
        self.assertEqual(mappings.get("PlaylistSelectorView"), "PlaylistViewModel")
        self.assertEqual(mappings.get("AllSongsView"), "AllSongsViewModel")
        self.assertEqual(mappings.get("ArtistsView"), "ArtistsViewModel")
        self.assertEqual(mappings.get("RecentView"), "RecentViewModel")

    def test_VIEW_MODEL_MAPPINGSの全ViewとViewModelが実リポジトリに実在すること(self) -> None:
        # Arrange
        views_dir = REPO_ROOT / "AudioEffector" / "Presentation" / "Views"
        auditor = sut.EquivalenceAuditor(REPO_ROOT)

        # Act & Assert
        for view_name, vm_name in sut.EquivalenceAuditor.VIEW_MODEL_MAPPINGS.items():
            with self.subTest(view=view_name, vm=vm_name):
                self.assertTrue(
                    (views_dir / f"{view_name}.xaml").exists(),
                    msg=f"View XAML が存在しません: {view_name}.xaml",
                )
                self.assertIn(
                    vm_name,
                    auditor.classes,
                    msg=f"対応 ViewModel クラスが存在しません: {vm_name}",
                )

    def test_MockupRenderer_captures_jsonに削除済みViewが残っておらずFavoritesViewが含まれること(self) -> None:
        # Arrange
        captures_path = REPO_ROOT / "tools" / "MockupRenderer" / "captures.json"
        views_dir = REPO_ROOT / "AudioEffector" / "Presentation" / "Views"
        captures = json.loads(captures_path.read_text(encoding="utf-8"))

        # Act
        view_names = [entry["view"] for entry in captures]

        # Assert
        self.assertNotIn("PlaylistTracksView", view_names)
        self.assertIn("FavoritesView", view_names)
        for entry in captures:
            view_name = entry["view"]
            with self.subTest(view=view_name, output=entry["output"]):
                self.assertTrue(
                    (views_dir / f"{view_name}.xaml").exists(),
                    msg=f"captures.json の対象 View が存在しません: {view_name}.xaml",
                )


class UserControlStaticResourceTests(unittest.TestCase):
    """UserControl の StaticResource 自己完結性検知テスト。"""

    def _write_app_xaml(self, root: Path) -> None:
        _write_text(
            root / "AudioEffector" / "App.xaml",
            """
<Application x:Class="AudioEffector.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:converters="clr-namespace:AudioEffector.Presentation.Converters">
    <Application.Resources>
        <ResourceDictionary>
            <converters:BoolToVisConverter x:Key="BoolToVis"/>
            <converters:InvertBoolConverter x:Key="InvertBool"/>
        </ResourceDictionary>
    </Application.Resources>
</Application>
""",
        )

    def test_ローカル定義済みStaticResourceとDynamicResourceのみのUserControlはWARNにならないこと(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "SelfContainedView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.SelfContainedView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <UserControl.Resources>
        <BooleanToVisibilityConverter x:Key="LocalBoolToVis"/>
        <Style x:Key="LocalButtonStyle" TargetType="Button"/>
    </UserControl.Resources>
    <Grid Background="{DynamicResource PanelBackgroundBrush}">
        <Button Style="{StaticResource LocalButtonStyle}"
                Foreground="{DynamicResource TextForegroundBrush}"
                Visibility="{Binding IsVisible, Converter={StaticResource LocalBoolToVis}}"/>
        <!-- <TextBlock Visibility="{Binding IsVisible, Converter={StaticResource CommentedOutKey}}"/> -->
    </Grid>
</UserControl>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_usercontrol_static_resources()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(warns, [], msg=warns)
        self.assertTrue(any(r.status == "PASS" and r.category == "XAML StaticResource" for r in results))

    def test_マージ済みResourceDictionaryに定義されたStaticResourceはWARNにならないこと(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Themes" / "CustomPartResources.xaml",
                """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Style x:Key="MergedButtonStyle" TargetType="Button"/>
</ResourceDictionary>
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "MergedResourceView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.MergedResourceView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <UserControl.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <ResourceDictionary Source="pack://application:,,,/AudioEffector;component/Presentation/Themes/CustomPartResources.xaml"/>
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </UserControl.Resources>
    <Button Style="{StaticResource MergedButtonStyle}"/>
</UserControl>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_usercontrol_static_resources()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(warns, [], msg=warns)
        self.assertTrue(any(r.status == "PASS" and r.category == "XAML StaticResource" for r in results))

    def test_ローカル未定義のStaticResource参照がApp定義依存および完全未定義ともにWARN検知されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "NewFeaturePanelView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.NewFeaturePanelView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel>
        <ToggleButton IsHitTestVisible="{Binding IsOpen, Converter={StaticResource InvertBool}}"
                      Background="{DynamicResource ControlBackgroundBrush}"/>
        <Border Style="{StaticResource ResourceKey=MissingEverywhereStyle}"/>
    </StackPanel>
</UserControl>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_usercontrol_static_resources()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(len(warns), 2, msg=warns)
        by_item = {w.item_name: w for w in warns}
        self.assertIn("NewFeaturePanelView.InvertBool", by_item)
        self.assertEqual(by_item["NewFeaturePanelView.InvertBool"].category, "XAML StaticResource")
        self.assertIn("App.xaml", by_item["NewFeaturePanelView.InvertBool"].message)
        self.assertIn("NewFeaturePanelView.MissingEverywhereStyle", by_item)
        self.assertIn("App.xaml 未定義", by_item["NewFeaturePanelView.MissingEverywhereStyle"].message)

    def test_WindowルートおよびDynamicResourceはUserControl自己完結性チェックの対象外であること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "SampleDialog.xaml",
                """
<Window x:Class="AudioEffector.Presentation.Views.SampleDialog"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Grid Visibility="{Binding IsOpen, Converter={StaticResource BoolToVis}}"/>
</Window>
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "DynamicOnlyView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.DynamicOnlyView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Border Style="{DynamicResource SurfacePanelBorderStyle}"
            Background="{StaticResource {x:Static SystemColors.WindowBrushKey}}"/>
</UserControl>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_usercontrol_static_resources()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(warns, [], msg=warns)

    def test_既知レガシービューの既知キーはデフォルトでINFO集約され新規キーはWARN検知されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "FavoritesView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.FavoritesView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel>
        <Border Visibility="{Binding IsEmpty, Converter={StaticResource BoolToVis}}"/>
        <Button Style="{StaticResource BrandNewUndefinedStyle}"/>
    </StackPanel>
</UserControl>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            default_results = auditor.verify_usercontrol_static_resources(include_legacy=False)
            legacy_results = auditor.verify_usercontrol_static_resources(include_legacy=True)

        # Assert
        default_warns = [r for r in default_results if r.status == "WARN"]
        self.assertEqual([w.item_name for w in default_warns], ["FavoritesView.BrandNewUndefinedStyle"])
        self.assertTrue(any(r.status == "INFO" and "既知 App.xaml 依存" in r.message for r in default_results))

        legacy_warns = [r for r in legacy_results if r.status == "WARN"]
        self.assertEqual(
            sorted(w.item_name for w in legacy_warns),
            ["FavoritesView.BoolToVis", "FavoritesView.BrandNewUndefinedStyle"],
        )

    def test_実リポジトリ全体に対して偽陽性WARNまたはFAILが発生しないこと(self) -> None:
        # Arrange
        auditor = sut.EquivalenceAuditor(REPO_ROOT)

        # Act
        results = auditor.verify_usercontrol_static_resources()

        # Assert
        warns_or_fails = [r for r in results if r.status in ("WARN", "FAIL")]
        self.assertEqual(warns_or_fails, [], msg=warns_or_fails)
        self.assertTrue(any(r.status == "PASS" and r.category == "XAML StaticResource" for r in results))

    def test_ネスト要素のResources定義は配下子要素ではPASSし兄弟および親要素からのスコープ外参照はWARN検知されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Themes" / "NestedScopedDict.xaml",
                """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Style x:Key="NestedDictStyle" TargetType="Button"/>
</ResourceDictionary>
""",
            )
            # 1) 正当な配下子要素からの参照のみ → PASS
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "ValidNestedScopeView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.ValidNestedScopeView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Grid>
        <Border>
            <Border.Resources>
                <ResourceDictionary>
                    <ResourceDictionary.MergedDictionaries>
                        <ResourceDictionary Source="../Themes/NestedScopedDict.xaml"/>
                    </ResourceDictionary.MergedDictionaries>
                    <BooleanToVisibilityConverter x:Key="LocalNestedConv"/>
                </ResourceDictionary>
            </Border.Resources>
            <Button Style="{StaticResource NestedDictStyle}"
                    Visibility="{Binding IsVisible, Converter={StaticResource LocalNestedConv}}"/>
        </Border>
    </Grid>
</UserControl>
""",
            )
            auditor_ok = sut.EquivalenceAuditor(root)
            results_ok = auditor_ok.verify_usercontrol_static_resources()

            # 2) 兄弟要素および親要素からのスコープ外参照 → WARN
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "InvalidNestedScopeView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.InvalidNestedScopeView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Grid Tag="{StaticResource ParentOutOfScopeConv}">
        <Border>
            <Border.Resources>
                <ResourceDictionary>
                    <ResourceDictionary.MergedDictionaries>
                        <ResourceDictionary Source="../Themes/NestedScopedDict.xaml"/>
                    </ResourceDictionary.MergedDictionaries>
                    <BooleanToVisibilityConverter x:Key="ParentOutOfScopeConv"/>
                    <BooleanToVisibilityConverter x:Key="SiblingOutOfScopeConv"/>
                </ResourceDictionary>
            </Border.Resources>
            <TextBlock Visibility="{Binding IsVisible, Converter={StaticResource SiblingOutOfScopeConv}}"/>
        </Border>
        <Button Style="{StaticResource NestedDictStyle}"
                Visibility="{Binding IsVisible, Converter={StaticResource SiblingOutOfScopeConv}}"/>
    </Grid>
</UserControl>
""",
            )
            auditor_ng = sut.EquivalenceAuditor(root)
            results_ng = auditor_ng.verify_usercontrol_static_resources()

        # Assert
        self.assertEqual([r for r in results_ok if r.status == "WARN"], [], msg=results_ok)

        warns_ng = [r for r in results_ng if r.status == "WARN"]
        self.assertEqual(
            sorted(w.item_name for w in warns_ng),
            [
                "InvalidNestedScopeView.NestedDictStyle",
                "InvalidNestedScopeView.ParentOutOfScopeConv",
                "InvalidNestedScopeView.SiblingOutOfScopeConv",
            ],
            msg=warns_ng,
        )

    def test_複数行属性値や複数行StaticResource要素およびシングルクォート記法が漏れなく検知されること(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            xaml_path = _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "MultilineSyntaxView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.MultilineSyntaxView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <StackPanel>
        <Border Visibility="{Binding IsVisible,
                                     Converter={StaticResource MultiLineMissing}}"
                Style='{StaticResource SingleQuotedAttr}'
                Tag="{StaticResource 'QuotedKeyName'}">
            <Border.Background>
                <StaticResource
                    ResourceKey='MultiLineElementKey'/>
            </Border.Background>
        </Border>
    </StackPanel>
</UserControl>
""",
            )

            # Act
            flat_refs = sut.XamlParser.parse_static_resources(xaml_path)
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_usercontrol_static_resources()

        # Assert (フラットパーサーの複数行・クォート抽出と行番号)
        flat_by_key = {ref.key: ref for ref in flat_refs}
        self.assertEqual(
            set(flat_by_key.keys()),
            {"MultiLineMissing", "SingleQuotedAttr", "QuotedKeyName", "MultiLineElementKey"},
        )
        self.assertEqual(flat_by_key["MultiLineMissing"].line_number, 7)
        self.assertEqual(flat_by_key["SingleQuotedAttr"].line_number, 8)
        self.assertEqual(flat_by_key["QuotedKeyName"].line_number, 9)
        self.assertEqual(flat_by_key["MultiLineElementKey"].line_number, 11)

        # Assert (スコープ検証での全件 WARN 検知)
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(
            sorted(w.item_name for w in warns),
            [
                "MultilineSyntaxView.MultiLineElementKey",
                "MultilineSyntaxView.MultiLineMissing",
                "MultilineSyntaxView.QuotedKeyName",
                "MultilineSyntaxView.SingleQuotedAttr",
            ],
            msg=warns,
        )

    def test_相対パスResourceDictionaryは解決され外部アセンブリcomponent_URIは誤解決されないこと(self) -> None:
        # Arrange
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self._write_app_xaml(root)
            _write_text(
                root / "AudioEffector" / "Presentation" / "Themes" / "RelativePartResources.xaml",
                """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Style x:Key="RelativeButtonStyle" TargetType="Button"/>
</ResourceDictionary>
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "RelativeMergedView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.RelativeMergedView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <UserControl.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <ResourceDictionary Source="../Themes/RelativePartResources.xaml"/>
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </UserControl.Resources>
    <Button Style="{StaticResource RelativeButtonStyle}"/>
</UserControl>
""",
            )
            _write_text(
                root / "AudioEffector" / "Presentation" / "Views" / "ExternalAssemblyMergedView.xaml",
                """
<UserControl x:Class="AudioEffector.Presentation.Views.ExternalAssemblyMergedView"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <UserControl.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <ResourceDictionary Source="pack://application:,,,/ExternalLib;component/Presentation/Themes/RelativePartResources.xaml"/>
                <ResourceDictionary Source="/ExternalLib;component/Presentation/Themes/RelativePartResources.xaml"/>
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </UserControl.Resources>
    <Button Style="{StaticResource RelativeButtonStyle}"/>
</UserControl>
""",
            )

            # Act
            auditor = sut.EquivalenceAuditor(root)
            results = auditor.verify_usercontrol_static_resources()

        # Assert
        warns = [r for r in results if r.status == "WARN"]
        self.assertEqual(
            [w.item_name for w in warns],
            ["ExternalAssemblyMergedView.RelativeButtonStyle"],
            msg=warns,
        )

    def test_既知レガシー許可リストが実リポジトリの検出結果と完全一致し余剰エントリがないこと(self) -> None:
        # Arrange
        auditor = sut.EquivalenceAuditor(REPO_ROOT)
        expected_legacy = {
            f"{view_name}.{key}"
            for view_name, keys in sut.EquivalenceAuditor.KNOWN_LEGACY_APP_STATIC_RESOURCES.items()
            for key in keys
        }

        # Act
        results = auditor.verify_usercontrol_static_resources(include_legacy=True)
        detected_legacy = {r.item_name for r in results if r.status == "WARN"}

        # Assert
        self.assertEqual(detected_legacy, expected_legacy)


if __name__ == "__main__":
    unittest.main()
