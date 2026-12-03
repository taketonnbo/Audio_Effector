using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Themes;

/// <summary>
/// テーマリソース（DarkTheme / LightTheme）のXAMLロード、主要ブラシ定義、およびビューのリソース参照検証を行うテストクラス。
/// </summary>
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
        RunInStaThread(() =>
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
        RunInStaThread(() =>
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
    /// およびアクセントカラーとしてテーマに依存しないAlwaysNeonCyanBrushが参照されていることを検証します。
    /// （Issue #202, #225）
    /// </summary>
    [Fact]
    public void PlayQueueSidePanel_再生オーバーレイ確認_AlwaysNeonCyanリソースを参照していること()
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

        // パネル内のアクセント表示（ヘッダーアイコン、アクティブインジケーター、予約クリア等）でAlwaysNeonCyanBrushが参照されていること
        Assert.Contains("{DynamicResource AlwaysNeonCyanBrush}", xamlContent);
    }

    /// <summary>
    /// PlayQueueSidePanel.xamlのヘッダー（タイトルおよびアイコン）において、AlwaysNeonCyanBrushが参照されていることを検証します。
    /// （Issue #202 再発防止）
    /// </summary>
    [Fact]
    public void PlayQueueSidePanel_ヘッダー確認_AlwaysNeonCyanリソースを参照していること()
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
        Assert.Equal("{DynamicResource AlwaysNeonCyanBrush}", titleBlock.Attribute("Foreground")?.Value);
    }

    /// <summary>
    /// DarkThemeおよびLightThemeにアクセントボタン上の反転文字色リソース（InverseTextForegroundBrush）が定義されていることを検証します。
    /// </summary>
    [Fact]
    public void Theme_リソース読み込み時_InverseTextForegroundBrushが両テーマで視認性の高い色として定義されていること()
    {
        RunInStaThread(() =>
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
        RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var xamlPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "MiniPlayerWindow.xaml");
            Assert.True(File.Exists(xamlPath), $"MiniPlayerWindow.xaml が見つかりません: {xamlPath}");

            var xamlContent = File.ReadAllText(xamlPath);
            var doc = XDocument.Parse(xamlContent);
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };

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
                Assert.True(darkDict.Contains(key), $"DarkTheme.xaml に未定義のリソース '{key}' が MiniPlayerWindow.xaml で参照されています。");
                Assert.True(lightDict.Contains(key), $"LightTheme.xaml に未定義のリソース '{key}' が MiniPlayerWindow.xaml で参照されています。");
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
        RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var titleBarResourcesPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Themes", "TitleBarResources.xaml");
            Assert.True(File.Exists(titleBarResourcesPath), $"TitleBarResources.xaml が見つかりません: {titleBarResourcesPath}");

            string titleBarResourcesXaml = File.ReadAllText(titleBarResourcesPath);
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };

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
                Assert.True(darkDict.Contains(key), $"DarkTheme.xaml に未定義のリソース '{key}' が TitleBarResources.xaml で参照されています。");
                Assert.True(lightDict.Contains(key), $"LightTheme.xaml に未定義のリソース '{key}' が TitleBarResources.xaml で参照されています。");
            }

            Assert.False(sut.Contains("TitleBarMenuButtonStyle"), "未使用スタイル TitleBarMenuButtonStyle が TitleBarResources.xaml に残存しています。");
        });
    }

    /// <summary>
    /// DarkTheme.xaml と LightTheme.xaml の定義済みリソースキー集合が完全に一致していることを検証します。
    /// </summary>
    [Fact]
    public void Theme_キー集合比較_DarkThemeとLightThemeのリソースキーが完全に一致すること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var darkUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml");
            var lightUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml");

            // Act
            var sut = new ResourceDictionary { Source = darkUri };
            var lightDict = new ResourceDictionary { Source = lightUri };
            var darkKeys = sut.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k, StringComparer.Ordinal).ToList();
            var lightKeys = lightDict.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k, StringComparer.Ordinal).ToList();

            // Assert
            Assert.NotEmpty(darkKeys);
            Assert.Equal(darkKeys, lightKeys);
        });
    }

    /// <summary>
    /// Issue #745 で拡張されたセマンティック・バッジ色、オーバーレイ色、アクセント半透明・スライダー色、
    /// および透過サーフェス分離用トークン（Color および SolidColorBrush）が DarkTheme / LightTheme 両方に定義され、
    /// Phase 1 初期値として透過サーフェス用トークンが既存不透明サーフェス値と整合していることを検証します。
    /// </summary>
    [Fact]
    public void Theme_拡張デザイントークン確認_全トークンが両テーマに定義され透過サーフェス初期値が既存不透明値と一致すること()
    {
        RunInStaThread(() =>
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
                "FavoriteAccent",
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

            // Phase 1 時点では透過サーフェス分離用トークンは既存サーフェスと同等の不透明初期値とする
            Assert.Equal((Color)sut["ControlBackgroundColor"], (Color)sut["SurfaceCardColor"]);
            Assert.Equal((Color)sut["BorderColor"], (Color)sut["SurfaceCardBorderColor"]);
            Assert.Equal((Color)sut["PanelBackgroundColor"], (Color)sut["SurfacePanelColor"]);
            Assert.Equal((Color)sut["BorderColor"], (Color)sut["SurfacePanelBorderColor"]);

            Assert.Equal((Color)lightDict["ControlBackgroundColor"], (Color)lightDict["SurfaceCardColor"]);
            Assert.Equal((Color)lightDict["BorderColor"], (Color)lightDict["SurfaceCardBorderColor"]);
            Assert.Equal((Color)lightDict["PanelBackgroundColor"], (Color)lightDict["SurfacePanelColor"]);
            Assert.Equal((Color)lightDict["BorderColor"], (Color)lightDict["SurfacePanelBorderColor"]);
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
        RunInStaThread(() =>
        {
            // Arrange
            var rootDir = FindWorkspaceRoot();
            var drawerPath = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views", "SpectrumAnalyzerDrawerView.xaml");
            Assert.True(File.Exists(drawerPath), $"SpectrumAnalyzerDrawerView.xaml が見つかりません: {drawerPath}");

            string drawerXaml = File.ReadAllText(drawerPath);
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml") };
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/LightTheme.xaml") };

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
                bool inDark = darkDict.Contains(key) || sut.Contains(key);
                bool inLight = lightDict.Contains(key) || sut.Contains(key);
                Assert.True(inDark, $"DarkTheme + SpectrumAnalyzerResources に未定義のリソース '{key}' が SpectrumAnalyzerDrawerView.xaml で参照されています。");
                Assert.True(inLight, $"LightTheme + SpectrumAnalyzerResources に未定義のリソース '{key}' が SpectrumAnalyzerDrawerView.xaml で参照されています。");
            }
        });
    }

    /// <summary>
    /// AudioEffector/App.xaml および Presentation/Views 配下の全 XAML において、
    /// HEX カラーおよび名前付き色（Transparent 除く）の直書きが 0 件であることを検証します。
    /// （Issue #746 再発防止）
    /// </summary>
    [Fact]
    public void ViewsおよびApp_ハードコード色検証_HEXおよび名前付き色の直書きが0件であること()
    {
        // Arrange
        var rootDir = FindWorkspaceRoot();
        var appDir = Path.Combine(rootDir, "AudioEffector");
        var xamlFiles = new[] { Path.Combine(appDir, "App.xaml") }
            .Concat(Directory.GetFiles(Path.Combine(appDir, "Presentation", "Views"), "*.xaml", SearchOption.AllDirectories))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var namedColors = typeof(Colors)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Select(p => p.Name)
            .Where(name => !string.Equals(name, "Transparent", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        var commentRegex = new System.Text.RegularExpressions.Regex(@"<!--.*?-->", System.Text.RegularExpressions.RegexOptions.Singleline);
        var hexRegex = new System.Text.RegularExpressions.Regex("\"(#[0-9A-Fa-f]{3,8})\"|>(#[0-9A-Fa-f]{3,8})<");
        var attrColorRegex = new System.Text.RegularExpressions.Regex(@"(?:Background|Foreground|BorderBrush|Fill|Stroke|Color|Value|OpacityMask|CaretBrush|SelectionBrush|To|From)=""([A-Za-z]+)""");

        // Act
        var sut = new List<string>();
        foreach (string file in xamlFiles)
        {
            string content = commentRegex.Replace(File.ReadAllText(file), string.Empty);
            string relativePath = Path.GetRelativePath(rootDir, file);

            foreach (System.Text.RegularExpressions.Match match in hexRegex.Matches(content))
            {
                string value = !string.IsNullOrEmpty(match.Groups[1].Value) ? match.Groups[1].Value : match.Groups[2].Value;
                sut.Add($"{relativePath}: HEX '{value}'");
            }

            foreach (System.Text.RegularExpressions.Match match in attrColorRegex.Matches(content))
            {
                string value = match.Groups[1].Value;
                if (namedColors.Contains(value))
                {
                    sut.Add($"{relativePath}: NamedColor '{value}'");
                }
            }
        }

        // Assert
        Assert.True(sut.Count == 0, $"ハードコード色が残存しています:{Environment.NewLine}{string.Join(Environment.NewLine, sut)}");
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
        Assert.True(File.Exists(xamlPath), $"PlaylistSelectionDialog.xaml が見つかりません: {xamlPath}");

        // Act
        var sut = XDocument.Parse(File.ReadAllText(xamlPath));
        var listBoxItemStyle = sut.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Style" &&
                string.Equals(e.Attribute("TargetType")?.Value, "ListBoxItem", StringComparison.Ordinal));

        // Assert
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

    private static void RunInStaThread(Action action)
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application();
                }
                action();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                // STAスレッド終了前にDispatcherをシャットダウンし、
                // 後続テストでdispatcher.Invoke()がハングするのを防止する
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            throw threadEx;
        }
    }
}
