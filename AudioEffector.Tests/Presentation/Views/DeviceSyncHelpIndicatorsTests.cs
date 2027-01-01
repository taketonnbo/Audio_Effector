using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// 機器転送および機器ストレージ管理画面における <c>HelpInfoButton</c> 配置・重要制約文言を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public class DeviceSyncHelpIndicatorsTests
{
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ControlsNs = "clr-namespace:AudioEffector.Presentation.Controls";

    /// <summary>
    /// 対象 XAML 2 ファイルに期待する全 HelpInfoButton が配置され、必須属性と配置方向が正しく設定されていることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DeviceSyncView.xaml", "DeviceExplorerHelpButton", "Bottom")]
    [InlineData("DeviceSyncView.xaml", "DeviceTransferHelpButton", "Top")]
    [InlineData("DeviceManagerDialog.xaml", "DeviceManagerHelpButton", "Bottom")]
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
    /// 機器転送・機器ストレージ管理の重要制約語句がヘルプ文言に含まれていることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DeviceSyncView.xaml", "DeviceExplorerHelpButton", "既定")]
    [InlineData("DeviceSyncView.xaml", "DeviceTransferHelpButton", "空き容量")]
    [InlineData("DeviceSyncView.xaml", "DeviceTransferHelpButton", "不完全ファイル")]
    [InlineData("DeviceManagerDialog.xaml", "DeviceManagerHelpButton", "オンデマンド")]
    [InlineData("DeviceManagerDialog.xaml", "DeviceManagerHelpButton", "アルバムフォルダ（中身を含む）")]
    [InlineData("DeviceManagerDialog.xaml", "DeviceManagerHelpButton", "空になった親アーティストフォルダ")]
    [InlineData("DeviceManagerDialog.xaml", "DeviceManagerHelpButton", "PC 上の元音源ファイルは削除されません")]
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
