using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// スマートタグ・リスニング統計・再生キュー画面における <c>HelpInfoButton</c> 配置・重要制約文言を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public class SmartTagsStatsQueueHelpIndicatorsTests
{
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ControlsNs = "clr-namespace:AudioEffector.Presentation.Controls";

    /// <summary>
    /// 対象 XAML 4 ファイルに期待する全 HelpInfoButton が配置され、必須属性と配置方向が正しく設定されていることを検証します。
    /// </summary>
    [Theory]
    [InlineData("SmartTagsView.xaml", "SmartTagsHelpButton", "Left")]
    [InlineData("SmartTagsView.xaml", "SmartMixHelpButton", "Left")]
    [InlineData("ListeningStatsView.xaml", "ListeningStatsHelpButton", "Left")]
    [InlineData("LibraryStatsView.xaml", "LibraryStatsHelpButton", "Bottom")]
    [InlineData("PlayQueueSidePanel.xaml", "PlayQueueHelpButton", "Bottom")]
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
    /// スマートタグ・リスニング統計・再生キューの重要制約語句がヘルプ文言に含まれていることを検証します。
    /// </summary>
    [Theory]
    [InlineData("SmartTagsView.xaml", "SmartTagsHelpButton", "# / ＃")]
    [InlineData("SmartTagsView.xaml", "SmartTagsHelpButton", "大文字・小文字は区別")]
    [InlineData("SmartTagsView.xaml", "SmartTagsHelpButton", "0 件になったタグは一覧から自動で消えます")]
    [InlineData("SmartTagsView.xaml", "SmartMixHelpButton", "AND")]
    [InlineData("SmartTagsView.xaml", "SmartMixHelpButton", "最大 200 曲")]
    [InlineData("ListeningStatsView.xaml", "ListeningStatsHelpButton", "1 分以上")]
    [InlineData("ListeningStatsView.xaml", "ListeningStatsHelpButton", "上記の条件を満たす前の")]
    [InlineData("LibraryStatsView.xaml", "LibraryStatsHelpButton", "月曜 00:00〜翌月曜 00:00 未満")]
    [InlineData("PlayQueueSidePanel.xaml", "PlayQueueHelpButton", "最大 100 曲")]
    [InlineData("PlayQueueSidePanel.xaml", "PlayQueueHelpButton", "先読み最大 20 曲")]
    [InlineData("PlayQueueSidePanel.xaml", "PlayQueueHelpButton", "セッション限定データ")]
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
