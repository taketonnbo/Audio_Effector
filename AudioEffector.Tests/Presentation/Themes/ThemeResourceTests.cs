using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Themes;

/// <summary>
/// テーマリソース（DarkTheme / LightTheme）のXAMLロード、主要ブラシ定義、およびビューのリソース参照検証を行うテストクラス。
/// </summary>
[Trait("Category", "Integration")]
public class ThemeResourceTests
{
    private static readonly Color ExpectedNeonCyanColor = Color.FromRgb(0, 255, 255);
    private static readonly Color ExpectedLightAccentColor = Color.FromRgb(0, 120, 215);

    /// <summary>
    /// DarkThemeリソースディクショナリが例外なく正常にロードされ、主要ブラシおよびAlwaysNeonCyanが期待通り定義されていることを検証します。
    /// </summary>
    [Fact]
    public void DarkTheme_リソース読み込み時_主要ブラシおよびAlwaysNeonCyanが期待通り定義されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var uri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml");

            // Act
            var sut = new ResourceDictionary { Source = uri };

            // Assert
            Assert.NotNull(sut);
            Assert.True(sut.Contains("WindowBackgroundBrush"));
            Assert.True(sut.Contains("NeonCyanBrush"));
            Assert.True(sut.Contains("AlwaysNeonCyanBrush"));
            Assert.True(sut.Contains("AlwaysNeonCyanColor"));

            var neonCyanColor = (Color)sut["NeonCyanColor"];
            Assert.Equal(ExpectedNeonCyanColor, neonCyanColor);

            var neonCyanBrush = Assert.IsType<SolidColorBrush>(sut["NeonCyanBrush"]);
            Assert.Equal(ExpectedNeonCyanColor, neonCyanBrush.Color);

            var alwaysColor = (Color)sut["AlwaysNeonCyanColor"];
            Assert.Equal(ExpectedNeonCyanColor, alwaysColor);

            var alwaysBrush = Assert.IsType<SolidColorBrush>(sut["AlwaysNeonCyanBrush"]);
            Assert.Equal(ExpectedNeonCyanColor, alwaysBrush.Color);
        });
    }

    /// <summary>
    /// LightThemeリソースディクショナリ読み込み時、通常アクセントは青色であり、ダークサーフェス用AlwaysNeonCyanは水色(#00FFFF)を保持していることを検証します。
    /// （Issue #129 再発防止）
    /// </summary>
    [Fact]
    public void LightTheme_リソース読み込み時_AlwaysNeonCyanがダークサーフェス用ネオンシアン色を保持していること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var uri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml");

            // Act
            var sut = new ResourceDictionary { Source = uri };

            // Assert
            Assert.NotNull(sut);
            Assert.True(sut.Contains("WindowBackgroundBrush"));
            Assert.True(sut.Contains("NeonCyanBrush"));
            Assert.True(sut.Contains("AlwaysNeonCyanBrush"));
            Assert.True(sut.Contains("AlwaysNeonCyanColor"));

            // ライトテーマの通常アクセントは暗青色(#0078D7)
            var neonCyanColor = (Color)sut["NeonCyanColor"];
            Assert.Equal(ExpectedLightAccentColor, neonCyanColor);

            var neonCyanBrush = Assert.IsType<SolidColorBrush>(sut["NeonCyanBrush"]);
            Assert.Equal(ExpectedLightAccentColor, neonCyanBrush.Color);

            // 【Issue #129 再発防止】黒半透明の再生オーバーレイ向けカラーは、ライトテーマでも鮮やかな水色(#00FFFF)
            var alwaysColor = (Color)sut["AlwaysNeonCyanColor"];
            Assert.Equal(ExpectedNeonCyanColor, alwaysColor);

            var alwaysBrush = Assert.IsType<SolidColorBrush>(sut["AlwaysNeonCyanBrush"]);
            Assert.Equal(ExpectedNeonCyanColor, alwaysBrush.Color);
        });
    }

    /// <summary>
    /// MainWindow.xaml において、ローカルの NeonCyanColor/NeonCyanBrush 直書き定義が廃止され、
    /// テーマトークン（DynamicResource NeonCyanBrush / AlwaysNeonCyanBrush）を参照してテーマ切替に追従できることを検証します。
    /// </summary>
    [Fact]
    public void MainWindow_リソース参照確認_ローカルNeonCyan直書きが廃止されDynamicResourceでテーマ追従していること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        Assert.True(File.Exists(xamlPath), $"MainWindow.xaml が見つかりません: {xamlPath}");

        // Act
        var xamlContent = File.ReadAllText(xamlPath);
        var sut = XDocument.Parse(xamlContent);

        // Assert
        var resourcesElement = sut.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Window.Resources");
        Assert.NotNull(resourcesElement);

        // ローカルの色直書き定義が除去されていること
        var localColorElement = resourcesElement.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "Color" &&
            e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "NeonCyanColor"));
        Assert.Null(localColorElement);

        var localBrushElement = resourcesElement.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "SolidColorBrush" &&
            e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "NeonCyanBrush"));
        Assert.Null(localBrushElement);

        // テーマ動的参照へ統一されていること
        Assert.Contains("{DynamicResource NeonCyanBrush}", xamlContent);
        Assert.DoesNotContain("{StaticResource NeonCyanBrush}", xamlContent);
    }

    /// <summary>
    /// LibraryView.xamlのアルバムアート再生オーバーレイにおいて、テーマに依存しないAlwaysNeonCyanBrushおよびAlwaysNeonCyanColorが参照されていることを検証します。
    /// （Issue #129 再発防止）
    /// </summary>
    [Fact]
    public void LibraryView_再生オーバーレイ確認_AlwaysNeonCyanリソースを参照していること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "LibraryView.xaml");
        Assert.True(File.Exists(xamlPath), $"LibraryView.xaml が見つかりません: {xamlPath}");

        // Act
        var xamlContent = File.ReadAllText(xamlPath);
        var sut = XDocument.Parse(xamlContent);

        // Assert
        // ListView側およびGridView側のPlay Overlay（背景がOverlayBackdropBrushのGrid）を取得
        var overlayGrids = sut.Descendants()
            .Where(e => e.Name.LocalName == "Grid" &&
                e.Attributes().Any(a => a.Name.LocalName == "Background" && a.Value == "{DynamicResource OverlayBackdropBrush}"))
            .ToList();

        Assert.Equal(2, overlayGrids.Count);

        foreach (var overlay in overlayGrids)
        {
            var overlayXml = overlay.ToString();
            // 常時ネオンシアンのリソースが参照されていること（DropShadowEffect使用箇所ではAlwaysNeonCyanColorも参照）
            Assert.Contains("{DynamicResource AlwaysNeonCyanBrush}", overlayXml);
            if (overlayXml.Contains("DropShadowEffect", StringComparison.Ordinal))
            {
                Assert.Contains("{DynamicResource AlwaysNeonCyanColor}", overlayXml);
            }

            // 通常のNeonCyanBrush/Colorが参照されていないこと（ライトテーマ時の暗青色化・視認性低下防止）
            Assert.DoesNotContain("NeonCyanBrush", overlayXml.Replace("AlwaysNeonCyanBrush", ""));
            Assert.DoesNotContain("NeonCyanColor", overlayXml.Replace("AlwaysNeonCyanColor", ""));
        }
    }

    /// <summary>
    /// PlayQueueSidePanel.xamlにおいて、Issue #225に伴い再生オーバーレイが消去されていること、
    /// および通常テーマ背景上のアクセント表示にAlwaysNeonCyanBrushを誤用せずテーマ連動のNeonCyanBrushが参照されていることを検証します。
    /// （Issue #202, #225, #1245 再発防止）
    /// </summary>
    [Fact]
    public void PlayQueueSidePanel_テーマアクセント確認_AlwaysNeonCyanを誤用せずNeonCyanリソースを参照していること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "PlayQueueSidePanel.xaml");
        Assert.True(File.Exists(xamlPath), $"PlayQueueSidePanel.xaml が見つかりません: {xamlPath}");

        // Act
        var xamlContent = File.ReadAllText(xamlPath);
        var sut = XDocument.Parse(xamlContent);

        // Assert: Issue #225により再生中アイコンの半透明オーバーレイ(#80000000)は消去されていること
        var overlayBorders = sut.Descendants()
            .Where(e => e.Name.LocalName == "Border" &&
                e.Attributes().Any(a => a.Name.LocalName == "Background" && a.Value == "#80000000"))
            .ToList();

        Assert.Empty(overlayBorders);

        // Issue #1245: 白背景になり得る通常サーフェス上のため AlwaysNeonCyanBrush を使用しないこと
        Assert.DoesNotContain("AlwaysNeonCyanBrush", xamlContent);
        Assert.DoesNotContain("AlwaysNeonCyanColor", xamlContent);

        // タブインジケータ・選択タブ文字・「予約をクリア」ボタンが NeonCyanBrush を参照していること
        var activeIndicators = sut.Descendants()
            .Where(e => e.Name.LocalName == "Border" &&
                e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "ActiveIndicator"))
            .ToList();
        Assert.Equal(2, activeIndicators.Count);
        Assert.All(activeIndicators, indicator =>
            Assert.Equal("{DynamicResource NeonCyanBrush}", indicator.Attribute("Background")?.Value));

        var tabActiveSetters = sut.Descendants()
            .Where(e => e.Name.LocalName == "Setter" &&
                e.Attribute("Property")?.Value == "Foreground" &&
                (e.Attribute("TargetName")?.Value == "TabTitle" || e.Attribute("TargetName")?.Value == "TabCount") &&
                e.Parent?.Name.LocalName == "DataTrigger")
            .ToList();
        Assert.Equal(4, tabActiveSetters.Count);
        Assert.All(tabActiveSetters, setter =>
            Assert.Equal("{DynamicResource NeonCyanBrush}", setter.Attribute("Value")?.Value));

        var clearUserQueueButton = sut.Descendants()
            .Single(e => e.Name.LocalName == "Button" &&
                e.Attribute("Content")?.Value == "予約をクリア");
        Assert.Equal("{DynamicResource NeonCyanBrush}", clearUserQueueButton.Attribute("Foreground")?.Value);
    }

    /// <summary>
    /// PlayQueueSidePanel.xamlのヘッダー（タイトルおよびアイコン）において、テーマ連動のNeonCyanBrushが参照されていることを検証します。
    /// （Issue #1245 再発防止）
    /// </summary>
    [Fact]
    public void PlayQueueSidePanel_ヘッダー確認_NeonCyanリソースを参照していること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "PlayQueueSidePanel.xaml");
        Assert.True(File.Exists(xamlPath), $"PlayQueueSidePanel.xaml が見つかりません: {xamlPath}");

        // Act
        var xamlContent = File.ReadAllText(xamlPath);
        var sut = XDocument.Parse(xamlContent);

        // Assert
        var titleBlock = sut.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "TextBlock" &&
                e.Attributes().Any(a => a.Name.LocalName == "Text" && a.Value == "再生キュー"));

        Assert.NotNull(titleBlock);
        Assert.Equal("{DynamicResource NeonCyanBrush}", titleBlock.Attribute("Foreground")?.Value);

        var headerIcon = titleBlock.Parent?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Path");
        Assert.NotNull(headerIcon);
        Assert.Equal("{DynamicResource NeonCyanBrush}", headerIcon.Attribute("Fill")?.Value);
    }

    /// <summary>
    /// DarkThemeおよびLightThemeにアクセントボタン上の反転文字色リソース（InverseTextForegroundBrush）が定義されていることを検証します。
    /// </summary>
    [Fact]
    public void Theme_リソース読み込み時_InverseTextForegroundBrushが両テーマで視認性の高い色として定義されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var darkUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml");
            var lightUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml");

            // Act
            var darkDict = new ResourceDictionary { Source = darkUri };
            var lightDict = new ResourceDictionary { Source = lightUri };

            // Assert
            Assert.True(darkDict.Contains("InverseTextForegroundBrush"));
            Assert.True(lightDict.Contains("InverseTextForegroundBrush"));

            var darkInverse = Assert.IsType<SolidColorBrush>(darkDict["InverseTextForegroundBrush"]);
            var lightInverse = Assert.IsType<SolidColorBrush>(lightDict["InverseTextForegroundBrush"]);
            Assert.Equal(Color.FromRgb(0x16, 0x19, 0x20), darkInverse.Color);
            Assert.Equal(Color.FromRgb(0xFF, 0xFF, 0xFF), lightInverse.Color);
        });
    }

    /// <summary>
    /// AllSongsView.xamlの暗い再生オーバーレイにおいてAlwaysNeonCyanBrushが参照されていることを検証します。
    /// </summary>
    [Fact]
    public void AllSongsView_再生オーバーレイ確認_AlwaysNeonCyanリソースを参照していること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "AllSongsView.xaml");
        Assert.True(File.Exists(xamlPath), $"AllSongsView.xaml が見つかりません: {xamlPath}");

        // Act
        var xamlContent = File.ReadAllText(xamlPath);
        var sut = XDocument.Parse(xamlContent);

        // Assert
        var overlayBorders = sut.Descendants()
            .Where(e => e.Name.LocalName == "Border" &&
                e.Attributes().Any(a => a.Name.LocalName == "Background" && a.Value == "{DynamicResource OverlaySurfaceBrush}"))
            .ToList();

        Assert.Single(overlayBorders);
        var overlayXml = overlayBorders[0].ToString();
        Assert.Contains("{DynamicResource AlwaysNeonCyanBrush}", overlayXml);
        Assert.DoesNotContain("NeonCyanBrush", overlayXml.Replace("AlwaysNeonCyanBrush", ""));
    }

    /// <summary>
    /// MiniPlayerWindow.xaml で参照されているすべての DynamicResource が DarkTheme / LightTheme 両方に定義されており、
    /// テーマ背景上（横長レイアウト・キュー領域）では NeonCyanBrush を使用し、
    /// 正方形デザインの暗幕オーバーレイ（#B3161920）上では両テーマ共通の AlwaysNeonCyanBrush を使用していることを検証します。
    /// </summary>
    [Fact]
    public void MiniPlayerWindow_テーマリソース参照確認_全DynamicResourceが両テーマに定義され暗幕オーバーレイはAlwaysNeonCyanBrushであること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "MiniPlayerWindow.xaml");
            Assert.True(File.Exists(xamlPath), $"MiniPlayerWindow.xaml が見つかりません: {xamlPath}");

            var xamlContent = File.ReadAllText(xamlPath);
            var doc = XDocument.Parse(xamlContent);
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };
            var commonStylesDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml") };
            var iconsDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml") };

            // Act
            var referencedKeys = System.Text.RegularExpressions.Regex
                .Matches(xamlContent, @"\{DynamicResource\s+([A-Za-z0-9_]+)\}")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();

            var overlayBorders = doc.Descendants()
                .Where(e => e.Name.LocalName == "Border" &&
                    e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "SquarePlaybackControlsOverlay"))
                .ToList();

            var standardLayout = doc.Descendants()
                .Single(e => e.Name.LocalName == "Grid" &&
                    e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "StandardLayoutGrid"));

            // Assert
            Assert.NotEmpty(referencedKeys);
            foreach (var key in referencedKeys)
            {
                bool inShared = commonStylesDict.Contains(key) || iconsDict.Contains(key);
                Assert.True(inShared || darkDict.Contains(key), $"DarkTheme.xaml / CommonControlStyles.xaml / Icons.xaml に未定義のリソース '{key}' が MiniPlayerWindow.xaml で参照されています。");
                Assert.True(inShared || lightDict.Contains(key), $"LightTheme.xaml / CommonControlStyles.xaml / Icons.xaml に未定義のリソース '{key}' が MiniPlayerWindow.xaml で参照されています。");
            }

            // 横長レイアウト（テーマ背景上）では AlwaysNeonCyanBrush を誤用せず NeonCyanBrush を使用する
            var standardXml = standardLayout.ToString();
            Assert.DoesNotContain("AlwaysNeonCyanBrush", standardXml);
            Assert.Contains("{DynamicResource NeonCyanBrush}", standardXml);

            // 正方形暗幕オーバーレイ（OverlaySurfaceBrush）上では両テーマ共通の AlwaysNeonCyanBrush を使用する
            var overlayBorder = Assert.Single(overlayBorders);
            Assert.Equal("{DynamicResource OverlaySurfaceBrush}", overlayBorder.Attributes().First(a => a.Name.LocalName == "Background").Value);
            var overlayXml = overlayBorder.ToString();
            Assert.Contains("{DynamicResource AlwaysNeonCyanBrush}", overlayXml);
            Assert.DoesNotContain("NeonCyanBrush", overlayXml.Replace("AlwaysNeonCyanBrush", ""));

            // 両テーマで AlwaysNeonCyanBrush が #00FFFF として定義されていることを確認
            var darkAlwaysCyan = Assert.IsType<SolidColorBrush>(darkDict["AlwaysNeonCyanBrush"]);
            var lightAlwaysCyan = Assert.IsType<SolidColorBrush>(lightDict["AlwaysNeonCyanBrush"]);
            Assert.Equal(Color.FromRgb(0x00, 0xFF, 0xFF), darkAlwaysCyan.Color);
            Assert.Equal(Color.FromRgb(0x00, 0xFF, 0xFF), lightAlwaysCyan.Color);
            Assert.Contains("BorderBrush", referencedKeys);
        });
    }

    /// <summary>
    /// DarkTheme / LightTheme 両方に IDE 風タイトルバー用の新規ブラシトークンがすべて定義されており、
    /// TitleBarResources.xaml の共通スタイルがロード可能かつ全 DynamicResource が両テーマで解決できることを検証します。
    /// </summary>
    [Fact]
    public void Theme_タイトルバー拡張トークンと共通スタイル_両テーマで全リソースが定義されTitleBarResourcesが解決できること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var titleBarResourcesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "TitleBarResources.xaml");
            Assert.True(File.Exists(titleBarResourcesPath), $"TitleBarResources.xaml が見つかりません: {titleBarResourcesPath}");

            string titleBarResourcesXaml = File.ReadAllText(titleBarResourcesPath);
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };
            var iconsDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml") };

            string[] requiredBrushKeys =
            [
                "TitleBarBackgroundBrush",
                "TitleBarForegroundBrush",
                "TitleBarBorderBrush",
                "TitleBarButtonHoverBrush",
                "TitleBarButtonPressedBrush",
                "TitleBarCloseButtonHoverBrush",
                "TitleBarCloseButtonPressedBrush",
                "TitleBarSurfaceBrush",
                "TitleBarSurfaceHoverBrush",
                "TitleBarDropdownBackgroundBrush",
                "TitleBarDropdownBorderBrush",
                "TitleBarDropdownItemHoverBrush",
                "TitleBarActiveIndicatorBrush"
            ];

            string[] requiredStyleKeys =
            [
                "TitleBarButtonStyle",
                "TitleBarMinimizeButtonStyle",
                "TitleBarMaximizeButtonStyle",
                "TitleBarCloseButtonStyle",
                "TitleBarIconButtonStyle",
                "TitleBarIconToggleButtonStyle",
                "TitleBarStatusChipToggleButtonStyle",
                "TitleBarDropdownBorderStyle",
                "TitleBarCommandCenterTriggerStyle",
                "TitleBarMenuStyle",
                "TitleBarMenuItemStyle"
            ];

            // Act
            var sut = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/TitleBarResources.xaml")
            };

            var referencedKeys = System.Text.RegularExpressions.Regex
                .Matches(titleBarResourcesXaml, @"\{DynamicResource\s+([A-Za-z0-9_]+)\}")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();

            // Assert
            foreach (string key in requiredBrushKeys)
            {
                Assert.True(darkDict.Contains(key), $"DarkTheme.xaml に '{key}' が定義されていません。");
                Assert.True(lightDict.Contains(key), $"LightTheme.xaml に '{key}' が定義されていません。");
                Assert.IsType<SolidColorBrush>(darkDict[key]);
                Assert.IsType<SolidColorBrush>(lightDict[key]);
            }

            foreach (string styleKey in requiredStyleKeys)
            {
                Assert.True(sut.Contains(styleKey), $"TitleBarResources.xaml に '{styleKey}' が定義されていません。");
                Assert.IsType<Style>(sut[styleKey]);
            }

            Assert.NotEmpty(referencedKeys);
            foreach (string key in referencedKeys)
            {
                bool inIcons = iconsDict.Contains(key);
                Assert.True(inIcons || darkDict.Contains(key), $"DarkTheme.xaml / Icons.xaml に未定義のリソース '{key}' が TitleBarResources.xaml で参照されています。");
                Assert.True(inIcons || lightDict.Contains(key), $"LightTheme.xaml / Icons.xaml に未定義のリソース '{key}' が TitleBarResources.xaml で参照されています。");
            }

            Assert.False(sut.Contains("TitleBarMenuButtonStyle"), "未使用スタイル TitleBarMenuButtonStyle が TitleBarResources.xaml に残存しています。");
        });
    }

    /// <summary>
    /// DarkTheme.xaml と LightTheme.xaml の定義済みリソースキー集合が完全に一致していることを検証します。
    /// 不一致時は不足キー・余剰キーを明確に出力します。
    /// </summary>
    [Fact]
    public void Theme_キー集合比較_DarkThemeとLightThemeのリソースキーが完全に一致すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var darkPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "DarkTheme.xaml");
            var lightPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "LightTheme.xaml");
            var darkUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml");
            var lightUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml");

            // Act
            var sut = new ResourceDictionary { Source = darkUri };
            var lightDict = new ResourceDictionary { Source = lightUri };
            var runtimeDarkKeys = sut.Keys.Cast<object>().Select(k => k.ToString()!).ToList();
            var runtimeLightKeys = lightDict.Keys.Cast<object>().Select(k => k.ToString()!).ToList();
            var runtimeDiff = CompareThemeResourceKeys(runtimeDarkKeys, runtimeLightKeys);

            var xamlDarkKeys = ExtractDefinedResourceKeys(File.ReadAllText(darkPath));
            var xamlLightKeys = ExtractDefinedResourceKeys(File.ReadAllText(lightPath));
            var xamlDiff = CompareThemeResourceKeys(xamlDarkKeys, xamlLightKeys);

            // Assert
            Assert.NotEmpty(runtimeDarkKeys);
            Assert.True(
                runtimeDiff.IsMatch,
                $"ResourceDictionary ロード結果のキー集合が不一致です。{Environment.NewLine}{runtimeDiff.FormatMessage()}");
            Assert.True(
                xamlDiff.IsMatch,
                $"XAML 定義の x:Key 集合が不一致です。{Environment.NewLine}{xamlDiff.FormatMessage()}");
        });
    }

    /// <summary>
    /// 拡張デザイントークン（セマンティック・バッジ色、オーバーレイ色、アクセント半透明・スライダー色、
    /// および透過サーフェス分離用トークン）が DarkTheme / LightTheme 両方に定義され、
    /// Phase 3（#754）の半透明サーフェス配色および不透明維持トークンのアルファ値仕様と整合していることを検証します。
    /// </summary>
    [Fact]
    public void Theme_拡張デザイントークン確認_全トークンが両テーマに定義され透過サーフェスが半透明かつ不透明トークンがFFを維持すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var darkUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml");
            var lightUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml");
            string[] tokenBaseNames =
            [
                "Danger",
                "DangerSurface",
                "Warning",
                "Success",
                "HiResBadge",
                "OverlayBackdrop",
                "OverlaySurface",
                "OverlayForeground",
                "OverlayBorder",
                "AccentHoverBackground",
                "AccentSelectedBackground",
                "SliderThumb",
                "SurfaceCard",
                "SurfaceCardBorder",
                "SurfacePanel",
                "SurfacePanelBorder"
            ];

            string[] opaqueColorKeys =
            [
                "WindowBackgroundColor",
                "PanelBackgroundColor",
                "ControlBackgroundColor",
                "ControlBackgroundHighlightColor",
                "BorderColor",
                "TitleBarBackgroundColor",
                "TitleBarDropdownBackgroundColor",
                "TitleBarDropdownBorderColor",
                "StatusBarBackgroundColor"
            ];

            // Act
            var sut = new ResourceDictionary { Source = darkUri };
            var lightDict = new ResourceDictionary { Source = lightUri };

            // Assert
            foreach (string baseName in tokenBaseNames)
            {
                string colorKey = $"{baseName}Color";
                string brushKey = $"{baseName}Brush";

                Assert.True(sut.Contains(colorKey), $"DarkTheme.xaml に '{colorKey}' が定義されていません。");
                Assert.True(lightDict.Contains(colorKey), $"LightTheme.xaml に '{colorKey}' が定義されていません。");
                Assert.True(sut.Contains(brushKey), $"DarkTheme.xaml に '{brushKey}' が定義されていません。");
                Assert.True(lightDict.Contains(brushKey), $"LightTheme.xaml に '{brushKey}' が定義されていません。");

                var darkColor = Assert.IsType<Color>(sut[colorKey]);
                var lightColor = Assert.IsType<Color>(lightDict[colorKey]);
                var darkBrush = Assert.IsType<SolidColorBrush>(sut[brushKey]);
                var lightBrush = Assert.IsType<SolidColorBrush>(lightDict[brushKey]);

                Assert.Equal(darkColor, darkBrush.Color);
                Assert.Equal(lightColor, lightBrush.Color);
            }

            // Phase 3 (#754, #755): DarkTheme の透過サーフェス・1pxハイライト枠線トークン
            Assert.Equal(Color.FromArgb(0xA6, 0x18, 0x1D, 0x26), (Color)sut["SurfaceCardColor"]);
            Assert.Equal(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF), (Color)sut["SurfaceCardBorderColor"]);
            Assert.Equal(Color.FromArgb(0xCC, 0x14, 0x18, 0x20), (Color)sut["SurfacePanelColor"]);
            Assert.Equal(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF), (Color)sut["SurfacePanelBorderColor"]);

            // Phase 3 (#754): LightTheme のフロストホワイト透過サーフェス・繊細ダーク枠線トークン
            Assert.Equal(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF), (Color)lightDict["SurfaceCardColor"]);
            Assert.Equal(Color.FromArgb(0x1F, 0x00, 0x00, 0x00), (Color)lightDict["SurfaceCardBorderColor"]);
            Assert.Equal(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF), (Color)lightDict["SurfacePanelColor"]);
            Assert.Equal(Color.FromArgb(0x1F, 0x00, 0x00, 0x00), (Color)lightDict["SurfacePanelBorderColor"]);

            // MetallicCardBackgroundBrush が両テーマで半透明グラデーションであること
            var darkMetallic = Assert.IsType<LinearGradientBrush>(sut["MetallicCardBackgroundBrush"]);
            var lightMetallic = Assert.IsType<LinearGradientBrush>(lightDict["MetallicCardBackgroundBrush"]);
            Assert.Equal(3, darkMetallic.GradientStops.Count);
            Assert.Equal(3, lightMetallic.GradientStops.Count);
            Assert.All(darkMetallic.GradientStops, stop => Assert.InRange(stop.Color.A, (byte)0x80, (byte)0xDF));
            Assert.All(lightMetallic.GradientStops, stop => Assert.InRange(stop.Color.A, (byte)0x90, (byte)0xDF));

            // 不透明維持トークン（入力欄・ポップアップ・ダイアログ・タイトルバー・ステータスバー用）は完全不透明(0xFF)を維持
            foreach (string key in opaqueColorKeys)
            {
                var darkOpaque = Assert.IsType<Color>(sut[key]);
                var lightOpaque = Assert.IsType<Color>(lightDict[key]);
                Assert.Equal(0xFF, darkOpaque.A);
                Assert.Equal(0xFF, lightOpaque.A);
            }
        });
    }

    /// <summary>
    /// 未定義リソース参照（ControlBorderBrush, CustomWindowStyle）および整理済みの未使用リソース
    /// （MainWindow.xaml のローカルスライダースタイル、App.xaml の未使用コンバーター登録）が除去されていることを検証します。
    /// </summary>
    [Fact]
    public void ViewsおよびApp_未定義および未使用リソース整理確認_対象キーが残存していないこと()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var mainWindowXaml = File.ReadAllText(Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "MainWindow.xaml"));
        var playQueueXaml = File.ReadAllText(Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "PlayQueueSidePanel.xaml"));
        var deviceManagerXaml = File.ReadAllText(Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "DeviceManagerDialog.xaml"));
        var appXaml = File.ReadAllText(Path.Combine(rootDir, "AudioEffector", "App.xaml"));

        // Act
        var sut = new[] { mainWindowXaml, playQueueXaml, deviceManagerXaml, appXaml };

        // Assert
        Assert.DoesNotContain("ControlBorderBrush", sut[0]);
        Assert.DoesNotContain("NeonVerticalSliderStyle", sut[0]);
        Assert.DoesNotContain("NeonVolumeSliderStyle", sut[0]);
        Assert.DoesNotContain("ControlBorderBrush", sut[1]);
        Assert.DoesNotContain("CustomWindowStyle", sut[2]);
        Assert.DoesNotContain("IndexToZebraBackgroundConverter", sut[3]);
        Assert.DoesNotContain("ZeroToTransparent", sut[3]);
        Assert.DoesNotContain("HeightToBorderThickness", sut[3]);
    }

    /// <summary>
    /// SpectrumAnalyzerResources.xaml が正常にロードされ、SpectrumAnalyzerDrawerView.xaml の単独インスタンス化および
    /// DarkTheme / LightTheme 両方との組み合わせで全計器リソースが解決できることを検証します。
    /// </summary>
    [Fact]
    public void SpectrumAnalyzerResources_リソース読み込みと単独生成時_全計器リソースが解決できること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var drawerPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "SpectrumAnalyzerDrawerView.xaml");
            Assert.True(File.Exists(drawerPath), $"SpectrumAnalyzerDrawerView.xaml が見つかりません: {drawerPath}");

            string drawerXaml = File.ReadAllText(drawerPath);
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };
            var iconsDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml") };

            // Act
            var sut = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/SpectrumAnalyzerResources.xaml")
            };
            var drawerView = new AudioEffector.Presentation.Views.SpectrumAnalyzerDrawerView();

            var referencedKeys = System.Text.RegularExpressions.Regex
                .Matches(drawerXaml, @"\{DynamicResource\s+([A-Za-z0-9_]+)\}")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();

            // Assert
            Assert.NotEmpty(sut.Keys);
            Assert.True(sut.Contains("SpectrumBackdropBrush"));
            Assert.True(sut.Contains("SpectrumClipBackgroundBrush"));
            Assert.True(sut.Contains("SpectrumLowBandBrush"));
            Assert.True(sut.Contains("SpectrumMidBandBrush"));
            Assert.True(sut.Contains("SpectrumHighBandBrush"));
            Assert.IsType<SolidColorBrush>(drawerView.TryFindResource("SpectrumBackdropBrush"));

            Assert.NotEmpty(referencedKeys);
            foreach (string key in referencedKeys)
            {
                bool inDark = darkDict.Contains(key) || sut.Contains(key) || iconsDict.Contains(key);
                bool inLight = lightDict.Contains(key) || sut.Contains(key) || iconsDict.Contains(key);
                Assert.True(inDark, $"DarkTheme + SpectrumAnalyzerResources + Icons に未定義のリソース '{key}' が SpectrumAnalyzerDrawerView.xaml で参照されています。");
                Assert.True(inLight, $"LightTheme + SpectrumAnalyzerResources + Icons に未定義のリソース '{key}' が SpectrumAnalyzerDrawerView.xaml で参照されています。");
            }
        });
    }

    /// <summary>
    /// AudioEffector/App.xaml および Presentation/Views 配下の全 XAML において、
    /// HEX カラーおよび名前付き色（Transparent 除く）の直書きが 0 件であることを検証します。
    /// 違反時はファイル名・行番号・該当値・テーマトークン利用案内を出力します。
    /// （Issue #746, #747 再発防止）
    /// </summary>
    [Fact]
    public void ViewsおよびApp_ハードコード色検証_HEXおよび名前付き色の直書きが0件であること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlFiles = GetTargetViewAndAppXamlFiles(rootDir);
        Assert.NotEmpty(xamlFiles);

        // Act
        var sut = new List<string>();
        foreach (string file in xamlFiles)
        {
            string relativePath = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            string content = File.ReadAllText(file);
            sut.AddRange(FindHardcodedColorViolations(relativePath, content));
        }

        // Assert
        Assert.True(
            sut.Count == 0,
            $"ハードコード色が {sut.Count} 件検出されました:{Environment.NewLine}{string.Join(Environment.NewLine, sut)}");
    }

    /// <summary>
    /// AudioEffector/App.xaml および Presentation/Views 配下の全 XAML において、
    /// すべての {DynamicResource} / {StaticResource} 参照が共通リソース辞書群または当該ファイル内ローカルリソースに定義されていることを検証します。
    /// （Issue #747 再発防止）
    /// </summary>
    [Fact]
    public void ViewsおよびApp_未定義リソース参照検証_全DynamicResourceおよびStaticResourceが定義済みであること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlFiles = GetTargetViewAndAppXamlFiles(rootDir);
        var sharedDefinedKeys = CollectSharedDefinedResourceKeys(rootDir);
        Assert.NotEmpty(xamlFiles);
        Assert.NotEmpty(sharedDefinedKeys);

        // Act
        var sut = new List<string>();
        foreach (string file in xamlFiles)
        {
            string relativePath = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            string content = File.ReadAllText(file);
            sut.AddRange(FindUndefinedResourceReferences(relativePath, content, sharedDefinedKeys));
        }

        // Assert
        Assert.True(
            sut.Count == 0,
            $"未定義のリソース参照が {sut.Count} 件検出されました:{Environment.NewLine}{string.Join(Environment.NewLine, sut)}");
    }

    /// <summary>
    /// PlaylistSelectionDialog.xaml の ListBoxItem スタイルにおいて、ホバー背景トリガーが非選択時限定（MultiTrigger）となっており、
    /// 選択中アイテムへのホバー時に InverseTextForegroundBrush とのコントラスト破綻が起きないことを検証します。
    /// </summary>
    [Fact]
    public void PlaylistSelectionDialog_ListBoxItemトリガー確認_ホバー背景が非選択時限定のMultiTriggerであること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "PlaylistSelectionDialog.xaml");
        var commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
        Assert.True(File.Exists(xamlPath), $"PlaylistSelectionDialog.xaml が見つかりません: {xamlPath}");
        Assert.True(File.Exists(commonStylesPath), $"CommonControlStyles.xaml が見つかりません: {commonStylesPath}");

        // Act
        var sut = XDocument.Parse(File.ReadAllText(xamlPath));
        var listBox = sut.Descendants().Single(e => e.Name.LocalName == "ListBox");
        var commonDoc = XDocument.Parse(File.ReadAllText(commonStylesPath));
        var listBoxItemStyle = commonDoc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "StandardListBoxItemStyle", StringComparison.Ordinal));

        // Assert
        Assert.Equal("{DynamicResource StandardListBoxItemStyle}", listBox.Attribute("ItemContainerStyle")?.Value);
        Assert.NotNull(listBoxItemStyle);

        // 無条件の IsMouseOver 単独 Trigger が存在しないこと
        var unconditionalHoverTrigger = listBoxItemStyle!.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Trigger" &&
                string.Equals(e.Attribute("Property")?.Value, "IsMouseOver", StringComparison.Ordinal));
        Assert.Null(unconditionalHoverTrigger);

        // IsMouseOver=True かつ IsSelected=False の MultiTrigger が存在すること
        var multiHoverTrigger = listBoxItemStyle.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "MultiTrigger" &&
                e.Descendants().Any(c => c.Name.LocalName == "Condition" && c.Attribute("Property")?.Value == "IsMouseOver" && c.Attribute("Value")?.Value == "True") &&
                e.Descendants().Any(c => c.Name.LocalName == "Condition" && c.Attribute("Property")?.Value == "IsSelected" && c.Attribute("Value")?.Value == "False"));
        Assert.NotNull(multiHoverTrigger);
    }

    /// <summary>
    /// FindHardcodedColorViolations において、属性値・Setter・Color 要素に直書きされた HEX カラー
    /// （#RGB, #ARGB, #RRGGBB, #AARRGGBB）がすべて検出され、ファイル名・行番号・該当値・テーマトークン案内が出力されることを検証します。
    /// </summary>
    [Fact]
    public void FindHardcodedColorViolations_HEX直書きがある場合_ファイル名と行番号と該当値およびトークン案内付きで検出すること()
    {
        // Arrange
        const string samplePath = "AudioEffector/Presentation/Views/SampleHexView.xaml";
        const string xaml = """
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <UserControl.Resources>
                    <Color x:Key="InlineColor">#00FF00</Color>
                    <Style x:Key="BadStyle" TargetType="Border">
                        <Setter Property="Background" Value="#FF00FF" />
                    </Style>
                </UserControl.Resources>
                <Grid Background="#FFF">
                    <Border BorderBrush="#80FF"
                            Background="#1A2B3C">
                        <Rectangle Fill="#CC112233" />
                    </Border>
                </Grid>
            </UserControl>
            """;

        // Act
        var sut = FindHardcodedColorViolations(samplePath, xaml);

        // Assert
        Assert.Equal(6, sut.Count);
        Assert.Contains(sut, v => v.Contains($"{samplePath}(4):", StringComparison.Ordinal) && v.Contains("'#00FF00'", StringComparison.Ordinal) && v.Contains("テーマトークン", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(6):", StringComparison.Ordinal) && v.Contains("'#FF00FF'", StringComparison.Ordinal) && v.Contains("DynamicResource", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(9):", StringComparison.Ordinal) && v.Contains("'#FFF'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(10):", StringComparison.Ordinal) && v.Contains("'#80FF'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(11):", StringComparison.Ordinal) && v.Contains("'#1A2B3C'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(12):", StringComparison.Ordinal) && v.Contains("'#CC112233'", StringComparison.Ordinal));
    }

    /// <summary>
    /// FindHardcodedColorViolations において、Transparent・XMLコメント・通常テキスト属性は誤検出せず通過し、
    /// White や Red などの名前付き色直書き（大文字小文字不問・Setter・Color 要素含む）を正確に検出することを検証します。
    /// </summary>
    [Fact]
    public void FindHardcodedColorViolations_名前付き色直書きがある場合_Transparentは通過しWhiteやRed等を検出すること()
    {
        // Arrange
        const string samplePath = "AudioEffector/Presentation/Views/SampleNamedColorView.xaml";
        const string xaml = """
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <!-- <Border Background="#FF0000" Foreground="White" /> -->
                <UserControl.Resources>
                    <Color x:Key="NamedColor">Yellow</Color>
                    <Style x:Key="NamedStyle" TargetType="TextBlock">
                        <Setter Property="Control.Foreground" Value="Blue" />
                        <Setter Property="Background" Value="Transparent" />
                    </Style>
                </UserControl.Resources>
                <Grid Background="Transparent">
                    <TextBlock Text="Red" ToolTip="#123456" Foreground="White" />
                    <Rectangle Stroke="Red" Fill="{DynamicResource WindowBackgroundBrush}" />
                    <Border BorderBrush="black" />
                </Grid>
            </UserControl>
            """;

        // Act
        var sut = FindHardcodedColorViolations(samplePath, xaml);

        // Assert
        Assert.Equal(5, sut.Count);
        Assert.Contains(sut, v => v.Contains($"{samplePath}(5):", StringComparison.Ordinal) && v.Contains("'Yellow'", StringComparison.Ordinal) && v.Contains("テーマトークン", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(7):", StringComparison.Ordinal) && v.Contains("'Blue'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(12):", StringComparison.Ordinal) && v.Contains("'White'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(13):", StringComparison.Ordinal) && v.Contains("'Red'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(14):", StringComparison.Ordinal) && v.Contains("'black'", StringComparison.Ordinal));
        Assert.DoesNotContain(sut, v => v.Contains("Transparent", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(sut, v => v.Contains("#FF0000", StringComparison.Ordinal));
        Assert.DoesNotContain(sut, v => v.Contains("#123456", StringComparison.Ordinal));
    }

    /// <summary>
    /// FindUndefinedResourceReferences において、通常の {DynamicResource} / {StaticResource}、
    /// ResourceKey= 指定形式、およびマークアップ拡張内ネスト参照の未定義キーが
    /// ファイル名・行番号・未定義キー名付きで検出されることを検証します。
    /// </summary>
    [Fact]
    public void FindUndefinedResourceReferences_未定義リソース参照がある場合_形式やネストを問わずファイル名と行番号とキー名付きで検出すること()
    {
        // Arrange
        const string samplePath = "AudioEffector/Presentation/Views/SampleUndefinedResourceView.xaml";
        var sharedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "WindowBackgroundBrush",
            "BoolToVis"
        };
        const string xaml = """
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid Background="{DynamicResource MissingDynamicBrush}">
                    <Button Style="{StaticResource MissingStaticStyle}"
                            Foreground="{DynamicResource ResourceKey=MissingExplicitKey}"
                            Visibility="{Binding IsEnabled, Converter={StaticResource MissingConverter}}" />
                </Grid>
            </UserControl>
            """;

        // Act
        var sut = FindUndefinedResourceReferences(samplePath, xaml, sharedKeys);

        // Assert
        Assert.Equal(4, sut.Count);
        Assert.Contains(sut, v => v.Contains($"{samplePath}(3):", StringComparison.Ordinal) && v.Contains("'MissingDynamicBrush'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(4):", StringComparison.Ordinal) && v.Contains("'MissingStaticStyle'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(5):", StringComparison.Ordinal) && v.Contains("'MissingExplicitKey'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(6):", StringComparison.Ordinal) && v.Contains("'MissingConverter'", StringComparison.Ordinal));
    }

    /// <summary>
    /// FindUndefinedResourceReferences において、共通定義キー・同一ファイル内ローカル定義キー・
    /// {x:Static ...} や {x:Type ...} などのシステム/型キー参照が誤検出されず通過することを検証します。
    /// </summary>
    [Fact]
    public void FindUndefinedResourceReferences_定義済みリソースおよびシステムキー参照の場合_誤検出せず通過すること()
    {
        // Arrange
        const string samplePath = "AudioEffector/Presentation/Views/SampleValidResourceView.xaml";
        var sharedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "WindowBackgroundBrush",
            "BoolToVis"
        };
        const string xaml = """
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <UserControl.Resources>
                    <Style x:Key="LocalButtonStyle" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}" />
                </UserControl.Resources>
                <Grid Background="{DynamicResource WindowBackgroundBrush}"
                      MinWidth="{DynamicResource {x:Static SystemParameters.VerticalScrollBarWidthKey}}">
                    <Button Style="{StaticResource LocalButtonStyle}"
                            Foreground="{DynamicResource {x:Static SystemColors.HighlightBrushKey}}"
                            Visibility="{Binding IsVisible, Converter={StaticResource BoolToVis}}" />
                </Grid>
            </UserControl>
            """;

        // Act
        var sut = FindUndefinedResourceReferences(samplePath, xaml, sharedKeys);

        // Assert
        Assert.Empty(sut);
    }

    /// <summary>
    /// FindUndefinedResourceReferences において、KeyBinding の Key 属性など x:Key 以外の Key 属性が
    /// ローカル定義済みリソースとして誤登録されず、同名の未定義リソース参照が確実に検出されることを検証します。
    /// </summary>
    [Fact]
    public void FindUndefinedResourceReferences_KeyBindingのKey属性がある場合_ローカルリソースとして誤登録せず未定義検出すること()
    {
        // Arrange
        const string samplePath = "AudioEffector/Presentation/Views/SampleKeyBindingView.xaml";
        var sharedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "WindowBackgroundBrush"
        };
        const string xaml = """
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <UserControl.InputBindings>
                    <KeyBinding Key="Return" Command="{Binding AddTagCommand}" />
                </UserControl.InputBindings>
                <Grid Background="{DynamicResource Return}" />
            </UserControl>
            """;

        // Act
        var sut = FindUndefinedResourceReferences(samplePath, xaml, sharedKeys);

        // Assert
        var violation = Assert.Single(sut);
        Assert.Contains($"{samplePath}(6):", violation, StringComparison.Ordinal);
        Assert.Contains("'Return'", violation, StringComparison.Ordinal);
    }

    /// <summary>
    /// FindUndefinedResourceReferences において、要素構文の省略名（DynamicResource / StaticResource）および
    /// 完全名（DynamicResourceExtension / StaticResourceExtension）の未定義キーが検出されることを検証します。
    /// </summary>
    [Fact]
    public void FindUndefinedResourceReferences_要素構文の省略名と完全名がある場合_未定義キーをすべて検出すること()
    {
        // Arrange
        const string samplePath = "AudioEffector/Presentation/Views/SampleElementSyntaxView.xaml";
        var sharedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "WindowBackgroundBrush"
        };
        const string xaml = """
            <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Grid.Background>
                        <DynamicResource ResourceKey="MissingElementDynamic" />
                    </Grid.Background>
                    <Border>
                        <Border.BorderBrush>
                            <StaticResource ResourceKey="MissingElementStatic" />
                        </Border.BorderBrush>
                        <Border.Background>
                            <DynamicResourceExtension ResourceKey="MissingElementDynamicExt" />
                        </Border.Background>
                    </Border>
                    <Rectangle>
                        <Rectangle.Fill>
                            <StaticResourceExtension ResourceKey="MissingElementStaticExt" />
                        </Rectangle.Fill>
                    </Rectangle>
                    <Canvas>
                        <Canvas.Background>
                            <DynamicResource ResourceKey="WindowBackgroundBrush" />
                        </Canvas.Background>
                    </Canvas>
                </Grid>
            </UserControl>
            """;

        // Act
        var sut = FindUndefinedResourceReferences(samplePath, xaml, sharedKeys);

        // Assert
        Assert.Equal(4, sut.Count);
        Assert.Contains(sut, v => v.Contains($"{samplePath}(5):", StringComparison.Ordinal) && v.Contains("'MissingElementDynamic'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(9):", StringComparison.Ordinal) && v.Contains("'MissingElementStatic'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(12):", StringComparison.Ordinal) && v.Contains("'MissingElementDynamicExt'", StringComparison.Ordinal));
        Assert.Contains(sut, v => v.Contains($"{samplePath}(17):", StringComparison.Ordinal) && v.Contains("'MissingElementStaticExt'", StringComparison.Ordinal));
    }

    /// <summary>
    /// CompareThemeResourceKeys において、DarkTheme / LightTheme のキー不一致時に
    /// 不足キー・余剰キーが明確に出力され、完全一致時は一致と判定されることを検証します。
    /// </summary>
    [Fact]
    public void CompareThemeResourceKeys_キー集合に不一致がある場合_不足キーと余剰キーを明確に出力すること()
    {
        // Arrange
        string[] darkKeys = ["CommonBrush", "DarkOnlyBrush", "AnotherDarkOnlyColor"];
        string[] lightKeys = ["CommonBrush", "LightOnlyBrush"];
        string[] matchingLightKeys = ["AnotherDarkOnlyColor", "CommonBrush", "DarkOnlyBrush"];

        // Act
        var sut = CompareThemeResourceKeys(darkKeys, lightKeys);
        var matchingResult = CompareThemeResourceKeys(darkKeys, matchingLightKeys);
        string formattedMessage = sut.FormatMessage();

        // Assert
        Assert.False(sut.IsMatch);
        Assert.Equal(["AnotherDarkOnlyColor", "DarkOnlyBrush"], sut.OnlyInDark);
        Assert.Equal(["LightOnlyBrush"], sut.OnlyInLight);
        Assert.Contains("DarkTheme.xaml にのみ存在", formattedMessage, StringComparison.Ordinal);
        Assert.Contains("DarkOnlyBrush", formattedMessage, StringComparison.Ordinal);
        Assert.Contains("LightTheme.xaml にのみ存在", formattedMessage, StringComparison.Ordinal);
        Assert.Contains("LightOnlyBrush", formattedMessage, StringComparison.Ordinal);

        Assert.True(matchingResult.IsMatch);
        Assert.Empty(matchingResult.OnlyInDark);
        Assert.Empty(matchingResult.OnlyInLight);
        Assert.Equal(string.Empty, matchingResult.FormatMessage());
    }

    /// <summary>
    /// CommonControlStyles.xaml が App.xaml の MergedDictionaries に登録され、必須スタイルが定義されており、
    /// 参照する全 DynamicResource キーが DarkTheme / LightTheme 双方に存在することを検証します（Issue #749）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_リソース読み込み時_必須スタイル定義とApp登録および両テーマ解決が成立すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string rootDir = FindWorkspaceRoot();
            string appXamlPath = Path.Combine(rootDir, "AudioEffector", "App.xaml");
            string commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
            Assert.True(File.Exists(appXamlPath), $"App.xaml が見つかりません: {appXamlPath}");
            Assert.True(File.Exists(commonStylesPath), $"CommonControlStyles.xaml が見つかりません: {commonStylesPath}");

            string appXaml = File.ReadAllText(appXamlPath);
            string commonStylesXaml = File.ReadAllText(commonStylesPath);

            var darkDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml")
            };
            var lightDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml")
            };

            // Act
            var sut = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml")
            };
            var referencedKeys = Regex
                .Matches(commonStylesXaml, @"\{DynamicResource\s+([A-Za-z0-9_]+)\}")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            // Assert
            Assert.Contains("Presentation/Themes/CommonControlStyles.xaml", appXaml, StringComparison.Ordinal);

            string[] requiredStyles =
            [
                "SurfaceCardBorderStyle",
                "SurfacePanelBorderStyle",
                "DialogSectionCardStyle",
                "DialogSectionHeaderTextStyle",
                "DialogPropertyLabelTextStyle",
                "DialogPropertyValueTextStyle"
            ];
            foreach (string styleKey in requiredStyles)
            {
                Assert.True(sut.Contains(styleKey), $"CommonControlStyles.xaml に '{styleKey}' が定義されていません。");
                Assert.IsType<Style>(sut[styleKey]);
            }

            Assert.NotEmpty(referencedKeys);
            var iconsDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml")
            };
            foreach (string key in referencedKeys)
            {
                bool inIcons = iconsDict.Contains(key);
                Assert.True(inIcons || darkDict.Contains(key), $"DarkTheme.xaml / Icons.xaml に未定義のリソース '{key}' が CommonControlStyles.xaml で参照されています。");
                Assert.True(inIcons || lightDict.Contains(key), $"LightTheme.xaml / Icons.xaml に未定義のリソース '{key}' が CommonControlStyles.xaml で参照されています。");
            }
        });
    }

    /// <summary>
    /// 透過対象の各画面ビューが SurfaceCardBorderStyle / SurfacePanelBorderStyle または Surface* ブラシを参照していることを検証します（Issue #749）。
    /// </summary>
    [Theory]
    [InlineData("LibraryStatsView.xaml", "SurfaceCardBorderStyle")]
    [InlineData("LibraryStatsView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("ListeningStatsView.xaml", "SurfaceCardBorderStyle")]
    [InlineData("SmartTagsView.xaml", "SurfaceCardBorderStyle")]
    [InlineData("FolderView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("FolderView.xaml", "SurfaceCardBorderStyle")]
    [InlineData("EqualizerView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("LrcGeneratorView.xaml", "SurfaceCardBorderStyle")]
    [InlineData("LrcGeneratorView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("DeviceSyncView.xaml", "SurfaceCardBorderStyle")]
    [InlineData("MainWindow.xaml", "SurfacePanelBrush")]
    [InlineData("AllSongsView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("FavoritesView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("PlaylistSelectorView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("ArtistsView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("AlbumDetailView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("LibraryView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("RecentView.xaml", "SurfacePanelBorderStyle")]
    [InlineData("PlayQueueSidePanel.xaml", "SurfacePanelBorderStyle")]
    public void CommonControlStyles_透過対象ビュー_SurfaceスタイルまたはSurfaceブラシを参照していること(string viewFileName, string expectedToken)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", viewFileName);
        Assert.True(File.Exists(xamlPath), $"対象ビューが見つかりません: {xamlPath}");

        // Act
        string sut = File.ReadAllText(xamlPath);

        // Assert
        Assert.Contains($"{{DynamicResource {expectedToken}}}", sut, StringComparison.Ordinal);
    }

    /// <summary>
    /// SidebarControl.xaml の RootBorder が透過サーフェス用スタイル／ブラシ（SurfacePanelBorderStyle / SurfacePanelBrush / SurfacePanelBorderBrush）を使用せず、
    /// スライドモード展開時を含めて不透明維持トークン（PanelBackgroundBrush / BorderBrush）を参照していることを検証します（Issue #842）。
    /// </summary>
    [Fact]
    public void SidebarControl_背景トークン確認_透過スタイルを使用せず不透明維持トークンを参照していること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "SidebarControl.xaml");
        Assert.True(File.Exists(xamlPath), $"SidebarControl.xaml が見つかりません: {xamlPath}");

        // Act
        string xamlContent = File.ReadAllText(xamlPath);
        XDocument sut = XDocument.Parse(xamlContent);
        XElement? rootBorder = sut.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Border" &&
                e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "RootBorder"));

        // Assert
        Assert.NotNull(rootBorder);
        Assert.DoesNotContain("SurfacePanelBorderStyle", xamlContent, StringComparison.Ordinal);
        Assert.DoesNotContain("SurfacePanelBrush", xamlContent, StringComparison.Ordinal);
        Assert.DoesNotContain("SurfacePanelBorderBrush", xamlContent, StringComparison.Ordinal);
        Assert.Null(rootBorder!.Attribute("Style"));
        Assert.Equal("{DynamicResource PanelBackgroundBrush}", rootBorder.Attribute("Background")?.Value);
        Assert.Equal("{DynamicResource BorderBrush}", rootBorder.Attribute("BorderBrush")?.Value);
        Assert.Equal("0,0,1,0", rootBorder.Attribute("BorderThickness")?.Value);
    }

    /// <summary>
    /// McpServerStatusDialog および TrackPropertiesDialog で重複定義されていた SectionCardBorderStyle 等が撤去され、
    /// CommonControlStyles.xaml の DialogSectionCardStyle 等へ統一されていることを検証します（Issue #749）。
    /// </summary>
    [Theory]
    [InlineData("McpServerStatusDialog.xaml")]
    [InlineData("TrackPropertiesDialog.xaml")]
    public void CommonControlStyles_ダイアログ共通スタイル統一_重複SectionCardBorderStyleが撤去されDialogSectionCardStyleを参照していること(string dialogFileName)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", dialogFileName);
        Assert.True(File.Exists(xamlPath), $"対象ダイアログが見つかりません: {xamlPath}");

        // Act
        string sut = File.ReadAllText(xamlPath);
        HashSet<string> localDefinedKeys = ExtractDefinedResourceKeys(sut);

        // Assert
        Assert.DoesNotContain("SectionCardBorderStyle", localDefinedKeys);
        Assert.DoesNotContain("SectionHeaderTextStyle", localDefinedKeys);
        Assert.DoesNotContain("PropertyLabelTextStyle", localDefinedKeys);
        Assert.DoesNotContain("PropertyValueTextStyle", localDefinedKeys);
        Assert.DoesNotContain("{StaticResource SectionCardBorderStyle}", sut, StringComparison.Ordinal);
        Assert.DoesNotContain("{StaticResource SectionHeaderTextStyle}", sut, StringComparison.Ordinal);
        Assert.DoesNotContain("{StaticResource PropertyLabelTextStyle}", sut, StringComparison.Ordinal);
        Assert.DoesNotContain("{StaticResource PropertyValueTextStyle}", sut, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource DialogSectionCardStyle}", sut, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource DialogSectionHeaderTextStyle}", sut, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource DialogPropertyLabelTextStyle}", sut, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource DialogPropertyValueTextStyle}", sut, StringComparison.Ordinal);
        Assert.DoesNotContain("SurfaceCard", sut, StringComparison.Ordinal);
        Assert.DoesNotContain("SurfacePanel", sut, StringComparison.Ordinal);
    }

    /// <summary>
    /// 不透明維持対象のダイアログ・ポップアップ・トースト・オートコンプリート候補パネルに
    /// 透過対象（Surface*）トークン・スタイルが混入していないことを検証します（Issue #749）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_不透明維持領域_Surfaceトークンが混入せず既存不透明トークンを維持していること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string viewsDir = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views");
        string[] opaqueDialogFiles =
        [
            "CommonMessageDialog.xaml",
            "DeviceManagerDialog.xaml",
            "DataMigrationDialog.xaml",
            "AutoEqImportDialog.xaml",
            "TransferConfirmationDialog.xaml",
            "TransferResultDialog.xaml",
            "McpServerStatusDialog.xaml",
            "TrackPropertiesDialog.xaml",
            "PlaylistSelectionDialog.xaml"
        ];

        // Act & Assert: 不透明維持ダイアログ全体で Surface* 参照が 0 件であること
        foreach (string dialogFile in opaqueDialogFiles)
        {
            string dialogXaml = File.ReadAllText(Path.Combine(viewsDir, dialogFile));
            Assert.DoesNotContain("SurfaceCard", dialogXaml, StringComparison.Ordinal);
            Assert.DoesNotContain("SurfacePanel", dialogXaml, StringComparison.Ordinal);
        }

        // Act & Assert: MainWindow.xaml の ToastCardBorder は不透明維持トークンであること
        var mainWindowDoc = XDocument.Parse(File.ReadAllText(Path.Combine(viewsDir, "MainWindow.xaml")));
        var toastCard = mainWindowDoc.Descendants()
            .Single(e => e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ToastCardBorder", StringComparison.Ordinal));
        Assert.Equal("{DynamicResource ControlBackgroundBrush}", toastCard.Attribute("Background")?.Value);
        Assert.Equal("{DynamicResource BorderBrush}", toastCard.Attribute("BorderBrush")?.Value);

        // Act & Assert: SpectrumAnalyzerDrawerView.xaml の Popup 内部は不透明維持トークンであること
        var spectrumDoc = XDocument.Parse(File.ReadAllText(Path.Combine(viewsDir, "SpectrumAnalyzerDrawerView.xaml")));
        var popup = spectrumDoc.Descendants().Single(e => e.Name.LocalName == "Popup");
        string popupXml = popup.ToString();
        Assert.Contains("{DynamicResource PanelBackgroundBrush}", popupXml, StringComparison.Ordinal);
        Assert.DoesNotContain("SurfaceCard", popupXml, StringComparison.Ordinal);
        Assert.DoesNotContain("SurfacePanel", popupXml, StringComparison.Ordinal);

        // Act & Assert: SmartTagsView.xaml の AutocompleteSuggestionsPanel は不透明維持トークンであること
        var smartTagsDoc = XDocument.Parse(File.ReadAllText(Path.Combine(viewsDir, "SmartTagsView.xaml")));
        var autocompletePanel = smartTagsDoc.Descendants()
            .Single(e => e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "AutocompleteSuggestionsPanel", StringComparison.Ordinal));
        Assert.Equal("{DynamicResource PanelBackgroundBrush}", autocompletePanel.Attribute("Background")?.Value);
        Assert.Equal("{DynamicResource BorderBrush}", autocompletePanel.Attribute("BorderBrush")?.Value);
    }

    /// <summary>
    /// CommonControlStyles.xaml に全 7 種の共通ボタンスタイルが TargetType=Button として定義されており、
    /// 参照する全 DynamicResource キーが DarkTheme / LightTheme 双方に存在することを検証します（Issue #750）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_共通ボタンスタイル確認_全7種の共通ボタンスタイルが定義され両テーマで解決できること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var darkDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml")
            };
            var lightDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml")
            };
            string[] expectedButtonStyleKeys =
            [
                "PrimaryButtonStyle",
                "SecondaryButtonStyle",
                "AccentOutlineButtonStyle",
                "DestructiveButtonStyle",
                "SubtleButtonStyle",
                "IconButtonStyle",
                "RankingRowButtonStyle"
            ];

            // Act
            var sut = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml")
            };

            // Assert
            foreach (string styleKey in expectedButtonStyleKeys)
            {
                Assert.True(sut.Contains(styleKey), $"CommonControlStyles.xaml に '{styleKey}' が定義されていません。");
                var style = Assert.IsType<Style>(sut[styleKey]);
                Assert.Equal(typeof(System.Windows.Controls.Button), style.TargetType);
            }

            string rootDir = FindWorkspaceRoot();
            string commonStylesXaml = File.ReadAllText(Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml"));
            var referencedKeys = Regex
                .Matches(commonStylesXaml, @"\{DynamicResource\s+([A-Za-z0-9_]+)\}")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var iconsDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml")
            };
            foreach (string key in referencedKeys)
            {
                bool inIcons = iconsDict.Contains(key);
                Assert.True(inIcons || darkDict.Contains(key), $"DarkTheme.xaml / Icons.xaml に未定義のリソース '{key}' が CommonControlStyles.xaml で参照されています。");
                Assert.True(inIcons || lightDict.Contains(key), $"LightTheme.xaml / Icons.xaml に未定義のリソース '{key}' が CommonControlStyles.xaml で参照されています。");
            }
        });
    }

    /// <summary>
    /// 対象各 View / Dialog から重複ローカルボタンスタイル定義が撤去され、
    /// CommonControlStyles.xaml の共通ボタンスタイルを DynamicResource で参照していることを検証します（Issue #750）。
    /// </summary>
    [Theory]
    [InlineData("AllSongsView.xaml", "ToolbarPrimaryButtonStyle,ToolbarSecondaryButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("ArtistsView.xaml", "ArtistPrimaryButtonStyle,ArtistSecondaryButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("LibraryStatsView.xaml", "StatsPrimaryButtonStyle,StatsSecondaryButtonStyle,StatsRankingRowButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle,RankingRowButtonStyle")]
    [InlineData("RecentView.xaml", "RecentPrimaryButtonStyle,RecentSecondaryButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("SmartTagsView.xaml", "TagsPrimaryButtonStyle,TagsSecondaryButtonStyle", "PrimaryButtonStyle,AccentOutlineButtonStyle")]
    [InlineData("AlbumDetailView.xaml", "AlbumDetailSubtleButtonStyle,AlbumDetailPrimaryButtonStyle,AlbumDetailSecondaryButtonStyle,TrackRowIconButtonStyle", "SubtleButtonStyle,PrimaryButtonStyle,SecondaryButtonStyle,DestructiveButtonStyle,IconButtonStyle")]
    [InlineData("LrcGeneratorView.xaml", "LrcPrimaryButtonStyle,LrcSecondaryButtonStyle,LrcAccentSecondaryButtonStyle,LrcSubtleButtonStyle,LrcOffsetButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle,AccentOutlineButtonStyle,SubtleButtonStyle")]
    [InlineData("LyricsView.xaml", "LyricsHeaderIconButtonStyle,LyricsPrimaryButtonStyle,LyricsSecondaryButtonStyle,LyricsSubtleTextButtonStyle", "IconButtonStyle,PrimaryButtonStyle,SecondaryButtonStyle,SubtleButtonStyle")]
    [InlineData("FolderView.xaml", "FolderPrimaryButtonStyle,FolderSecondaryButtonStyle,FolderOutlineButtonStyle,FolderCompactButtonStyle,FolderCompactPrimaryButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle,AccentOutlineButtonStyle")]
    [InlineData("LibraryView.xaml", "ListTrackIconButtonStyle,ToolbarSecondaryButtonStyle", "IconButtonStyle,SecondaryButtonStyle")]
    [InlineData("EqualizerView.xaml", "EqToolbarActionButtonStyle", "SecondaryButtonStyle,DestructiveButtonStyle,IconButtonStyle")]
    [InlineData("ListeningStatsView.xaml", "DashboardSecondaryButtonStyle,TopTrackRowButtonStyle", "AccentOutlineButtonStyle,RankingRowButtonStyle")]
    [InlineData("CommonMessageDialog.xaml", "DialogActionButtonBaseStyle,DialogPrimaryButtonStyle,DialogSecondaryButtonStyle,DialogDestructiveButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("InputBox.xaml", "DialogActionButtonBaseStyle,DialogPrimaryButtonStyle,DialogSecondaryButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("McpServerStatusDialog.xaml", "DialogActionButtonBaseStyle,DialogPrimaryButtonStyle,DialogSecondaryButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("TrackPropertiesDialog.xaml", "DialogActionButtonBaseStyle,DialogPrimaryButtonStyle,DialogSecondaryButtonStyle", "PrimaryButtonStyle,SecondaryButtonStyle")]
    public void CommonControlStyles_ボタンスタイル統一_各Viewから重複ローカル定義が撤去され共通スタイルを参照していること(
        string viewFileName,
        string removedLocalKeysCsv,
        string expectedCommonStylesCsv)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", viewFileName);
        Assert.True(File.Exists(xamlPath), $"対象ビューが見つかりません: {xamlPath}");

        // Act
        string sut = File.ReadAllText(xamlPath);
        HashSet<string> localDefinedKeys = ExtractDefinedResourceKeys(sut);

        // Assert
        foreach (string removedKey in removedLocalKeysCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.DoesNotContain(removedKey, localDefinedKeys);
        }

        foreach (string expectedStyle in expectedCommonStylesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.Contains($"{{DynamicResource {expectedStyle}}}", sut, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// インラインボタン統一対象の各ダイアログ・ビューが共通ボタンスタイルを DynamicResource で参照していることを検証します（Issue #750）。
    /// </summary>
    [Theory]
    [InlineData("SettingsDialog.xaml", "SecondaryButtonStyle,DestructiveButtonStyle")]
    [InlineData("DeviceSyncView.xaml", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("DeviceManagerDialog.xaml", "IconButtonStyle,SecondaryButtonStyle")]
    [InlineData("AutoEqImportDialog.xaml", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("DataMigrationDialog.xaml", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("TransferConfirmationDialog.xaml", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("TransferResultDialog.xaml", "PrimaryButtonStyle")]
    [InlineData("PlaylistSelectionDialog.xaml", "PrimaryButtonStyle,SecondaryButtonStyle")]
    [InlineData("EqualizerAutoSwitchSettingsDialog.xaml", "PrimaryButtonStyle,SecondaryButtonStyle")]
    public void CommonControlStyles_インラインボタン統一_対象ダイアログおよびビューが共通ボタンスタイルを参照していること(
        string viewFileName,
        string expectedCommonStylesCsv)
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", viewFileName);
        Assert.True(File.Exists(xamlPath), $"対象ビューが見つかりません: {xamlPath}");

        // Act
        string sut = File.ReadAllText(xamlPath);

        // Assert
        foreach (string expectedStyle in expectedCommonStylesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.Contains($"{{DynamicResource {expectedStyle}}}", sut, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// DestructiveButtonStyle において、IsKeyboardFocused=True トリガーが通常枠線色（DangerBrush）と異なる
    /// フォーカス枠線色（TextForegroundBrush）へ切り替わることを検証します（PR #767 レビュー指摘再発防止）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_DestructiveButtonStyle_キーボードフォーカス時に通常枠線色と異なるフォーカス表示へ変化すること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
        Assert.True(File.Exists(xamlPath), $"CommonControlStyles.xaml が見つかりません: {xamlPath}");
        var doc = XDocument.Parse(File.ReadAllText(xamlPath));

        // Act
        var sut = doc.Descendants()
            .Single(e => e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "DestructiveButtonStyle", StringComparison.Ordinal));

        var defaultBorderBrushSetter = sut.Elements()
            .Single(e => e.Name.LocalName == "Setter" &&
                string.Equals(e.Attribute("Property")?.Value, "BorderBrush", StringComparison.Ordinal));

        var focusTrigger = sut.Descendants()
            .Single(e => e.Name.LocalName == "Trigger" &&
                string.Equals(e.Attribute("Property")?.Value, "IsKeyboardFocused", StringComparison.Ordinal) &&
                string.Equals(e.Attribute("Value")?.Value, "True", StringComparison.Ordinal));

        var focusBorderBrushSetter = focusTrigger.Elements()
            .Single(e => e.Name.LocalName == "Setter" &&
                string.Equals(e.Attribute("Property")?.Value, "BorderBrush", StringComparison.Ordinal));

        // Assert
        Assert.Equal("{DynamicResource DangerBrush}", defaultBorderBrushSetter.Attribute("Value")?.Value);
        Assert.Equal("{DynamicResource TextForegroundBrush}", focusBorderBrushSetter.Attribute("Value")?.Value);
        Assert.NotEqual(defaultBorderBrushSetter.Attribute("Value")?.Value, focusBorderBrushSetter.Attribute("Value")?.Value);
    }

    /// <summary>
    /// DeviceSyncView.xaml の TransferSelectedButton が PrimaryButtonStyle の反転文字色（InverseTextForegroundBrush）を継承し、
    /// 無効時・転送中にコントラスト破綻を招く独自 Foreground 上書きが残存していないことを検証します（PR #767 レビュー指摘再発防止）。
    /// </summary>
    [Fact]
    public void DeviceSyncView_TransferSelectedButton_PrimaryButtonStyleの反転文字色を継承し独自Foreground上書きが残存していないこと()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "DeviceSyncView.xaml");
        Assert.True(File.Exists(xamlPath), $"DeviceSyncView.xaml が見つかりません: {xamlPath}");
        var doc = XDocument.Parse(File.ReadAllText(xamlPath));

        // Act
        var sut = doc.Descendants()
            .Single(e => e.Name.LocalName == "Button" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "TransferSelectedButton", StringComparison.Ordinal));
        var innerTextBlocks = sut.Descendants()
            .Where(e => e.Name.LocalName == "TextBlock")
            .ToList();
        string buttonXml = sut.ToString();

        // Assert
        Assert.Equal("{DynamicResource PrimaryButtonStyle}", sut.Attribute("Style")?.Value);
        Assert.Equal(2, innerTextBlocks.Count);
        foreach (var textBlock in innerTextBlocks)
        {
            Assert.Null(textBlock.Attribute("Foreground"));
        }

        Assert.DoesNotContain("MutedTextForegroundBrush", buttonXml, StringComparison.Ordinal);
        Assert.DoesNotContain("TextForegroundBrush", buttonXml, StringComparison.Ordinal);
    }

    /// <summary>
    /// CommonControlStyles.xaml に NeonComboBoxStyle / StandardTextBoxStyle / SearchBoxBorderStyle / SearchBoxTextBoxStyle が定義され、
    /// App.xaml から NeonComboBoxStyle の重複定義が撤去されていることを検証します（Issue #751）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_共通入力スタイル確認_NeonComboBoxとTextBoxとSearchBoxが定義されAppからNeonComboBoxが撤去されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string rootDir = FindWorkspaceRoot();
            string appXaml = File.ReadAllText(Path.Combine(rootDir, "AudioEffector", "App.xaml"));
            var darkDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml")
            };
            var lightDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml")
            };

            // Act
            var sut = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml")
            };
            HashSet<string> appDefinedKeys = ExtractDefinedResourceKeys(appXaml);

            // Assert
            Assert.DoesNotContain("NeonComboBoxStyle", appDefinedKeys);

            Assert.True(sut.Contains("NeonComboBoxStyle"));
            Assert.Equal(typeof(System.Windows.Controls.ComboBox), Assert.IsType<Style>(sut["NeonComboBoxStyle"]).TargetType);

            Assert.True(sut.Contains("StandardTextBoxStyle"));
            Assert.Equal(typeof(System.Windows.Controls.TextBox), Assert.IsType<Style>(sut["StandardTextBoxStyle"]).TargetType);

            Assert.True(sut.Contains("SearchBoxBorderStyle"));
            Assert.Equal(typeof(System.Windows.Controls.Border), Assert.IsType<Style>(sut["SearchBoxBorderStyle"]).TargetType);

            Assert.True(sut.Contains("SearchBoxTextBoxStyle"));
            Assert.Equal(typeof(System.Windows.Controls.TextBox), Assert.IsType<Style>(sut["SearchBoxTextBoxStyle"]).TargetType);

            string commonStylesXaml = File.ReadAllText(Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml"));
            var referencedKeys = Regex
                .Matches(commonStylesXaml, @"\{DynamicResource\s+([A-Za-z0-9_]+)\}")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var iconsDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml")
            };
            foreach (string key in referencedKeys)
            {
                bool inIcons = iconsDict.Contains(key);
                Assert.True(inIcons || darkDict.Contains(key), $"DarkTheme.xaml / Icons.xaml に未定義のリソース '{key}' が CommonControlStyles.xaml で参照されています。");
                Assert.True(inIcons || lightDict.Contains(key), $"LightTheme.xaml / Icons.xaml に未定義のリソース '{key}' が CommonControlStyles.xaml で参照されています。");
            }
        });
    }

    /// <summary>
    /// NeonComboBoxStyle の PART_Popup 内 dropDownBorder が {TemplateBinding Background} 依存を解消し、
    /// 不透明専用ブラシ（TitleBarDropdownBackgroundBrush / TitleBarDropdownBorderBrush）へ分離され、
    /// キーボードフォーカス時の視覚的変化トリガーを備えていることを検証します（Issue #751）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_NeonComboBoxStyle_ドロップダウン枠が不透明専用ブラシへ分離されフォーカス時枠線トリガーを備えること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string rootDir = FindWorkspaceRoot();
            string commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
            var doc = XDocument.Parse(File.ReadAllText(commonStylesPath));
            var darkDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml")
            };
            var lightDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml")
            };

            // Act
            var sut = doc.Descendants()
                .Single(e => e.Name.LocalName == "Style" &&
                    string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "NeonComboBoxStyle", StringComparison.Ordinal));
            var dropDownBorder = sut.Descendants()
                .Single(e => e.Name.LocalName == "Border" &&
                    string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "dropDownBorder", StringComparison.Ordinal));
            var keyboardFocusedTrigger = sut.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Trigger" &&
                    string.Equals(e.Attribute("Property")?.Value, "IsKeyboardFocused", StringComparison.Ordinal) &&
                    string.Equals(e.Attribute("Value")?.Value, "True", StringComparison.Ordinal));
            var keyboardFocusWithinTrigger = sut.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Trigger" &&
                    string.Equals(e.Attribute("Property")?.Value, "IsKeyboardFocusWithin", StringComparison.Ordinal) &&
                    string.Equals(e.Attribute("Value")?.Value, "True", StringComparison.Ordinal));

            // Assert
            Assert.Equal("{DynamicResource TitleBarDropdownBackgroundBrush}", dropDownBorder.Attribute("Background")?.Value);
            Assert.Equal("{DynamicResource TitleBarDropdownBorderBrush}", dropDownBorder.Attribute("BorderBrush")?.Value);
            Assert.DoesNotContain("TemplateBinding Background", dropDownBorder.ToString(), StringComparison.Ordinal);

            var darkDropdownBg = Assert.IsType<SolidColorBrush>(darkDict["TitleBarDropdownBackgroundBrush"]);
            var lightDropdownBg = Assert.IsType<SolidColorBrush>(lightDict["TitleBarDropdownBackgroundBrush"]);
            Assert.Equal(255, darkDropdownBg.Color.A);
            Assert.Equal(255, lightDropdownBg.Color.A);

            Assert.NotNull(keyboardFocusedTrigger);
            Assert.Contains("{DynamicResource NeonCyanBrush}", keyboardFocusedTrigger!.ToString(), StringComparison.Ordinal);
            Assert.NotNull(keyboardFocusWithinTrigger);
            Assert.Contains("{DynamicResource NeonCyanBrush}", keyboardFocusWithinTrigger!.ToString(), StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// StandardTextBoxStyle および SearchBoxBorderStyle が不透明背景（ControlBackgroundBrush）・CornerRadius=4・
    /// キーボードフォーカス時の NeonCyanBrush 枠線変化を備えていることを検証します（Issue #751）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_StandardTextBoxとSearchBoxBorder_不透明背景とキーボードフォーカス時枠線変化を備えること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string rootDir = FindWorkspaceRoot();
            string commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
            var doc = XDocument.Parse(File.ReadAllText(commonStylesPath));
            var darkDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml")
            };
            var lightDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml")
            };

            // Act
            var sutTextBox = doc.Descendants()
                .Single(e => e.Name.LocalName == "Style" &&
                    string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "StandardTextBoxStyle", StringComparison.Ordinal));
            var sutSearchBorder = doc.Descendants()
                .Single(e => e.Name.LocalName == "Style" &&
                    string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "SearchBoxBorderStyle", StringComparison.Ordinal));

            var textBoxRootBorder = sutTextBox.Descendants()
                .Single(e => e.Name.LocalName == "Border" &&
                    string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "RootBorder", StringComparison.Ordinal));
            var contentHost = sutTextBox.Descendants()
                .Single(e => e.Name.LocalName == "ScrollViewer" &&
                    string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "PART_ContentHost", StringComparison.Ordinal));

            // Assert: StandardTextBoxStyle
            Assert.Equal("{DynamicResource ControlBackgroundBrush}", sutTextBox.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "Background").Attribute("Value")?.Value);
            Assert.Equal("4", textBoxRootBorder.Attribute("CornerRadius")?.Value);
            Assert.Equal("{TemplateBinding ScrollViewer.VerticalScrollBarVisibility}", contentHost.Attribute("VerticalScrollBarVisibility")?.Value);
            Assert.Contains("Property=\"IsKeyboardFocused\" Value=\"True\"", sutTextBox.ToString(), StringComparison.Ordinal);
            Assert.Contains("{DynamicResource NeonCyanBrush}", sutTextBox.ToString(), StringComparison.Ordinal);
            Assert.Contains("Property=\"Validation.HasError\" Value=\"True\"", sutTextBox.ToString(), StringComparison.Ordinal);

            // Assert: SearchBoxBorderStyle
            Assert.Equal("{DynamicResource ControlBackgroundBrush}", sutSearchBorder.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "Background").Attribute("Value")?.Value);
            Assert.Equal("4", sutSearchBorder.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "CornerRadius").Attribute("Value")?.Value);
            var searchFocusTrigger = sutSearchBorder.Descendants()
                .Single(e => e.Name.LocalName == "Trigger" &&
                    string.Equals(e.Attribute("Property")?.Value, "IsKeyboardFocusWithin", StringComparison.Ordinal) &&
                    string.Equals(e.Attribute("Value")?.Value, "True", StringComparison.Ordinal));
            Assert.Contains("{DynamicResource NeonCyanBrush}", searchFocusTrigger.ToString(), StringComparison.Ordinal);

            // 両テーマの ControlBackgroundBrush が不透明であること
            Assert.Equal(255, Assert.IsType<SolidColorBrush>(darkDict["ControlBackgroundBrush"]).Color.A);
            Assert.Equal(255, Assert.IsType<SolidColorBrush>(lightDict["ControlBackgroundBrush"]).Color.A);
        });
    }

    /// <summary>
    /// Presentation/Views 配下の全 ComboBox（全 22 箇所）が NeonComboBoxStyle を DynamicResource 参照しており、
    /// DeviceSyncView.xaml および EqualizerView.xaml に冗長なローカル ComboBoxItem スタイルが残存していないことを検証します（Issue #751）。
    /// </summary>
    [Fact]
    public void Views_全ComboBox統一確認_全22箇所がNeonComboBoxStyleを参照し冗長なローカルComboBoxItemスタイルが残存していないこと()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string viewsDir = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views");
        var viewFiles = Directory.GetFiles(viewsDir, "*.xaml", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Act
        int totalComboBoxCount = 0;
        var unstyledComboBoxes = new List<string>();
        foreach (string file in viewFiles)
        {
            var doc = XDocument.Parse(File.ReadAllText(file), LoadOptions.SetLineInfo);
            foreach (XElement comboBox in doc.Descendants().Where(e => e.Name.LocalName == "ComboBox"))
            {
                totalComboBoxCount++;
                string? styleAttr = comboBox.Attribute("Style")?.Value;
                if (!string.Equals(styleAttr, "{DynamicResource NeonComboBoxStyle}", StringComparison.Ordinal))
                {
                    string fileName = Path.GetFileName(file);
                    int line = GetLineNumber(comboBox);
                    unstyledComboBoxes.Add($"{fileName}({line}): Style='{styleAttr ?? "(未指定)"}'");
                }
            }
        }

        string deviceSyncXaml = File.ReadAllText(Path.Combine(viewsDir, "DeviceSyncView.xaml"));
        string equalizerXaml = File.ReadAllText(Path.Combine(viewsDir, "EqualizerView.xaml"));

        // Assert
        Assert.True(totalComboBoxCount >= 22, $"ComboBox 総数が想定（22箇所以上）を下回っています: {totalComboBoxCount}");
        Assert.True(
            unstyledComboBoxes.Count == 0,
            $"NeonComboBoxStyle 未適用の ComboBox が {unstyledComboBoxes.Count} 件あります:{Environment.NewLine}{string.Join(Environment.NewLine, unstyledComboBoxes)}");
        Assert.DoesNotContain("TargetType=\"ComboBoxItem\"", deviceSyncXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("TargetType=\"ComboBoxItem\"", equalizerXaml, StringComparison.Ordinal);
    }

    /// <summary>
    /// Presentation/Views 配下の全 TextBox（全 19 箇所）が StandardTextBoxStyle または SearchBoxTextBoxStyle を
    /// DynamicResource 参照しており、InputBox.xaml からローカル InputDialogTextBoxStyle が撤去され、
    /// 各検索ボックス外枠が SearchBoxBorderStyle で統一されていることを検証します（Issue #751）。
    /// </summary>
    [Fact]
    public void Views_全TextBoxおよび検索ボックス統一確認_全19箇所が共通入力スタイルを参照しローカル定義が撤去されていること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string viewsDir = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views");
        var viewFiles = Directory.GetFiles(viewsDir, "*.xaml", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        string[] searchBoxViews =
        [
            "AllSongsView.xaml",
            "FavoritesView.xaml",
            "PlaylistSelectorView.xaml",
            "PlaylistSelectionDialog.xaml",
            "ArtistsView.xaml",
            "LibraryView.xaml",
            "RecentView.xaml",
            "SmartTagsView.xaml"
        ];

        // Act
        int totalTextBoxCount = 0;
        var unstyledTextBoxes = new List<string>();
        foreach (string file in viewFiles)
        {
            var doc = XDocument.Parse(File.ReadAllText(file), LoadOptions.SetLineInfo);
            foreach (XElement textBox in doc.Descendants().Where(e => e.Name.LocalName == "TextBox"))
            {
                totalTextBoxCount++;
                string? styleAttr = textBox.Attribute("Style")?.Value;
                bool isStandard = string.Equals(styleAttr, "{DynamicResource StandardTextBoxStyle}", StringComparison.Ordinal);
                bool isSearchInner = string.Equals(styleAttr, "{DynamicResource SearchBoxTextBoxStyle}", StringComparison.Ordinal);
                if (!isStandard && !isSearchInner)
                {
                    string fileName = Path.GetFileName(file);
                    int line = GetLineNumber(textBox);
                    unstyledTextBoxes.Add($"{fileName}({line}): Style='{styleAttr ?? "(未指定)"}'");
                }
            }
        }

        string inputBoxXaml = File.ReadAllText(Path.Combine(viewsDir, "InputBox.xaml"));
        HashSet<string> inputBoxLocalKeys = ExtractDefinedResourceKeys(inputBoxXaml);

        // Assert
        Assert.True(totalTextBoxCount >= 19, $"TextBox 総数が想定（19箇所以上）を下回っています: {totalTextBoxCount}");
        Assert.True(
            unstyledTextBoxes.Count == 0,
            $"共通スタイル未適用の TextBox が {unstyledTextBoxes.Count} 件あります:{Environment.NewLine}{string.Join(Environment.NewLine, unstyledTextBoxes)}");
        Assert.DoesNotContain("InputDialogTextBoxStyle", inputBoxLocalKeys);

        foreach (string searchView in searchBoxViews)
        {
            string content = File.ReadAllText(Path.Combine(viewsDir, searchView));
            Assert.Contains("{DynamicResource SearchBoxBorderStyle}", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// CommonControlStyles.xaml にバッジ・タグチップ・タブバー・セグメント切替・リストアイテム行・重複ユーティリティの
    /// 共通 10 スタイルが定義され、Dark/Light 両テーマで解決でき、角丸・フォーカス・無効状態・トリガー条件を満たすことを検証します（Issue #752）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_バッジタブセグメントリスト行ユーティリティ10スタイル_両テーマで解決でき仕様通り定義されていること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
        XDocument commonDoc = XDocument.Parse(File.ReadAllText(commonStylesPath));
        string[] expectedKeys =
        [
            "FormatBadgeBorderStyle",
            "StatusBadgeBorderStyle",
            "TagChipBorderStyle",
            "UnderlineTabButtonStyle",
            "SegmentToggleRadioButtonStyle",
            "SegmentToggleButtonStyle",
            "StandardListBoxItemStyle",
            "ColumnHeaderTextStyle",
            "CompactGaugeProgressBarStyle",
            "NeonVerticalSliderStyle"
        ];

        // Act & Assert
        WpfStaTestHelper.RunInStaThread(() =>
        {
            var darkDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml", UriKind.Absolute)
            };
            var lightDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml", UriKind.Absolute)
            };
            var sut = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml", UriKind.Absolute)
            };

            foreach (string key in expectedKeys)
            {
                Assert.True(sut.Contains(key), $"CommonControlStyles.xaml に '{key}' が定義されていません。");
                Assert.IsType<Style>(sut[key]);
            }

            // 角丸規約確認（標準 4、ピル型タグチップ 12）
            XElement formatBadge = commonDoc.Descendants().Single(e => e.Name.LocalName == "Style" && e.Attribute(XamlNamespace + "Key")?.Value == "FormatBadgeBorderStyle");
            XElement statusBadge = commonDoc.Descendants().Single(e => e.Name.LocalName == "Style" && e.Attribute(XamlNamespace + "Key")?.Value == "StatusBadgeBorderStyle");
            XElement tagChip = commonDoc.Descendants().Single(e => e.Name.LocalName == "Style" && e.Attribute(XamlNamespace + "Key")?.Value == "TagChipBorderStyle");
            Assert.Equal("4", formatBadge.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "CornerRadius").Attribute("Value")?.Value);
            Assert.Equal("4", statusBadge.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "CornerRadius").Attribute("Value")?.Value);
            Assert.Equal("12", tagChip.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "CornerRadius").Attribute("Value")?.Value);

            // インタラクティブスタイルに IsKeyboardFocused / IsEnabled="False" トリガーが存在すること
            string[] interactiveKeys =
            [
                "UnderlineTabButtonStyle",
                "SegmentToggleRadioButtonStyle",
                "SegmentToggleButtonStyle",
                "StandardListBoxItemStyle",
                "NeonVerticalSliderStyle"
            ];
            foreach (string key in interactiveKeys)
            {
                XElement styleEl = commonDoc.Descendants().Single(e => e.Name.LocalName == "Style" && e.Attribute(XamlNamespace + "Key")?.Value == key);
                string xml = styleEl.ToString();
                Assert.Contains("IsKeyboardFocused", xml, StringComparison.Ordinal);
                Assert.Contains("IsEnabled", xml, StringComparison.Ordinal);
            }

            // StandardListBoxItemStyle の基本属性と角丸 4・ゼブラ/ホバー/選択トリガー検証
            XElement listItemStyle = commonDoc.Descendants().Single(e => e.Name.LocalName == "Style" && e.Attribute(XamlNamespace + "Key")?.Value == "StandardListBoxItemStyle");
            Assert.Equal("Stretch", listItemStyle.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "HorizontalContentAlignment").Attribute("Value")?.Value);
            Assert.Contains("CornerRadius=\"4\"", listItemStyle.ToString(), StringComparison.Ordinal);
            Assert.Contains("AlternationIndex", listItemStyle.ToString(), StringComparison.Ordinal);
            Assert.Contains("IsMouseOver", listItemStyle.ToString(), StringComparison.Ordinal);
            Assert.Contains("IsSelected", listItemStyle.ToString(), StringComparison.Ordinal);

            // 両テーマでステータスバッジ用の主要ブラシが解決できること
            Assert.IsType<SolidColorBrush>(darkDict["ControlBackgroundBrush"]);
            Assert.IsType<SolidColorBrush>(darkDict["NeonCyanBrush"]);
            Assert.IsType<SolidColorBrush>(lightDict["ControlBackgroundBrush"]);
            Assert.IsType<SolidColorBrush>(lightDict["NeonCyanBrush"]);

            // FormatBadgeBorderStyle の空文字 Tag 時自動非表示（Visibility.Collapsed）検証
            var merged = new ResourceDictionary();
            merged.MergedDictionaries.Add(darkDict);
            merged.MergedDictionaries.Add(sut);
            var badge = new System.Windows.Controls.Border
            {
                Resources = merged,
                Style = (Style)sut["FormatBadgeBorderStyle"],
                Tag = string.Empty
            };
            Assert.Equal(Visibility.Collapsed, badge.Visibility);
            badge.Tag = "FLAC";
            Assert.Equal(Visibility.Visible, badge.Visibility);

            // NeonVerticalSliderStyle の Thumb テンプレートが BorderThickness を TemplateBinding していること（PR #769 レビュー指摘回帰検証）
            XElement sliderStyle = commonDoc.Descendants().Single(e => e.Name.LocalName == "Style" && e.Attribute(XamlNamespace + "Key")?.Value == "NeonVerticalSliderStyle");
            XElement thumbTemplate = sliderStyle.Descendants().Single(e => e.Name.LocalName == "ControlTemplate" && e.Attribute("TargetType")?.Value == "Thumb");
            XElement thumbBorder = thumbTemplate.Descendants().Single(e => e.Name.LocalName == "Border");
            Assert.Equal("{TemplateBinding BorderThickness}", thumbBorder.Attribute("BorderThickness")?.Value);

            // UnderlineTabButtonStyle / SegmentToggleButtonStyle の Tag=bool 実 WPF トリガー切替検証（PR #769 レビュー指摘回帰検証）
            var expectedSecondary = (SolidColorBrush)darkDict["SecondaryTextForegroundBrush"];
            var expectedNeonCyan = (SolidColorBrush)darkDict["NeonCyanBrush"];
            var expectedInverse = (SolidColorBrush)darkDict["InverseTextForegroundBrush"];
            var expectedControlBg = (SolidColorBrush)darkDict["ControlBackgroundBrush"];

            var underlineTab = new System.Windows.Controls.Button
            {
                Resources = merged,
                Style = (Style)sut["UnderlineTabButtonStyle"],
                Tag = false
            };
            Assert.True(underlineTab.ApplyTemplate());
            Assert.Equal(expectedSecondary.Color, Assert.IsType<SolidColorBrush>(underlineTab.Foreground).Color);
            underlineTab.Tag = true;
            Assert.Equal(expectedNeonCyan.Color, Assert.IsType<SolidColorBrush>(underlineTab.Foreground).Color);
            Assert.Equal(expectedNeonCyan.Color, Assert.IsType<SolidColorBrush>(underlineTab.BorderBrush).Color);

            var segmentButton = new System.Windows.Controls.Button
            {
                Resources = merged,
                Style = (Style)sut["SegmentToggleButtonStyle"],
                Tag = false
            };
            Assert.True(segmentButton.ApplyTemplate());
            var segmentRootBorder = Assert.IsType<System.Windows.Controls.Border>(segmentButton.Template.FindName("RootBorder", segmentButton));
            Assert.Equal(expectedControlBg.Color, Assert.IsType<SolidColorBrush>(segmentRootBorder.Background).Color);
            Assert.Equal(expectedSecondary.Color, Assert.IsType<SolidColorBrush>(segmentButton.Foreground).Color);
            segmentButton.Tag = true;
            Assert.Equal(expectedNeonCyan.Color, Assert.IsType<SolidColorBrush>(segmentRootBorder.Background).Color);
            Assert.Equal(expectedNeonCyan.Color, Assert.IsType<SolidColorBrush>(segmentRootBorder.BorderBrush).Color);
            Assert.Equal(expectedInverse.Color, Assert.IsType<SolidColorBrush>(segmentButton.Foreground).Color);
        });
    }

    /// <summary>
    /// バッジ・タグチップ・タブバー・セグメント切替・リストアイテム行・重複ユーティリティスタイルが
    /// 各 View/Dialog から DynamicResource で統一参照され、重複ローカル定義が撤去されていることを検証します（Issue #752）。
    /// </summary>
    [Fact]
    public void Views_Issue752共通スタイル統一確認_重複定義が撤去され対象画面がDynamicResourceで共通スタイルを参照していること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string appDir = Path.Combine(rootDir, "AudioEffector");
        string viewsDir = Path.Combine(appDir, "Presentation", "Views");

        // Act
        string appXaml = File.ReadAllText(Path.Combine(appDir, "App.xaml"));
        string equalizerXaml = File.ReadAllText(Path.Combine(viewsDir, "EqualizerView.xaml"));
        string mainWindowXaml = File.ReadAllText(Path.Combine(viewsDir, "MainWindow.xaml"));
        string libraryStatsXaml = File.ReadAllText(Path.Combine(viewsDir, "LibraryStatsView.xaml"));
        string listeningStatsXaml = File.ReadAllText(Path.Combine(viewsDir, "ListeningStatsView.xaml"));
        string smartTagsXaml = File.ReadAllText(Path.Combine(viewsDir, "SmartTagsView.xaml"));

        // Assert: 重複ユーティリティのローカル定義撤去と DynamicResource 参照
        Assert.DoesNotContain("NeonVerticalSliderStyle", ExtractDefinedResourceKeys(appXaml));
        Assert.DoesNotContain("NeonVerticalSliderStyle", ExtractDefinedResourceKeys(equalizerXaml));
        Assert.Contains("{DynamicResource NeonVerticalSliderStyle}", equalizerXaml, StringComparison.Ordinal);

        string[] columnHeaderViews = ["AlbumDetailView.xaml", "AllSongsView.xaml", "FavoritesView.xaml", "PlaylistSelectorView.xaml", "LibraryView.xaml", "RecentView.xaml"];
        foreach (string view in columnHeaderViews)
        {
            string content = File.ReadAllText(Path.Combine(viewsDir, view));
            HashSet<string> localKeys = ExtractDefinedResourceKeys(content);
            Assert.DoesNotContain("ColumnHeaderTextStyle", localKeys);
            Assert.DoesNotContain("RecentHeaderTextStyle", localKeys);
            Assert.Contains("{DynamicResource ColumnHeaderTextStyle}", content, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("StatsGaugeProgressBarStyle", ExtractDefinedResourceKeys(libraryStatsXaml));
        Assert.DoesNotContain("TopTrackProgressBarStyle", ExtractDefinedResourceKeys(listeningStatsXaml));
        Assert.Contains("{DynamicResource CompactGaugeProgressBarStyle}", libraryStatsXaml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource CompactGaugeProgressBarStyle}", listeningStatsXaml, StringComparison.Ordinal);

        // Assert: タブバー・セグメント切替の統一
        Assert.Contains("{DynamicResource UnderlineTabButtonStyle}", mainWindowXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("StatsSegmentRadioButtonStyle", ExtractDefinedResourceKeys(libraryStatsXaml));
        Assert.DoesNotContain("StatsCompactToggleRadioButtonStyle", ExtractDefinedResourceKeys(libraryStatsXaml));
        Assert.Contains("{DynamicResource SegmentToggleRadioButtonStyle}", libraryStatsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("MatchModeSegmentButtonStyle", ExtractDefinedResourceKeys(smartTagsXaml));
        Assert.Contains("{DynamicResource SegmentToggleButtonStyle}", smartTagsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("EqTabButtonBaseStyle", ExtractDefinedResourceKeys(equalizerXaml));
        Assert.DoesNotContain("EqSlotButtonBaseStyle", ExtractDefinedResourceKeys(equalizerXaml));
        Assert.Contains("{DynamicResource SegmentToggleButtonStyle}", equalizerXaml, StringComparison.Ordinal);

        // Assert: バッジ・タグチップの統一
        string[] formatBadgeViews =
        [
            "AllSongsView.xaml",
            "FavoritesView.xaml",
            "PlaylistSelectorView.xaml",
            "AlbumDetailView.xaml",
            "LibraryView.xaml",
            "LyricsView.xaml",
            "LrcGeneratorView.xaml",
            "MainWindow.xaml",
            "TitleBarView.xaml",
            "CommandPaletteOverlayView.xaml"
        ];
        foreach (string view in formatBadgeViews)
        {
            string content = File.ReadAllText(Path.Combine(viewsDir, view));
            Assert.Contains("{DynamicResource FormatBadgeBorderStyle}", content, StringComparison.Ordinal);
        }

        string[] statusBadgeViews =
        [
            "StatusBarView.xaml",
            "CommandPaletteOverlayView.xaml",
            "TrackPropertiesDialog.xaml",
            "McpServerStatusDialog.xaml",
            "ListeningStatsView.xaml",
            "SmartTagsView.xaml",
            "DeviceSyncView.xaml"
        ];
        foreach (string view in statusBadgeViews)
        {
            string content = File.ReadAllText(Path.Combine(viewsDir, view));
            Assert.Contains("{DynamicResource StatusBadgeBorderStyle}", content, StringComparison.Ordinal);
        }

        Assert.Contains("{DynamicResource TagChipBorderStyle}", smartTagsXaml, StringComparison.Ordinal);

        // Assert: リストアイテム行の統一
        string[] listItemViews =
        [
            "AlbumDetailView.xaml",
            "AllSongsView.xaml",
            "FavoritesView.xaml",
            "PlaylistSelectorView.xaml",
            "PlaylistSelectionDialog.xaml",
            "ArtistsView.xaml",
            "RecentView.xaml",
            "LrcGeneratorView.xaml",
            "SettingsDialog.xaml",
            "DeviceSyncView.xaml"
        ];
        foreach (string view in listItemViews)
        {
            string content = File.ReadAllText(Path.Combine(viewsDir, view));
            Assert.Contains("{DynamicResource StandardListBoxItemStyle}", content, StringComparison.Ordinal);
        }
    }

    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly HashSet<string> DisallowedNamedColors = typeof(Colors)
        .GetProperties(BindingFlags.Public | BindingFlags.Static)
        .Select(p => p.Name)
        .Where(name => !string.Equals(name, nameof(Colors.Transparent), StringComparison.Ordinal))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex HexColorValueRegex = new(
        @"^#(?:[0-9A-Fa-f]{3}|[0-9A-Fa-f]{4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$",
        RegexOptions.Compiled);

    private static readonly Regex ResourceExtensionStartRegex = new(
        @"\{\s*(DynamicResource|StaticResource)(?=\s|\{)",
        RegexOptions.Compiled);

    private static readonly HashSet<string> ColorPropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Background",
        "Foreground",
        "BorderBrush",
        "Fill",
        "Stroke",
        "Color",
        "CaretBrush",
        "SelectionBrush",
        "OpacityMask",
        "To",
        "From"
    };

    private static readonly string[] ColorPropertySuffixes =
    [
        "Brush",
        "Color",
        "Background",
        "Foreground",
        "Fill",
        "Stroke"
    ];

    private static readonly HashSet<string> NonColorTextAttributeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Text",
        "ToolTip",
        "Content",
        "Header",
        "Tag",
        "CommandParameter",
        "StringFormat",
        "Data",
        "Name",
        "Key",
        "Title"
    };

    internal sealed record ThemeKeyComparisonResult(
        IReadOnlyList<string> OnlyInDark,
        IReadOnlyList<string> OnlyInLight)
    {
        public bool IsMatch => OnlyInDark.Count == 0 && OnlyInLight.Count == 0;

        public string FormatMessage()
        {
            var lines = new List<string>();
            if (OnlyInDark.Count > 0)
            {
                lines.Add($"DarkTheme.xaml にのみ存在（LightTheme.xaml に不足）[{OnlyInDark.Count}件]: {string.Join(", ", OnlyInDark)}");
            }

            if (OnlyInLight.Count > 0)
            {
                lines.Add($"LightTheme.xaml にのみ存在（DarkTheme.xaml に不足）[{OnlyInLight.Count}件]: {string.Join(", ", OnlyInLight)}");
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    internal static IReadOnlyList<string> FindHardcodedColorViolations(string filePath, string xamlContent)
    {
        var doc = XDocument.Parse(xamlContent, LoadOptions.SetLineInfo);
        var violations = new List<string>();

        foreach (XElement element in doc.Descendants())
        {
            string elementName = element.Name.LocalName;

            if ((string.Equals(elementName, "Color", StringComparison.Ordinal) ||
                 string.Equals(elementName, "SolidColorBrush", StringComparison.Ordinal)) &&
                !element.HasElements)
            {
                string textValue = element.Value.Trim();
                if (TryClassifyHardcodedColor(textValue, out string colorKind))
                {
                    int line = GetLineNumber(element);
                    violations.Add(
                        $"{filePath}({line}): <{elementName}> 要素にハードコード色（{colorKind}） '{textValue}' が直書きされています。DarkTheme.xaml / LightTheme.xaml のテーマトークン（{{DynamicResource ...}}）を使用してください。");
                }
            }

            string? setterProperty = string.Equals(elementName, "Setter", StringComparison.Ordinal)
                ? element.Attribute("Property")?.Value
                : null;

            foreach (XAttribute attr in element.Attributes())
            {
                if (attr.IsNamespaceDeclaration)
                {
                    continue;
                }

                string attrName = attr.Name.LocalName;
                string rawValue = attr.Value.Trim();
                if (string.IsNullOrEmpty(rawValue) || rawValue.StartsWith('{'))
                {
                    continue;
                }

                bool isSetterValue = string.Equals(elementName, "Setter", StringComparison.Ordinal) &&
                    string.Equals(attrName, "Value", StringComparison.Ordinal);

                bool checkNamedColor;
                bool checkHexColor;
                string targetLabel;

                if (isSetterValue)
                {
                    bool isColorSetter = !string.IsNullOrEmpty(setterProperty) && IsColorPropertyName(setterProperty);
                    checkNamedColor = isColorSetter;
                    checkHexColor = true;
                    targetLabel = string.IsNullOrEmpty(setterProperty)
                        ? "Setter.Value"
                        : $"Setter[Property={setterProperty}].Value";
                }
                else if (IsColorPropertyName(attrName))
                {
                    checkNamedColor = true;
                    checkHexColor = true;
                    targetLabel = $"{elementName}.{attrName}";
                }
                else
                {
                    checkNamedColor = false;
                    checkHexColor = !NonColorTextAttributeNames.Contains(attrName);
                    targetLabel = $"{elementName}.{attrName}";
                }

                if (TryClassifyHardcodedColor(rawValue, out string colorKind, checkHexColor, checkNamedColor))
                {
                    int line = GetLineNumber(attr, element);
                    violations.Add(
                        $"{filePath}({line}): 属性 {targetLabel} にハードコード色（{colorKind}） '{rawValue}' が直書きされています。DarkTheme.xaml / LightTheme.xaml のテーマトークン（{{DynamicResource ...}}）を使用してください。");
                }
            }
        }

        return violations;
    }

    internal static IReadOnlyList<string> FindUndefinedResourceReferences(
        string filePath,
        string xamlContent,
        IReadOnlySet<string> sharedDefinedKeys)
    {
        var doc = XDocument.Parse(xamlContent, LoadOptions.SetLineInfo);
        var availableKeys = new HashSet<string>(sharedDefinedKeys, StringComparer.Ordinal);
        foreach (string localKey in ExtractDefinedResourceKeys(doc))
        {
            availableKeys.Add(localKey);
        }

        var violations = new List<string>();

        foreach (XElement element in doc.Descendants())
        {
            string elementName = element.Name.LocalName;
            if (string.Equals(elementName, "DynamicResource", StringComparison.Ordinal) ||
                string.Equals(elementName, "DynamicResourceExtension", StringComparison.Ordinal) ||
                string.Equals(elementName, "StaticResource", StringComparison.Ordinal) ||
                string.Equals(elementName, "StaticResourceExtension", StringComparison.Ordinal))
            {
                string refKind = elementName.StartsWith("Dynamic", StringComparison.Ordinal)
                    ? "DynamicResource"
                    : "StaticResource";
                string? key = element.Attribute("ResourceKey")?.Value.Trim();
                if (!string.IsNullOrEmpty(key) && !key.StartsWith('{') && !availableKeys.Contains(key))
                {
                    int line = GetLineNumber(element);
                    violations.Add(
                        $"{filePath}({line}): 未定義の {refKind} キー '{key}' が参照されています。テーマ辞書・共通リソース辞書またはローカルリソースに定義してください。");
                }
            }

            foreach (XAttribute attr in element.Attributes())
            {
                if (attr.IsNamespaceDeclaration)
                {
                    continue;
                }

                string value = attr.Value;
                if (!value.Contains("Resource", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var (refKind, key) in ExtractResourceReferencesFromMarkup(value))
                {
                    if (!availableKeys.Contains(key))
                    {
                        int line = GetLineNumber(attr, element);
                        violations.Add(
                            $"{filePath}({line}): 未定義の {refKind} キー '{key}' が参照されています（属性: {elementName}.{attr.Name.LocalName}）。テーマ辞書・共通リソース辞書またはローカルリソースに定義してください。");
                    }
                }
            }
        }

        return violations;
    }

    internal static ThemeKeyComparisonResult CompareThemeResourceKeys(
        IReadOnlyCollection<string> darkKeys,
        IReadOnlyCollection<string> lightKeys)
    {
        var darkSet = new HashSet<string>(darkKeys, StringComparer.Ordinal);
        var lightSet = new HashSet<string>(lightKeys, StringComparer.Ordinal);

        var onlyInDark = darkSet
            .Except(lightSet, StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
        var onlyInLight = lightSet
            .Except(darkSet, StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        return new ThemeKeyComparisonResult(onlyInDark, onlyInLight);
    }

    internal static HashSet<string> ExtractDefinedResourceKeys(string xamlContent)
    {
        return ExtractDefinedResourceKeys(XDocument.Parse(xamlContent, LoadOptions.None));
    }

    private static HashSet<string> ExtractDefinedResourceKeys(XDocument doc)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement element in doc.Descendants())
        {
            foreach (XAttribute attr in element.Attributes())
            {
                if (attr.Name == XamlNamespace + "Key")
                {
                    string key = attr.Value.Trim();
                    if (!string.IsNullOrEmpty(key) && !key.StartsWith('{'))
                    {
                        keys.Add(key);
                    }
                }
            }
        }

        return keys;
    }

    private static List<(string ReferenceKind, string Key)> ExtractResourceReferencesFromMarkup(string attributeValue)
    {
        var results = new List<(string ReferenceKind, string Key)>();
        foreach (Match match in ResourceExtensionStartRegex.Matches(attributeValue))
        {
            string refKind = match.Groups[1].Value;
            int index = match.Index + match.Length;

            while (index < attributeValue.Length && char.IsWhiteSpace(attributeValue[index]))
            {
                index++;
            }

            if (index >= attributeValue.Length)
            {
                continue;
            }

            // {DynamicResource {x:Static ...}} / {StaticResource {x:Type ...}} 等のネスト式キーはシステム/型参照のため除外
            if (attributeValue[index] == '{')
            {
                continue;
            }

            // ResourceKey=... 形式に対応
            const string resourceKeyPrefix = "ResourceKey";
            if (attributeValue.AsSpan(index).StartsWith(resourceKeyPrefix, StringComparison.Ordinal))
            {
                int afterPrefix = index + resourceKeyPrefix.Length;
                while (afterPrefix < attributeValue.Length && char.IsWhiteSpace(attributeValue[afterPrefix]))
                {
                    afterPrefix++;
                }

                if (afterPrefix < attributeValue.Length && attributeValue[afterPrefix] == '=')
                {
                    index = afterPrefix + 1;
                    while (index < attributeValue.Length && char.IsWhiteSpace(attributeValue[index]))
                    {
                        index++;
                    }

                    if (index >= attributeValue.Length || attributeValue[index] == '{')
                    {
                        continue;
                    }
                }
            }

            string key;
            if (attributeValue[index] == '\'' || attributeValue[index] == '"')
            {
                char quote = attributeValue[index];
                index++;
                int start = index;
                while (index < attributeValue.Length && attributeValue[index] != quote)
                {
                    index++;
                }

                key = attributeValue[start..index].Trim();
            }
            else
            {
                int start = index;
                while (index < attributeValue.Length &&
                       attributeValue[index] != '}' &&
                       attributeValue[index] != ',' &&
                       !char.IsWhiteSpace(attributeValue[index]))
                {
                    index++;
                }

                key = attributeValue[start..index].Trim();
            }

            if (!string.IsNullOrEmpty(key))
            {
                results.Add((refKind, key));
            }
        }

        return results;
    }

    private static bool TryClassifyHardcodedColor(
        string value,
        out string colorKind,
        bool checkHex = true,
        bool checkNamed = true)
    {
        if (checkHex && HexColorValueRegex.IsMatch(value))
        {
            colorKind = "HEX";
            return true;
        }

        if (checkNamed && DisallowedNamedColors.Contains(value))
        {
            colorKind = "名前付き色";
            return true;
        }

        colorKind = string.Empty;
        return false;
    }

    private static bool IsColorPropertyName(string propertyName)
    {
        string shortName = propertyName;
        int lastDot = propertyName.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < propertyName.Length - 1)
        {
            shortName = propertyName[(lastDot + 1)..];
        }

        if (ColorPropertyNames.Contains(shortName))
        {
            return true;
        }

        foreach (string suffix in ColorPropertySuffixes)
        {
            if (shortName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static int GetLineNumber(IXmlLineInfo primary, IXmlLineInfo? fallback = null)
    {
        if (primary.HasLineInfo())
        {
            return primary.LineNumber;
        }

        if (fallback != null && fallback.HasLineInfo())
        {
            return fallback.LineNumber;
        }

        return 0;
    }

    private static List<string> GetTargetViewAndAppXamlFiles(string rootDir)
    {
        var appDir = Path.Combine(rootDir, "AudioEffector");
        return new[] { Path.Combine(appDir, "App.xaml") }
            .Concat(Directory.GetFiles(Path.Combine(appDir, "Presentation", "Views"), "*.xaml", SearchOption.AllDirectories))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static HashSet<string> CollectSharedDefinedResourceKeys(string rootDir)
    {
        var appDir = Path.Combine(rootDir, "AudioEffector");
        string[] sharedResourceFiles =
        [
            Path.Combine(appDir, "Presentation", "Themes", "DarkTheme.xaml"),
            Path.Combine(appDir, "Presentation", "Themes", "LightTheme.xaml"),
            Path.Combine(appDir, "App.xaml"),
            Path.Combine(appDir, "Presentation", "Themes", "CommonControlStyles.xaml"),
            Path.Combine(appDir, "Presentation", "Themes", "ScrollBarResources.xaml"),
            Path.Combine(appDir, "Presentation", "Themes", "TitleBarResources.xaml"),
            Path.Combine(appDir, "Presentation", "Themes", "SpectrumAnalyzerResources.xaml"),
            Path.Combine(appDir, "Presentation", "Themes", "Icons.xaml")
        ];

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in sharedResourceFiles)
        {
            Assert.True(File.Exists(file), $"共通リソース辞書が見つかりません: {file}");
            foreach (string key in ExtractDefinedResourceKeys(File.ReadAllText(file)))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    /// <summary>
    /// Dark / Light 両テーマにおいて、背景なし・明背景・暗背景・高彩度背景と TabBackgroundOverlay(0.45) の合成下で、
    /// SurfaceCardBrush / SurfacePanelBrush / MetallicCardBackgroundBrush 上の文字およびアクセント色の WCAG コントラスト比が
    /// 実用的な視認性基準を満たしていることを検証します（Issue #755）。
    /// </summary>
    [Fact]
    public void Theme_透過サーフェスコントラスト検証_DarkおよびLight両テーマで明暗および高彩度背景上の可読性基準を満たすこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };
            const double overlayOpacity = 0.45;

            Color?[] backdrops =
            [
                null,                                // 背景画像なし（PanelBackgroundColor ベース）
                Color.FromRgb(0xFF, 0xFF, 0xFF),     // 明背景
                Color.FromRgb(0x00, 0x00, 0x00),     // 暗背景
                Color.FromRgb(0x00, 0xE5, 0xFF),     // 高彩度シアン背景
                Color.FromRgb(0xFF, 0xE6, 0x00)      // 高彩度イエロー背景
            ];

            (string Name, ResourceDictionary Dict)[] themes =
            [
                ("Dark", darkDict),
                ("Light", lightDict)
            ];

            // Act & Assert
            foreach (var (themeName, dict) in themes)
            {
                var windowBg = (Color)dict["WindowBackgroundColor"];
                var panelBase = (Color)dict["PanelBackgroundColor"];
                var textColor = (Color)dict["TextForegroundColor"];
                var secondaryColor = (Color)dict["SecondaryTextForegroundColor"];
                var accentColor = (Color)dict["NeonCyanColor"];

                var metallic = Assert.IsType<LinearGradientBrush>(dict["MetallicCardBackgroundBrush"]);
                (string SurfaceName, Color SurfaceColor)[] surfaces =
                [
                    ("SurfaceCardColor", (Color)dict["SurfaceCardColor"]),
                    ("SurfacePanelColor", (Color)dict["SurfacePanelColor"]),
                    ("MetallicCardTopStop", metallic.GradientStops[0].Color)
                ];

                var overlayColor = Color.FromArgb((byte)Math.Round(overlayOpacity * 255.0), windowBg.R, windowBg.G, windowBg.B);

                foreach (Color? backdrop in backdrops)
                {
                    Color baseBg = backdrop.HasValue ? AlphaBlend(overlayColor, backdrop.Value) : panelBase;
                    foreach (var (surfaceName, surfaceColor) in surfaces)
                    {
                        Color effectiveBg = AlphaBlend(surfaceColor, baseBg);
                        double textContrast = CalculateContrastRatio(textColor, effectiveBg);
                        double secondaryContrast = CalculateContrastRatio(secondaryColor, effectiveBg);
                        double accentContrast = CalculateContrastRatio(accentColor, effectiveBg);

                        string backdropLabel = backdrop.HasValue
                            ? backdrop.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            : "None";

                        Assert.True(
                            textContrast >= 7.0,
                            $"{themeName} / {surfaceName} / backdrop={backdropLabel} の主要文字コントラスト比が不足しています ({textContrast:F2})。");
                        Assert.True(
                            secondaryContrast >= 3.5,
                            $"{themeName} / {surfaceName} / backdrop={backdropLabel} の補足文字コントラスト比が不足しています ({secondaryContrast:F2})。");
                        Assert.True(
                            accentContrast >= 3.0,
                            $"{themeName} / {surfaceName} / backdrop={backdropLabel} のアクセント色コントラスト比が不足しています ({accentContrast:F2})。");
                    }
                }
            }
        });
    }

    /// <summary>
    /// 状態オーバーレイ用デザイントークン（StateHoverOverlay / StateSelectedOverlay / StatePressedOverlay）の
    /// Color・SolidColorBrush 3 ペア（6 キー）が DarkTheme / LightTheme 両方に半透明（0 &lt; A &lt; 255）で定義され、
    /// 既存の ControlBackgroundHighlightColor / ControlBackgroundHighlightBrush が完全不透明（0xFF）を維持していることを検証します（Issue #828）。
    /// </summary>
    [Fact]
    public void Theme_状態オーバーレイトークン確認_両テーマに3ペアが半透明で定義されControlBackgroundHighlightBrushは不透明を維持すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var darkUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml");
            var lightUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml");
            string[] stateOverlayBaseNames =
            [
                "StateHoverOverlay",
                "StateSelectedOverlay",
                "StatePressedOverlay"
            ];

            // Act
            var sut = new ResourceDictionary { Source = darkUri };
            var lightDict = new ResourceDictionary { Source = lightUri };

            // Assert
            foreach (string baseName in stateOverlayBaseNames)
            {
                string colorKey = $"{baseName}Color";
                string brushKey = $"{baseName}Brush";

                Assert.True(sut.Contains(colorKey), $"DarkTheme.xaml に '{colorKey}' が定義されていません。");
                Assert.True(lightDict.Contains(colorKey), $"LightTheme.xaml に '{colorKey}' が定義されていません。");
                Assert.True(sut.Contains(brushKey), $"DarkTheme.xaml に '{brushKey}' が定義されていません。");
                Assert.True(lightDict.Contains(brushKey), $"LightTheme.xaml に '{brushKey}' が定義されていません。");

                var darkColor = Assert.IsType<Color>(sut[colorKey]);
                var lightColor = Assert.IsType<Color>(lightDict[colorKey]);
                var darkBrush = Assert.IsType<SolidColorBrush>(sut[brushKey]);
                var lightBrush = Assert.IsType<SolidColorBrush>(lightDict[brushKey]);

                Assert.Equal(darkColor, darkBrush.Color);
                Assert.Equal(lightColor, lightBrush.Color);

                // 両テーマとも厳密に半透明（0 < A < 255）であること
                Assert.InRange(darkColor.A, (byte)1, (byte)254);
                Assert.InRange(lightColor.A, (byte)1, (byte)254);
                Assert.InRange(darkBrush.Color.A, (byte)1, (byte)254);
                Assert.InRange(lightBrush.Color.A, (byte)1, (byte)254);

                // Dark テーマは白ベース、Light テーマは黒ベースであること
                Assert.Equal(0xFF, darkColor.R);
                Assert.Equal(0xFF, darkColor.G);
                Assert.Equal(0xFF, darkColor.B);
                Assert.Equal(0x00, lightColor.R);
                Assert.Equal(0x00, lightColor.G);
                Assert.Equal(0x00, lightColor.B);
            }

            // 状態強度の段階関係（Dark: Pressed < Hover < Selected、Light: Hover < Selected < Pressed）
            var darkHover = (Color)sut["StateHoverOverlayColor"];
            var darkSelected = (Color)sut["StateSelectedOverlayColor"];
            var darkPressed = (Color)sut["StatePressedOverlayColor"];
            Assert.True(darkPressed.A < darkHover.A && darkHover.A < darkSelected.A,
                $"DarkTheme の状態オーバーレイ強度順序が不正です (Pressed={darkPressed.A}, Hover={darkHover.A}, Selected={darkSelected.A})。");

            var lightHover = (Color)lightDict["StateHoverOverlayColor"];
            var lightSelected = (Color)lightDict["StateSelectedOverlayColor"];
            var lightPressed = (Color)lightDict["StatePressedOverlayColor"];
            Assert.True(lightHover.A < lightSelected.A && lightSelected.A < lightPressed.A,
                $"LightTheme の状態オーバーレイ強度順序が不正です (Hover={lightHover.A}, Selected={lightSelected.A}, Pressed={lightPressed.A})。");

            // 既存 ControlBackgroundHighlightColor / Brush は完全不透明（0xFF）を維持すること
            var darkHighlightColor = Assert.IsType<Color>(sut["ControlBackgroundHighlightColor"]);
            var lightHighlightColor = Assert.IsType<Color>(lightDict["ControlBackgroundHighlightColor"]);
            var darkHighlightBrush = Assert.IsType<SolidColorBrush>(sut["ControlBackgroundHighlightBrush"]);
            var lightHighlightBrush = Assert.IsType<SolidColorBrush>(lightDict["ControlBackgroundHighlightBrush"]);
            Assert.Equal(0xFF, darkHighlightColor.A);
            Assert.Equal(0xFF, lightHighlightColor.A);
            Assert.Equal(0xFF, darkHighlightBrush.Color.A);
            Assert.Equal(0xFF, lightHighlightBrush.Color.A);
        });
    }

    /// <summary>
    /// Dark / Light 両テーマにおいて、透過サーフェス（SurfaceCardBrush / SurfacePanelBrush）および
    /// 不透明サーフェス（PanelBackgroundBrush / ControlBackgroundBrush / ゼブラ奇数行）上へ
    /// StateHoverOverlayBrush / StateSelectedOverlayBrush / StatePressedOverlayBrush をアルファ合成した際に、
    /// TextForegroundBrush との WCAG 2.1 コントラスト比基準（AA 通常テキスト 4.5 以上、不透明サーフェス上 7.0 以上）を
    /// すべて満たすことを検証します（Issue #828）。
    /// </summary>
    [Fact]
    public void Theme_状態オーバーレイコントラスト検証_DarkおよびLight両テーマで透過および不透明サーフェス合成時の主要文字可読性基準を満たすこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };
            const double overlayOpacity = 0.45;
            const double wcagAaNormalTextMinimum = 4.5;
            const double wcagAaaNormalTextMinimum = 7.0;

            Color?[] backdrops =
            [
                null,                                // 背景画像なし（PanelBackgroundColor ベース）
                Color.FromRgb(0xFF, 0xFF, 0xFF),     // 明背景
                Color.FromRgb(0x00, 0x00, 0x00),     // 暗背景
                Color.FromRgb(0x00, 0xE5, 0xFF),     // 高彩度シアン背景
                Color.FromRgb(0xFF, 0xE6, 0x00)      // 高彩度イエロー背景
            ];

            string[] stateOverlayBrushKeys =
            [
                "StateHoverOverlayBrush",
                "StateSelectedOverlayBrush",
                "StatePressedOverlayBrush"
            ];

            (string Name, ResourceDictionary Dict)[] themes =
            [
                ("Dark", darkDict),
                ("Light", lightDict)
            ];

            // Act
            var sut = new List<(string CaseLabel, double ContrastRatio, double RequiredMinimum)>();
            foreach (var (themeName, dict) in themes)
            {
                var windowBg = Assert.IsType<SolidColorBrush>(dict["WindowBackgroundBrush"]).Color;
                var panelBg = Assert.IsType<SolidColorBrush>(dict["PanelBackgroundBrush"]).Color;
                var controlBg = Assert.IsType<SolidColorBrush>(dict["ControlBackgroundBrush"]).Color;
                var zebraOdd = Assert.IsType<SolidColorBrush>(dict["ZebraOddBackgroundBrush"]).Color;
                var surfaceCard = Assert.IsType<SolidColorBrush>(dict["SurfaceCardBrush"]).Color;
                var surfacePanel = Assert.IsType<SolidColorBrush>(dict["SurfacePanelBrush"]).Color;
                var textColor = Assert.IsType<SolidColorBrush>(dict["TextForegroundBrush"]).Color;
                var tabOverlay = Color.FromArgb((byte)Math.Round(overlayOpacity * 255.0), windowBg.R, windowBg.G, windowBg.B);

                (string SurfaceName, Color BaseColor)[] opaqueSurfaces =
                [
                    ("PanelBackgroundBrush", panelBg),
                    ("ControlBackgroundBrush", controlBg),
                    ("PanelBackground+ZebraOdd", AlphaBlend(zebraOdd, panelBg))
                ];

                (string SurfaceName, Color SurfaceColor)[] translucentSurfaces =
                [
                    ("SurfaceCardBrush", surfaceCard),
                    ("SurfacePanelBrush", surfacePanel)
                ];

                foreach (string stateKey in stateOverlayBrushKeys)
                {
                    Color stateOverlayColor = Assert.IsType<SolidColorBrush>(dict[stateKey]).Color;

                    foreach (var (surfaceName, baseColor) in opaqueSurfaces)
                    {
                        Color effectiveBg = AlphaBlend(stateOverlayColor, baseColor);
                        double ratio = CalculateContrastRatio(textColor, effectiveBg);
                        sut.Add(($"{themeName} / {surfaceName} / {stateKey}", ratio, wcagAaaNormalTextMinimum));
                    }

                    foreach (Color? backdrop in backdrops)
                    {
                        Color baseBg = backdrop.HasValue ? AlphaBlend(tabOverlay, backdrop.Value) : panelBg;
                        string backdropLabel = backdrop.HasValue
                            ? backdrop.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            : "None";

                        foreach (var (surfaceName, surfaceColor) in translucentSurfaces)
                        {
                            Color surfaceEffectiveBg = AlphaBlend(surfaceColor, baseBg);
                            Color effectiveBg = AlphaBlend(stateOverlayColor, surfaceEffectiveBg);
                            double ratio = CalculateContrastRatio(textColor, effectiveBg);
                            sut.Add(($"{themeName} / {surfaceName} / backdrop={backdropLabel} / {stateKey}", ratio, wcagAaNormalTextMinimum));
                        }
                    }
                }
            }

            // Assert
            Assert.NotEmpty(sut);
            foreach (var (caseLabel, contrastRatio, requiredMinimum) in sut)
            {
                Assert.True(
                    contrastRatio >= requiredMinimum,
                    $"{caseLabel} の TextForegroundBrush コントラスト比が WCAG 2.1 基準 ({requiredMinimum:F1}) を下回っています ({contrastRatio:F2})。");
            }
        });
    }

    /// <summary>
    /// 全 View XAML において、透過サーフェス（SurfaceCardBorderStyle / SurfacePanelBorderStyle / SurfaceCardBrush /
    /// SurfacePanelBrush / MetallicCardBackgroundBrush）の親子二重入れ子（二重透過）が 0 件であり、
    /// かつ描画負荷の高いリアルタイム BlurEffect / BitmapEffect が使用されていないことを検証します（Issue #755）。
    /// </summary>
    [Fact]
    public void Views_二重透過および過重描画エフェクト検証_透過サーフェスの親子入れ子とBlurEffectが0件であること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var viewFiles = Directory.GetFiles(Path.Combine(rootDir, "AudioEffector", "Presentation", "Views"), "*.xaml");
        Assert.NotEmpty(viewFiles);

        string[] translucentTokens =
        [
            "SurfaceCardBorderStyle",
            "SurfacePanelBorderStyle",
            "SurfaceCardBrush",
            "SurfacePanelBrush",
            "MetallicCardBackgroundBrush"
        ];

        // Act
        var sut = new List<string>();
        foreach (string file in viewFiles)
        {
            string fileName = Path.GetFileName(file);
            var doc = XDocument.Load(file);
            if (doc.Root != null)
            {
                InspectNestedTranslucentSurfacesAndEffects(fileName, doc.Root, null, translucentTokens, sut);
            }
        }

        // Assert
        Assert.True(
            sut.Count == 0,
            $"二重透過または過重描画エフェクトが {sut.Count} 件検出されました:{Environment.NewLine}{string.Join(Environment.NewLine, sut)}");
    }

    private static void InspectNestedTranslucentSurfacesAndEffects(
        string fileName,
        XElement element,
        string? ancestorSurface,
        string[] translucentTokens,
        List<string> violations)
    {
        string localName = element.Name.LocalName;
        if (string.Equals(localName, "BlurEffect", StringComparison.Ordinal) ||
            string.Equals(localName, "BitmapEffect", StringComparison.Ordinal))
        {
            violations.Add($"{fileName}: 過重描画エフェクト <{localName}> が検出されました。");
        }

        string? currentSurface = null;
        foreach (XAttribute attr in element.Attributes())
        {
            if (translucentTokens.Any(tok => attr.Value.Contains(tok, StringComparison.Ordinal)))
            {
                currentSurface = $"{localName}({attr.Name.LocalName}={attr.Value})";
                break;
            }
        }

        if (currentSurface != null && ancestorSurface != null)
        {
            violations.Add($"{fileName}: 二重透過ネスト検出 {ancestorSurface} -> {currentSurface}");
        }

        string? nextAncestor = currentSurface ?? ancestorSurface;
        foreach (XElement child in element.Elements())
        {
            InspectNestedTranslucentSurfacesAndEffects(fileName, child, nextAncestor, translucentTokens, violations);
        }
    }

    private static Color AlphaBlend(Color fg, Color bg)
    {
        double a = fg.A / 255.0;
        byte r = (byte)Math.Round(fg.R * a + bg.R * (1.0 - a));
        byte g = (byte)Math.Round(fg.G * a + bg.G * (1.0 - a));
        byte b = (byte)Math.Round(fg.B * a + bg.B * (1.0 - a));
        return Color.FromRgb(r, g, b);
    }

    private static double CalculateContrastRatio(Color c1, Color c2)
    {
        double l1 = CalculateRelativeLuminance(c1);
        double l2 = CalculateRelativeLuminance(c2);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static double CalculateRelativeLuminance(Color c)
    {
        static double Linearize(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }

    /// <summary>
    /// アプリ全体のお気に入りアイコンが星型（★/☆）デザインへ統一されており、
    /// ハート型ベクター Path および廃止済み FavoriteAccentBrush が残存していないことを検証します（#734）。
    /// </summary>
    [Fact]
    public void Views_お気に入りアイコン星型統一確認_ハート型PathおよびFavoriteAccentBrushが残存せず星型PathとNeonCyanBrushおよび日本語ToolTipで統一されていること()
    {
        // Arrange
        const string heartPathPrefix = "M12,21.35";
        const string starPathData = "M12,17.27L18.18,21L16.54,13.97L22,9.24L14.81,8.62L12,2L9.19,8.62L2,9.24L7.45,13.97L5.82,21L12,17.27Z";
        string viewsDir = Path.Combine(FindWorkspaceRoot(), "AudioEffector", "Presentation", "Views");
        string[] xamlFiles = Directory.GetFiles(viewsDir, "*.xaml", SearchOption.AllDirectories);

        // Act
        var heartViolations = new List<string>();
        var favoriteAccentViolations = new List<string>();
        foreach (string file in xamlFiles)
        {
            string content = File.ReadAllText(file);
            string fileName = Path.GetFileName(file);
            if (content.Contains(heartPathPrefix, StringComparison.Ordinal))
            {
                heartViolations.Add(fileName);
            }
            if (content.Contains("FavoriteAccentBrush", StringComparison.Ordinal))
            {
                favoriteAccentViolations.Add(fileName);
            }
        }

        string sidebarXaml = File.ReadAllText(Path.Combine(viewsDir, "SidebarControl.xaml"));
        string mainWindowXaml = File.ReadAllText(Path.Combine(viewsDir, "MainWindow.xaml"));
        var mainWindowDoc = XDocument.Parse(mainWindowXaml);
        XNamespace wpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        List<XElement> favoriteButtons = mainWindowDoc
            .Descendants(wpfNs + "Button")
            .Where(b => string.Equals(b.Attribute("Command")?.Value, "{Binding ToggleFavoriteCommand}", StringComparison.Ordinal))
            .ToList();

        // Assert
        Assert.Empty(heartViolations);
        Assert.Empty(favoriteAccentViolations);
        Assert.Contains("{DynamicResource IconStar}", sidebarXaml, StringComparison.Ordinal);
        Assert.DoesNotContain(starPathData, sidebarXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ToolTip=\"Favorite\"", mainWindowXaml, StringComparison.Ordinal);
        Assert.Equal(2, favoriteButtons.Count);
        foreach (XElement button in favoriteButtons)
        {
            Assert.Equal("お気に入り切り替え", button.Attribute("ToolTip")?.Value);
            XElement? path = button.Descendants(wpfNs + "Path").FirstOrDefault();
            Assert.NotNull(path);
            bool hasDefaultStar = path
                .Descendants(wpfNs + "Setter")
                .Any(s => string.Equals(s.Attribute("Property")?.Value, "Data", StringComparison.Ordinal)
                    && string.Equals(s.Attribute("Value")?.Value, "{DynamicResource IconStar}", StringComparison.Ordinal));
            Assert.True(hasDefaultStar);

            bool hasNeonCyanActiveTrigger = path
                .Descendants(wpfNs + "DataTrigger")
                .Where(dt => string.Equals(dt.Attribute("Binding")?.Value, "{Binding CurrentTrackItem.IsFavorite}", StringComparison.Ordinal)
                    && string.Equals(dt.Attribute("Value")?.Value, "True", StringComparison.Ordinal))
                .SelectMany(dt => dt.Elements(wpfNs + "Setter"))
                .Any(s => string.Equals(s.Attribute("Property")?.Value, "Fill", StringComparison.Ordinal)
                    && string.Equals(s.Attribute("Value")?.Value, "{DynamicResource NeonCyanBrush}", StringComparison.Ordinal));
            Assert.True(hasNeonCyanActiveTrigger);

            bool hasFilledStarActiveTrigger = path
                .Descendants(wpfNs + "DataTrigger")
                .Where(dt => string.Equals(dt.Attribute("Binding")?.Value, "{Binding CurrentTrackItem.IsFavorite}", StringComparison.Ordinal)
                    && string.Equals(dt.Attribute("Value")?.Value, "True", StringComparison.Ordinal))
                .SelectMany(dt => dt.Elements(wpfNs + "Setter"))
                .Any(s => string.Equals(s.Attribute("Property")?.Value, "Data", StringComparison.Ordinal)
                    && string.Equals(s.Attribute("Value")?.Value, "{DynamicResource IconStarFilled}", StringComparison.Ordinal));
            Assert.True(hasFilledStarActiveTrigger);
        }
    }

    /// <summary>
    /// Presentation 配下の全 XAML に定義された静的 ToolTip（ToolTip / ToolTipService.ToolTip 属性、Setter、要素形式 ToolTip 配下）に
    /// 日本語を含まない英語のみの表記および内部 Issue 番号（例: #98）が再混入しないことを検証します（#1132）。
    /// </summary>
    [Fact]
    public void Views_静的ToolTip_英語のみの表記および内部Issue番号が混入していないこと()
    {
        // Arrange
        string presentationDir = Path.Combine(FindWorkspaceRoot(), "AudioEffector", "Presentation");
        string[] xamlFiles = Directory.GetFiles(presentationDir, "*.xaml", SearchOption.AllDirectories);
        var japaneseRegex = new Regex(@"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]", RegexOptions.Compiled);
        var issueNumberRegex = new Regex(@"#\d+", RegexOptions.Compiled);
        var hexColorRegex = new Regex(@"^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$", RegexOptions.Compiled);
        XNamespace wpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        var englishOnlyViolations = new List<string>();
        var issueRefViolations = new List<string>();

        // Act
        foreach (string file in xamlFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            string relativePath = Path.GetRelativePath(presentationDir, file).Replace('\\', '/');
            var doc = XDocument.Parse(File.ReadAllText(file), LoadOptions.SetLineInfo);

            foreach (XElement element in doc.Descendants())
            {
                CheckAttribute(relativePath, element.Attribute("ToolTip"));
                CheckAttribute(relativePath, element.Attribute("ToolTipService.ToolTip"));

                if (element.Name == wpfNs + "Setter")
                {
                    string? prop = element.Attribute("Property")?.Value;
                    if (string.Equals(prop, "ToolTip", StringComparison.Ordinal)
                        || string.Equals(prop, "ToolTipService.ToolTip", StringComparison.Ordinal))
                    {
                        CheckAttribute(relativePath, element.Attribute("Value"));
                        XElement? setterValue = element.Element(wpfNs + "Setter.Value");
                        if (setterValue != null)
                        {
                            CheckToolTipSubtree(relativePath, setterValue);
                        }
                    }
                }

                string localName = element.Name.LocalName;
                if (string.Equals(localName, "ToolTip", StringComparison.Ordinal)
                    || localName.EndsWith(".ToolTip", StringComparison.Ordinal))
                {
                    CheckToolTipSubtree(relativePath, element);
                }
            }
        }

        // Assert
        Assert.True(
            englishOnlyViolations.Count == 0,
            "日本語を含まない静的 ToolTip が検出されました:" + Environment.NewLine + string.Join(Environment.NewLine, englishOnlyViolations));
        Assert.True(
            issueRefViolations.Count == 0,
            "内部 Issue 番号を含む静的 ToolTip が検出されました:" + Environment.NewLine + string.Join(Environment.NewLine, issueRefViolations));

        void CheckAttribute(string relativePath, XAttribute? attribute)
        {
            if (attribute != null)
            {
                CheckStaticToolTipValue(relativePath, attribute, attribute.Value);
            }
        }

        void CheckToolTipSubtree(string relativePath, XElement container)
        {
            foreach (XElement node in container.DescendantsAndSelf())
            {
                CheckAttribute(relativePath, node.Attribute("Content"));
                CheckAttribute(relativePath, node.Attribute("Text"));

                if (node.Name == wpfNs + "Setter")
                {
                    string? prop = node.Attribute("Property")?.Value;
                    if (string.Equals(prop, "Text", StringComparison.Ordinal)
                        || string.Equals(prop, "Content", StringComparison.Ordinal))
                    {
                        CheckAttribute(relativePath, node.Attribute("Value"));
                    }
                }
            }
        }

        void CheckStaticToolTipValue(string relativePath, IXmlLineInfo lineInfo, string value)
        {
            string trimmed = value.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('{'))
            {
                return;
            }

            string location = lineInfo.HasLineInfo() ? $"{relativePath}:{lineInfo.LineNumber}" : relativePath;
            if (!japaneseRegex.IsMatch(trimmed))
            {
                englishOnlyViolations.Add($"{location}: \"{trimmed}\"");
            }

            if (issueNumberRegex.IsMatch(trimmed) && !hexColorRegex.IsMatch(trimmed))
            {
                issueRefViolations.Add($"{location}: \"{trimmed}\"");
            }
        }
    }

    /// <summary>
    /// CommonControlStyles.xaml の状態オーバーレイ対象 10 スタイルが、外枠 Border 内の Grid に
    /// StateOverlay 層（IsHitTestVisible="False"・角丸整合）と ContentPresenter（Margin="{TemplateBinding Padding}"）を持つ 2 層構造へ統一され、
    /// 不透明 ControlBackgroundHighlightBrush のホバー・選択上書きへ逆戻りしていないこと、
    /// および ShaderEffect / DropShadowEffect / BlurEffect が含まれないことを検証します（Issue #829）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_状態オーバーレイ導入対象スタイル_StateOverlay構造と状態オーバーレイトークン参照および角丸整合を満たすこと()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
        Assert.True(File.Exists(commonStylesPath), $"CommonControlStyles.xaml が見つかりません: {commonStylesPath}");
        XDocument doc = XDocument.Parse(File.ReadAllText(commonStylesPath));

        (string StyleKey, string OuterBorderName, string? ExpectedOuterRadius, string? ExpectedOverlayRadius)[] targetSpecs =
        [
            ("SecondaryButtonStyle", "RootBorder", "4", "3"),
            ("SubtleButtonStyle", "RootBorder", "4", "3"),
            ("IconButtonStyle", "RootBorder", "4", "3"),
            ("RankingRowButtonStyle", "RootBorder", "6", "5"),
            ("UnderlineTabButtonStyle", "TabBorder", null, null),
            ("SegmentToggleRadioButtonStyle", "RootBorder", "4", "3"),
            ("SegmentToggleButtonStyle", "RootBorder", "4", "3"),
            ("StandardListBoxItemStyle", "RootBorder", "4", "3"),
            ("SortableColumnHeaderButtonStyle", "HeaderBorder", "3", "2")
        ];

        // Act & Assert: 高負荷エフェクトが一切導入されていないこと
        Assert.DoesNotContain(doc.Descendants(), e =>
            string.Equals(e.Name.LocalName, "DropShadowEffect", StringComparison.Ordinal) ||
            string.Equals(e.Name.LocalName, "BlurEffect", StringComparison.Ordinal) ||
            e.Name.LocalName.EndsWith("ShaderEffect", StringComparison.Ordinal));

        foreach (var (styleKey, outerBorderName, expectedOuterRadius, expectedOverlayRadius) in targetSpecs)
        {
            XElement sut = doc.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, styleKey, StringComparison.Ordinal));

            // 対象スタイルに不透明ホバー上書き（ControlBackgroundHighlightBrush）が残存していないこと
            Assert.DoesNotContain("ControlBackgroundHighlightBrush", sut.ToString(), StringComparison.Ordinal);

            // ControlTemplate の 2 層構造（外枠 Border -> Grid -> [StateOverlay, ContentPresenter]）検証
            XElement template = sut.Descendants().Single(e => e.Name.LocalName == "ControlTemplate");
            XElement outerBorder = template.Elements().Single(e =>
                e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, outerBorderName, StringComparison.Ordinal));
            Assert.Null(outerBorder.Attribute("Padding"));
            Assert.Equal(expectedOuterRadius, outerBorder.Attribute("CornerRadius")?.Value);

            XElement innerGrid = outerBorder.Elements().Single(e => e.Name.LocalName == "Grid");
            List<XElement> gridChildren = innerGrid.Elements().ToList();
            Assert.Equal(2, gridChildren.Count);

            XElement stateOverlay = gridChildren[0];
            Assert.Equal("Border", stateOverlay.Name.LocalName);
            Assert.Equal("StateOverlay", stateOverlay.Attribute(XamlNamespace + "Name")?.Value);
            Assert.Equal("Transparent", stateOverlay.Attribute("Background")?.Value);
            Assert.Equal("False", stateOverlay.Attribute("IsHitTestVisible")?.Value);
            Assert.Equal(expectedOverlayRadius, stateOverlay.Attribute("CornerRadius")?.Value);

            XElement contentPresenter = gridChildren[1];
            Assert.Equal("ContentPresenter", contentPresenter.Name.LocalName);
            Assert.Equal("{TemplateBinding Padding}", contentPresenter.Attribute("Margin")?.Value);

            // StateOverlay を対象とする StateHoverOverlayBrush Setter が存在すること
            Assert.Contains(template.Descendants(), e =>
                e.Name.LocalName == "Setter" &&
                string.Equals(e.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
                string.Equals(e.Attribute("Property")?.Value, "Background", StringComparison.Ordinal) &&
                string.Equals(e.Attribute("Value")?.Value, "{DynamicResource StateHoverOverlayBrush}", StringComparison.Ordinal));

            // フォーカス枠線（NeonCyanBrush）と無効状態（Opacity="0.45"）が維持されていること
            Assert.Contains("IsKeyboardFocused", sut.ToString(), StringComparison.Ordinal);
            Assert.Contains("{DynamicResource NeonCyanBrush}", sut.ToString(), StringComparison.Ordinal);
            Assert.Contains("Property=\"Opacity\" Value=\"0.45\"", sut.ToString(), StringComparison.Ordinal);
        }

        // 押下状態を持つボタン・タブ・セグメントに StatePressedOverlayBrush が設定されていること
        string[] pressedTargetStyles =
        [
            "SecondaryButtonStyle",
            "SubtleButtonStyle",
            "IconButtonStyle",
            "RankingRowButtonStyle",
            "SortableColumnHeaderButtonStyle",
            "UnderlineTabButtonStyle",
            "SegmentToggleRadioButtonStyle",
            "SegmentToggleButtonStyle"
        ];
        foreach (string styleKey in pressedTargetStyles)
        {
            XElement styleEl = doc.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, styleKey, StringComparison.Ordinal));
            Assert.Contains(styleEl.Descendants(), e =>
                e.Name.LocalName == "Setter" &&
                string.Equals(e.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
                string.Equals(e.Attribute("Property")?.Value, "Background", StringComparison.Ordinal) &&
                string.Equals(e.Attribute("Value")?.Value, "{DynamicResource StatePressedOverlayBrush}", StringComparison.Ordinal));
        }

        // StandardListBoxItemStyle: ゼブラは RootBorder、ホバー/選択は StateOverlay へ分離されていること
        XElement listItemStyle = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "StandardListBoxItemStyle", StringComparison.Ordinal));
        Assert.Contains(listItemStyle.Descendants(), e =>
            e.Name.LocalName == "Setter" &&
            string.Equals(e.Attribute("TargetName")?.Value, "RootBorder", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, "{DynamicResource ZebraOddBackgroundBrush}", StringComparison.Ordinal));
        Assert.Contains(listItemStyle.Descendants(), e =>
            e.Name.LocalName == "Setter" &&
            string.Equals(e.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, "{DynamicResource StateSelectedOverlayBrush}", StringComparison.Ordinal));

        // SegmentToggleRadioButtonStyle / SegmentToggleButtonStyle: 選択中ホバー分離規約（無条件 IsMouseOver Trigger 禁止・選択中は NeonCyanBrush/DarkNeonCyanBrush 維持）
        foreach (string segmentKey in new[] { "SegmentToggleRadioButtonStyle", "SegmentToggleButtonStyle" })
        {
            XElement segmentStyle = doc.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, segmentKey, StringComparison.Ordinal));
            Assert.DoesNotContain(segmentStyle.Descendants(), e =>
                e.Name.LocalName == "Trigger" &&
                string.Equals(e.Attribute("Property")?.Value, "IsMouseOver", StringComparison.Ordinal));
            Assert.Contains("{DynamicResource NeonCyanBrush}", segmentStyle.ToString(), StringComparison.Ordinal);
            Assert.Contains("{DynamicResource DarkNeonCyanBrush}", segmentStyle.ToString(), StringComparison.Ordinal);
            Assert.Contains("{DynamicResource InverseTextForegroundBrush}", segmentStyle.ToString(), StringComparison.Ordinal);
        }

        // NeonComboBoxStyle の ItemContainerStyle (ComboBoxItem): StateOverlay 化され PART_Popup の不透明維持が保たれていること
        XElement comboStyle = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "NeonComboBoxStyle", StringComparison.Ordinal));
        XElement comboItemStyle = comboStyle.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute("TargetType")?.Value, "ComboBoxItem", StringComparison.Ordinal));
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", comboItemStyle.ToString(), StringComparison.Ordinal);
        XElement comboItemBorder = comboItemStyle.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ItemBorder", StringComparison.Ordinal));
        Assert.Null(comboItemBorder.Attribute("Padding"));
        XElement comboOverlay = comboItemBorder.Elements().Single(e => e.Name.LocalName == "Grid").Elements().First();
        Assert.Equal("StateOverlay", comboOverlay.Attribute(XamlNamespace + "Name")?.Value);
        Assert.Equal("False", comboOverlay.Attribute("IsHitTestVisible")?.Value);
        Assert.Contains(comboItemStyle.Descendants(), e =>
            e.Name.LocalName == "Setter" &&
            string.Equals(e.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, "{DynamicResource StateHoverOverlayBrush}", StringComparison.Ordinal));
        Assert.Contains(comboItemStyle.Descendants(), e =>
            e.Name.LocalName == "Setter" &&
            string.Equals(e.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, "{DynamicResource StateSelectedOverlayBrush}", StringComparison.Ordinal));
    }

    /// <summary>
    /// 例外スタイル（PrimaryButtonStyle / AccentOutlineButtonStyle / DestructiveButtonStyle）が
    /// State*OverlayBrush による白飛び・色相損失を起こさず現行のアクセント／セマンティック演出を維持し、
    /// DestructiveButtonStyle は不透明下地（ControlBackgroundBrush）上に StateOverlay で DangerSurfaceBrush を重ねること、
    /// および NeonVerticalSliderStyle がトラック背景に ControlBackgroundHighlightBrush を維持していることを検証します（Issue #829）。
    /// </summary>
    [Fact]
    public void CommonControlStyles_例外スタイル確認_アクセント塗りおよび専用セマンティック演出を維持していること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
        XDocument doc = XDocument.Parse(File.ReadAllText(commonStylesPath));

        // Act
        XElement primaryStyle = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "PrimaryButtonStyle", StringComparison.Ordinal));
        XElement accentOutlineStyle = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "AccentOutlineButtonStyle", StringComparison.Ordinal));
        XElement destructiveStyle = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "DestructiveButtonStyle", StringComparison.Ordinal));
        XElement sliderStyle = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "NeonVerticalSliderStyle", StringComparison.Ordinal));

        // Assert: PrimaryButtonStyle は NeonCyanBrush + InverseTextForegroundBrush + Opacity="0.88" / "0.78" を維持
        string primaryXml = primaryStyle.ToString();
        Assert.Contains("{DynamicResource NeonCyanBrush}", primaryXml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource InverseTextForegroundBrush}", primaryXml, StringComparison.Ordinal);
        Assert.Contains("Property=\"Opacity\" Value=\"0.88\"", primaryXml, StringComparison.Ordinal);
        Assert.Contains("Property=\"Opacity\" Value=\"0.78\"", primaryXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StateHoverOverlayBrush", primaryXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StateSelectedOverlayBrush", primaryXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StatePressedOverlayBrush", primaryXml, StringComparison.Ordinal);

        // Assert: AccentOutlineButtonStyle は AccentHoverBackgroundBrush / AccentSelectedBackgroundBrush を維持
        string accentOutlineXml = accentOutlineStyle.ToString();
        Assert.Contains("{DynamicResource AccentHoverBackgroundBrush}", accentOutlineXml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource AccentSelectedBackgroundBrush}", accentOutlineXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StateHoverOverlayBrush", accentOutlineXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StateSelectedOverlayBrush", accentOutlineXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StatePressedOverlayBrush", accentOutlineXml, StringComparison.Ordinal);

        // Assert: DestructiveButtonStyle は不透明下地維持のため StateOverlay へ DangerSurfaceBrush を適用し、汎用白黒オーバーレイは不使用
        string destructiveXml = destructiveStyle.ToString();
        Assert.Contains("{DynamicResource ControlBackgroundBrush}", destructiveXml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource DangerSurfaceBrush}", destructiveXml, StringComparison.Ordinal);
        Assert.Contains(destructiveStyle.Descendants(), e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("CornerRadius")?.Value, "3", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("IsHitTestVisible")?.Value, "False", StringComparison.Ordinal));
        Assert.Contains(destructiveStyle.Descendants(), e =>
            e.Name.LocalName == "Setter" &&
            string.Equals(e.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Property")?.Value, "Background", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, "{DynamicResource DangerSurfaceBrush}", StringComparison.Ordinal));
        Assert.DoesNotContain("StateHoverOverlayBrush", destructiveXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StateSelectedOverlayBrush", destructiveXml, StringComparison.Ordinal);
        Assert.DoesNotContain("StatePressedOverlayBrush", destructiveXml, StringComparison.Ordinal);

        // Assert: NeonVerticalSliderStyle はトラック背景に ControlBackgroundHighlightBrush を維持
        Assert.Contains("{DynamicResource ControlBackgroundHighlightBrush}", sliderStyle.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// DarkTheme / LightTheme 両テーマと CommonControlStyles.xaml を組み合わせた実 WPF テンプレート適用時、
    /// 各対象コントロールで StateOverlay が非ヒットテスト対象として生成され、ListBoxItem・ComboBoxItem の選択時に
    /// StateSelectedOverlayBrush が適用されること、および SegmentToggle の選択時に StateOverlay が透過のまま
    /// RootBorder へ NeonCyanBrush が適用されることを検証します（Issue #829）。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void CommonControlStyles_実WPFテンプレート適用時_両テーマでStateOverlay解決と選択切替が成立すること(string themeRelativePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var themeDict = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/AudioEffector;component/{themeRelativePath}", UriKind.Absolute)
            };
            var commonDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml", UriKind.Absolute)
            };
            var merged = new ResourceDictionary();
            merged.MergedDictionaries.Add(themeDict);
            merged.MergedDictionaries.Add(commonDict);

            var expectedSelectedOverlay = Assert.IsType<SolidColorBrush>(themeDict["StateSelectedOverlayBrush"]).Color;
            var expectedNeonCyan = Assert.IsType<SolidColorBrush>(themeDict["NeonCyanBrush"]).Color;
            var expectedControlBg = Assert.IsType<SolidColorBrush>(themeDict["ControlBackgroundBrush"]).Color;

            // Act & Assert 1: 対象ボタンスタイル群で StateOverlay が解決でき初期透明かつ IsHitTestVisible=false であること
            string[] buttonStyleKeys =
            [
                "SecondaryButtonStyle",
                "DestructiveButtonStyle",
                "SubtleButtonStyle",
                "IconButtonStyle",
                "RankingRowButtonStyle",
                "SortableColumnHeaderButtonStyle",
                "UnderlineTabButtonStyle",
                "SegmentToggleButtonStyle"
            ];
            foreach (string styleKey in buttonStyleKeys)
            {
                var sut = new System.Windows.Controls.Button
                {
                    Resources = merged,
                    Style = (Style)commonDict[styleKey],
                    Tag = false
                };
                Assert.True(sut.ApplyTemplate(), $"{styleKey} の ApplyTemplate に失敗しました。");
                var overlay = Assert.IsType<System.Windows.Controls.Border>(sut.Template.FindName("StateOverlay", sut));
                Assert.False(overlay.IsHitTestVisible);
                Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(overlay.Background).Color);
            }

            // Act & Assert 2: SegmentToggleRadioButtonStyle の選択切替（非選択は ControlBackgroundBrush、選択は NeonCyanBrush・StateOverlay 透明維持）
            var segmentRadio = new System.Windows.Controls.RadioButton
            {
                Resources = merged,
                Style = (Style)commonDict["SegmentToggleRadioButtonStyle"],
                IsChecked = false
            };
            Assert.True(segmentRadio.ApplyTemplate());
            var radioRoot = Assert.IsType<System.Windows.Controls.Border>(segmentRadio.Template.FindName("RootBorder", segmentRadio));
            var radioOverlay = Assert.IsType<System.Windows.Controls.Border>(segmentRadio.Template.FindName("StateOverlay", segmentRadio));
            Assert.False(radioOverlay.IsHitTestVisible);
            Assert.Equal(expectedControlBg, Assert.IsType<SolidColorBrush>(radioRoot.Background).Color);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(radioOverlay.Background).Color);

            segmentRadio.IsChecked = true;
            Assert.Equal(expectedNeonCyan, Assert.IsType<SolidColorBrush>(radioRoot.Background).Color);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(radioOverlay.Background).Color);

            // Act & Assert 3: StandardListBoxItemStyle の選択切替で StateOverlay に StateSelectedOverlayBrush が適用され RootBorder の下地が壊れないこと
            var listBoxItem = new System.Windows.Controls.ListBoxItem
            {
                Resources = merged,
                Style = (Style)commonDict["StandardListBoxItemStyle"],
                IsSelected = false
            };
            Assert.True(listBoxItem.ApplyTemplate());
            var listRoot = Assert.IsType<System.Windows.Controls.Border>(listBoxItem.Template.FindName("RootBorder", listBoxItem));
            var listOverlay = Assert.IsType<System.Windows.Controls.Border>(listBoxItem.Template.FindName("StateOverlay", listBoxItem));
            Assert.False(listOverlay.IsHitTestVisible);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(listRoot.Background).Color);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(listOverlay.Background).Color);

            listBoxItem.IsSelected = true;
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(listRoot.Background).Color);
            Assert.Equal(expectedSelectedOverlay, Assert.IsType<SolidColorBrush>(listOverlay.Background).Color);

            // Act & Assert 4: NeonComboBoxStyle の ComboBoxItem で選択時に StateSelectedOverlayBrush が適用されること
            var comboStyle = (Style)commonDict["NeonComboBoxStyle"];
            var itemContainerStyleSetter = comboStyle.Setters
                .OfType<Setter>()
                .Single(s => s.Property == System.Windows.Controls.ItemsControl.ItemContainerStyleProperty);
            var comboItem = new System.Windows.Controls.ComboBoxItem
            {
                Resources = merged,
                Style = Assert.IsType<Style>(itemContainerStyleSetter.Value),
                IsSelected = false
            };
            Assert.True(comboItem.ApplyTemplate());
            var comboOverlay = Assert.IsType<System.Windows.Controls.Border>(comboItem.Template.FindName("StateOverlay", comboItem));
            Assert.False(comboOverlay.IsHitTestVisible);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(comboOverlay.Background).Color);

            comboItem.IsSelected = true;
            Assert.Equal(expectedSelectedOverlay, Assert.IsType<SolidColorBrush>(comboOverlay.Background).Color);
        });
    }

    /// <summary>
    /// 個別ホバー・選択スタイル統一対象の各 View（Library / Artists / Lyrics / PlayQueue / Sidebar / Breadcrumb / Spectrum / MainWindow / Equalizer / MiniPlayer）が
    /// StateOverlay 構造・状態オーバーレイトークン・角丸整合・例外維持（計器固定色・非ホバー用途・不透明サーフェス）を満たし、
    /// 不透明ホバー上書きへの逆戻りおよび高負荷エフェクトの追加がないことを検証します（Issue #830）。
    /// </summary>
    [Fact]
    public void Views_個別状態オーバーレイ導入対象_StateOverlay構造と例外維持および逆戻り防止を満たすこと()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string viewsDir = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views");
        string themesDir = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes");

        static XDocument LoadDoc(string path) => XDocument.Parse(File.ReadAllText(path));
        static bool HasHeavyEffect(XElement element) => element.Descendants().Any(e =>
            string.Equals(e.Name.LocalName, "DropShadowEffect", StringComparison.Ordinal) ||
            string.Equals(e.Name.LocalName, "BlurEffect", StringComparison.Ordinal) ||
            e.Name.LocalName.EndsWith("ShaderEffect", StringComparison.Ordinal));
        static bool HasStateOverlaySetter(XElement scope, string expectedBrush) => scope.Descendants().Any(e =>
            e.Name.LocalName == "Setter" &&
            string.Equals(e.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Property")?.Value, "Background", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, $"{{DynamicResource {expectedBrush}}}", StringComparison.Ordinal));

        // Act
        var sut = new Dictionary<string, XDocument>(StringComparer.Ordinal)
        {
            ["LibraryView"] = LoadDoc(Path.Combine(viewsDir, "LibraryView.xaml")),
            ["ArtistsView"] = LoadDoc(Path.Combine(viewsDir, "ArtistsView.xaml")),
            ["LyricsView"] = LoadDoc(Path.Combine(viewsDir, "LyricsView.xaml")),
            ["PlayQueueSidePanel"] = LoadDoc(Path.Combine(viewsDir, "PlayQueueSidePanel.xaml")),
            ["SidebarControl"] = LoadDoc(Path.Combine(viewsDir, "SidebarControl.xaml")),
            ["BreadcrumbBarView"] = LoadDoc(Path.Combine(viewsDir, "BreadcrumbBarView.xaml")),
            ["SpectrumAnalyzerDrawerView"] = LoadDoc(Path.Combine(viewsDir, "SpectrumAnalyzerDrawerView.xaml")),
            ["MainWindow"] = LoadDoc(Path.Combine(viewsDir, "MainWindow.xaml")),
            ["EqualizerView"] = LoadDoc(Path.Combine(viewsDir, "EqualizerView.xaml")),
            ["MiniPlayerWindow"] = LoadDoc(Path.Combine(viewsDir, "MiniPlayerWindow.xaml")),
            ["StatusBarView"] = LoadDoc(Path.Combine(viewsDir, "StatusBarView.xaml")),
            ["TitleBarResources"] = LoadDoc(Path.Combine(themesDir, "TitleBarResources.xaml"))
        };
        XDocument libraryDoc = sut["LibraryView"];
        XDocument artistsDoc = sut["ArtistsView"];
        XDocument lyricsDoc = sut["LyricsView"];
        XDocument playQueueDoc = sut["PlayQueueSidePanel"];
        XDocument sidebarDoc = sut["SidebarControl"];
        XDocument breadcrumbDoc = sut["BreadcrumbBarView"];
        XDocument spectrumDoc = sut["SpectrumAnalyzerDrawerView"];
        XDocument mainWindowDoc = sut["MainWindow"];
        XDocument equalizerDoc = sut["EqualizerView"];
        XDocument miniPlayerDoc = sut["MiniPlayerWindow"];
        XDocument statusBarDoc = sut["StatusBarView"];
        XDocument titleBarResDoc = sut["TitleBarResources"];

        // Assert 1: LibraryView.xaml (ListTrackRowBorderStyle)
        XElement listTrackRowStyle = libraryDoc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "ListTrackRowBorderStyle", StringComparison.Ordinal));
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", listTrackRowStyle.ToString(), StringComparison.Ordinal);
        Assert.Contains("{DynamicResource StateHoverOverlayBrush}", listTrackRowStyle.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(listTrackRowStyle));

        // Assert 2: ArtistsView.xaml (AlbumCard)
        XElement albumCardBorder = artistsDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "AlbumCard", StringComparison.Ordinal));
        XElement albumCardTemplate = albumCardBorder.Ancestors().First(e => e.Name.LocalName == "ControlTemplate");
        Assert.Null(albumCardBorder.Attribute("Padding"));
        Assert.Equal("6", albumCardBorder.Attribute("CornerRadius")?.Value);
        XElement albumCardOverlay = albumCardBorder.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
        Assert.Equal("5", albumCardOverlay.Attribute("CornerRadius")?.Value);
        Assert.Equal("False", albumCardOverlay.Attribute("IsHitTestVisible")?.Value);
        Assert.True(HasStateOverlaySetter(albumCardTemplate, "StateHoverOverlayBrush"));
        Assert.True(HasStateOverlaySetter(albumCardTemplate, "StatePressedOverlayBrush"));
        Assert.Contains("{DynamicResource NeonCyanBrush}", albumCardTemplate.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", artistsDoc.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(albumCardTemplate));

        // Assert 3: LyricsView.xaml (LyricRowBorder)
        XElement lyricRowBorder = lyricsDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "LyricRowBorder", StringComparison.Ordinal));
        XElement lyricOverlay = lyricRowBorder.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
        Assert.Equal("4", lyricOverlay.Attribute("CornerRadius")?.Value);
        Assert.Equal("False", lyricOverlay.Attribute("IsHitTestVisible")?.Value);
        Assert.Contains("{DynamicResource StateHoverOverlayBrush}", lyricOverlay.ToString(), StringComparison.Ordinal);
        Assert.Contains("{DynamicResource StateSelectedOverlayBrush}", lyricOverlay.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", lyricsDoc.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(lyricRowBorder));

        // Assert 4: PlayQueueSidePanel.xaml (ItemBorder / HistoryItemBorder / IconButtonStyle 統一)
        XElement queueItemBorder = playQueueDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ItemBorder", StringComparison.Ordinal));
        XElement historyItemBorder = playQueueDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "HistoryItemBorder", StringComparison.Ordinal));
        foreach (XElement rowBorder in new[] { queueItemBorder, historyItemBorder })
        {
            Assert.Null(rowBorder.Attribute("Padding"));
            XElement overlay = rowBorder.Descendants().Single(e =>
                e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
            Assert.Equal("6", overlay.Attribute("CornerRadius")?.Value);
            Assert.Equal("False", overlay.Attribute("IsHitTestVisible")?.Value);
            XElement dataTemplate = rowBorder.Ancestors().First(e => e.Name.LocalName == "DataTemplate");
            Assert.True(HasStateOverlaySetter(dataTemplate, "StateHoverOverlayBrush"));
            Assert.False(HasHeavyEffect(dataTemplate));
        }
        int iconButtonCount = playQueueDoc.Descendants().Count(e =>
            e.Name.LocalName == "Button" &&
            string.Equals(e.Attribute("Style")?.Value, "{DynamicResource IconButtonStyle}", StringComparison.Ordinal));
        Assert.True(iconButtonCount >= 4, $"PlayQueueSidePanel.xaml の IconButtonStyle 参照数が不足しています: {iconButtonCount}");
        Assert.Contains(playQueueDoc.Descendants(), e =>
            e.Name.LocalName == "Button" &&
            string.Equals(e.Attribute("Tag")?.Value, "NoDrag", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Style")?.Value, "{DynamicResource IconButtonStyle}", StringComparison.Ordinal));
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", playQueueDoc.ToString(), StringComparison.Ordinal);

        // Assert 5: SidebarControl.xaml (SidebarRadioButtonStyle / SidebarButtonStyle, ベース背景不透明維持)
        XElement sidebarRadioStyle = sidebarDoc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "SidebarRadioButtonStyle", StringComparison.Ordinal));
        XElement sidebarButtonStyle = sidebarDoc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "SidebarButtonStyle", StringComparison.Ordinal));
        Assert.True(HasStateOverlaySetter(sidebarRadioStyle, "StateHoverOverlayBrush"));
        Assert.True(HasStateOverlaySetter(sidebarRadioStyle, "StateSelectedOverlayBrush"));
        Assert.True(HasStateOverlaySetter(sidebarRadioStyle, "StatePressedOverlayBrush"));
        Assert.Contains(sidebarRadioStyle.Descendants(), e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "AccentLine", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Width")?.Value, "4", StringComparison.Ordinal));
        Assert.True(HasStateOverlaySetter(sidebarButtonStyle, "StateHoverOverlayBrush"));
        Assert.True(HasStateOverlaySetter(sidebarButtonStyle, "StatePressedOverlayBrush"));
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", sidebarDoc.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(sidebarRadioStyle));
        Assert.False(HasHeavyEffect(sidebarButtonStyle));

        // Assert 6: BreadcrumbBarView.xaml (BreadcrumbSegmentButtonStyle / BreadcrumbChevronButtonStyle)
        foreach (string key in new[] { "BreadcrumbSegmentButtonStyle", "BreadcrumbChevronButtonStyle" })
        {
            XElement style = breadcrumbDoc.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, key, StringComparison.Ordinal));
            XElement overlay = style.Descendants().Single(e =>
                e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
            Assert.Equal("4", overlay.Attribute("CornerRadius")?.Value);
            Assert.Equal("False", overlay.Attribute("IsHitTestVisible")?.Value);
            Assert.True(HasStateOverlaySetter(style, "StateHoverOverlayBrush"));
            Assert.True(HasStateOverlaySetter(style, "StatePressedOverlayBrush"));
            Assert.True(HasStateOverlaySetter(style, "TitleBarActiveIndicatorBrush"));
            Assert.False(HasHeavyEffect(style));
        }
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", breadcrumbDoc.ToString(), StringComparison.Ordinal);

        // Assert 7: SpectrumAnalyzerDrawerView.xaml (ModeChip / OptionChip / Toggle / Clip + 計器固定トークン例外維持)
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", spectrumDoc.ToString(), StringComparison.Ordinal);
        foreach (string key in new[] { "ModeChipButtonStyle", "OptionChipToggleStyle" })
        {
            XElement style = spectrumDoc.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, key, StringComparison.Ordinal));
            XElement overlay = style.Descendants().Single(e =>
                e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
            Assert.Equal("2", overlay.Attribute("CornerRadius")?.Value);
            Assert.Equal("False", overlay.Attribute("IsHitTestVisible")?.Value);
            Assert.True(HasStateOverlaySetter(style, "StateHoverOverlayBrush"));
            Assert.True(HasStateOverlaySetter(style, "StateSelectedOverlayBrush"));
            Assert.True(HasStateOverlaySetter(style, "StatePressedOverlayBrush"));
            Assert.False(HasHeavyEffect(style));
        }
        XElement clipBorder = spectrumDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ClipBorder", StringComparison.Ordinal));
        XElement clipTemplate = clipBorder.Ancestors().First(e => e.Name.LocalName == "ControlTemplate");
        XElement clipOverlay = clipBorder.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
        Assert.Equal("2", clipOverlay.Attribute("CornerRadius")?.Value);
        Assert.Equal("False", clipOverlay.Attribute("IsHitTestVisible")?.Value);
        Assert.True(HasStateOverlaySetter(clipTemplate, "StateHoverOverlayBrush"));
        Assert.Contains("{DynamicResource SpectrumClipBackgroundBrush}", clipTemplate.ToString(), StringComparison.Ordinal);
        Assert.Contains("{DynamicResource SpectrumClipBorderBrush}", clipTemplate.ToString(), StringComparison.Ordinal);
        Assert.Contains("{DynamicResource SpectrumClipHoverBackgroundBrush}", clipTemplate.ToString(), StringComparison.Ordinal);
        Assert.Contains("{DynamicResource SpectrumBadgeForegroundBrush}", clipTemplate.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(clipTemplate));

        // Assert 8: MainWindow.xaml (右パネル開閉トグル / ZenModeExitButton / ToastCloseButton + TrackBackground 例外維持)
        XElement rightPanelToggle = mainWindowDoc.Descendants().Single(e =>
            e.Name.LocalName == "ToggleButton" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "RightPanelToggleButton", StringComparison.Ordinal));
        Assert.Equal("{Binding IsRightPanelOpen, Mode=TwoWay}", rightPanelToggle.Attribute("IsChecked")?.Value);
        XElement rightPanelOverlay = rightPanelToggle.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
        Assert.Equal("11,0,0,11", rightPanelOverlay.Attribute("CornerRadius")?.Value);
        Assert.Contains(
            rightPanelToggle.Descendants().Where(e =>
                e.Name.LocalName == "Trigger" &&
                string.Equals(e.Attribute("Property")?.Value, "IsChecked", StringComparison.Ordinal) &&
                string.Equals(e.Attribute("Value")?.Value, "True", StringComparison.Ordinal))
                .SelectMany(t => t.Elements()),
            s => s.Name.LocalName == "Setter" &&
                string.Equals(s.Attribute("TargetName")?.Value, "StateOverlay", StringComparison.Ordinal) &&
                string.Equals(s.Attribute("Property")?.Value, "CornerRadius", StringComparison.Ordinal) &&
                string.Equals(s.Attribute("Value")?.Value, "0,11,11,0", StringComparison.Ordinal));
        Assert.Equal("False", rightPanelOverlay.Attribute("IsHitTestVisible")?.Value);
        Assert.True(HasStateOverlaySetter(rightPanelToggle, "StateHoverOverlayBrush"));
        Assert.True(HasStateOverlaySetter(rightPanelToggle, "StatePressedOverlayBrush"));
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", rightPanelToggle.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(rightPanelToggle));

        XElement zenExitButton = mainWindowDoc.Descendants().Single(e =>
            e.Name.LocalName == "Button" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ZenModeExitButton", StringComparison.Ordinal));
        XElement zenOverlay = zenExitButton.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
        Assert.Equal("13", zenOverlay.Attribute("CornerRadius")?.Value);
        Assert.Equal("False", zenOverlay.Attribute("IsHitTestVisible")?.Value);
        Assert.True(HasStateOverlaySetter(zenExitButton, "StateHoverOverlayBrush"));
        Assert.True(HasStateOverlaySetter(zenExitButton, "StatePressedOverlayBrush"));
        Assert.DoesNotContain("TitleBarDropdownItemHoverBrush", zenExitButton.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("TitleBarButtonPressedBrush", zenExitButton.ToString(), StringComparison.Ordinal);
        List<string?> zenTriggerProps = zenExitButton.Descendants()
            .Single(e => e.Name.LocalName == "Style.Triggers")
            .Elements()
            .Where(t => t.Name.LocalName == "Trigger")
            .Select(t => t.Attribute("Property")?.Value)
            .ToList();
        Assert.True(
            zenTriggerProps.IndexOf("IsKeyboardFocused") >= 0 &&
            zenTriggerProps.IndexOf("IsPressed") > zenTriggerProps.IndexOf("IsKeyboardFocused"),
            "ZenModeExitButton の Style.Triggers で IsPressed は IsKeyboardFocused より後ろに配置してください。");
        Assert.False(HasHeavyEffect(zenExitButton));

        XElement toastCloseButton = mainWindowDoc.Descendants().Single(e =>
            e.Name.LocalName == "Button" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ToastCloseButton", StringComparison.Ordinal));
        Assert.True(HasStateOverlaySetter(toastCloseButton, "StateHoverOverlayBrush"));
        Assert.True(HasStateOverlaySetter(toastCloseButton, "StatePressedOverlayBrush"));
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", toastCloseButton.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(toastCloseButton));

        // MainWindow.xaml 例外維持: TrackBackground の非ホバー ControlBackgroundHighlightBrush
        XElement trackBackground = mainWindowDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "TrackBackground", StringComparison.Ordinal));
        Assert.Equal("{DynamicResource ControlBackgroundHighlightBrush}", trackBackground.Attribute("Background")?.Value);

        // Assert 9: EqualizerView.xaml (EqBypassToggleButtonStyle: 非選択ホバー StateOverlay + ON 強調維持)
        XElement eqBypassStyle = equalizerDoc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "EqBypassToggleButtonStyle", StringComparison.Ordinal));
        XElement eqOverlay = eqBypassStyle.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
        Assert.Equal("3", eqOverlay.Attribute("CornerRadius")?.Value);
        Assert.Equal("False", eqOverlay.Attribute("IsHitTestVisible")?.Value);
        Assert.True(HasStateOverlaySetter(eqBypassStyle, "StateHoverOverlayBrush"));
        Assert.True(HasStateOverlaySetter(eqBypassStyle, "StatePressedOverlayBrush"));
        Assert.Contains("{DynamicResource DarkNeonCyanBrush}", eqBypassStyle.ToString(), StringComparison.Ordinal);
        Assert.Contains("{DynamicResource InverseTextForegroundBrush}", eqBypassStyle.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ControlBackgroundHighlightBrush", equalizerDoc.ToString(), StringComparison.Ordinal);
        Assert.False(HasHeavyEffect(eqBypassStyle));

        // Assert 10: MiniPlayerWindow.xaml (IconButtonStyle / QueueActionButtonStyle / QueueItemBorder + 不透明外枠・プレースホルダ維持)
        foreach (var (key, expectedRadius) in new[] { ("IconButtonStyle", "15"), ("QueueActionButtonStyle", "4") })
        {
            XElement style = miniPlayerDoc.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, key, StringComparison.Ordinal));
            XElement overlay = style.Descendants().Single(e =>
                e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
            Assert.Equal(expectedRadius, overlay.Attribute("CornerRadius")?.Value);
            Assert.Equal("False", overlay.Attribute("IsHitTestVisible")?.Value);
            Assert.True(HasStateOverlaySetter(style, "StateHoverOverlayBrush"));
            Assert.True(HasStateOverlaySetter(style, "StatePressedOverlayBrush"));
            Assert.DoesNotContain("ControlBackgroundHighlightBrush", style.ToString(), StringComparison.Ordinal);
            Assert.False(HasHeavyEffect(style));
        }
        XElement miniQueueItemBorder = miniPlayerDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "QueueItemBorder", StringComparison.Ordinal));
        XElement miniQueueTemplate = miniQueueItemBorder.Ancestors().First(e => e.Name.LocalName == "DataTemplate");
        Assert.Null(miniQueueItemBorder.Attribute("Padding"));
        Assert.True(HasStateOverlaySetter(miniQueueTemplate, "StateHoverOverlayBrush"));
        Assert.False(HasHeavyEffect(miniQueueTemplate));

        // Assert 11: 不透明維持サーフェス境界（StatusBarView / TitleBarResources）のベース背景不透明性が損なわれていないこと
        XElement statusBarRoot = statusBarDoc.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StatusBarRootBorder", StringComparison.Ordinal));
        Assert.Equal("{DynamicResource StatusBarBackgroundBrush}", statusBarRoot.Attribute("Background")?.Value);
        Assert.DoesNotContain("SurfacePanel", statusBarDoc.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("SurfacePanel", titleBarResDoc.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// DarkTheme / LightTheme 両テーマで個別状態オーバーレイ導入対象の各 View スタイル
    /// （SidebarControl / EqualizerView / SpectrumAnalyzerDrawerView / BreadcrumbBarView / MiniPlayerWindow）を実 WPF テンプレート適用し、
    /// StateOverlay の解決・非ヒットテスト属性・選択状態遷移（および EqBypassToggleButtonStyle の ON 強調維持）が成立することを検証します（Issue #830）。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void Views_個別状態オーバーレイ実WPFテンプレート適用時_両テーマでStateOverlay解決と選択切替が成立すること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themeFileName);
            var expectedSelectedOverlay = Assert.IsType<SolidColorBrush>(themeDict["StateSelectedOverlayBrush"]).Color;
            var expectedDarkNeonCyan = Assert.IsType<SolidColorBrush>(themeDict["DarkNeonCyanBrush"]).Color;
            var expectedControlBg = Assert.IsType<SolidColorBrush>(themeDict["ControlBackgroundBrush"]).Color;

            // Act & Assert 1: SidebarControl の SidebarRadioButtonStyle / SidebarButtonStyle
            var sidebar = new AudioEffector.Presentation.Views.SidebarControl();
            sidebar.Resources.MergedDictionaries.Add(themeDict);
            var sidebarRadio = new System.Windows.Controls.RadioButton
            {
                Resources = sidebar.Resources,
                Style = Assert.IsType<Style>(sidebar.Resources["SidebarRadioButtonStyle"]),
                IsChecked = false
            };
            Assert.True(sidebarRadio.ApplyTemplate());
            var sidebarRadioOverlay = Assert.IsType<System.Windows.Controls.Border>(sidebarRadio.Template.FindName("StateOverlay", sidebarRadio));
            var accentLine = Assert.IsType<System.Windows.Controls.Border>(sidebarRadio.Template.FindName("AccentLine", sidebarRadio));
            Assert.False(sidebarRadioOverlay.IsHitTestVisible);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(sidebarRadioOverlay.Background).Color);
            Assert.Equal(0.0, accentLine.Opacity);

            sidebarRadio.IsChecked = true;
            Assert.Equal(expectedSelectedOverlay, Assert.IsType<SolidColorBrush>(sidebarRadioOverlay.Background).Color);
            Assert.Equal(1.0, accentLine.Opacity);

            var sidebarButton = new System.Windows.Controls.Button
            {
                Resources = sidebar.Resources,
                Style = Assert.IsType<Style>(sidebar.Resources["SidebarButtonStyle"])
            };
            Assert.True(sidebarButton.ApplyTemplate());
            var sidebarButtonOverlay = Assert.IsType<System.Windows.Controls.Border>(sidebarButton.Template.FindName("StateOverlay", sidebarButton));
            Assert.False(sidebarButtonOverlay.IsHitTestVisible);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(sidebarButtonOverlay.Background).Color);

            // Act & Assert 2: EqualizerView の EqBypassToggleButtonStyle（ON 時は DarkNeonCyanBrush 維持・StateOverlay 透過維持）
            var eqView = new AudioEffector.Presentation.Views.EqualizerView();
            eqView.Resources.MergedDictionaries.Add(themeDict);
            var eqToggle = new System.Windows.Controls.Primitives.ToggleButton
            {
                Resources = eqView.Resources,
                Style = Assert.IsType<Style>(eqView.Resources["EqBypassToggleButtonStyle"]),
                IsChecked = false
            };
            Assert.True(eqToggle.ApplyTemplate());
            var eqBd = Assert.IsType<System.Windows.Controls.Border>(eqToggle.Template.FindName("Bd", eqToggle));
            var eqOverlay = Assert.IsType<System.Windows.Controls.Border>(eqToggle.Template.FindName("StateOverlay", eqToggle));
            Assert.False(eqOverlay.IsHitTestVisible);
            Assert.Equal(expectedControlBg, Assert.IsType<SolidColorBrush>(eqBd.Background).Color);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(eqOverlay.Background).Color);

            eqToggle.IsChecked = true;
            Assert.Equal(expectedDarkNeonCyan, Assert.IsType<SolidColorBrush>(eqBd.Background).Color);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(eqOverlay.Background).Color);

            // Act & Assert 3: SpectrumAnalyzerDrawerView の ModeChipButtonStyle / OptionChipToggleStyle
            var spectrumView = new AudioEffector.Presentation.Views.SpectrumAnalyzerDrawerView();
            spectrumView.Resources.MergedDictionaries.Add(themeDict);
            var modeChip = new System.Windows.Controls.Button
            {
                Resources = spectrumView.Resources,
                Style = Assert.IsType<Style>(spectrumView.Resources["ModeChipButtonStyle"]),
                Tag = false
            };
            Assert.True(modeChip.ApplyTemplate());
            var modeOverlay = Assert.IsType<System.Windows.Controls.Border>(modeChip.Template.FindName("StateOverlay", modeChip));
            Assert.False(modeOverlay.IsHitTestVisible);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(modeOverlay.Background).Color);
            modeChip.Tag = true;
            Assert.Equal(expectedSelectedOverlay, Assert.IsType<SolidColorBrush>(modeOverlay.Background).Color);

            var optionToggle = new System.Windows.Controls.Primitives.ToggleButton
            {
                Resources = spectrumView.Resources,
                Style = Assert.IsType<Style>(spectrumView.Resources["OptionChipToggleStyle"]),
                IsChecked = false
            };
            Assert.True(optionToggle.ApplyTemplate());
            var optionOverlay = Assert.IsType<System.Windows.Controls.Border>(optionToggle.Template.FindName("StateOverlay", optionToggle));
            Assert.False(optionOverlay.IsHitTestVisible);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(optionOverlay.Background).Color);
            optionToggle.IsChecked = true;
            Assert.Equal(expectedSelectedOverlay, Assert.IsType<SolidColorBrush>(optionOverlay.Background).Color);

            // Act & Assert 4: BreadcrumbBarView の BreadcrumbSegmentButtonStyle / BreadcrumbChevronButtonStyle
            var breadcrumbView = new AudioEffector.Presentation.Views.BreadcrumbBarView();
            breadcrumbView.Resources.MergedDictionaries.Add(themeDict);
            foreach (string styleKey in new[] { "BreadcrumbSegmentButtonStyle", "BreadcrumbChevronButtonStyle" })
            {
                var btn = new System.Windows.Controls.Button
                {
                    Resources = breadcrumbView.Resources,
                    Style = Assert.IsType<Style>(breadcrumbView.Resources[styleKey])
                };
                Assert.True(btn.ApplyTemplate(), $"{styleKey} の ApplyTemplate に失敗しました。");
                var overlay = Assert.IsType<System.Windows.Controls.Border>(btn.Template.FindName("StateOverlay", btn));
                Assert.False(overlay.IsHitTestVisible);
                Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(overlay.Background).Color);
            }

            // Act & Assert 5: MiniPlayerWindow の IconButtonStyle / QueueActionButtonStyle（実環境 %APPDATA% 依存を避けるためモック注入）
            var uiSettingsServiceMock = new Moq.Mock<AudioEffector.Presentation.Settings.IUiSettingsService>();
            uiSettingsServiceMock
                .Setup(s => s.LoadSettings())
                .Returns(new AudioEffector.Presentation.Settings.UiSettings());
            var miniPlayer = new AudioEffector.Presentation.Views.MiniPlayerWindow(uiSettingsServiceMock.Object);
            miniPlayer.Resources.MergedDictionaries.Add(themeDict);
            foreach (string styleKey in new[] { "IconButtonStyle", "QueueActionButtonStyle", "SquareOverlayRestoreButtonStyle" })
            {
                var sut = new System.Windows.Controls.Button
                {
                    Resources = miniPlayer.Resources,
                    Style = Assert.IsType<Style>(miniPlayer.Resources[styleKey])
                };
                Assert.True(sut.ApplyTemplate(), $"MiniPlayerWindow.{styleKey} の ApplyTemplate に失敗しました。");
                var overlay = Assert.IsType<System.Windows.Controls.Border>(sut.Template.FindName("StateOverlay", sut));
                Assert.False(overlay.IsHitTestVisible);
                Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(overlay.Background).Color);
            }
        });
    }

    /// <summary>
    /// NeonVerticalSliderStyle が下側（DecreaseRepeatButton）アクティブ塗り・上側（IncreaseRepeatButton）透過、
    /// 幅 6px インセットトラック、および精密フェーダーノブ（22×12px・角丸 4px・中央インジケーターバー・ホバー／ドラッグ強調）を
    /// 色直書きなしで定義していることを検証します（Issue #1088）。
    /// </summary>
    [Fact]
    public void NeonVerticalSliderStyle_縦スライダー構造確認_下側アクティブ塗りと精密フェーダーノブおよび色直書き禁止を満たすこと()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
        XDocument doc = XDocument.Parse(File.ReadAllText(commonStylesPath));

        // Act
        XElement sut = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" &&
            string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "NeonVerticalSliderStyle", StringComparison.Ordinal));

        XElement trackBackground = sut.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "TrackBackground", StringComparison.Ordinal));
        XElement decreaseContainer = sut.Descendants().Single(e => e.Name.LocalName == "Track.DecreaseRepeatButton");
        XElement increaseContainer = sut.Descendants().Single(e => e.Name.LocalName == "Track.IncreaseRepeatButton");
        XElement decreaseButton = decreaseContainer.Descendants().Single(e => e.Name.LocalName == "RepeatButton");
        XElement increaseButton = increaseContainer.Descendants().Single(e => e.Name.LocalName == "RepeatButton");
        XElement thumb = sut.Descendants().Single(e =>
            e.Name.LocalName == "Thumb" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "SliderThumb", StringComparison.Ordinal));
        XElement thumbBorder = thumb.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ThumbBorder", StringComparison.Ordinal));
        XElement thumbIndicator = thumb.Descendants().Single(e =>
            e.Name.LocalName == "Rectangle" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ThumbIndicator", StringComparison.Ordinal));

        // Assert: トラック溝（幅 6px・角丸 3px・インセット枠線）
        Assert.Equal("6", trackBackground.Attribute("Width")?.Value);
        Assert.Equal("3", trackBackground.Attribute("CornerRadius")?.Value);
        Assert.Equal("{DynamicResource ControlBackgroundHighlightBrush}", trackBackground.Attribute("Background")?.Value);
        Assert.Equal("{DynamicResource BorderBrush}", trackBackground.Attribute("BorderBrush")?.Value);
        Assert.Equal("1", trackBackground.Attribute("BorderThickness")?.Value);

        // Assert: 上下配色（下側 Decrease がアクティブシアン塗り、上側 Increase が Transparent）
        Assert.Equal("{DynamicResource NeonCyanBrush}", decreaseButton.Attribute("Background")?.Value);
        Assert.Equal("Transparent", increaseButton.Attribute("Background")?.Value);

        // Assert: 精密フェーダーノブ（22×12px・角丸 4px・中央シアンインジケーターバー・ホバー／ドラッグ強調）
        Assert.Equal("22", thumb.Attribute("Width")?.Value);
        Assert.Equal("12", thumb.Attribute("Height")?.Value);
        Assert.Equal("{DynamicResource SliderThumbBrush}", thumb.Attribute("Background")?.Value);
        Assert.Equal("{DynamicResource NeonCyanBrush}", thumb.Attribute("BorderBrush")?.Value);
        Assert.Equal("4", thumbBorder.Attribute("CornerRadius")?.Value);
        Assert.Equal("{DynamicResource NeonCyanBrush}", thumbIndicator.Attribute("Fill")?.Value);
        Assert.Contains(thumb.Descendants(), e =>
            e.Name.LocalName == "Trigger" &&
            string.Equals(e.Attribute("Property")?.Value, "IsMouseOver", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, "True", StringComparison.Ordinal));
        Assert.Contains(thumb.Descendants(), e =>
            e.Name.LocalName == "Trigger" &&
            string.Equals(e.Attribute("Property")?.Value, "IsDragging", StringComparison.Ordinal) &&
            string.Equals(e.Attribute("Value")?.Value, "True", StringComparison.Ordinal));

        // Assert: 色直書き（HEX カラーコード）が含まれないこと
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", sut.ToString());
    }

    /// <summary>
    /// DarkTheme / LightTheme 両テーマで NeonVerticalSliderStyle を実 WPF テンプレート適用した際、
    /// DecreaseRepeatButton がアクティブ色（NeonCyanBrush）、IncreaseRepeatButton が Transparent、
    /// Thumb が精密フェーダーノブとして正常に解決されることを検証します（Issue #1088）。
    /// </summary>
    /// <param name="themeRelativePath">検証対象テーマ XAML の相対パス</param>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void NeonVerticalSliderStyle_実WPFテンプレート適用時_両テーマで下側アクティブ塗りと上側透過が解決されること(string themeRelativePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var themeDict = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/AudioEffector;component/{themeRelativePath}", UriKind.Absolute)
            };
            var commonDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml", UriKind.Absolute)
            };
            var merged = new ResourceDictionary();
            merged.MergedDictionaries.Add(themeDict);
            merged.MergedDictionaries.Add(commonDict);

            var expectedAccent = Assert.IsType<SolidColorBrush>(themeDict["NeonCyanBrush"]).Color;
            var sut = new System.Windows.Controls.Slider
            {
                Resources = merged,
                Style = Assert.IsType<Style>(commonDict["NeonVerticalSliderStyle"]),
                Minimum = -10,
                Maximum = 10,
                Value = 0,
                MinHeight = 230
            };

            // Act
            bool applied = sut.ApplyTemplate();
            var track = Assert.IsType<System.Windows.Controls.Primitives.Track>(sut.Template.FindName("PART_Track", sut));
            bool thumbApplied = track.Thumb.ApplyTemplate();
            var thumbBorder = Assert.IsType<System.Windows.Controls.Border>(track.Thumb.Template.FindName("ThumbBorder", track.Thumb));
            var thumbIndicator = Assert.IsType<System.Windows.Shapes.Rectangle>(track.Thumb.Template.FindName("ThumbIndicator", track.Thumb));

            // Assert
            Assert.True(applied);
            Assert.True(thumbApplied);
            Assert.Equal(expectedAccent, Assert.IsType<SolidColorBrush>(track.DecreaseRepeatButton.Background).Color);
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(track.IncreaseRepeatButton.Background).Color);
            Assert.Equal(22, track.Thumb.Width);
            Assert.Equal(12, track.Thumb.Height);
            Assert.Equal(new CornerRadius(4), thumbBorder.CornerRadius);
            Assert.Equal(expectedAccent, Assert.IsType<SolidColorBrush>(thumbIndicator.Fill).Color);
        });
    }

    /// <summary>
    /// EqualizerView.xaml でローカルの NeonVolumeSliderStyle が撤去され、PREAMP・10 バンド・VOL の全縦スライダーが
    /// NeonVerticalSliderStyle を参照していること、および 0 dB 基準ガイドライン・左端 dB スケール・等幅 dB 表示を備えることを検証します（Issue #1088）。
    /// </summary>
    [Fact]
    public void EqualizerView_縦スライダー統一および0dBガイドライン確認_全縦スライダーがNeonVerticalSliderStyleを参照しガイドラインと等幅dB表示を備えること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string equalizerPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "EqualizerView.xaml");
        string equalizerXaml = File.ReadAllText(equalizerPath);
        XDocument sut = XDocument.Parse(equalizerXaml);

        // Act
        HashSet<string> localKeys = ExtractDefinedResourceKeys(equalizerXaml);
        List<XElement> sliders = sut.Descendants().Where(e => e.Name.LocalName == "Slider").ToList();
        XElement guideLine = sut.Descendants().Single(e =>
            e.Name.LocalName == "Border" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "ZeroDbGuideLine", StringComparison.Ordinal));
        XElement scaleLabels = sut.Descendants().Single(e =>
            e.Name.LocalName == "Grid" &&
            string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "BandScaleLabels", StringComparison.Ordinal));
        XElement gainTextBlock = sut.Descendants().Single(e =>
            e.Name.LocalName == "TextBlock" &&
            string.Equals(e.Attribute("Text")?.Value, "{Binding GainText}", StringComparison.Ordinal));

        // Assert: ローカル NeonVolumeSliderStyle 撤去・全 3 縦スライダーが NeonVerticalSliderStyle を DynamicResource 参照
        Assert.DoesNotContain("NeonVolumeSliderStyle", localKeys);
        Assert.DoesNotContain("NeonVolumeSliderStyle", equalizerXaml, StringComparison.Ordinal);
        Assert.Equal(3, sliders.Count);
        Assert.All(sliders, slider =>
            Assert.Equal("{DynamicResource NeonVerticalSliderStyle}", slider.Attribute("Style")?.Value));

        // Assert: 0 dB 基準ガイドラインと左端 dB スケール（+10 / 0 / -10）
        Assert.Equal("1", guideLine.Attribute("Height")?.Value);
        Assert.Equal("Center", guideLine.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("{DynamicResource SecondaryTextForegroundBrush}", guideLine.Attribute("Background")?.Value);
        string scaleText = scaleLabels.ToString();
        Assert.Contains("Text=\"+10\"", scaleText, StringComparison.Ordinal);
        Assert.Contains("Text=\"0\"", scaleText, StringComparison.Ordinal);
        Assert.Contains("Text=\"-10\"", scaleText, StringComparison.Ordinal);

        // Assert: 各バンド dB 数値表示が等幅（Consolas）かつ非 0dB アクセント色・0.0 時 SecondaryTextForegroundBrush
        Assert.Equal("Consolas", gainTextBlock.Attribute("FontFamily")?.Value);
        string gainTextXml = gainTextBlock.ToString();
        Assert.Contains("{DynamicResource NeonCyanBrush}", gainTextXml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource SecondaryTextForegroundBrush}", gainTextXml, StringComparison.Ordinal);
        Assert.Contains("Value=\"0.0\"", gainTextXml, StringComparison.Ordinal);
    }

    /// <summary>
    /// MiniPlayerWindow.xaml の拡大（元に戻す）ボタン（スクエア・標準モード双方）が Unicode 文字 ⤢ を廃止し、
    /// 16×16 整数グリッド完全対称のベクター Path アイコン・色直書きなし・適切なサイズおよびテーマトークンを使用していることを検証します
    /// </summary>
    [Fact]
    public void MiniPlayerWindow_拡大ボタン確認_対称ベクターPathアイコンと色直書きなしおよびリソース参照が適切であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "MiniPlayerWindow.xaml");
            Assert.True(File.Exists(xamlPath), $"MiniPlayerWindow.xaml が見つかりません: {xamlPath}");

            var xamlContent = File.ReadAllText(xamlPath);
            var sut = XDocument.Parse(xamlContent);
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };
            var commonStylesDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml") };

            // Act
            var squareRestoreButton = sut.Descendants().Single(e =>
                e.Name.LocalName == "Button" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "SquareRestoreButton", StringComparison.Ordinal));
            var standardRestoreButton = sut.Descendants().Single(e =>
                e.Name.LocalName == "Button" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StandardRestoreButton", StringComparison.Ordinal));
            var squareRestoreStyle = sut.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "SquareOverlayRestoreButtonStyle", StringComparison.Ordinal));
            var squareOverlayIconStyle = sut.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "SquareOverlayIconButtonStyle", StringComparison.Ordinal));

            // Assert: Unicode ⤢ テキスト描画および HEX 色直書きが存在しないこと
            Assert.DoesNotContain("⤢", xamlContent, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}", xamlContent);

            // 全 DynamicResource キーが DarkTheme / LightTheme 双方に定義されていること
            var iconsDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml") };
            var referencedKeys = Regex.Matches(xamlContent, @"\{DynamicResource\s+([A-Za-z0-9_]+)\}")
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToList();
            foreach (var key in referencedKeys)
            {
                bool inShared = commonStylesDict.Contains(key) || iconsDict.Contains(key);
                Assert.True(inShared || darkDict.Contains(key), $"DarkTheme.xaml / CommonControlStyles.xaml / Icons.xaml に未定義のリソース '{key}' が参照されています。");
                Assert.True(inShared || lightDict.Contains(key), $"LightTheme.xaml / CommonControlStyles.xaml / Icons.xaml に未定義のリソース '{key}' が参照されています。");
            }

            // スクエアモード SquareRestoreButton のサイズ・スタイル・Path アイコン検証
            Assert.Equal("32", squareRestoreButton.Attribute("Width")?.Value);
            Assert.Equal("32", squareRestoreButton.Attribute("Height")?.Value);
            Assert.Equal("{StaticResource SquareOverlayRestoreButtonStyle}", squareRestoreButton.Attribute("Style")?.Value);
            var squarePath = Assert.Single(squareRestoreButton.Descendants(), e => e.Name.LocalName == "Path");
            Assert.Equal("16", squarePath.Attribute("Width")?.Value);
            Assert.Equal("16", squarePath.Attribute("Height")?.Value);
            Assert.Equal("None", squarePath.Attribute("Stretch")?.Value);
            Assert.Equal("True", squarePath.Attribute("SnapsToDevicePixels")?.Value);
            Assert.Equal("True", squarePath.Attribute("UseLayoutRounding")?.Value);
            Assert.DoesNotContain(squareRestoreButton.Descendants(), e => e.Name.LocalName == "TextBlock");

            // SquareOverlayRestoreButtonStyle のサーフェス・枠線・角丸・ホバー強調・Focusable=False 検証
            var styleXml = squareRestoreStyle.ToString();
            Assert.Contains("{DynamicResource OverlaySurfaceBrush}", styleXml, StringComparison.Ordinal);
            Assert.Contains("{DynamicResource OverlayBorderBrush}", styleXml, StringComparison.Ordinal);
            Assert.Contains("{DynamicResource OverlayForegroundBrush}", styleXml, StringComparison.Ordinal);
            Assert.Contains("{DynamicResource AlwaysNeonCyanBrush}", styleXml, StringComparison.Ordinal);
            Assert.Contains("{DynamicResource StateHoverOverlayBrush}", styleXml, StringComparison.Ordinal);
            Assert.Contains("{DynamicResource StatePressedOverlayBrush}", styleXml, StringComparison.Ordinal);
            Assert.Contains("Property=\"Focusable\" Value=\"False\"", styleXml, StringComparison.Ordinal);
            var rootBorder = squareRestoreStyle.Descendants().Single(e =>
                e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "RootBorder", StringComparison.Ordinal));
            Assert.Equal("16", rootBorder.Attribute("CornerRadius")?.Value);
            var stateOverlay = squareRestoreStyle.Descendants().Single(e =>
                e.Name.LocalName == "Border" &&
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "StateOverlay", StringComparison.Ordinal));
            Assert.Equal("15", stateOverlay.Attribute("CornerRadius")?.Value);
            Assert.Equal("False", stateOverlay.Attribute("IsHitTestVisible")?.Value);

            // 他ボタン用 SquareOverlayIconButtonStyle が Focusable=False を維持していること
            Assert.Contains("Property=\"Focusable\" Value=\"False\"", squareOverlayIconStyle.ToString(), StringComparison.Ordinal);

            // 標準横長モード StandardRestoreButton のサイズ・Path アイコン・ホバーアクセント検証
            Assert.Equal("28", standardRestoreButton.Attribute("Width")?.Value);
            Assert.Equal("28", standardRestoreButton.Attribute("Height")?.Value);
            var standardPath = Assert.Single(standardRestoreButton.Descendants(), e => e.Name.LocalName == "Path");
            Assert.Equal("16", standardPath.Attribute("Width")?.Value);
            Assert.Equal("16", standardPath.Attribute("Height")?.Value);
            Assert.Equal("None", standardPath.Attribute("Stretch")?.Value);
            Assert.Equal("True", standardPath.Attribute("SnapsToDevicePixels")?.Value);
            Assert.Equal("True", standardPath.Attribute("UseLayoutRounding")?.Value);
            Assert.Equal(squarePath.Attribute("Data")?.Value, standardPath.Attribute("Data")?.Value);
            Assert.DoesNotContain(standardRestoreButton.Descendants(), e => e.Name.LocalName == "TextBlock");
            var standardPathXml = standardPath.ToString();
            Assert.Contains("{DynamicResource TextForegroundBrush}", standardPathXml, StringComparison.Ordinal);
            Assert.Contains("{DynamicResource NeonCyanBrush}", standardPathXml, StringComparison.Ordinal);
            Assert.DoesNotContain("AlwaysNeonCyanBrush", standardPathXml, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// 再生・一時停止ボタン共通スタイル（PlayPauseButtonStyle）が CommonControlStyles.xaml に定義され、
    /// MainWindow（3 箇所）および MiniPlayerWindow（2 箇所）の全 5 箇所に適用されていること、
    /// ホバー拡大・押下縮小・読み込み中スピナー＆呼吸パルス・波紋リップル・非表示時アニメーション停止ガードを備え、
    /// Dark / Light 両テーマでロード可能であることを検証します（Issue #1087）。
    /// </summary>
    [Fact]
    public void PlayPauseButtonStyle_共通スタイルと適用箇所確認_全5箇所に適用されマイクロインタラクションと非表示時停止ガードを備えること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var commonStylesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
            var mainWindowPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            var miniPlayerPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "MiniPlayerWindow.xaml");

            var commonDoc = XDocument.Parse(File.ReadAllText(commonStylesPath));
            var mainDoc = XDocument.Parse(File.ReadAllText(mainWindowPath));
            var miniDoc = XDocument.Parse(File.ReadAllText(miniPlayerPath));

            var commonDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml")
            };

            // Act
            var playPauseStyle = commonDoc.Descendants().Single(e =>
                e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute(XamlNamespace + "Key")?.Value, "PlayPauseButtonStyle", StringComparison.Ordinal));
            string styleXml = playPauseStyle.ToString();

            var mainButtons = new[] { "TopBarPlayPauseButton", "ExpandedPlayPauseButton", "CompactPlayPauseButton" }
                .Select(name => mainDoc.Descendants().Single(e =>
                    e.Name.LocalName == "Button" &&
                    string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, name, StringComparison.Ordinal)))
                .ToList();
            var miniButtons = new[] { "BarPlayPauseButton", "SquarePlayPauseButton" }
                .Select(name => miniDoc.Descendants().Single(e =>
                    e.Name.LocalName == "Button" &&
                    string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, name, StringComparison.Ordinal)))
                .ToList();

            // Assert: リソース辞書ロードと色直書きなし
            Assert.True(commonDict.Contains("PlayPauseButtonStyle"));
            Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}", styleXml);

            // ホバー拡大(1.06)・押下縮小(0.92)・スピナー(IsPlaybackLoading & IsVisible)・波紋(IsPlaying & IsVisible)・完全停止ガード
            Assert.Contains("To=\"1.06\"", styleXml, StringComparison.Ordinal);
            Assert.Contains("To=\"0.92\"", styleXml, StringComparison.Ordinal);
            Assert.Contains("LoadingSpinnerContainer", styleXml, StringComparison.Ordinal);
            Assert.Contains("IsPlaybackLoading", styleXml, StringComparison.Ordinal);
            Assert.Contains("RippleRing", styleXml, StringComparison.Ordinal);
            Assert.Contains("StopStoryboard", styleXml, StringComparison.Ordinal);
            Assert.Contains("RemoveStoryboard", styleXml, StringComparison.Ordinal);
            Assert.Contains("IsVisible", styleXml, StringComparison.Ordinal);

            var spinnerElement = playPauseStyle.Descendants().Single(e =>
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "LoadingSpinnerContainer", StringComparison.Ordinal));
            Assert.Equal("Collapsed", spinnerElement.Attribute("Visibility")?.Value);

            var rippleElement = playPauseStyle.Descendants().Single(e =>
                string.Equals(e.Attribute(XamlNamespace + "Name")?.Value, "RippleRing", StringComparison.Ordinal));
            Assert.Equal("Collapsed", rippleElement.Attribute("Visibility")?.Value);

            // 全 5 箇所が DynamicResource で PlayPauseButtonStyle を参照していること
            foreach (var button in mainButtons.Concat(miniButtons))
            {
                Assert.Equal("{DynamicResource PlayPauseButtonStyle}", button.Attribute("Style")?.Value);
                Assert.Equal("{Binding TogglePlayPauseCommand}", button.Attribute("Command")?.Value);
            }

            // スクエアモードはダークオーバーレイ向けに AlwaysNeonCyanBrush を使用すること
            var squareButton = miniButtons[1];
            Assert.Equal("{DynamicResource AlwaysNeonCyanBrush}", squareButton.Attribute("Foreground")?.Value);
            Assert.Equal("{DynamicResource AlwaysNeonCyanBrush}", squareButton.Attribute("BorderBrush")?.Value);
        });
    }
    /// <summary>
    /// Icons.xaml に定義された全 Material Symbols の StreamGeometry が正常にロード可能かつ
    /// 全 Views / Themes XAML の Icon* DynamicResource 参照が漏れなく解決できることを検証します。
    /// また、Issue #758 で破棄した未使用画像・旧アイコンが残留していないことも確認します。
    /// </summary>
    [Fact]
    public void Icons_全StreamGeometryと全XAML参照および不要アセット削除が整合していること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var iconsUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml");
            var appXamlPath = Path.Combine(rootDir, "AudioEffector", "App.xaml");
            var presentationDir = Path.Combine(rootDir, "AudioEffector", "Presentation");

            // Act
            var iconsDict = new ResourceDictionary { Source = iconsUri };
            var appXamlText = File.ReadAllText(appXamlPath);
            var xamlFiles = Directory.GetFiles(presentationDir, "*.xaml", SearchOption.AllDirectories);

            // Assert: App.xaml に Icons.xaml が登録されていること
            Assert.Contains("Presentation/Themes/Icons.xaml", appXamlText);

            // Assert: Icons.xaml に重複 x:Key がないこと
            var iconsDoc = XDocument.Load(Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "Icons.xaml"));
            var rawKeys = iconsDoc.Root!
                .Elements()
                .Select(e => e.Attribute(XamlNamespace + "Key")?.Value)
                .Where(k => !string.IsNullOrEmpty(k))
                .ToList();
            Assert.Equal(rawKeys.Count, rawKeys.Distinct(StringComparer.Ordinal).Count());

            // Assert: 全アイコンリソースが StreamGeometry かつ 0..24 座標系で妥当であること
            Assert.NotEmpty(iconsDict.Keys);
            foreach (object key in iconsDict.Keys)
            {
                var geometry = Assert.IsType<StreamGeometry>(iconsDict[key]);
                Assert.False(geometry.Bounds.IsEmpty, $"アイコン '{key}' の Bounds が空です。");
                Assert.True(geometry.Bounds.Left >= -0.5 && geometry.Bounds.Right <= 24.5,
                    $"アイコン '{key}' の横範囲 ({geometry.Bounds.Left}..{geometry.Bounds.Right}) が 0..24 座標系から外れています。");
                Assert.True(geometry.Bounds.Top >= -0.5 && geometry.Bounds.Bottom <= 24.5,
                    $"アイコン '{key}' の縦範囲 ({geometry.Bounds.Top}..{geometry.Bounds.Bottom}) が 0..24 座標系から外れています。");
            }

            // Assert: 全 Views/Themes XAML 内の Icon* ジオメトリ参照（DynamicResource / StaticResource）が Icons.xaml に定義されていること
            var iconRefRegex = new Regex(@"(?:Data\s*=\s*""|Property\s*=\s*""Data""[^>]*Value\s*=\s*"")\{(?:Dynamic|Static)Resource\s+(Icon[A-Za-z0-9_]+)\}");
            var referencedIconKeys = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach (var file in xamlFiles)
            {
                var content = File.ReadAllText(file);
                foreach (Match match in iconRefRegex.Matches(content))
                {
                    string iconKey = match.Groups[1].Value;
                    referencedIconKeys.Add(iconKey);
                    Assert.True(iconsDict.Contains(iconKey),
                        $"'{Path.GetFileName(file)}' が参照する '{iconKey}' が Icons.xaml に定義されていません。");
                }
            }

            // Assert: Icons.xaml に未使用キーが残っていないこと
            var unusedIconKeys = rawKeys.Where(k => !referencedIconKeys.Contains(k!)).ToList();
            Assert.True(unusedIconKeys.Count == 0,
                $"Icons.xaml に未使用キーが残っています: {string.Join(", ", unusedIconKeys)}");

            Assert.Contains("IconLibraryMusic", referencedIconKeys);
            Assert.Contains("IconArtist", referencedIconKeys);
            Assert.Contains("IconDiscoverTune", referencedIconKeys);

            // Assert: Issue #758 で破棄した未使用 3 ファイルが存在しないこと
            Assert.False(File.Exists(Path.Combine(rootDir, "AudioEffector", "Assets", "Images", "default_spectrum_bg.png")));
            Assert.False(File.Exists(Path.Combine(rootDir, "AudioEffector", "Assets", "Images", "favorites_bg.png")));
            Assert.False(File.Exists(Path.Combine(rootDir, "AudioEffector", "AudioEffector_icon.ico")));
            Assert.True(File.Exists(Path.Combine(rootDir, "AudioEffector", "Assets", "Images", "default_now_playing_bg.png")));
            Assert.True(File.Exists(Path.Combine(rootDir, "AudioEffector", "AudioEffector.ico")));
        });
    }

    /// <summary>
    /// 収録曲ソケットトレイ専用背景トークン（OverlayTraySurfaceColor / OverlayTraySurfaceBrush）が
    /// DarkTheme / LightTheme 両方に高不透明暗色として定義されており、既存の OverlaySurface トークンも維持されていることを検証します。
    /// </summary>
    [Fact]
    public void Theme_OverlayTraySurfaceトークン_両テーマで高不透明暗色として定義されOverlaySurfaceと分離されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var darkUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml");
            var lightUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml");

            // Act
            var sut = new ResourceDictionary { Source = darkUri };
            var lightDict = new ResourceDictionary { Source = lightUri };

            // Assert
            Assert.True(sut.Contains("OverlayTraySurfaceColor"));
            Assert.True(sut.Contains("OverlayTraySurfaceBrush"));
            Assert.True(lightDict.Contains("OverlayTraySurfaceColor"));
            Assert.True(lightDict.Contains("OverlayTraySurfaceBrush"));

            var darkTray = Assert.IsType<SolidColorBrush>(sut["OverlayTraySurfaceBrush"]);
            var lightTray = Assert.IsType<SolidColorBrush>(lightDict["OverlayTraySurfaceBrush"]);
            var darkOverlay = Assert.IsType<SolidColorBrush>(sut["OverlaySurfaceBrush"]);
            var lightOverlay = Assert.IsType<SolidColorBrush>(lightDict["OverlaySurfaceBrush"]);

            Assert.Equal((Color)sut["OverlayTraySurfaceColor"], darkTray.Color);
            Assert.Equal((Color)lightDict["OverlayTraySurfaceColor"], lightTray.Color);
            Assert.True(darkTray.Color.A > darkOverlay.Color.A);
            Assert.True(lightTray.Color.A > lightOverlay.Color.A);
            Assert.True(darkTray.Color.A >= 0xE6);
            Assert.True(lightTray.Color.A >= 0xE6);
        });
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
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
        }
        throw new InvalidOperationException("AudioEffector.sln が見つかりませんでした。");
    }
}
