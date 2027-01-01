using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// メイン画面・ライブラリ各画面・ミニプレイヤーにおける <c>HelpInfoButton</c> 厳選配置・制約文言・非配置方針を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public class MainLibraryHelpIndicatorsTests
{
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ControlsNs = "clr-namespace:AudioEffector.Presentation.Controls";

    /// <summary>
    /// 対象 XAML 5 ファイルに期待する全 HelpInfoButton が配置され、必須属性と配置方向が正しく設定されていることを検証します。
    /// </summary>
    [Theory]
    [InlineData("FolderView.xaml", "FolderSyncHelpButton", "Bottom")]
    [InlineData("LibraryView.xaml", "LibraryHelpButton", "Left")]
    [InlineData("AllSongsView.xaml", "AllSongsHelpButton", "Left")]
    [InlineData("ArtistsView.xaml", "ArtistsHelpButton", "Left")]
    [InlineData("PlaylistSelectorView.xaml", "PlaylistTracksHelpButton", "Left")]
    public void Views_ヘルプボタン定義確認_必須属性と配置方向が正しく設定されていること(
        string viewFileName,
        string expectedName,
        string expectedPlacement)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", viewFileName);
        Assert.True(File.Exists(xamlPath), $"View ファイルが見つかりません: {xamlPath}");
        var doc = XDocument.Load(xamlPath);

        // Act
        var sut = doc.Descendants(ControlsNs + "HelpInfoButton")
            .SingleOrDefault(e => e.Attribute(XamlNs + "Name")?.Value == expectedName);

        // Assert
        Assert.NotNull(sut);
        Assert.False(string.IsNullOrWhiteSpace(sut!.Attribute("Title")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(sut.Attribute("Description")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(sut.Attribute("ToolTip")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(sut.Attribute("AutomationProperties.Name")?.Value));
        Assert.Equal(expectedPlacement, sut.Attribute("PopupPlacement")?.Value);
    }

    /// <summary>
    /// ライブラリ・プレイリストの重要制約語句がヘルプ文言に含まれていることを検証します。
    /// </summary>
    [Theory]
    [InlineData("FolderView.xaml", "FolderSyncHelpButton", "対応 14 形式")]
    [InlineData("FolderView.xaml", "FolderSyncHelpButton", "5 段階照合")]
    [InlineData("FolderView.xaml", "FolderSyncHelpButton", "0 バイトの空ファイル")]
    [InlineData("FolderView.xaml", "FolderSyncHelpButton", "最大 10 件")]
    [InlineData("FolderView.xaml", "FolderSyncHelpButton", "オフライン保持")]
    [InlineData("FolderView.xaml", "FolderSyncHelpButton", "再スキャン時に更新されたファイルのメタデータを再読み込みする")]
    [InlineData("LibraryView.xaml", "LibraryHelpButton", "7 項目")]
    [InlineData("LibraryView.xaml", "LibraryHelpButton", "Various Artists")]
    [InlineData("LibraryView.xaml", "LibraryHelpButton", "オフライン")]
    [InlineData("LibraryView.xaml", "LibraryHelpButton", "お気に入り登録も解除")]
    [InlineData("AllSongsView.xaml", "AllSongsHelpButton", "6 項目")]
    [InlineData("AllSongsView.xaml", "AllSongsHelpButton", "オフライン")]
    [InlineData("AllSongsView.xaml", "AllSongsHelpButton", "お気に入り登録も解除")]
    [InlineData("ArtistsView.xaml", "ArtistsHelpButton", "3 項目")]
    [InlineData("ArtistsView.xaml", "ArtistsHelpButton", "オフライン")]
    [InlineData("PlaylistSelectorView.xaml", "PlaylistTracksHelpButton", "永続識別子")]
    [InlineData("PlaylistSelectorView.xaml", "PlaylistTracksHelpButton", "自動スキップ")]
    [InlineData("PlaylistSelectorView.xaml", "PlaylistTracksHelpButton", "ドラッグ＆ドロップ")]
    [InlineData("PlaylistSelectorView.xaml", "PlaylistTracksHelpButton", "1 曲以下")]
    [InlineData("PlaylistSelectorView.xaml", "PlaylistTracksHelpButton", "最大 100 文字")]
    [InlineData("PlaylistSelectorView.xaml", "PlaylistTracksHelpButton", "大文字・小文字区別なし")]
    public void Views_ヘルプ重要制約語句_期待する案内文言が含まれていること(
        string viewFileName,
        string expectedName,
        string expectedKeyword)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", viewFileName);
        var doc = XDocument.Load(xamlPath);
        var sut = doc.Descendants(ControlsNs + "HelpInfoButton")
            .Single(e => e.Attribute(XamlNs + "Name")?.Value == expectedName);

        // Act
        string combined = $"{sut.Attribute("Description")?.Value}\n{sut.Attribute("Note")?.Value}";

        // Assert
        Assert.Contains(expectedKeyword, combined, StringComparison.Ordinal);
    }

    /// <summary>
    /// 省スペース・単純一覧の画面では視覚ノイズ抑制のため HelpInfoButton を配置しない方針を検証します。
    /// </summary>
    [Theory]
    [InlineData("FavoritesView.xaml")]
    [InlineData("RecentView.xaml")]
    [InlineData("MainWindow.xaml")]
    [InlineData("MiniPlayerWindow.xaml")]
    public void Views_ToolTip主体画面_HelpInfoButtonが配置されていないこと(string viewFileName)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", viewFileName);
        var doc = XDocument.Load(xamlPath);

        // Act
        int count = doc.Descendants(ControlsNs + "HelpInfoButton").Count();

        // Assert
        Assert.Equal(0, count);
    }

    /// <summary>
    /// 仮想化・レンダリング軽量化方針として DataTemplate 内に HelpInfoButton が配置されていないことを検証します。
    /// </summary>
    [Theory]
    [InlineData("FolderView.xaml")]
    [InlineData("LibraryView.xaml")]
    [InlineData("AllSongsView.xaml")]
    [InlineData("ArtistsView.xaml")]
    [InlineData("PlaylistSelectorView.xaml")]
    public void Views_仮想化テンプレート内_HelpInfoButtonが配置されていないこと(string viewFileName)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", viewFileName);
        var doc = XDocument.Load(xamlPath);
        var presentationNs = doc.Root!.Name.Namespace;

        // Act
        var inTemplate = doc.Descendants(presentationNs + "DataTemplate")
            .SelectMany(dt => dt.Descendants(ControlsNs + "HelpInfoButton"))
            .ToList();

        // Assert
        Assert.Empty(inTemplate);
    }

    private static string FindWorkspaceRoot()
    {
        var current = AppDomain.CurrentDomain.BaseDirectory;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "AudioEffector.sln")))
            {
                return current;
            }

            current = Directory.GetParent(current)?.FullName ?? string.Empty;
        }

        throw new InvalidOperationException("AudioEffector.sln が見つかりませんでした。");
    }
}
