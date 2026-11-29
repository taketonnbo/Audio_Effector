using System;
using System.IO;
using System.Xml.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Views;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="MainWindow"/> の最小化時コンパクトプレイヤー表示判定および画面切替定義を検証するテストクラス。
/// </summary>
public sealed class MainWindowTests
{
    /// <summary>
    /// DisableMiniPlayerOnMinimize が true の場合、最小化時にコンパクトプレイヤーを表示しない（false を返す）ことを検証します。
    /// </summary>
    [Fact]
    public void ShouldShowMiniPlayerOnMinimize_DisableMiniPlayerOnMinimizeがTrueの場合_Falseを返す()
    {
        // Arrange
        var sut = new AppSettings { DisableMiniPlayerOnMinimize = true };

        // Act
        bool result = MainWindow.ShouldShowMiniPlayerOnMinimize(sut);

        // Assert
        Assert.False(result);
    }

    /// <summary>
    /// DisableMiniPlayerOnMinimize が false（既定値）の場合、最小化時にコンパクトプレイヤーを表示する（true を返す）ことを検証します。
    /// </summary>
    [Fact]
    public void ShouldShowMiniPlayerOnMinimize_DisableMiniPlayerOnMinimizeがFalseの場合_Trueを返す()
    {
        // Arrange
        var sut = new AppSettings { DisableMiniPlayerOnMinimize = false };

        // Act
        bool result = MainWindow.ShouldShowMiniPlayerOnMinimize(sut);

        // Assert
        Assert.True(result);
    }

    /// <summary>
    /// 設定オブジェクトが null の場合でも例外を発生させず、既定動作としてコンパクトプレイヤーを表示する（true を返す）ことを検証します。
    /// </summary>
    [Fact]
    public void ShouldShowMiniPlayerOnMinimize_設定がNullの場合_既定動作としてTrueを返す()
    {
        // Arrange
        AppSettings? sut = null;

        // Act
        bool result = MainWindow.ShouldShowMiniPlayerOnMinimize(sut);

        // Assert
        Assert.True(result);
    }

    /// <summary>
    /// MainWindow.xaml のメイン CachedViewHost に ViewType.AlbumDetail 用の CachedViewEntry と AlbumDetailView が定義されていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_ViewTypeAlbumDetail切替定義_AlbumDetailViewのDataTriggerが存在すること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace controlsNs = "clr-namespace:AudioEffector.Presentation.Controls";
        XNamespace viewsNs = "clr-namespace:AudioEffector.Presentation.Views";

        // Act
        var albumDetailEntry = System.Linq.Enumerable.Single(
            sut.Descendants(controlsNs + "CachedViewEntry"),
            entry => string.Equals((string?)entry.Attribute("ViewType"), "{x:Static vm:ViewType.AlbumDetail}", StringComparison.Ordinal));
        var albumDetailViewElement = System.Linq.Enumerable.Single(
            albumDetailEntry.Descendants(viewsNs + "AlbumDetailView"));

        // Assert
        Assert.Equal("{Binding AlbumDetail}", (string?)albumDetailViewElement.Attribute("DataContext"));
    }

    /// <summary>
    /// MainWindow.xaml のスペクトラムバー描画が固定 Height=80 および ScaleTransform.ScaleY 構成であることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_スペクトラムバー定義_固定HeightとScaleTransform構成であること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var spectrumControl = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "ItemsControl"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "SpectrumBarsControl", StringComparison.Ordinal));
        var barBorder = System.Linq.Enumerable.Single(spectrumControl.Descendants(wpfn + "Border"));
        var scaleTransform = System.Linq.Enumerable.Single(barBorder.Descendants(wpfn + "ScaleTransform"));

        // Assert
        Assert.Equal("80", (string?)barBorder.Attribute("Height"));
        Assert.Equal("0.5,1", (string?)barBorder.Attribute("RenderTransformOrigin"));
        Assert.Equal("{Binding ScaleY}", (string?)scaleTransform.Attribute("ScaleY"));
    }

    /// <summary>
    /// MainWindow.xaml の右側タブ右上に拡大／縮小の単一ボタン、コンパクト上部情報行へ干渉防止マージン、
    /// 下部拡張領域へ 3 タブバーおよび LyricsView / ListeningStatsView が仕様通り定義されていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_右側タブ3タブ統合_単一サイズ切替ボタンとマージンと3タブおよびビューが仕様通り定義されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        XNamespace viewsNs = "clr-namespace:AudioEffector.Presentation.Views";

        // Act
        var legacyLyricsToggle = System.Linq.Enumerable.FirstOrDefault(
            sut.Descendants(wpfn + "ToggleButton"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "LyricsToggleButton", StringComparison.Ordinal));
        var sizeModeButton = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "AlbumViewSizeModeButton", StringComparison.Ordinal));
        var compactInfoGrid = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightPanelCompactInfoGrid", StringComparison.Ordinal));
        var lyricsTabButton = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightExtensionLyricsTabButton", StringComparison.Ordinal));
        var dashboardTabButton = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightExtensionDashboardTabButton", StringComparison.Ordinal));
        var tagsTabButton = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightExtensionTagsTabButton", StringComparison.Ordinal));
        var lyricsView = System.Linq.Enumerable.Single(
            sut.Descendants(viewsNs + "LyricsView"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightPanelLyricsView", StringComparison.Ordinal));
        var dashboardView = System.Linq.Enumerable.Single(
            sut.Descendants(viewsNs + "ListeningStatsView"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightPanelDashboardView", StringComparison.Ordinal));
        var tagsView = System.Linq.Enumerable.Single(
            sut.Descendants(viewsNs + "SmartTagsView"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightPanelTagsView", StringComparison.Ordinal));

        // Assert
        Assert.Null(legacyLyricsToggle);
        Assert.Equal("{Binding ToggleAlbumViewSizeModeCommand}", (string?)sizeModeButton.Attribute("Command"));
        Assert.Equal("28", (string?)sizeModeButton.Attribute("Width"));
        Assert.Equal("28", (string?)sizeModeButton.Attribute("Height"));
        Assert.Equal("0,0,38,8", (string?)compactInfoGrid.Attribute("Margin"));
        Assert.Equal("{Binding SelectRightExtensionTabCommand}", (string?)lyricsTabButton.Attribute("Command"));
        Assert.Equal("{Binding SelectRightExtensionTabCommand}", (string?)dashboardTabButton.Attribute("Command"));
        Assert.Equal("{Binding SelectRightExtensionTabCommand}", (string?)tagsTabButton.Attribute("Command"));
        Assert.Equal("{Binding Lyrics}", (string?)lyricsView.Attribute("DataContext"));
        Assert.Equal("{Binding ListeningStats}", (string?)dashboardView.Attribute("DataContext"));
        Assert.Equal("{Binding SmartTags}", (string?)tagsView.Attribute("DataContext"));
    }

    /// <summary>
    /// MainWindow.xaml のメインコンテンツ領域背面にタブ背景レイヤー（TabBackgroundLayer / TabBackgroundImage / TabBackgroundOverlay）が
    /// ヒットテスト無効・UniformToFill・非表示時 Collapsed・条件付き BlurEffect・テーマ連動オーバーレイで定義されていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_タブ背景レイヤー定義_パフォーマンス配慮とテーマ連動オーバーレイが仕様通り定義されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var backgroundLayer = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TabBackgroundLayer", StringComparison.Ordinal));
        var backgroundImage = System.Linq.Enumerable.Single(
            backgroundLayer.Descendants(wpfn + "Image"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TabBackgroundImage", StringComparison.Ordinal));
        var blurredBackgroundImage = System.Linq.Enumerable.Single(
            backgroundLayer.Descendants(wpfn + "Image"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TabBackgroundBlurredImage", StringComparison.Ordinal));
        var backgroundOverlay = System.Linq.Enumerable.Single(
            backgroundLayer.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TabBackgroundOverlay", StringComparison.Ordinal));
        var blurEffect = System.Linq.Enumerable.Single(
            blurredBackgroundImage.Descendants(wpfn + "BlurEffect"));

        // Assert
        Assert.Equal("False", (string?)backgroundLayer.Attribute("IsHitTestVisible"));
        Assert.Equal("{Binding IsTabBackgroundVisible, Converter={StaticResource BoolToVis}}", (string?)backgroundLayer.Attribute("Visibility"));
        Assert.Equal("UniformToFill", (string?)backgroundImage.Attribute("Stretch"));
        Assert.Equal("{Binding CurrentTabBackgroundImageSource}", (string?)backgroundImage.Attribute("Source"));
        Assert.Equal("{Binding CurrentTabBackgroundOpacity}", (string?)backgroundImage.Attribute("Opacity"));
        Assert.Equal("UniformToFill", (string?)blurredBackgroundImage.Attribute("Stretch"));
        Assert.Equal("{Binding CurrentTabBackgroundBlurRadius}", (string?)blurEffect.Attribute("Radius"));
        Assert.Equal("{DynamicResource WindowBackgroundBrush}", (string?)backgroundOverlay.Attribute("Background"));
        Assert.Equal("False", (string?)backgroundOverlay.Attribute("IsHitTestVisible"));
    }

    /// <summary>
    /// WM_DEVICECHANGEのwParamについて、USB接続・切断およびMTP/WPDデバイスノード変更のみが通知対象と判定されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(MainWindow.DBT_DEVICEARRIVAL, true)]
    [InlineData(MainWindow.DBT_DEVICEREMOVECOMPLETE, true)]
    [InlineData(MainWindow.DBT_DEVNODES_CHANGED, true)]
    [InlineData(0x0018, false)]
    [InlineData(0x8001, false)]
    [InlineData(0x0000, false)]
    public void IsRelevantDeviceChangeEvent_各種wParam受信時_対象イベントのみTrueを返すこと(int wParamValue, bool expected)
    {
        // Arrange
        var wParam = new IntPtr(wParamValue);

        // Act
        bool actual = MainWindow.IsRelevantDeviceChangeEvent(wParam);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// MainWindow.WndProc内のWM_DEVICECHANGE判定が、通常ウィンドウ表示時でも確実に到達するようミニプレイヤーガードより前に配置されていることを検証します。
    /// </summary>
    [Fact]
    public void WndProc_WM_DEVICECHANGE判定位置_ミニプレイヤーガードより前に配置されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowCsPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml.cs");
        string source = File.ReadAllText(mainWindowCsPath);

        // Act
        int wndProcIndex = source.IndexOf("WndProc(", StringComparison.Ordinal);
        int deviceChangeIndex = source.IndexOf("msg == WM_DEVICECHANGE", wndProcIndex, StringComparison.Ordinal);
        int restoringGuardIndex = source.IndexOf("if (_isRestoringFromMiniPlayer)", wndProcIndex, StringComparison.Ordinal);
        int miniPlayerGuardIndex = source.IndexOf("if (!isMiniPlayerMode)", wndProcIndex, StringComparison.Ordinal);

        // Assert
        Assert.True(wndProcIndex >= 0);
        Assert.True(deviceChangeIndex > wndProcIndex);
        Assert.True(deviceChangeIndex < restoringGuardIndex);
        Assert.True(deviceChangeIndex < miniPlayerGuardIndex);
    }

    private static string? FindRepositoryRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AudioEffector.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
