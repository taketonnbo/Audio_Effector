using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// 歌詞表示および LRC 自動生成画面における <c>HelpInfoButton</c> 配置・文言整合を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public class LyricsHelpIndicatorsTests
{
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ControlsNs = "clr-namespace:AudioEffector.Presentation.Controls";

    /// <summary>
    /// 対象 XAML 2 ファイルに期待する全 HelpInfoButton が配置され、見出し・本文・アクセシビリティ名が非空であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("LyricsView.xaml", "LyricsHelpButton", "Bottom")]
    [InlineData("LrcGeneratorView.xaml", "LrcGeneratorHelpButton", "Bottom")]
    [InlineData("LrcGeneratorView.xaml", "LrcModelHelpButton", "Left")]
    [InlineData("LrcGeneratorView.xaml", "LrcOffsetHelpButton", "Left")]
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
