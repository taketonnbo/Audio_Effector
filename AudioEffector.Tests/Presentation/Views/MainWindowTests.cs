using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Xml.Linq;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="MainWindow"/> の最小化時コンパクトプレイヤー表示判定および画面切替定義を検証するテストクラス。
/// </summary>
[Trait("Category", "Integration")]
public sealed class MainWindowTests
{
    /// <summary>
    /// DisableMiniPlayerOnMinimize が true の場合、最小化時にコンパクトプレイヤーを表示しない（false を返す）ことを検証します。
    /// </summary>
    [Fact]
    public void ShouldShowMiniPlayerOnMinimize_DisableMiniPlayerOnMinimizeがTrueの場合_Falseを返す()
    {
        // Arrange
        var sut = new UiSettings { DisableMiniPlayerOnMinimize = true };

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
        var sut = new UiSettings { DisableMiniPlayerOnMinimize = false };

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
        UiSettings? sut = null;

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
    /// MainWindow.xaml に SpectrumAnalyzerDrawerView が配置され、SpectrumAnalyzerDrawerView.xaml が 3 ペインおよび軽量カスタム描画 SpectrumCanvasControl 構成であることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_スペクトラムドロワー定義_専用UserControlとSpectrumCanvasControl構成であること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        string drawerXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "SpectrumAnalyzerDrawerView.xaml");
        var mainDoc = XDocument.Load(mainWindowXamlPath);
        var drawerDoc = XDocument.Load(drawerXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        XNamespace viewsNs = "clr-namespace:AudioEffector.Presentation.Views";
        XNamespace controlsNs = "clr-namespace:AudioEffector.Presentation.Controls";

        // Act
        var drawerElement = System.Linq.Enumerable.Single(mainDoc.Descendants(viewsNs + "SpectrumAnalyzerDrawerView"));
        var spectrumCanvas = System.Linq.Enumerable.Single(
            drawerDoc.Descendants(controlsNs + "SpectrumCanvasControl"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "SpectrumCanvas", StringComparison.Ordinal));
        var dropShadows = System.Linq.Enumerable.ToList(drawerDoc.Descendants(wpfn + "DropShadowEffect"));
        var visualBrushes = System.Linq.Enumerable.ToList(drawerDoc.Descendants(wpfn + "VisualBrush"));

        // Assert
        Assert.Equal("2", (string?)drawerElement.Attribute("Grid.Row"));
        Assert.Equal("{Binding SpectrumAnalyzer.SpectrumDisplayMode}", (string?)spectrumCanvas.Attribute("DisplayMode"));
        Assert.Equal("{Binding SpectrumAnalyzer.ShowPeakHold}", (string?)spectrumCanvas.Attribute("ShowPeakHold"));
        Assert.Equal("{Binding SpectrumAnalyzer.ShowDbGrid}", (string?)spectrumCanvas.Attribute("ShowDbGrid"));
        Assert.Empty(dropShadows);
        Assert.Empty(visualBrushes);
    }

    /// <summary>
    /// SpectrumAnalyzerDrawerView.UpdateResponsiveSidePanes が 1100px 境界で左右ペインを自動縮退／表示切替することを検証します。
    /// </summary>
    [Fact]
    public void SpectrumAnalyzerDrawerView_幅1100px境界_左右ペインが自動縮退および展開されること()
    {
        // Arrange & Act
        System.Windows.Visibility leftNarrow = System.Windows.Visibility.Visible;
        System.Windows.Visibility rightNarrow = System.Windows.Visibility.Visible;
        System.Windows.Visibility leftWide = System.Windows.Visibility.Collapsed;
        System.Windows.Visibility rightWide = System.Windows.Visibility.Collapsed;

        WpfStaTestHelper.RunInStaThread(() =>
        {
            var sut = new AudioEffector.Presentation.Views.SpectrumAnalyzerDrawerView();
            sut.UpdateResponsiveSidePanes(1099.0);
            leftNarrow = sut.LeftMeterPane.Visibility;
            rightNarrow = sut.RightTelemetryPane.Visibility;

            sut.UpdateResponsiveSidePanes(1100.0);
            leftWide = sut.LeftMeterPane.Visibility;
            rightWide = sut.RightTelemetryPane.Visibility;
        });

        // Assert
        Assert.Equal(System.Windows.Visibility.Collapsed, leftNarrow);
        Assert.Equal(System.Windows.Visibility.Collapsed, rightNarrow);
        Assert.Equal(System.Windows.Visibility.Visible, leftWide);
        Assert.Equal(System.Windows.Visibility.Visible, rightWide);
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
        Assert.Equal("32", (string?)sizeModeButton.Attribute("Width"));
        Assert.Equal("32", (string?)sizeModeButton.Attribute("Height"));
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
    /// ヒットテスト無効・UniformToFill・非表示時 Collapsed・BitmapCache・リアルタイム BlurEffect 非使用・テーマ連動オーバーレイで定義されていることを検証します。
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
            backgroundLayer.Descendants(wpfn + "Image"));
        var backgroundOverlay = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TabBackgroundOverlay", StringComparison.Ordinal));
        var blurEffects = System.Linq.Enumerable.ToList(
            backgroundLayer.Descendants(wpfn + "BlurEffect"));

        // Assert
        Assert.Equal("False", (string?)backgroundLayer.Attribute("IsHitTestVisible"));
        Assert.Equal("BitmapCache", (string?)backgroundLayer.Attribute("CacheMode"));
        Assert.Equal("{Binding IsTabBackgroundVisible, Converter={StaticResource BoolToVis}}", (string?)backgroundLayer.Attribute("Visibility"));
        Assert.Equal("TabBackgroundImage", (string?)backgroundImage.Attribute(xNs + "Name"));
        Assert.Equal("UniformToFill", (string?)backgroundImage.Attribute("Stretch"));
        Assert.Equal("{Binding CurrentTabBackgroundImageSource}", (string?)backgroundImage.Attribute("Source"));
        Assert.Equal("{Binding CurrentTabBackgroundOpacity}", (string?)backgroundImage.Attribute("Opacity"));
        Assert.Empty(blurEffects);
        Assert.Equal("{DynamicResource WindowBackgroundBrush}", (string?)backgroundOverlay.Attribute("Background"));
        Assert.Equal("0.45", (string?)backgroundOverlay.Attribute("Opacity"));
        Assert.Equal("False", (string?)backgroundOverlay.Attribute("IsHitTestVisible"));
        Assert.Equal("{Binding IsTabBackgroundVisible, Converter={StaticResource BoolToVis}}", (string?)backgroundOverlay.Attribute("Visibility"));
    }

    /// <summary>
    /// MainWindow.xaml の TabBackgroundLayer がメインコンテンツ領域（Row 1）と下部スペクトラムドロワー（Row 2）を跨ぐ
    /// 親 Grid（MainWorkspaceRootGrid）の最背面へ Grid.Row="1" Grid.RowSpan="2" で配置され、
    /// MainContentPaneGrid・左右カラム・右側拡張領域が Transparent で背景透過を妨げないことを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_タブ背景レイヤー配置_左右ペイン共通親Gridの背面に配置され左右カラムが透過構成であること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var workspaceRootGrid = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainWorkspaceRootGrid", StringComparison.Ordinal));
        var workspaceBackgroundBase = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "WorkspaceBackgroundBase", StringComparison.Ordinal));
        var mainContentPaneGrid = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainContentPaneGrid", StringComparison.Ordinal));
        var backgroundLayer = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TabBackgroundLayer", StringComparison.Ordinal));
        var backgroundOverlay = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TabBackgroundOverlay", StringComparison.Ordinal));
        var leftPaneGrid = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "LeftPaneGrid", StringComparison.Ordinal));
        var rightPaneGrid = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightPaneGrid", StringComparison.Ordinal));
        var rightExtensionAreaGrid = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightExtensionAreaGrid", StringComparison.Ordinal));

        // Assert
        Assert.Same(workspaceRootGrid, workspaceBackgroundBase.Parent);
        Assert.Equal("{DynamicResource PanelBackgroundBrush}", (string?)workspaceBackgroundBase.Attribute("Background"));
        Assert.Equal("1", (string?)workspaceBackgroundBase.Attribute("Grid.Row"));
        Assert.Equal("2", (string?)workspaceBackgroundBase.Attribute("Grid.RowSpan"));
        Assert.Same(workspaceRootGrid, backgroundLayer.Parent);
        Assert.NotSame(leftPaneGrid, backgroundLayer.Parent);
        Assert.Equal("1", (string?)backgroundLayer.Attribute("Grid.Row"));
        Assert.Equal("2", (string?)backgroundLayer.Attribute("Grid.RowSpan"));
        Assert.Equal("0", (string?)backgroundLayer.Attribute("Panel.ZIndex"));
        Assert.Equal("Transparent", (string?)mainContentPaneGrid.Attribute("Background"));
        Assert.Equal("True", (string?)mainContentPaneGrid.Attribute("ClipToBounds"));
        Assert.Same(mainContentPaneGrid, backgroundOverlay.Parent);
        Assert.Equal("0", (string?)backgroundOverlay.Attribute("Grid.Column"));
        Assert.Equal("3", (string?)backgroundOverlay.Attribute("Grid.ColumnSpan"));
        Assert.Equal("0", (string?)backgroundOverlay.Attribute("Panel.ZIndex"));
        Assert.Equal("0", (string?)leftPaneGrid.Attribute("Grid.Column"));
        Assert.Equal("Transparent", (string?)leftPaneGrid.Attribute("Background"));
        Assert.Equal("2", (string?)rightPaneGrid.Attribute("Grid.Column"));
        Assert.Equal("Transparent", (string?)rightPaneGrid.Attribute("Background"));
        Assert.Equal("Transparent", (string?)rightExtensionAreaGrid.Attribute("Background"));
    }

    /// <summary>
    /// SpectrumAnalyzerDrawerView.xaml から旧アルバムアート背景・リアルタイム BlurEffect が撤去され、
    /// 透過ルート構成および背景不透明度スライダーが SpectrumAnalyzer.SpectrumBackgroundOpacity へバインドされていることを検証します。
    /// </summary>
    [Fact]
    public void SpectrumAnalyzerDrawerViewXaml_背景構成と不透明度スライダー_独自BlurEffectが撤去され不透明度スライダーがバインドされていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string drawerXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "SpectrumAnalyzerDrawerView.xaml");
        var sut = XDocument.Load(drawerXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var rootGrid = System.Linq.Enumerable.First(sut.Root!.Elements(wpfn + "Grid"));
        var slidePanel = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "SpectrumSlidePanel", StringComparison.Ordinal));
        var spectrumOverlay = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "SpectrumBackgroundOverlay", StringComparison.Ordinal));
        var opacitySlider = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Slider"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "SpectrumBackgroundOpacitySlider", StringComparison.Ordinal));
        var blurEffects = System.Linq.Enumerable.ToList(sut.Descendants(wpfn + "BlurEffect"));
        var legacyBgImages = System.Linq.Enumerable.ToList(
            System.Linq.Enumerable.Where(
                sut.Descendants(wpfn + "Image"),
                img =>
                {
                    string? src = (string?)img.Attribute("Source");
                    return src != null && (src.Contains("SpectrumBackgroundImage", StringComparison.Ordinal) || src.Contains("SpectrumBackgroundImageGray", StringComparison.Ordinal));
                }));

        // Assert
        Assert.Equal("Transparent", (string?)rootGrid.Attribute("Background"));
        Assert.Equal("Transparent", (string?)slidePanel.Attribute("Background"));
        Assert.Equal("{DynamicResource SpectrumBackdropBrush}", (string?)spectrumOverlay.Attribute("Background"));
        Assert.Equal("False", (string?)spectrumOverlay.Attribute("IsHitTestVisible"));
        Assert.Equal("{Binding SpectrumAnalyzer.SpectrumBackgroundOpacity, Mode=TwoWay}", (string?)opacitySlider.Attribute("Value"));
        Assert.Equal("0", (string?)opacitySlider.Attribute("Minimum"));
        Assert.Equal("1", (string?)opacitySlider.Attribute("Maximum"));
        Assert.Empty(blurEffects);
        Assert.Empty(legacyBgImages);
    }

    /// <summary>
    /// 右側パネル内子ビュー（LyricsView / LrcGeneratorView / ListeningStatsView / SmartTagsView）の通常モード背景が
    /// 共通背景レイヤーを遮らない Transparent 構成であり、LyricsView のコンパクトモード背景は維持されていることを検証します。
    /// </summary>
    [Fact]
    public void RightPanelChildViewsXaml_右側パネル子ビュー背景_通常モードがTransparentでコンパクト歌詞背景が維持されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string viewsDir = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views");
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        var sut = new[]
        {
            XDocument.Load(Path.Combine(viewsDir, "LyricsView.xaml")),
            XDocument.Load(Path.Combine(viewsDir, "LrcGeneratorView.xaml")),
            XDocument.Load(Path.Combine(viewsDir, "ListeningStatsView.xaml")),
            XDocument.Load(Path.Combine(viewsDir, "SmartTagsView.xaml")),
        };

        // Act
        var lyricsOuterBorder = System.Linq.Enumerable.Single(
            sut[0].Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "OuterContainerBorder", StringComparison.Ordinal));
        var lyricsOuterStyle = lyricsOuterBorder.Element(wpfn + "Border.Style")!.Element(wpfn + "Style")!;
        var lyricsDefaultBgSetter = System.Linq.Enumerable.Single(
            lyricsOuterStyle.Elements(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("Property"), "Background", StringComparison.Ordinal));
        var lyricsCompactBgSetter = System.Linq.Enumerable.Single(
            lyricsOuterStyle.Descendants(wpfn + "DataTrigger").Elements(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("Property"), "Background", StringComparison.Ordinal));

        var lrcRootBorder = System.Linq.Enumerable.Single(sut[1].Root!.Elements(wpfn + "Border"));
        var statsRootBorder = System.Linq.Enumerable.Single(sut[2].Root!.Elements(wpfn + "Border"));
        var tagsRootBorder = System.Linq.Enumerable.Single(sut[3].Root!.Elements(wpfn + "Border"));

        // Assert
        Assert.Equal("Transparent", (string?)lyricsDefaultBgSetter.Attribute("Value"));
        Assert.Equal("{DynamicResource WindowBackgroundBrush}", (string?)lyricsCompactBgSetter.Attribute("Value"));
        Assert.Equal("Transparent", (string?)lrcRootBorder.Attribute("Background"));
        Assert.Equal("Transparent", (string?)statsRootBorder.Attribute("Background"));
        Assert.Equal("Transparent", (string?)tagsRootBorder.Attribute("Background"));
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

    /// <summary>
    /// 2ペイン統合済みの PlaylistSelectorView.xaml に独自背景 Image（PlaylistBackgroundImage）およびリアルタイム BlurEffect が存在せず、
    /// ルート Grid が透過構成（Transparent）で背面の共通タブ背景レイヤー（TabBackgroundLayer）を遮らないことを検証します。
    /// </summary>
    [Fact]
    public void PlaylistSelectorViewXaml_背景構成_独自背景ImageとリアルタイムBlurEffectが存在せず透過構成であること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string playlistViewXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "PlaylistSelectorView.xaml");
        var sut = XDocument.Load(playlistViewXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        // Act
        var rootGrid = System.Linq.Enumerable.First(sut.Root!.Elements(wpfn + "Grid"));
        var blurEffects = System.Linq.Enumerable.ToList(sut.Descendants(wpfn + "BlurEffect"));
        var legacyBgImages = System.Linq.Enumerable.ToList(
            System.Linq.Enumerable.Where(
                sut.Descendants(wpfn + "Image"),
                img => string.Equals((string?)img.Attribute("Source"), "{Binding PlaylistBackgroundImage}", StringComparison.Ordinal)));

        // Assert
        Assert.Equal("Transparent", (string?)rootGrid.Attribute("Background"));
        Assert.Empty(blurEffects);
        Assert.Empty(legacyBgImages);
    }

    /// <summary>
    /// MainWindow.xaml の WindowChrome.CaptionHeight が 36 に設定され、Row 0 に TitleBarView がイベント接続済みで配置されており、
    /// 旧直書きウィンドウ制御ボタンが除去されていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_タイトルバー抽出定義_WindowChrome高さ36pxとTitleBarView組み込みが仕様通りであること()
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
        var windowChrome = System.Linq.Enumerable.Single(sut.Descendants(wpfn + "WindowChrome"));
        var titleBarView = System.Linq.Enumerable.Single(sut.Descendants(viewsNs + "TitleBarView"));
        var legacyMinButtons = System.Linq.Enumerable.ToList(
            System.Linq.Enumerable.Where(
                sut.Descendants(wpfn + "Button"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "TitleBarMinimizeButton", StringComparison.Ordinal)));

        // Assert
        Assert.Equal("36", (string?)windowChrome.Attribute("CaptionHeight"));
        Assert.Equal("TitleBar", (string?)titleBarView.Attribute(xNs + "Name"));
        Assert.Equal("0", (string?)titleBarView.Attribute("Grid.Row"));
        Assert.Equal("TitleBar_MinimizeRequested", (string?)titleBarView.Attribute("MinimizeRequested"));
        Assert.Equal("TitleBar_MaximizeRestoreRequested", (string?)titleBarView.Attribute("MaximizeRestoreRequested"));
        Assert.Equal("TitleBar_CloseRequested", (string?)titleBarView.Attribute("CloseRequested"));
        Assert.Empty(legacyMinButtons);
    }

    /// <summary>
    /// MainWindow.xaml で SidebarControl.IsPinned が IsSidebarPinned へバインドされ、
    /// MainWorkspaceRootGrid の Margin が IsSidebarPinned=True 時に 200,0,0,0 へ切り替わる定義であることを検証します
    /// </summary>
    [Fact]
    public void MainWindowXaml_サイドバー固定連動定義_SidebarのIsPinnedと本文左マージンDataTriggerが定義されていること()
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
        var sidebar = System.Linq.Enumerable.Single(sut.Descendants(viewsNs + "SidebarControl"));
        var workspaceGrid = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainWorkspaceRootGrid", StringComparison.Ordinal));
        var pinTrigger = System.Linq.Enumerable.Single(
            workspaceGrid.Descendants(wpfn + "DataTrigger"),
            dt => string.Equals((string?)dt.Attribute("Binding"), "{Binding IsSidebarPinned}", StringComparison.Ordinal)
                && string.Equals((string?)dt.Attribute("Value"), "True", StringComparison.Ordinal));
        var pinnedMarginSetter = System.Linq.Enumerable.Single(
            pinTrigger.Elements(wpfn + "Setter"),
            s => string.Equals((string?)s.Attribute("Property"), "Margin", StringComparison.Ordinal));

        // Assert
        Assert.Equal("{Binding IsSidebarPinned, Mode=OneWay}", (string?)sidebar.Attribute("IsPinned"));
        Assert.Equal("{Binding SidebarMode, Mode=OneWay}", (string?)sidebar.Attribute("DisplayMode"));
        Assert.Null(workspaceGrid.Attribute("Margin"));
        Assert.Equal("200,0,0,0", (string?)pinnedMarginSetter.Attribute("Value"));
    }

    /// <summary>
    /// MainWindow.xaml の Zen Mode 解除フロートボタン（ZenModeExitButton）が
    /// IsZenMode 連動の Collapsed 可視性・Panel.ZIndex="40"・ExitZenModeCommand・キーボードフォーカス枠トリガー・
    /// リアルタイムエフェクト非使用で定義されていることを検証します
    /// </summary>
    [Fact]
    public void MainWindowXaml_ZenMode解除フロートボタン定義_ZIndexと可視性バインドとフォーカス枠トリガーが仕様通りであること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var exitButton = Enumerable.Single(
            sut.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ZenModeExitButton", StringComparison.Ordinal));
        var focusTrigger = Enumerable.Single(
            exitButton.Descendants(wpfn + "Trigger"),
            t => string.Equals((string?)t.Attribute("Property"), "IsKeyboardFocused", StringComparison.Ordinal)
                && string.Equals((string?)t.Attribute("Value"), "True", StringComparison.Ordinal));
        var rightPanelShiftTrigger = Enumerable.Single(
            exitButton.Descendants(wpfn + "DataTrigger"),
            dt => string.Equals((string?)dt.Attribute("Binding"), "{Binding IsRightPanelOpen}", StringComparison.Ordinal)
                && string.Equals((string?)dt.Attribute("Value"), "True", StringComparison.Ordinal));
        var dropShadows = Enumerable.ToList(exitButton.Descendants(wpfn + "DropShadowEffect"));
        var blurEffects = Enumerable.ToList(exitButton.Descendants(wpfn + "BlurEffect"));

        // Assert
        Assert.Equal("40", (string?)exitButton.Attribute("Panel.ZIndex"));
        Assert.Equal("{Binding ExitZenModeCommand}", (string?)exitButton.Attribute("Command"));
        Assert.Equal("{Binding IsZenMode, Converter={StaticResource BoolToVis}, FallbackValue=Collapsed}", (string?)exitButton.Attribute("Visibility"));
        Assert.Equal("Right", (string?)exitButton.Attribute("HorizontalAlignment"));
        Assert.Equal("Top", (string?)exitButton.Attribute("VerticalAlignment"));
        Assert.NotNull(focusTrigger);
        Assert.NotNull(rightPanelShiftTrigger);
        Assert.Empty(dropShadows);
        Assert.Empty(blurEffects);
    }

    /// <summary>
    /// MainWindow.xaml の PlayQueueSidePanelHost が MainWorkspaceRootGrid 内の Grid.Row="1" Grid.RowSpan="2"
    /// （トップバーの下）へ配置され、ZIndex・幅・クリッピング・ToastOverlayHost / ZenModeExitButton との重なり順が
    /// 仕様通り定義されていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_再生キューパネル配置_MainWorkspaceRootGrid内のRow1からRow2に配置されトップバーと分離されていること()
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
        var workspaceRootGrid = Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainWorkspaceRootGrid", StringComparison.Ordinal));
        var playQueueHost = Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "PlayQueueSidePanelHost", StringComparison.Ordinal));
        var playQueuePanel = Enumerable.Single(playQueueHost.Elements(viewsNs + "PlayQueueSidePanel"));
        var spectrumDrawer = Enumerable.Single(sut.Descendants(viewsNs + "SpectrumAnalyzerDrawerView"));
        var topBarGrid = Enumerable.Single(
            workspaceRootGrid.Elements(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute("Grid.Row"), "0", StringComparison.Ordinal));
        var toastOverlayHost = Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ToastOverlayHost", StringComparison.Ordinal));
        var zenModeExitButton = Enumerable.Single(
            sut.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ZenModeExitButton", StringComparison.Ordinal));
        var toastOpenMargins = toastOverlayHost.Descendants(wpfn + "MultiDataTrigger")
            .Where(t => t.Descendants(wpfn + "Condition").Any(c =>
                string.Equals((string?)c.Attribute("Binding"), "{Binding IsPlayQueuePanelOpen}", StringComparison.Ordinal)
                && string.Equals((string?)c.Attribute("Value"), "True", StringComparison.Ordinal)))
            .Select(t => (string?)t.Elements(wpfn + "Setter")
                .Single(s => string.Equals((string?)s.Attribute("Property"), "Margin", StringComparison.Ordinal))
                .Attribute("Value"))
            .ToList();

        // Assert
        Assert.Same(workspaceRootGrid, playQueueHost.Parent);
        Assert.Equal("1", (string?)playQueueHost.Attribute("Grid.Row"));
        Assert.Equal("2", (string?)playQueueHost.Attribute("Grid.RowSpan"));
        Assert.Equal("Right", (string?)playQueueHost.Attribute("HorizontalAlignment"));
        Assert.Equal("360", (string?)playQueueHost.Attribute("Width"));
        Assert.Equal("True", (string?)playQueueHost.Attribute("ClipToBounds"));
        Assert.Equal("30", (string?)playQueueHost.Attribute("Panel.ZIndex"));
        Assert.Equal("Right", (string?)playQueuePanel.Attribute("HorizontalAlignment"));

        Assert.Equal("0", (string?)topBarGrid.Attribute("Grid.Row"));
        Assert.Same(workspaceRootGrid, spectrumDrawer.Parent);
        Assert.Equal("2", (string?)spectrumDrawer.Attribute("Grid.Row"));
        Assert.Equal("1", (string?)spectrumDrawer.Attribute("Panel.ZIndex"));

        Assert.NotSame(workspaceRootGrid, toastOverlayHost.Parent);
        Assert.Equal("60", (string?)toastOverlayHost.Attribute("Panel.ZIndex"));
        Assert.Contains("0,0,376,32", toastOpenMargins);
        Assert.Contains("0,0,376,172", toastOpenMargins);

        Assert.NotSame(workspaceRootGrid, zenModeExitButton.Parent);
        Assert.Equal("40", (string?)zenModeExitButton.Attribute("Panel.ZIndex"));
    }

    /// <summary>
    /// Zen Mode 中にコマンドパレットを開いて Esc を押した場合はまずコマンドパレットのみが閉じて Zen Mode は維持され、
    /// 次の Esc で Zen Mode が解除されること、および IME 変換中やモーダル／メニュー表示中の Esc で誤解除されないことを検証します
    /// </summary>
    [Fact]
    public void HandleZenModeKeyInput_ZenMode中のEscキー入力_モーダルやIME変換を優先保護し通常Escのみ解除すること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { IsSidebarPinned = true };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        using var provider = CreateMinimalZenModeTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var vm = new MainViewModel();
            vm.IsSidebarPinned = true;
            vm.IsPlayQueuePanelOpen = true;
            vm.EnterZenMode();
            Assert.True(vm.IsZenMode);

            // Act & Assert 1: Zen Mode 中にコマンドパレットを開いて Esc → まずコマンドパレットのみ閉じる
            vm.CommandPalette.Open(CommandPaletteMode.Search);
            Assert.True(vm.CommandPalette.IsOpen);

            var paletteEscResult = MainWindow.HandleCommandPaletteKeyInput(Key.Escape, ModifierKeys.None, vm.CommandPalette);
            Assert.Equal(MainWindow.CommandPaletteKeyHandlingResult.Handled, paletteEscResult);
            Assert.False(vm.CommandPalette.IsOpen);
            Assert.True(vm.IsZenMode);

            // Act & Assert 2: コマンドパレットが開いたまま HandleZenModeKeyInput を直接呼んでも解除しない（二重防御）
            vm.CommandPalette.Open(CommandPaletteMode.Command);
            Assert.False(MainWindow.HandleZenModeKeyInput(Key.Escape, ModifierKeys.None, vm));
            Assert.True(vm.IsZenMode);
            vm.CommandPalette.Close();

            // Act & Assert 3: IME 変換中の Esc は横取りせず Zen Mode を維持する
            Assert.False(MainWindow.HandleZenModeKeyInput(Key.Escape, ModifierKeys.None, vm, isImeProcessed: true));
            Assert.True(vm.IsZenMode);

            // Act & Assert 4: モーダルダイアログ／メニュー展開中の Esc は横取りせず Zen Mode を維持する
            Assert.False(MainWindow.HandleZenModeKeyInput(Key.Escape, ModifierKeys.None, vm, hasBlockingOverlayOrDialog: true));
            Assert.True(vm.IsZenMode);

            // Act & Assert 5: 修飾キー付き Esc（Ctrl+Esc）では解除しない
            Assert.False(MainWindow.HandleZenModeKeyInput(Key.Escape, ModifierKeys.Control, vm));
            Assert.True(vm.IsZenMode);

            // Act & Assert 6: 通常の Esc で Zen Mode が解除され直前のペイン状態へ復元されること
            Assert.True(MainWindow.HandleZenModeKeyInput(Key.Escape, ModifierKeys.None, vm));
            Assert.False(vm.IsZenMode);
            Assert.True(vm.IsSidebarPinned);
            Assert.True(vm.IsPlayQueuePanelOpen);

            // Act & Assert 7: Zen Mode オフ時の Esc は false を返すこと
            Assert.False(MainWindow.HandleZenModeKeyInput(Key.Escape, ModifierKeys.None, vm));
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// LrcPreviewLineViewModel がインライン編集中の TextBox にフォーカスがある場合は IsInlineEditFocused が true を返し、
    /// Zen Mode 中の Esc で編集キャンセルが優先保護されること、および編集終了後や通常 TextBox では false を返すことを検証します
    /// </summary>
    [Fact]
    public void IsInlineEditFocused_LrcPreviewLine編集中TextBoxの場合_Trueを返し非編集中や通常TextBoxではFalseを返すこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var lineVm = new LrcPreviewLineViewModel(0, TimeSpan.FromSeconds(1), "Sample lyric");
            var lrcEditBox = new TextBox { DataContext = lineVm };
            var normalTextBox = new TextBox();

            // Act & Assert 1: 編集開始前は false
            Assert.False(MainWindow.IsInlineEditFocused(lrcEditBox));
            Assert.False(MainWindow.IsInlineEditFocused(normalTextBox));
            Assert.False(MainWindow.IsInlineEditFocused(null));

            // Act & Assert 2: インライン編集中は true（Esc による Zen Mode 誤解除を抑止できる）
            lineVm.BeginEditCommand.Execute(null);
            Assert.True(lineVm.IsEditing);
            Assert.True(MainWindow.IsInlineEditFocused(lrcEditBox));

            // Act & Assert 3: 編集キャンセル後は false に戻る
            lineVm.CancelEditCommand.Execute(null);
            Assert.False(lineVm.IsEditing);
            Assert.False(MainWindow.IsInlineEditFocused(lrcEditBox));
        });
    }

    /// <summary>
    /// F5 キー入力による手動画面リフレッシュが通常時のみ発火し、編集可能テキスト入力欄（TextBox / PasswordBox / 編集可能 ComboBox）・
    /// IME 変換中・コマンドパレット開時・ブロッキングオーバーレイ表示中・修飾キー併用時・キーリピート時には抑止されることを検証します
    /// </summary>
    [Fact]
    public void HandleWorkspaceRefreshKeyInput_F5キー入力と抑止条件_通常時のみ発火し各種保護条件では抑止されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_MainWindowF5_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            IServiceProvider? previousProvider = App.ServiceProvider;
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var uiSettingsMock = new Mock<IUiSettingsService>();
            uiSettingsMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());

            int playlistReloadCount = 0;
            var playlistRepoMock = new Mock<IPlaylistRepository>();
            playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    Interlocked.Increment(ref playlistReloadCount);
                    return Task.FromResult<IReadOnlyList<UserPlaylist>>(Array.Empty<UserPlaylist>());
                });

            var tagRepoMock = new Mock<ITagRepository>();
            tagRepoMock.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new System.Collections.Generic.Dictionary<TrackId, System.Collections.Generic.IReadOnlyList<TagName>>());
            tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TagName>());

            using var toastService = new FakeToastService();
            var dataDirMock = new Mock<IDataDirectoryProvider>();
            dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var statsRepoMock = new Mock<IListeningStatsRepository>();
            statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackListeningStat>());
            statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackPlayRecord>());
            var lyricsProviderMock = new Mock<ILyricsProvider>();
            var eventBus = new InMemoryEventBus();
            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var lyricsService = new LyricsApplicationService(lyricsProviderMock.Object, eventBus);
            var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus, favoriteRepoMock.Object);
            var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
            var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
            using var playlistViewModel = new PlaylistViewModel(playlistService, libraryService, audioServiceMock.Object, eventBus, new FakeDialogService(), toastService);
            var uiDispatcherMock = new Mock<IUiDispatcher>();
            uiDispatcherMock.Setup(d => d.Invoke(It.IsAny<Action>())).Callback<Action>(a => a());
            uiDispatcherMock.Setup(d => d.BeginInvoke(It.IsAny<Action>())).Callback<Action>(a => a());

            var services = new ServiceCollection();
            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton(uiDispatcherMock.Object);
            services.AddSingleton(dataDirMock.Object);
            services.AddSingleton<IToastService>(toastService);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(uiSettingsMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(audioAppService);
            services.AddSingleton(new Mock<IAudioEngine>().Object);
            services.AddSingleton(statsRepoMock.Object);
            services.AddSingleton(recentRepoMock.Object);
            services.AddSingleton(playlistRepoMock.Object);
            services.AddSingleton(tagRepoMock.Object);
            services.AddSingleton(playlistService);
            services.AddSingleton(playlistViewModel);
            services.AddSingleton(smartTagsService);
            services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
            services.AddSingleton(libraryService);
            services.AddSingleton(lyricsService);
            services.AddSingleton<ListeningStatsApplicationService>();
            services.AddSingleton<PlayerControlViewModel>();

            using var provider = services.BuildServiceProvider();
            try
            {
                App.ServiceProvider = provider;
                using var sut = new MainViewModel();
                WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.Playlist!.EnsurePlaylistsLoadedAsync(),
                    TimeSpan.FromSeconds(5));
                Interlocked.Exchange(ref playlistReloadCount, 0);

                var editableTextBox = new TextBox();
                var readOnlyTextBox = new TextBox { IsReadOnly = true };
                var passwordBox = new PasswordBox();
                var editableComboBox = new ComboBox { IsEditable = true };
                var readOnlyComboBox = new ComboBox { IsEditable = false };

                // Act & Assert 1: 編集可能テキスト入力フォーカス中は抑止されること
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, editableTextBox));
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, passwordBox));
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, editableComboBox));

                // Act & Assert 2: IME 変換中・ブロッキングオーバーレイ表示中・コマンドパレット開時・修飾キー併用時は抑止されること
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, focusedElement: null, isImeProcessed: true));
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, focusedElement: null, hasBlockingOverlayOrDialog: true));
                sut.CommandPalette.Open(CommandPaletteMode.Search);
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, focusedElement: null));
                sut.CommandPalette.Close();
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.Control, sut, focusedElement: null));
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.Shift, sut, focusedElement: null));
                Assert.False(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.Alt, sut, focusedElement: null));

                // Act & Assert 3: キーリピート時はイベント消費しつつリフレッシュを発火しないこと
                Assert.True(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, focusedElement: null, isRepeat: true));
                Assert.Equal(0, Volatile.Read(ref playlistReloadCount));
                Assert.Empty(toastService.Calls);

                // Act & Assert 4: 通常時（フォーカスなし）に F5 で発火すること
                Assert.True(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, focusedElement: null));
                WpfStaTestHelper.WaitUntilWithDispatcherPump(
                    () => !sut.IsRefreshing && toastService.Calls.Count >= 1,
                    TimeSpan.FromSeconds(5));
                Assert.Equal(1, Volatile.Read(ref playlistReloadCount));

                // Act & Assert 5: 読み取り専用 TextBox / 非編集 ComboBox フォーカス時は F5 が発火すること
                Assert.True(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, readOnlyTextBox));
                WpfStaTestHelper.WaitUntilWithDispatcherPump(
                    () => !sut.IsRefreshing && toastService.Calls.Count >= 2,
                    TimeSpan.FromSeconds(5));
                Assert.True(MainWindow.HandleWorkspaceRefreshKeyInput(Key.F5, ModifierKeys.None, sut, readOnlyComboBox));
                WpfStaTestHelper.WaitUntilWithDispatcherPump(
                    () => !sut.IsRefreshing && toastService.Calls.Count >= 3,
                    TimeSpan.FromSeconds(5));
                Assert.Equal(3, Volatile.Read(ref playlistReloadCount));
            }
            finally
            {
                App.ServiceProvider = previousProvider;
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        });
    }

    /// <summary>
    /// ユーザーが F5 キーをカスタム再生ショートカットへ割り当てている場合、
    /// カスタムショートカットが優先発火して手動画面リフレッシュが横取りしないこと、
    /// および未割り当て時のみ F5 で手動画面リフレッシュが発火することを検証します
    /// </summary>
    [Fact]
    public void HandleShortcutOrWorkspaceRefreshKeyInput_F5をカスタムショートカットに割り当て済みの場合_カスタム割り当てが優先され未割り当て時のみリフレッシュが発火すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_MainWindowF5Custom_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            IServiceProvider? previousProvider = App.ServiceProvider;
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var uiSettingsMock = new Mock<IUiSettingsService>();
            uiSettingsMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());

            int playlistReloadCount = 0;
            var playlistRepoMock = new Mock<IPlaylistRepository>();
            playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    Interlocked.Increment(ref playlistReloadCount);
                    return Task.FromResult<IReadOnlyList<UserPlaylist>>(Array.Empty<UserPlaylist>());
                });

            var tagRepoMock = new Mock<ITagRepository>();
            tagRepoMock.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new System.Collections.Generic.Dictionary<TrackId, System.Collections.Generic.IReadOnlyList<TagName>>());
            tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TagName>());

            using var toastService = new FakeToastService();
            var dataDirMock = new Mock<IDataDirectoryProvider>();
            dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var statsRepoMock = new Mock<IListeningStatsRepository>();
            statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackListeningStat>());
            statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackPlayRecord>());
            var lyricsProviderMock = new Mock<ILyricsProvider>();
            var eventBus = new InMemoryEventBus();
            var libraryService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, new TagLibMetadataExtractor(), eventBus);
            var lyricsService = new LyricsApplicationService(lyricsProviderMock.Object, eventBus);
            var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus, favoriteRepoMock.Object);
            var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
            var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
            using var playlistViewModel = new PlaylistViewModel(playlistService, libraryService, audioServiceMock.Object, eventBus, new FakeDialogService(), toastService);
            var uiDispatcherMock = new Mock<IUiDispatcher>();
            uiDispatcherMock.Setup(d => d.Invoke(It.IsAny<Action>())).Callback<Action>(a => a());
            uiDispatcherMock.Setup(d => d.BeginInvoke(It.IsAny<Action>())).Callback<Action>(a => a());

            var services = new ServiceCollection();
            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton(uiDispatcherMock.Object);
            services.AddSingleton(dataDirMock.Object);
            services.AddSingleton<IToastService>(toastService);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(uiSettingsMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(audioAppService);
            services.AddSingleton(new Mock<IAudioEngine>().Object);
            services.AddSingleton(statsRepoMock.Object);
            services.AddSingleton(recentRepoMock.Object);
            services.AddSingleton(playlistRepoMock.Object);
            services.AddSingleton(tagRepoMock.Object);
            services.AddSingleton(playlistService);
            services.AddSingleton(playlistViewModel);
            services.AddSingleton(smartTagsService);
            services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
            services.AddSingleton(libraryService);
            services.AddSingleton(lyricsService);
            services.AddSingleton<ListeningStatsApplicationService>();
            services.AddSingleton<PlayerControlViewModel>();

            using var provider = services.BuildServiceProvider();
            try
            {
                App.ServiceProvider = provider;
                using var sut = new MainViewModel();
                WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.Playlist!.EnsurePlaylistsLoadedAsync(),
                    TimeSpan.FromSeconds(5));
                Interlocked.Exchange(ref playlistReloadCount, 0);

                int customPlayPauseCount = 0;
                var customTarget = new Mock<IShortcutCommandTarget>();
                customTarget.Setup(t => t.TogglePlayPauseCommand).Returns(new RelayCommand(_ => customPlayPauseCount++));

                var shortcutHandler = new WindowShortcutHandler();
                shortcutHandler.UpdateSettings(new UiSettings
                {
                    PlayPauseShortcut = ShortcutKeyHelper.CreateConfig(Key.F5, ModifierKeys.None)
                });

                // Act 1: F5 がカスタムショートカットに割り当てられている場合はカスタム側が優先発火する
                bool handledByCustom = MainWindow.HandleShortcutOrWorkspaceRefreshKeyInput(
                    shortcutHandler,
                    Key.F5,
                    ModifierKeys.None,
                    sut,
                    customTarget.Object,
                    focusedElement: null);

                // Assert 1
                Assert.True(handledByCustom);
                Assert.Equal(1, customPlayPauseCount);
                Assert.Equal(0, Volatile.Read(ref playlistReloadCount));
                Assert.Empty(toastService.Calls);

                // Act 2: カスタム割り当てを解除した後は F5 で手動画面リフレッシュが発火する
                shortcutHandler.UpdateSettings(new UiSettings { PlayPauseShortcut = new ShortcutKeyConfig() });
                bool handledByRefresh = MainWindow.HandleShortcutOrWorkspaceRefreshKeyInput(
                    shortcutHandler,
                    Key.F5,
                    ModifierKeys.None,
                    sut,
                    customTarget.Object,
                    focusedElement: null);
                WpfStaTestHelper.WaitUntilWithDispatcherPump(
                    () => !sut.IsRefreshing && toastService.Calls.Count >= 1,
                    TimeSpan.FromSeconds(5));

                // Assert 2
                Assert.True(handledByRefresh);
                Assert.Equal(1, customPlayPauseCount);
                Assert.Equal(1, Volatile.Read(ref playlistReloadCount));
            }
            finally
            {
                App.ServiceProvider = previousProvider;
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        });
    }

    private static ServiceProvider CreateMinimalZenModeTestServiceProvider(
        ISettingsService settingsService,
        IUiSettingsService? uiSettingsService = null)
    {
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<RecentTrackEntry>());
        var statsRepoMock = new Mock<IListeningStatsRepository>();
        statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TrackListeningStat>());
        statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TrackPlayRecord>());
        var lyricsProviderMock = new Mock<ILyricsProvider>();

        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var lyricsService = new LyricsApplicationService(lyricsProviderMock.Object, eventBus);

        var uiDispatcherMock = new Mock<IUiDispatcher>();
        uiDispatcherMock.Setup(d => d.Invoke(It.IsAny<Action>())).Callback<Action>(a => a());
        uiDispatcherMock.Setup(d => d.BeginInvoke(It.IsAny<Action>())).Callback<Action>(a => a());

        var services = new ServiceCollection();
        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton(uiDispatcherMock.Object);
        services.AddSingleton(settingsService);
        services.AddSingleton<IUiSettingsService>(uiSettingsService ?? new InMemoryUiSettingsService());
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton(statsRepoMock.Object);
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// MainWindow.xaml の全 3 箇所のシークバー（上部・Now Playing・右下コンパクト）に、
    /// トラック直接クリックシークおよびドラッグ排他用ハンドラが漏れなく設定されていることを検証します。
    /// </summary>
    [Theory]
    [InlineData("TopSeekSlider")]
    [InlineData("NowPlayingSeekSlider")]
    [InlineData("CompactSeekSlider")]
    public void MainWindowXaml_全3箇所のシークバー_クリックシークとドラッグ排他ハンドラが接続されていること(string sliderName)
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var slider = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Slider"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), sliderName, StringComparison.Ordinal));

        // Assert
        Assert.Equal("True", (string?)slider.Attribute("IsMoveToPointEnabled"));
        Assert.Equal("Slider_DragStarted", (string?)slider.Attribute("Thumb.DragStarted"));
        Assert.Equal("Slider_DragCompleted", (string?)slider.Attribute("Thumb.DragCompleted"));
        Assert.Null(slider.Attribute("PreviewMouseLeftButtonDown"));
        Assert.Null(slider.Attribute("PreviewMouseLeftButtonUp"));
        Assert.Equal("Slider_LostMouseCapture", (string?)slider.Attribute("LostMouseCapture"));
        Assert.Equal("Slider_MouseLeave", (string?)slider.Attribute("MouseLeave"));
    }

    /// <summary>
    /// NeonSliderStyle が拡大ヒット領域（MinHeight=18、透明背景 Grid、カスタム RepeatButton テンプレート、16x16 Thumb）、
    /// ホバー／ドラッグ時の視覚フィードバック（Cursor=Hand、Ellipse 10px→12px）を備え、
    /// DropShadowEffect / BlurEffect を使用していないことを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_NeonSliderStyle_拡大ヒット領域と操作フィードバックがあり高負荷エフェクトがないこと()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var style = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Style"),
            el => string.Equals((string?)el.Attribute(xNs + "Key"), "NeonSliderStyle", StringComparison.Ordinal));
        var setters = System.Linq.Enumerable.ToList(style.Elements(wpfn + "Setter"));
        var template = System.Linq.Enumerable.First(style.Descendants(wpfn + "ControlTemplate"));
        var rootGrid = System.Linq.Enumerable.First(template.Elements(wpfn + "Grid"));
        var decreaseBtn = System.Linq.Enumerable.Single(template.Descendants(wpfn + "Track.DecreaseRepeatButton")).Element(wpfn + "RepeatButton");
        var increaseBtn = System.Linq.Enumerable.Single(template.Descendants(wpfn + "Track.IncreaseRepeatButton")).Element(wpfn + "RepeatButton");
        var thumb = System.Linq.Enumerable.Single(template.Descendants(wpfn + "Track.Thumb")).Element(wpfn + "Thumb");
        var thumbEllipse = System.Linq.Enumerable.Single(
            thumb!.Descendants(wpfn + "Ellipse"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ThumbEllipse", StringComparison.Ordinal));
        var dropShadows = System.Linq.Enumerable.ToList(style.Descendants(wpfn + "DropShadowEffect"));
        var blurEffects = System.Linq.Enumerable.ToList(style.Descendants(wpfn + "BlurEffect"));

        // Assert
        Assert.Contains(setters, s => (string?)s.Attribute("Property") == "Cursor" && (string?)s.Attribute("Value") == "Hand");
        Assert.Contains(setters, s => (string?)s.Attribute("Property") == "MinHeight" && (string?)s.Attribute("Value") == "18");
        Assert.Equal("Transparent", (string?)rootGrid.Attribute("Background"));
        Assert.NotNull(decreaseBtn?.Element(wpfn + "RepeatButton.Template"));
        Assert.NotNull(increaseBtn?.Element(wpfn + "RepeatButton.Template"));
        Assert.Equal("16", (string?)thumb.Attribute("Width"));
        Assert.Equal("16", (string?)thumb.Attribute("Height"));
        Assert.Equal("10", (string?)thumbEllipse.Attribute("Width"));
        Assert.Equal("10", (string?)thumbEllipse.Attribute("Height"));
        Assert.Contains(thumb.Descendants(wpfn + "Setter"), s => (string?)s.Attribute("TargetName") == "ThumbEllipse" && (string?)s.Attribute("Property") == "Width" && (string?)s.Attribute("Value") == "12");
        Assert.Empty(dropShadows);
        Assert.Empty(blurEffects);
    }

    /// <summary>
    /// NeonSliderStyle を実 WPF Slider へ適用した際、ThumbEllipse.StrokeThickness が型不一致なく 1.5 に解決され、
    /// ProgressTrackBar の左マージンが TrackBackground と一致（8px）することを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_NeonSliderStyle実テンプレート適用時_StrokeThicknessと進捗バー左端が正しく解決されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var styleElement = System.Linq.Enumerable.Single(
                doc.Descendants(wpfn + "Style"),
                el => string.Equals((string?)el.Attribute(xNs + "Key"), "NeonSliderStyle", StringComparison.Ordinal));
            string wrappedXaml = $"<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">{styleElement}</ResourceDictionary>";
            var dict = (ResourceDictionary)XamlReader.Parse(wrappedXaml);
            var neonStyle = (Style)dict["NeonSliderStyle"];

            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = 50,
                Width = 200,
                Style = neonStyle
            };

            var hostWindow = new Window
            {
                Width = 240,
                Height = 80,
                Left = -10000,
                Top = -10000,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = slider
            };

            try
            {
                // Act
                hostWindow.Show();
                slider.ApplyTemplate();
                slider.UpdateLayout();

                var track = slider.Template.FindName("PART_Track", slider) as System.Windows.Controls.Primitives.Track;
                Assert.NotNull(track);
                Assert.NotNull(track!.Thumb);
                Assert.NotNull(track.DecreaseRepeatButton);

                track.Thumb.ApplyTemplate();
                track.DecreaseRepeatButton.ApplyTemplate();

                var thumbEllipse = track.Thumb.Template.FindName("ThumbEllipse", track.Thumb) as System.Windows.Shapes.Ellipse;
                var progressTrackBar = track.DecreaseRepeatButton.Template.FindName("ProgressTrackBar", track.DecreaseRepeatButton) as Border;

                // Assert
                Assert.NotNull(thumbEllipse);
                Assert.NotNull(progressTrackBar);
                Assert.Equal(1.5, thumbEllipse!.StrokeThickness, precision: 6);
                Assert.Equal(8.0, progressTrackBar!.Margin.Left, precision: 6);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// 実 WPF Slider（IsMoveToPointEnabled=True）のトラック上クリックでクラスハンドラが
    /// PreviewMouseLeftButtonDown を処理済み（Handled=true）にした場合でも、
    /// AttachClickHandlers（handledEventsToo: true）経由で Seek が 1 回発火することを検証します。
    /// </summary>
    [Fact]
    public void SeekSliderInteractionController_実WPFSliderのトラック直接クリック時_Handled済みでもSeekが1回発火すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = new SeekSliderInteractionController();
            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = 10,
                Width = 200,
                Height = 20,
                IsMoveToPointEnabled = true
            };

            var hostWindow = new Window
            {
                Width = 240,
                Height = 80,
                Left = -10000,
                Top = -10000,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = slider
            };

            double? seekedValue = null;
            int seekCount = 0;
            bool downHandledBySliderClassHandler = false;

            MouseButtonEventHandler downHandler = (s, e) =>
            {
                downHandledBySliderClassHandler = e.Handled;
                sut.OnPreviewMouseLeftButtonDown(s as Slider);
            };
            MouseButtonEventHandler upHandler = (s, _) =>
            {
                sut.OnPreviewMouseLeftButtonUp(s as Slider, v =>
                {
                    seekCount++;
                    seekedValue = v;
                });
            };

            SeekSliderInteractionController.AttachClickHandlers(slider, downHandler, upHandler);

            try
            {
                hostWindow.Show();
                slider.ApplyTemplate();
                slider.UpdateLayout();

                var track = slider.Template.FindName("PART_Track", slider) as System.Windows.Controls.Primitives.Track;
                Assert.NotNull(track);
                Assert.NotNull(track!.IncreaseRepeatButton);

                // Act: 実 WPF Slider のトラック（IncreaseRepeatButton）上で Mouse.PreviewMouseDownEvent → PreviewMouseUpEvent を発火
                var downArgs = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent,
                    Source = track.IncreaseRepeatButton
                };
                track.IncreaseRepeatButton.RaiseEvent(downArgs);

                slider.Value = 62.5;

                var upArgs = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseUpEvent,
                    Source = track.IncreaseRepeatButton
                };
                track.IncreaseRepeatButton.RaiseEvent(upArgs);

                // Assert
                Assert.True(downHandledBySliderClassHandler);
                Assert.Equal(1, seekCount);
                Assert.Equal(62.5, seekedValue);
                Assert.False(sut.IsDragging);
                Assert.False(sut.IsPointerPressed);
            }
            finally
            {
                SeekSliderInteractionController.DetachClickHandlers(slider, downHandler, upHandler);
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// Thumb ドラッグ開始から完了までのシーケンスで、PreviewMouseLeftButtonUp による二重シークが発生せず、
    /// 開始・完了コールバックがそれぞれ 1 回ずつ呼ばれることを検証します。
    /// </summary>
    [Fact]
    public void SeekSliderInteractionController_Thumbドラッグ操作時_二重シークせず開始と完了が正常に呼ばれること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = new SeekSliderInteractionController();
            var slider = new Slider { Minimum = 0, Maximum = 100 };
            int beginCount = 0;
            int endCount = 0;
            int clickSeekCount = 0;

            // Act
            sut.OnPreviewMouseLeftButtonDown(slider);
            sut.OnDragStarted(() => beginCount++);
            slider.Value = 48.0;
            sut.OnPreviewMouseLeftButtonUp(slider, _ => clickSeekCount++);
            sut.OnDragCompleted(() => endCount++);

            // Assert
            Assert.Equal(1, beginCount);
            Assert.Equal(1, endCount);
            Assert.Equal(0, clickSeekCount);
            Assert.False(sut.IsDragging);
            Assert.False(sut.IsPointerPressed);
        });
    }

    /// <summary>
    /// マウスキャプチャ喪失・マウス離脱・別スライダーでの解放およびウィンドウ終了時に、
    /// 誤シークが発生せずドラッグ状態が安全にリセットされることを検証します。
    /// </summary>
    [Fact]
    public void SeekSliderInteractionController_キャプチャ喪失および終了時_状態が安全にリセットされること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = new SeekSliderInteractionController();
            var sliderA = new Slider { Minimum = 0, Maximum = 100 };
            var sliderB = new Slider { Minimum = 0, Maximum = 100 };
            int clickSeekCount = 0;
            int endCount = 0;

            // Act 1: マウスキャプチャ喪失後にマウスアップしても誤シークしない
            sut.OnPreviewMouseLeftButtonDown(sliderA);
            sut.OnLostMouseCapture(sliderA);
            sliderA.Value = 80.0;
            sut.OnPreviewMouseLeftButtonUp(sliderA, _ => clickSeekCount++);

            // Act 2: マウス離脱時、ボタン押下継続中（isLeftButtonReleased=false）は状態維持、解放済み（true）でリセットされること
            sut.OnPreviewMouseLeftButtonDown(sliderA);
            sut.OnMouseLeave(sliderA, isLeftButtonReleased: false);
            Assert.True(sut.IsPointerPressed);
            sut.OnMouseLeave(sliderA, isLeftButtonReleased: true);
            Assert.False(sut.IsPointerPressed);
            sliderA.Value = 55.0;
            sut.OnPreviewMouseLeftButtonUp(sliderA, _ => clickSeekCount++);

            // Act 3: 別スライダーでマウスアップしても誤シークしない
            sut.OnPreviewMouseLeftButtonDown(sliderA);
            sliderB.Value = 20.0;
            sut.OnPreviewMouseLeftButtonUp(sliderB, _ => clickSeekCount++);

            // Act 4: ドラッグ中にウィンドウ終了時リセットが呼ばれた場合
            sut.OnDragStarted(() => { });
            sut.ResetOnClose(() => endCount++);

            // Assert
            Assert.Equal(0, clickSeekCount);
            Assert.Equal(1, endCount);
            Assert.False(sut.IsDragging);
            Assert.False(sut.IsPointerPressed);
        });
    }

    /// <summary>
    /// MainWindow.xaml の右下トースト通知オーバーレイが非ブロッキング設計（空時 IsHitTestVisible=False / Collapsed、
    /// 右下配置・ZIndex=60・再生キューおよびスペクトラム連動余白・全4種別アクセント・フェードアニメーション・
    /// 閉じるボタンバインディング・DropShadowEffect非使用）を満たすことを検証します
    /// </summary>
    [Fact]
    public void MainWindowXaml_トースト通知オーバーレイ定義_非ブロッキング構成と4種別スタイルが仕様通り定義されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var toastHost = System.Linq.Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ToastOverlayHost", StringComparison.Ordinal));
        var itemsControl = System.Linq.Enumerable.Single(
            toastHost.Descendants(wpfn + "ItemsControl"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ToastOverlayItemsControl", StringComparison.Ordinal));
        var closeButton = System.Linq.Enumerable.Single(
            toastHost.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ToastCloseButton", StringComparison.Ordinal));
        var accentBar = System.Linq.Enumerable.Single(
            toastHost.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "ToastAccentBar", StringComparison.Ordinal));
        var dropShadows = System.Linq.Enumerable.ToList(toastHost.Descendants(wpfn + "DropShadowEffect"));
        var animations = System.Linq.Enumerable.ToList(toastHost.Descendants(wpfn + "DoubleAnimation"));
        var accentTriggerValues = accentBar.Descendants(wpfn + "DataTrigger")
            .Select(t => (string?)t.Attribute("Value"))
            .ToArray();

        // Assert
        Assert.Equal("Right", (string?)toastHost.Attribute("HorizontalAlignment"));
        Assert.Equal("Bottom", (string?)toastHost.Attribute("VerticalAlignment"));
        Assert.Equal("60", (string?)toastHost.Attribute("Panel.ZIndex"));
        Assert.Equal("{x:Null}", (string?)toastHost.Attribute("Background"));
        Assert.Equal("{Binding ToastNotifications}", (string?)itemsControl.Attribute("ItemsSource"));
        Assert.Equal("{Binding DataContext.DismissToastCommand, RelativeSource={RelativeSource AncestorType=Window}}", (string?)closeButton.Attribute("Command"));
        Assert.Equal("{Binding Id}", (string?)closeButton.Attribute("CommandParameter"));
        Assert.Contains("{x:Static services:ToastType.Success}", accentTriggerValues);
        Assert.Contains("{x:Static services:ToastType.Info}", accentTriggerValues);
        Assert.Contains("{x:Static services:ToastType.Warning}", accentTriggerValues);
        Assert.Contains("{x:Static services:ToastType.Error}", accentTriggerValues);
        Assert.True(animations.Count >= 4);
        Assert.Empty(dropShadows);
    }

    /// <summary>
    /// 機器転送中でも LRC 未保存編集中でもない場合、ConfirmClosing が確認ダイアログを表示せず終了を許可することを検証します。
    /// </summary>
    [Fact]
    public void ConfirmClosing_転送中でもLRC未保存でもない場合_確認ダイアログを表示せず終了を許可する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        bool cancelTransferCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: false,
            hasUnsavedLrcEdits: false,
            dialogService,
            () => cancelTransferCalled = true);

        // Assert
        Assert.True(result);
        Assert.Empty(dialogService.Calls);
        Assert.False(cancelTransferCalled);
    }

    /// <summary>
    /// 機器転送中のみの場合、ConfirmClosing が転送中断確認ダイアログ（破壊的操作）を表示し、キャンセル時に終了を中断することを検証します。
    /// </summary>
    [Fact]
    public void ConfirmClosing_機器転送中のみの場合_転送中断確認ダイアログを表示しキャンセル時は終了しない()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        bool cancelTransferCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: true,
            hasUnsavedLrcEdits: false,
            dialogService,
            () => cancelTransferCalled = true);

        // Assert
        Assert.False(result);
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal("終了確認", call.Title);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Contains("データ転送中", call.Message);
        Assert.DoesNotContain("LRC", call.Message);
        Assert.False(cancelTransferCalled);
    }

    /// <summary>
    /// LRC 未保存編集のみの場合、ConfirmClosing が未保存破棄確認ダイアログ（破壊的操作）を表示し、キャンセル時に終了を中断することを検証します。
    /// </summary>
    [Fact]
    public void ConfirmClosing_LRC未保存編集のみの場合_未保存破棄確認ダイアログを表示しキャンセル時は終了しない()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        bool cancelTransferCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: false,
            hasUnsavedLrcEdits: true,
            dialogService,
            () => cancelTransferCalled = true);

        // Assert
        Assert.False(result);
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal("終了確認", call.Title);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Contains("LRC", call.Message);
        Assert.Contains("未保存", call.Message);
        Assert.DoesNotContain("データ転送", call.Message);
        Assert.False(cancelTransferCalled);
    }

    /// <summary>
    /// LRC 未保存編集のみでユーザーが終了を承諾した場合、転送キャンセルを呼ばずに終了を許可することを検証します。
    /// </summary>
    [Fact]
    public void ConfirmClosing_LRC未保存編集のみで終了承諾時_転送キャンセルは呼ばず終了を許可する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        bool cancelTransferCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: false,
            hasUnsavedLrcEdits: true,
            dialogService,
            () => cancelTransferCalled = true);

        // Assert
        Assert.True(result);
        Assert.Single(dialogService.Calls);
        Assert.False(cancelTransferCalled);
    }

    /// <summary>
    /// 機器転送中と LRC 未保存編集が同時に発生している場合、両方の状態を明示した単一確認ダイアログを表示し、承諾時に転送キャンセルを実行することを検証します。
    /// </summary>
    [Fact]
    public void ConfirmClosing_機器転送中とLRC未保存編集が同時の場合_両方の状態を明示した単一確認ダイアログを表示し承諾時に転送キャンセルする()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        bool cancelTransferCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: true,
            hasUnsavedLrcEdits: true,
            dialogService,
            () => cancelTransferCalled = true);

        // Assert
        Assert.True(result);
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal("終了確認", call.Title);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Contains("データ転送中", call.Message);
        Assert.Contains("LRC", call.Message);
        Assert.Contains("未保存", call.Message);
        Assert.True(cancelTransferCalled);
    }

    /// <summary>
    /// 機器転送中と LRC 未保存編集が同時に発生しキャンセルされた場合、転送キャンセルを呼ばず終了を中断することを検証します。
    /// </summary>
    [Fact]
    public void ConfirmClosing_機器転送中とLRC未保存編集が同時でキャンセル時_転送キャンセルを呼ばず終了を中断する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        bool cancelTransferCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: true,
            hasUnsavedLrcEdits: true,
            dialogService,
            () => cancelTransferCalled = true);

        // Assert
        Assert.False(result);
        Assert.Single(dialogService.Calls);
        Assert.False(cancelTransferCalled);
    }

    /// <summary>
    /// LRC 自動生成中の場合、ConfirmClosing が生成中断確認ダイアログを表示し、キャンセル時は LRC キャンセルを呼ばず終了を中断することを検証します
    /// </summary>
    [Fact]
    public void ConfirmClosing_LRC生成中でキャンセル時_生成中断確認ダイアログを表示し終了を中断する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        bool cancelTransferCalled = false;
        bool cancelLrcCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: false,
            hasUnsavedLrcEdits: false,
            dialogService,
            () => cancelTransferCalled = true,
            isLrcGenerating: true,
            isLrcModelDownloading: false,
            () => cancelLrcCalled = true);

        // Assert
        Assert.False(result);
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal("終了確認", call.Title);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Contains("LRC を自動生成中", call.Message);
        Assert.False(cancelTransferCalled);
        Assert.False(cancelLrcCalled);
    }

    /// <summary>
    /// LRC 自動生成中でユーザーが終了を承諾した場合、LRC 進行中処理のキャンセルを呼び出して終了を許可することを検証します
    /// </summary>
    [Fact]
    public void ConfirmClosing_LRC生成中で終了承諾時_LRCキャンセルを呼び終了を許可する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        bool cancelTransferCalled = false;
        bool cancelLrcCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: false,
            hasUnsavedLrcEdits: false,
            dialogService,
            () => cancelTransferCalled = true,
            isLrcGenerating: true,
            isLrcModelDownloading: false,
            () => cancelLrcCalled = true);

        // Assert
        Assert.True(result);
        Assert.Single(dialogService.Calls);
        Assert.False(cancelTransferCalled);
        Assert.True(cancelLrcCalled);
    }

    /// <summary>
    /// Whisper モデルダウンロード中の場合、ConfirmClosing がダウンロード中断確認ダイアログを表示し、承諾時のみ LRC キャンセルを呼び出すことを検証します
    /// </summary>
    [Fact]
    public void ConfirmClosing_Whisperモデルダウンロード中_キャンセル時は中断し承諾時はLRCキャンセルを呼び終了を許可する()
    {
        // Arrange
        var cancelDialog = new FakeDialogService { ConfirmationResult = false };
        bool cancelCalledOnNo = false;

        // Act 1: キャンセル
        bool resultOnNo = MainWindow.ConfirmClosing(
            isTransferring: false,
            hasUnsavedLrcEdits: false,
            cancelDialog,
            cancelTransferAction: null,
            isLrcGenerating: false,
            isLrcModelDownloading: true,
            cancelLrcOperationAction: () => cancelCalledOnNo = true);

        // Assert 1
        Assert.False(resultOnNo);
        var call = Assert.Single(cancelDialog.Calls);
        Assert.Contains("Whisper モデルをダウンロード中", call.Message);
        Assert.True(call.IsDestructive);
        Assert.False(cancelCalledOnNo);

        // Arrange 2
        var confirmDialog = new FakeDialogService { ConfirmationResult = true };
        bool cancelCalledOnYes = false;

        // Act 2: 承諾
        bool resultOnYes = MainWindow.ConfirmClosing(
            isTransferring: false,
            hasUnsavedLrcEdits: false,
            confirmDialog,
            cancelTransferAction: null,
            isLrcGenerating: false,
            isLrcModelDownloading: true,
            cancelLrcOperationAction: () => cancelCalledOnYes = true);

        // Assert 2
        Assert.True(resultOnYes);
        Assert.Single(confirmDialog.Calls);
        Assert.True(cancelCalledOnYes);
    }

    /// <summary>
    /// 機器転送中・LRC 生成中・未保存 LRC が同時該当する場合、単一の確認ダイアログに全状態を列挙し、承諾時に両方キャンセルすることを検証します
    /// </summary>
    [Fact]
    public void ConfirmClosing_複数条件が同時該当する場合_単一確認ダイアログを表示し承諾時に進行中処理をすべてキャンセルする()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        bool cancelTransferCalled = false;
        bool cancelLrcCalled = false;

        // Act
        bool result = MainWindow.ConfirmClosing(
            isTransferring: true,
            hasUnsavedLrcEdits: true,
            dialogService,
            () => cancelTransferCalled = true,
            isLrcGenerating: true,
            isLrcModelDownloading: false,
            () => cancelLrcCalled = true);

        // Assert
        Assert.True(result);
        var call = Assert.Single(dialogService.Calls);
        Assert.Contains("データ転送中", call.Message);
        Assert.Contains("LRC 自動生成中", call.Message);
        Assert.Contains("未保存", call.Message);
        Assert.True(cancelTransferCalled);
        Assert.True(cancelLrcCalled);
    }

    private sealed class HiddenHotkeyHostWindow : Window
    {
        private readonly IGlobalHotkeyManager _hotkeyManager;
        private readonly UiSettings _settings;

        public bool SourceInitializedRaised { get; private set; }

        public HiddenHotkeyHostWindow(IGlobalHotkeyManager hotkeyManager, UiSettings settings)
        {
            _hotkeyManager = hotkeyManager;
            _settings = settings;
            Width = 100;
            Height = 100;
            ShowInTaskbar = false;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            SourceInitializedRaised = true;
            var source = HwndSource.FromVisual(this) as HwndSource
                ?? HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            if (source != null)
            {
                _hotkeyManager.Attach(source.Handle);
                if (_settings.EnableGlobalShortcuts)
                {
                    _hotkeyManager.RegisterHotkeys(ShortcutKeyHelper.BuildGlobalHotkeyRequests(_settings));
                }
            }
        }
    }

    /// <summary>
    /// EnsureHiddenWindowHandle（StartInMiniPlayerMode 経路）がウィンドウを非表示のまま HWND を確定して
    /// OnSourceInitialized を発火させ、グローバルホットキーの Attach および登録が完了することを検証します
    /// </summary>
    [Fact]
    public void StartInMiniPlayerMode_グローバルショートカット有効時_非表示のままHWND確定しホットキーが登録されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var settings = new UiSettings
            {
                EnableGlobalShortcuts = true,
                PlayPauseShortcut = ShortcutKeyHelper.CreateConfig(Key.P, ModifierKeys.Control | ModifierKeys.Shift),
            };
            IntPtr attachedHandle = IntPtr.Zero;
            var hotkeyManagerMock = new Mock<IGlobalHotkeyManager>();
            hotkeyManagerMock.SetupGet(m => m.IsAttached).Returns(() => attachedHandle != IntPtr.Zero);
            hotkeyManagerMock.Setup(m => m.Attach(It.IsAny<IntPtr>())).Callback<IntPtr>(h => attachedHandle = h);
            hotkeyManagerMock
                .Setup(m => m.RegisterHotkeys(It.IsAny<IEnumerable<GlobalHotkeyRegistrationRequest>>()))
                .Returns(GlobalHotkeyRegistrationSummary.Empty);

            var sut = new HiddenHotkeyHostWindow(hotkeyManagerMock.Object, settings);
            try
            {
                // Act
                IntPtr handle = MainWindow.EnsureHiddenWindowHandle(sut);

                // Assert
                Assert.Equal(Visibility.Hidden, sut.Visibility);
                Assert.False(sut.IsVisible);
                Assert.True(sut.SourceInitializedRaised);
                Assert.NotEqual(IntPtr.Zero, handle);
                Assert.Equal(handle, attachedHandle);
                hotkeyManagerMock.Verify(
                    m => m.RegisterHotkeys(It.IsAny<IEnumerable<GlobalHotkeyRegistrationRequest>>()),
                    Times.Once);
            }
            finally
            {
                sut.Close();
            }
        });
    }

    /// <summary>
    /// MainWindow.xaml の右側再生リストが UI 仮想化 4 属性付き ListBox（PlaybackListBox）で構成され、
    /// AlternationCount="999" 依存が撤去され、残り総曲数（TotalPlaybackListCount）および表示行モデルの連番へバインドされていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_右側再生リスト定義_仮想化ListBox構成でAlternationCount非依存かつ残り総曲数へバインドされていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var playbackListBox = Enumerable.Single(
            sut.Descendants(wpfn + "ListBox"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "PlaybackListBox", StringComparison.Ordinal));
        var legacyItemsControls = Enumerable.ToList(
            Enumerable.Where(
                sut.Descendants(wpfn + "ItemsControl"),
                el => string.Equals((string?)el.Attribute("ItemsSource"), "{Binding PlaybackListTrackItems}", StringComparison.Ordinal)));
        var totalCountTextBlock = Enumerable.Single(
            sut.Descendants(wpfn + "TextBlock"),
            el => string.Equals((string?)el.Attribute("Text"), "{Binding TotalPlaybackListCount, StringFormat='{}{0} Tracks'}", StringComparison.Ordinal));

        // Assert
        Assert.Empty(legacyItemsControls);
        Assert.Equal("{Binding PlaybackListTrackItems}", (string?)playbackListBox.Attribute("ItemsSource"));
        Assert.Equal("True", (string?)playbackListBox.Attribute("VirtualizingPanel.IsVirtualizing"));
        Assert.Equal("Recycling", (string?)playbackListBox.Attribute("VirtualizingPanel.VirtualizationMode"));
        Assert.Equal("Pixel", (string?)playbackListBox.Attribute("VirtualizingPanel.ScrollUnit"));
        Assert.Equal("True", (string?)playbackListBox.Attribute("ScrollViewer.CanContentScroll"));
        Assert.Null(playbackListBox.Attribute("AlternationCount"));
        Assert.NotNull(totalCountTextBlock);
        Assert.Contains(
            playbackListBox.Descendants(wpfn + "TextBlock"),
            tb => string.Equals((string?)tb.Attribute("Text"), "{Binding PlaybackListNumber, StringFormat='{}{0:00}.'}", StringComparison.Ordinal));
        Assert.Contains(
            playbackListBox.Descendants(wpfn + "DataTrigger"),
            dt => string.Equals((string?)dt.Attribute("Binding"), "{Binding IsPlaybackListOddRow}", StringComparison.Ordinal));
    }

    /// <summary>
    /// MainWindow.xaml の PlaybackListBox 内にある再生中／一時停止中インジケータ（Path）の MultiDataTrigger が
    /// RelativeSource AncestorType=Window や DataContext.IsPlaying を参照せず、行アイテムの IsPlaying / IsAudioPlaying へ直接バインドされていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindowXaml_再生一時停止インジケータ定義_AncestorTypeWindowを使わずIsAudioPlayingへ直接バインドされていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var playbackListBox = Enumerable.Single(
            sut.Descendants(wpfn + "ListBox"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "PlaybackListBox", StringComparison.Ordinal));
        var indicatorPaths = Enumerable.ToList(
            playbackListBox.Descendants(wpfn + "Path"));
        var multiDataTriggers = Enumerable.ToList(
            indicatorPaths.SelectMany(p => p.Descendants(wpfn + "MultiDataTrigger")));
        var allConditionBindings = Enumerable.ToList(
            multiDataTriggers
                .SelectMany(t => t.Descendants(wpfn + "Condition"))
                .Select(c => (string?)c.Attribute("Binding")));

        // Assert
        Assert.Equal(2, indicatorPaths.Count);
        Assert.Equal(2, multiDataTriggers.Count);
        Assert.DoesNotContain(allConditionBindings, b => b != null && b.Contains("AncestorType=Window", StringComparison.Ordinal));
        Assert.DoesNotContain(allConditionBindings, b => b != null && b.Contains("DataContext.IsPlaying", StringComparison.Ordinal));
        Assert.Contains(
            multiDataTriggers,
            t =>
            {
                var conds = t.Descendants(wpfn + "Condition").ToList();
                return conds.Any(c => (string?)c.Attribute("Binding") == "{Binding IsPlaying}" && (string?)c.Attribute("Value") == "True")
                    && conds.Any(c => (string?)c.Attribute("Binding") == "{Binding IsAudioPlaying}" && (string?)c.Attribute("Value") == "True");
            });
        Assert.Contains(
            multiDataTriggers,
            t =>
            {
                var conds = t.Descendants(wpfn + "Condition").ToList();
                return conds.Any(c => (string?)c.Attribute("Binding") == "{Binding IsPlaying}" && (string?)c.Attribute("Value") == "True")
                    && conds.Any(c => (string?)c.Attribute("Binding") == "{Binding IsAudioPlaying}" && (string?)c.Attribute("Value") == "False");
            });
    }

    /// <summary>
    /// PlaybackListBox の再生中／一時停止中インジケータ（Path）Style を Window 未接続状態で評価した際、
    /// BindingError が 0 件のまま Visibility が再生中・一時停止中・非再生状態で正しく切り替わることを検証します。
    /// </summary>
    [Fact]
    public void PlaybackIndicatorStyle_Window未接続状態で評価時_BindingError0件でVisibilityが切り替わること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var playbackListBox = Enumerable.Single(
                doc.Descendants(wpfn + "ListBox"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "PlaybackListBox", StringComparison.Ordinal));
            var indicatorStyles = playbackListBox
                .Descendants(wpfn + "Path")
                .Select(p => p.Descendants(wpfn + "Style").First())
                .ToList();
            Assert.Equal(2, indicatorStyles.Count);

            var playingStyle = (Style)XamlReader.Parse(indicatorStyles[0].ToString());
            var pausedStyle = (Style)XamlReader.Parse(indicatorStyles[1].ToString());

            var item = new TrackItemViewModel(new Track { FilePath = @"C:\Music\detached.mp3", Title = "Detached" });
            var playingPath = new System.Windows.Shapes.Path { Style = playingStyle };
            var pausedPath = new System.Windows.Shapes.Path { Style = pausedStyle };
            var detachedHost = new StackPanel { DataContext = item };
            detachedHost.Children.Add(playingPath);
            detachedHost.Children.Add(pausedPath);

            using var listener = new BindingErrorTraceListener();

            void FlushLayout()
            {
                detachedHost.Measure(new Size(32, 32));
                detachedHost.Arrange(new Rect(0, 0, 32, 32));
                detachedHost.UpdateLayout();
            }

            // Act & Assert 1: 非再生（初期状態）
            FlushLayout();
            Assert.Equal(Visibility.Collapsed, playingPath.Visibility);
            Assert.Equal(Visibility.Collapsed, pausedPath.Visibility);

            // Act & Assert 2: 再生中（IsPlaying=true, IsAudioPlaying=true）
            item.SetPlaying(true);
            item.SetAudioPlaying(true);
            FlushLayout();
            Assert.Equal(Visibility.Visible, playingPath.Visibility);
            Assert.Equal(Visibility.Collapsed, pausedPath.Visibility);

            // Act & Assert 3: 一時停止中（IsPlaying=true, IsAudioPlaying=false）
            item.SetAudioPlaying(false);
            FlushLayout();
            Assert.Equal(Visibility.Collapsed, playingPath.Visibility);
            Assert.Equal(Visibility.Visible, pausedPath.Visibility);

            // Act & Assert 4: 再生解除（デタッチ相当 null DataContext 含む）
            item.SetPlaying(false);
            detachedHost.DataContext = null;
            FlushLayout();
            Assert.Equal(Visibility.Collapsed, playingPath.Visibility);
            Assert.Equal(Visibility.Collapsed, pausedPath.Visibility);
            Assert.False(listener.HasErrors, $"BindingError が検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// PlayQueueSidePanel.xaml および MiniPlayerWindow.xaml の曲数ヘッダー表示が、
    /// コレクション上限件数ではなく残り総曲数プロパティ（TotalPlayQueueCount / RemainingAlbumQueueCount）へバインドされていることを検証します。
    /// </summary>
    [Fact]
    public void PlayQueueSidePanelAndMiniPlayerXaml_曲数ヘッダー定義_残り総曲数プロパティへバインドされていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string sidePanelPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "PlayQueueSidePanel.xaml");
        string miniPlayerPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MiniPlayerWindow.xaml");
        var sidePanelDoc = XDocument.Load(sidePanelPath);
        var miniPlayerDoc = XDocument.Load(miniPlayerPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        // Act & Assert
        Assert.Contains(
            sidePanelDoc.Descendants(wpfn + "TextBlock"),
            tb => string.Equals((string?)tb.Attribute("Text"), "{Binding TotalPlayQueueCount, StringFormat=' ({0})'}", StringComparison.Ordinal));
        Assert.Contains(
            sidePanelDoc.Descendants(wpfn + "TextBlock"),
            tb => string.Equals((string?)tb.Attribute("Text"), "{Binding RemainingUserQueueCount, StringFormat=' ({0})'}", StringComparison.Ordinal));
        Assert.Contains(
            sidePanelDoc.Descendants(wpfn + "TextBlock"),
            tb => string.Equals((string?)tb.Attribute("Text"), "{Binding RemainingAlbumQueueCount, StringFormat='{}残り {0} 曲'}", StringComparison.Ordinal));
        Assert.Contains(
            miniPlayerDoc.Descendants(wpfn + "TextBlock"),
            tb => string.Equals((string?)tb.Attribute("Text"), "{Binding TotalPlayQueueCount, StringFormat=' ({0})'}", StringComparison.Ordinal));
    }

    /// <summary>
    /// MainWindow.xaml の MainContentPaneGrid における Column 1 区切り線と右パネル開閉ノッチタブ（RightPanelToggleButton）が、
    /// レイアウト幅を占有しないオーバーレイ配置・開閉方向連動ノッチ形状（閉時左飛び出し／開時右飛び出し）・
    /// ホバー拡幅アニメーション・グリップライン・既存カラートークンで仕様通り定義されていることを検証します（Issue #1086）。
    /// </summary>
    [Fact]
    public void MainWindowXaml_右側パネル開閉ハンドル定義_オーバーレイ配置と状態別スタイルが仕様通り定義されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var mainContentPaneGrid = Enumerable.Single(
            sut.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainContentPaneGrid", StringComparison.Ordinal));
        var separatorColumn = Enumerable.Single(
            mainContentPaneGrid.Elements(wpfn + "Grid.ColumnDefinitions").Elements(wpfn + "ColumnDefinition"),
            col => string.Equals((string?)col.Attribute(xNs + "Name"), "MainContentSeparatorColumn", StringComparison.Ordinal));
        var separatorBorder = Enumerable.Single(
            mainContentPaneGrid.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainContentSeparatorBorder", StringComparison.Ordinal));
        var toggleButton = Enumerable.Single(
            mainContentPaneGrid.Descendants(wpfn + "ToggleButton"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightPanelToggleButton", StringComparison.Ordinal));
        var toggleStyle = toggleButton.Element(wpfn + "ToggleButton.Style")!.Element(wpfn + "Style")!;
        var handleBorder = Enumerable.Single(
            toggleStyle.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "HandleBorder", StringComparison.Ordinal));
        var stateOverlay = Enumerable.Single(
            toggleStyle.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "StateOverlay", StringComparison.Ordinal));
        var topGripLine = Enumerable.Single(
            toggleStyle.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "TopGripLine", StringComparison.Ordinal));
        var bottomGripLine = Enumerable.Single(
            toggleStyle.Descendants(wpfn + "Border"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "BottomGripLine", StringComparison.Ordinal));
        var iconPath = Enumerable.Single(
            toggleStyle.Descendants(wpfn + "Path"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "IconPath", StringComparison.Ordinal));

        // Assert: Column 1 および区切り線
        Assert.Equal("Auto", (string?)separatorColumn.Attribute("Width"));
        Assert.Equal("1", (string?)separatorBorder.Attribute("Width"));
        Assert.Equal("{DynamicResource ControlBackgroundBrush}", (string?)separatorBorder.Attribute("Background"));

        // Assert: 開閉ノッチタブ基本属性（スタイル上書きを妨げるローカル属性がないこと・色直書きなし）
        Assert.Equal("{Binding IsRightPanelOpen, Mode=TwoWay}", (string?)toggleButton.Attribute("IsChecked"));
        Assert.Equal("10", (string?)toggleButton.Attribute("Panel.ZIndex"));
        Assert.Equal("24", (string?)toggleButton.Attribute("Width"));
        Assert.Equal("68", (string?)toggleButton.Attribute("Height"));
        Assert.Equal("True", (string?)toggleButton.Attribute("SnapsToDevicePixels"));
        Assert.Equal("True", (string?)toggleButton.Attribute("UseLayoutRounding"));
        Assert.Equal("Toggle Right Panel", (string?)toggleButton.Attribute("ToolTip"));
        Assert.Null(toggleButton.Attribute("HorizontalAlignment"));
        Assert.Null(toggleButton.Attribute("Margin"));
        Assert.Null(toggleButton.Attribute("Background"));
        Assert.Null(toggleButton.Attribute("BorderBrush"));
        Assert.Null(toggleButton.Attribute("BorderThickness"));
        Assert.DoesNotContain("#", toggleButton.ToString(), StringComparison.Ordinal);

        // Assert: 閉時既定 Setter（右端仕切りから左側へ飛び出すミニマル・ノッチタブ）
        Assert.Contains(
            toggleStyle.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "HorizontalAlignment" && (string?)s.Attribute("Value") == "Right");
        Assert.Contains(
            toggleStyle.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "Margin" && (string?)s.Attribute("Value") == "-24,0,0,0");
        Assert.Contains(
            toggleStyle.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "Background" && (string?)s.Attribute("Value") == "{DynamicResource SurfacePanelBrush}");
        Assert.Contains(
            toggleStyle.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "BorderBrush" && (string?)s.Attribute("Value") == "{DynamicResource SurfacePanelBorderBrush}");
        Assert.Contains(
            toggleStyle.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "BorderThickness" && (string?)s.Attribute("Value") == "1,1,0,1");
        Assert.Contains(
            toggleStyle.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "Foreground" && (string?)s.Attribute("Value") == "{DynamicResource SecondaryTextForegroundBrush}");
        Assert.Equal("18", (string?)handleBorder.Attribute("Width"));
        Assert.Equal("Right", (string?)handleBorder.Attribute("HorizontalAlignment"));
        Assert.Equal("12,0,0,12", (string?)handleBorder.Attribute("CornerRadius"));
        Assert.Equal("True", (string?)handleBorder.Attribute("SnapsToDevicePixels"));
        Assert.Equal("11,0,0,11", (string?)stateOverlay.Attribute("CornerRadius"));
        Assert.Equal("False", (string?)stateOverlay.Attribute("IsHitTestVisible"));
        Assert.Equal("{DynamicResource MutedTextForegroundBrush}", (string?)topGripLine.Attribute("Background"));
        Assert.Equal("{DynamicResource MutedTextForegroundBrush}", (string?)bottomGripLine.Attribute("Background"));
        Assert.Equal("{TemplateBinding Foreground}", (string?)iconPath.Attribute("Stroke"));
        Assert.Equal("M6,2 L2,6 L6,10", (string?)iconPath.Attribute("Data"));

        // Assert: Style.Triggers（開時右飛び出し配置・ホバー時 NeonCyanBrush 枠線＆シェブロン強調・フォーカス枠）
        var styleTriggers = toggleStyle.Element(wpfn + "Style.Triggers")!.Elements(wpfn + "Trigger").ToList();
        var styleOpenTrigger = Enumerable.Single(
            styleTriggers,
            t => (string?)t.Attribute("Property") == "IsChecked" && (string?)t.Attribute("Value") == "True");
        Assert.Contains(
            styleOpenTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "HorizontalAlignment" && (string?)s.Attribute("Value") == "Left");
        Assert.Contains(
            styleOpenTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "Margin" && (string?)s.Attribute("Value") == "1,0,-24,0");
        Assert.Contains(
            styleOpenTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "BorderThickness" && (string?)s.Attribute("Value") == "0,1,1,1");

        var styleHoverTrigger = Enumerable.Single(
            styleTriggers,
            t => (string?)t.Attribute("Property") == "IsMouseOver" && (string?)t.Attribute("Value") == "True");
        Assert.Contains(
            styleHoverTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "BorderBrush" && (string?)s.Attribute("Value") == "{DynamicResource NeonCyanBrush}");
        Assert.Contains(
            styleHoverTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("Property") == "Foreground" && (string?)s.Attribute("Value") == "{DynamicResource NeonCyanBrush}");

        // Assert: ControlTemplate.Triggers（開時右飛び出し角丸＆右向きシェブロン・ホバー拡幅 18→24px・StateOverlay 分離）
        var templateTriggers = toggleStyle.Descendants(wpfn + "ControlTemplate.Triggers").Single().Elements(wpfn + "Trigger").ToList();
        var templateOpenTrigger = Enumerable.Single(
            templateTriggers,
            t => (string?)t.Attribute("Property") == "IsChecked" && (string?)t.Attribute("Value") == "True");
        Assert.Contains(
            templateOpenTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("TargetName") == "HandleBorder" && (string?)s.Attribute("Property") == "HorizontalAlignment" && (string?)s.Attribute("Value") == "Left");
        Assert.Contains(
            templateOpenTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("TargetName") == "HandleBorder" && (string?)s.Attribute("Property") == "CornerRadius" && (string?)s.Attribute("Value") == "0,12,12,0");
        Assert.Contains(
            templateOpenTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("TargetName") == "StateOverlay" && (string?)s.Attribute("Property") == "CornerRadius" && (string?)s.Attribute("Value") == "0,11,11,0");
        Assert.Contains(
            templateOpenTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("TargetName") == "IconPath" && (string?)s.Attribute("Property") == "Data" && (string?)s.Attribute("Value") == "M2,2 L6,6 L2,10");

        var templateHoverTrigger = Enumerable.Single(
            templateTriggers,
            t => (string?)t.Attribute("Property") == "IsMouseOver" && (string?)t.Attribute("Value") == "True");
        Assert.Contains(
            templateHoverTrigger.Elements(wpfn + "Setter"),
            s => (string?)s.Attribute("TargetName") == "StateOverlay" && (string?)s.Attribute("Value") == "{DynamicResource StateHoverOverlayBrush}");
        Assert.Contains(
            templateHoverTrigger.Descendants(wpfn + "DoubleAnimation"),
            a => (string?)a.Attribute("Storyboard.TargetName") == "HandleBorder"
                && (string?)a.Attribute("Storyboard.TargetProperty") == "Width"
                && (string?)a.Attribute("To") == "24");
        Assert.Contains(
            templateHoverTrigger.Descendants(wpfn + "DoubleAnimation"),
            a => (string?)a.Attribute("Storyboard.TargetName") == "HandleBorder"
                && (string?)a.Attribute("Storyboard.TargetProperty") == "Width"
                && (string?)a.Attribute("To") == "18");

        Assert.Contains(
            templateTriggers,
            t => (string?)t.Attribute("Property") == "IsPressed"
                && t.Elements(wpfn + "Setter").Any(s => (string?)s.Attribute("TargetName") == "StateOverlay" && (string?)s.Attribute("Value") == "{DynamicResource StatePressedOverlayBrush}"));

        // HandleBorder.Background を ControlTemplate.Triggers で無条件上書きしていないこと
        Assert.DoesNotContain(
            templateTriggers.Descendants(wpfn + "Setter"),
            s => (string?)s.Attribute("TargetName") == "HandleBorder" && (string?)s.Attribute("Property") == "Background");
    }

    /// <summary>
    /// Dark / Light 両テーマの WPF STA 環境で MainWindow.xaml の Column 1 区切り線および RightPanelToggleButton の実スタイルを計測・配置し、
    /// 右パネル閉時は Column 1 幅 0px・左ペイン右端密着・ウィンドウ右端から左側へ飛び出すノッチタブ（18x68px）、
    /// 右パネル開時は Column 1 幅 1px・中央セパレーターから右側へ飛び出すノッチタブ（18x68px）へ切り替わり、
    /// サーフェスブラシ・シェブロン・クリップ範囲が破綻しないことを検証します（Issue #1086）。
    /// </summary>
    [Theory]
    [InlineData("AudioEffector/Presentation/Themes/DarkTheme.xaml")]
    [InlineData("AudioEffector/Presentation/Themes/LightTheme.xaml")]
    public void MainWindow_右側パネル開閉時レイアウト_Column1幅と開閉ハンドルのオーバーレイ配置および形状が状態に応じて切り替わること(string themeRelativePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            string themePath = Path.Combine(repoRoot!, themeRelativePath.Replace('/', Path.DirectorySeparatorChar));
            var themeDict = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(themePath));
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var mainContentPaneGridElement = Enumerable.Single(
                doc.Descendants(wpfn + "Grid"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainContentPaneGrid", StringComparison.Ordinal));
            var separatorContainerElement = Enumerable.Single(
                mainContentPaneGridElement.Elements(wpfn + "Grid"),
                el => string.Equals((string?)el.Attribute("Grid.Column"), "1", StringComparison.Ordinal));

            var parsedContainer = (Grid)XamlReader.Parse(separatorContainerElement.ToString());
            var separatorBorder = (Border)parsedContainer.FindName("MainContentSeparatorBorder");
            var toggleButton = (System.Windows.Controls.Primitives.ToggleButton)parsedContainer.FindName("RightPanelToggleButton");
            Assert.NotNull(separatorBorder);
            Assert.NotNull(toggleButton);

            var dataContext = new RightPanelLayoutTestViewModel { IsRightPanelOpen = false };
            var hostGrid = new Grid
            {
                Width = 1000,
                Height = 600,
                ClipToBounds = true,
                DataContext = dataContext,
            };
            hostGrid.Resources.MergedDictionaries.Add(themeDict);
            var leftCol = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 };
            var centerCol = new ColumnDefinition { Width = GridLength.Auto };
            var rightCol = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
            hostGrid.ColumnDefinitions.Add(leftCol);
            hostGrid.ColumnDefinitions.Add(centerCol);
            hostGrid.ColumnDefinitions.Add(rightCol);

            var leftPane = new Border();
            Grid.SetColumn(leftPane, 0);
            var rightPane = new Border();
            Grid.SetColumn(rightPane, 2);

            hostGrid.Children.Add(leftPane);
            hostGrid.Children.Add(parsedContainer);
            hostGrid.Children.Add(rightPane);

            // Act 1: 右パネル閉時（IsRightPanelOpen = false）
            hostGrid.Measure(new Size(1000, 600));
            hostGrid.Arrange(new Rect(0, 0, 1000, 600));
            hostGrid.UpdateLayout();

            var closedHandleBorder = (Border)toggleButton.Template.FindName("HandleBorder", toggleButton);
            var closedStateOverlay = (Border)toggleButton.Template.FindName("StateOverlay", toggleButton);
            var closedTopGrip = (Border)toggleButton.Template.FindName("TopGripLine", toggleButton);
            var closedBottomGrip = (Border)toggleButton.Template.FindName("BottomGripLine", toggleButton);
            var closedIconPath = (System.Windows.Shapes.Path)toggleButton.Template.FindName("IconPath", toggleButton);
            Point closedHandleTopLeft = closedHandleBorder.TranslatePoint(new Point(0, 0), hostGrid);

            // Assert 1: 閉時は Column 1 幅 0px、左ペイン幅 1000px、ノッチタブは右端から左側へ飛び出す（X=982..1000）
            Assert.Equal(Visibility.Collapsed, separatorBorder.Visibility);
            Assert.Equal(0.0, centerCol.ActualWidth, precision: 3);
            Assert.Equal(1000.0, leftCol.ActualWidth, precision: 3);
            Assert.Equal(18.0, closedHandleBorder.ActualWidth, precision: 3);
            Assert.Equal(68.0, closedHandleBorder.ActualHeight, precision: 3);
            Assert.Equal(982.0, closedHandleTopLeft.X, precision: 3);
            Assert.Equal(1000.0, closedHandleTopLeft.X + closedHandleBorder.ActualWidth, precision: 3);
            Assert.Equal(HorizontalAlignment.Right, toggleButton.HorizontalAlignment);
            Assert.Equal(HorizontalAlignment.Right, closedHandleBorder.HorizontalAlignment);
            Assert.Equal(new Thickness(1, 1, 0, 1), toggleButton.BorderThickness);
            Assert.Equal(new CornerRadius(12, 0, 0, 12), closedHandleBorder.CornerRadius);
            Assert.Equal(new CornerRadius(11, 0, 0, 11), closedStateOverlay.CornerRadius);
            Assert.False(closedStateOverlay.IsHitTestVisible);
            Assert.Same(themeDict["SurfacePanelBrush"], toggleButton.Background);
            Assert.Same(themeDict["SurfacePanelBorderBrush"], toggleButton.BorderBrush);
            Assert.Same(themeDict["SecondaryTextForegroundBrush"], toggleButton.Foreground);
            Assert.Same(themeDict["MutedTextForegroundBrush"], closedTopGrip.Background);
            Assert.Same(themeDict["MutedTextForegroundBrush"], closedBottomGrip.Background);
            string closedChevronGeometry = closedIconPath.Data.ToString(System.Globalization.CultureInfo.InvariantCulture);

            // Act 2: 右パネル開時（IsRightPanelOpen = true）
            dataContext.IsRightPanelOpen = true;
            rightCol.Width = new GridLength(1, GridUnitType.Star);
            hostGrid.Measure(new Size(1000, 600));
            hostGrid.Arrange(new Rect(0, 0, 1000, 600));
            hostGrid.UpdateLayout();

            var openHandleBorder = (Border)toggleButton.Template.FindName("HandleBorder", toggleButton);
            var openStateOverlay = (Border)toggleButton.Template.FindName("StateOverlay", toggleButton);
            var openIconPath = (System.Windows.Shapes.Path)toggleButton.Template.FindName("IconPath", toggleButton);
            Point openHandleTopLeft = openHandleBorder.TranslatePoint(new Point(0, 0), hostGrid);
            double separatorRightX = leftCol.ActualWidth + centerCol.ActualWidth;

            // Assert 2: 開時は Column 1 幅 1px、左右合計+1px=1000px、ノッチタブは中央セパレーター右端から右側へ飛び出す
            Assert.Equal(Visibility.Visible, separatorBorder.Visibility);
            Assert.Equal(1.0, centerCol.ActualWidth, precision: 3);
            Assert.Equal(1000.0, leftCol.ActualWidth + centerCol.ActualWidth + rightCol.ActualWidth, precision: 3);
            Assert.Equal(18.0, openHandleBorder.ActualWidth, precision: 3);
            Assert.Equal(68.0, openHandleBorder.ActualHeight, precision: 3);
            Assert.InRange(Math.Abs(openHandleTopLeft.X - separatorRightX), 0.0, 0.5);
            Assert.True(openHandleTopLeft.X + openHandleBorder.ActualWidth <= hostGrid.Width);
            Assert.Equal(HorizontalAlignment.Left, toggleButton.HorizontalAlignment);
            Assert.Equal(HorizontalAlignment.Left, openHandleBorder.HorizontalAlignment);
            Assert.Equal(new Thickness(0, 1, 1, 1), toggleButton.BorderThickness);
            Assert.Equal(new CornerRadius(0, 12, 12, 0), openHandleBorder.CornerRadius);
            Assert.Equal(new CornerRadius(0, 11, 11, 0), openStateOverlay.CornerRadius);
            Assert.NotEqual(closedChevronGeometry, openIconPath.Data.ToString(System.Globalization.CultureInfo.InvariantCulture));
        });
    }

    /// <summary>
    /// MainWindow.xaml の右側パネル右上拡大・縮小ボタン（AlbumViewSizeModeButton）が
    /// 32x32 角丸8pxサーフェスボタン（SurfacePanelBrush / SurfacePanelBorderBrush / StateOverlay 角丸7px）、
    /// 通常時 TextForegroundBrush・ホバー時 NeonCyanBrush 枠線＆アイコン、
    /// および 16x16 整数グリッド完全対称の対角2方向矢印アイコンで仕様通り定義されていることを検証します（Issue #1085）。
    /// </summary>
    [Fact]
    public void MainWindowXaml_右側パネル拡大縮小ボタン_32pxサーフェスボタンと対称ベクターアイコンが仕様通り定義されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var sut = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var sizeModeButton = Enumerable.Single(
            sut.Descendants(wpfn + "Button"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "AlbumViewSizeModeButton", StringComparison.Ordinal));
        var buttonStyle = sizeModeButton.Element(wpfn + "Button.Style")!.Element(wpfn + "Style")!;
        var controlTemplate = buttonStyle.Descendants(wpfn + "ControlTemplate").Single();
        var rootBorder = controlTemplate.Descendants(wpfn + "Border").Single(
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RootBorder", StringComparison.Ordinal));
        var stateOverlay = controlTemplate.Descendants(wpfn + "Border").Single(
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "StateOverlay", StringComparison.Ordinal));
        var iconPath = sizeModeButton.Descendants(wpfn + "Path").Single(
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "AlbumViewSizeModeIconPath", StringComparison.Ordinal));

        // Assert: ボタン基本属性・スナップ設定・最大化ビュー上端(42px)との非重なり配置
        Assert.Equal("32", (string?)sizeModeButton.Attribute("Width"));
        Assert.Equal("32", (string?)sizeModeButton.Attribute("Height"));
        Assert.Equal("True", (string?)sizeModeButton.Attribute("SnapsToDevicePixels"));
        Assert.Equal("True", (string?)sizeModeButton.Attribute("UseLayoutRounding"));
        Assert.Equal("True", (string?)sizeModeButton.Attribute("ToolTipService.ShowOnDisabled"));
        var sizeModeContainer = sizeModeButton.Parent;
        Assert.NotNull(sizeModeContainer);
        Assert.Equal("0,5,15,0", (string?)sizeModeContainer!.Attribute("Margin"));

        // Assert: Style デフォルトセッター（サーフェストークン・通常アイコン色）
        static string? GetStyleSetterValue(XElement style, XNamespace ns, string property) =>
            style.Elements(ns + "Setter")
                .Single(el => string.Equals((string?)el.Attribute("Property"), property, StringComparison.Ordinal))
                .Attribute("Value")?.Value;

        Assert.Equal("{DynamicResource SurfacePanelBrush}", GetStyleSetterValue(buttonStyle, wpfn, "Background"));
        Assert.Equal("{DynamicResource SurfacePanelBorderBrush}", GetStyleSetterValue(buttonStyle, wpfn, "BorderBrush"));
        Assert.Equal("1", GetStyleSetterValue(buttonStyle, wpfn, "BorderThickness"));
        Assert.Equal("{DynamicResource TextForegroundBrush}", GetStyleSetterValue(buttonStyle, wpfn, "Foreground"));

        // Assert: ControlTemplate 構造（RootBorder 角丸8 / StateOverlay 角丸7・非ヒットテスト）
        Assert.Equal("8", (string?)rootBorder.Attribute("CornerRadius"));
        Assert.Equal("True", (string?)rootBorder.Attribute("SnapsToDevicePixels"));
        Assert.Equal("7", (string?)stateOverlay.Attribute("CornerRadius"));
        Assert.Equal("Transparent", (string?)stateOverlay.Attribute("Background"));
        Assert.Equal("False", (string?)stateOverlay.Attribute("IsHitTestVisible"));

        // Assert: ControlTemplate.Triggers で StateOverlay へホバー／押下オーバーレイを適用し、RootBorder.Background 無条件上書きがないこと
        var templateTriggers = controlTemplate.Element(wpfn + "ControlTemplate.Triggers")!;
        Assert.Contains(
            templateTriggers.Descendants(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("TargetName"), "StateOverlay", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Property"), "Background", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Value"), "{DynamicResource StateHoverOverlayBrush}", StringComparison.Ordinal));
        Assert.Contains(
            templateTriggers.Descendants(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("TargetName"), "StateOverlay", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Property"), "Background", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Value"), "{DynamicResource StatePressedOverlayBrush}", StringComparison.Ordinal));
        Assert.DoesNotContain(
            templateTriggers.Descendants(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("TargetName"), "RootBorder", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Property"), "Background", StringComparison.Ordinal));

        // Assert: Style.Triggers でホバー時枠線＆アイコン NeonCyanBrush・非活性時 Opacity=0.4 維持
        var styleTriggers = buttonStyle.Element(wpfn + "Style.Triggers")!;
        var mouseOverTrigger = styleTriggers.Elements(wpfn + "Trigger").Single(
            el => string.Equals((string?)el.Attribute("Property"), "IsMouseOver", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Value"), "True", StringComparison.Ordinal));
        Assert.Contains(
            mouseOverTrigger.Elements(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("Property"), "BorderBrush", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Value"), "{DynamicResource NeonCyanBrush}", StringComparison.Ordinal));
        Assert.Contains(
            mouseOverTrigger.Elements(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("Property"), "Foreground", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Value"), "{DynamicResource NeonCyanBrush}", StringComparison.Ordinal));

        var disabledTrigger = styleTriggers.Elements(wpfn + "Trigger").Single(
            el => string.Equals((string?)el.Attribute("Property"), "IsEnabled", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Value"), "False", StringComparison.Ordinal));
        Assert.Contains(
            disabledTrigger.Elements(wpfn + "Setter"),
            el => string.Equals((string?)el.Attribute("Property"), "Opacity", StringComparison.Ordinal) &&
                  string.Equals((string?)el.Attribute("Value"), "0.4", StringComparison.Ordinal));

        // Assert: 16x16 整数グリッド完全対称ベクターアイコン
        Assert.Equal("16", (string?)iconPath.Attribute("Width"));
        Assert.Equal("16", (string?)iconPath.Attribute("Height"));
        Assert.Equal("None", (string?)iconPath.Attribute("Stretch"));
        Assert.Equal("True", (string?)iconPath.Attribute("SnapsToDevicePixels"));
        Assert.Equal("True", (string?)iconPath.Attribute("UseLayoutRounding"));
        Assert.DoesNotContain("#", sizeModeButton.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Dark / Light 両テーマの実 WPF 環境で AlbumViewSizeModeButton のテンプレート・サーフェスブラシ解決、
    /// IsAlbumViewMaximized 切替による対称ベクターアイコン＆ツールチップ変化、および IsEnabled=False の非活性表示を検証します（Issue #1085）。
    /// </summary>
    [Theory]
    [InlineData("AudioEffector/Presentation/Themes/DarkTheme.xaml")]
    [InlineData("AudioEffector/Presentation/Themes/LightTheme.xaml")]
    public void MainWindowXaml_右側パネル拡大縮小ボタン_実WPF環境で状態切替と非活性表示が仕様通り動作すること(string themeRelativePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            string themePath = Path.Combine(repoRoot!, themeRelativePath.Replace('/', Path.DirectorySeparatorChar));

            var themeDict = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(themePath));
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var buttonElement = Enumerable.Single(
                doc.Descendants(wpfn + "Button"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "AlbumViewSizeModeButton", StringComparison.Ordinal));

            var sut = (Button)XamlReader.Parse(buttonElement.ToString());
            var dataContext = new AlbumViewSizeModeTestViewModel { IsAlbumViewMaximized = false };
            var host = new Grid
            {
                Width = 100,
                Height = 100,
                DataContext = dataContext,
            };
            host.Resources.MergedDictionaries.Add(themeDict);
            host.Children.Add(sut);

            // Act 1: コンパクト状態（IsAlbumViewMaximized = false -> 拡大アイコン表示）
            host.Measure(new Size(100, 100));
            host.Arrange(new Rect(0, 0, 100, 100));
            host.UpdateLayout();

            var rootBorder = Assert.IsType<Border>(sut.Template.FindName("RootBorder", sut));
            var stateOverlay = Assert.IsType<Border>(sut.Template.FindName("StateOverlay", sut));
            var iconPath = Assert.IsType<System.Windows.Shapes.Path>(sut.Content);
            Rect expandBounds = iconPath.Data.Bounds;

            // Assert 1: サーフェス・角丸・拡大アイコンの 16x16 中心対称性
            Assert.Equal(32.0, sut.ActualWidth, precision: 3);
            Assert.Equal(32.0, sut.ActualHeight, precision: 3);
            Assert.Equal(new CornerRadius(8), rootBorder.CornerRadius);
            Assert.Equal(new CornerRadius(7), stateOverlay.CornerRadius);
            Assert.False(stateOverlay.IsHitTestVisible);
            Assert.Same(themeDict["SurfacePanelBrush"], sut.Background);
            Assert.Same(themeDict["SurfacePanelBorderBrush"], sut.BorderBrush);
            Assert.Same(themeDict["TextForegroundBrush"], sut.Foreground);
            Assert.Same(sut.Foreground, iconPath.Stroke);
            Assert.Equal("Maximize to Full Album View", sut.ToolTip);
            Assert.Equal(16.0, expandBounds.Left + expandBounds.Right, precision: 3);
            Assert.Equal(16.0, expandBounds.Top + expandBounds.Bottom, precision: 3);
            Assert.Equal(expandBounds.Width, expandBounds.Height, precision: 3);

            string expandGeometryText = iconPath.Data.ToString(System.Globalization.CultureInfo.InvariantCulture);

            // Act 2: 最大化状態へ切替（IsAlbumViewMaximized = true -> 縮小アイコン表示）
            dataContext.IsAlbumViewMaximized = true;
            host.UpdateLayout();
            Rect collapseBounds = iconPath.Data.Bounds;

            // Assert 2: ツールチップとアイコンジオメトリが切り替わり、縮小アイコンも 16x16 中心対称であること
            Assert.Equal("Minimize to Compact View", sut.ToolTip);
            Assert.NotEqual(expandGeometryText, iconPath.Data.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(16.0, collapseBounds.Left + collapseBounds.Right, precision: 3);
            Assert.Equal(16.0, collapseBounds.Top + collapseBounds.Bottom, precision: 3);
            Assert.Equal(collapseBounds.Width, collapseBounds.Height, precision: 3);

            // Act 3: 楽曲未再生時の非活性状態（IsEnabled = false）
            sut.IsEnabled = false;
            host.UpdateLayout();

            // Assert 3: Opacity=0.4・Cursor=Arrow・非活性ツールチップが維持されること
            Assert.Equal(0.4, sut.Opacity, precision: 3);
            Assert.Equal(Cursors.Arrow, sut.Cursor);
            Assert.Equal("楽曲を再生すると拡張パネルを開けます", sut.ToolTip);
        });
    }

    private sealed class AlbumViewSizeModeTestViewModel : INotifyPropertyChanged
    {
        private bool _isAlbumViewMaximized;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsAlbumViewMaximized
        {
            get => _isAlbumViewMaximized;
            set
            {
                if (_isAlbumViewMaximized != value)
                {
                    _isAlbumViewMaximized = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAlbumViewMaximized)));
                }
            }
        }
    }

    private sealed class RightPanelLayoutTestViewModel : INotifyPropertyChanged
    {
        private bool _isRightPanelOpen;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsRightPanelOpen
        {
            get => _isRightPanelOpen;
            set
            {
                if (_isRightPanelOpen != value)
                {
                    _isRightPanelOpen = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRightPanelOpen)));
                }
            }
        }
    }

    /// <summary>
    /// 大判アルバムアートのホバークイック操作オーバーレイとスペクトラム連動リサイズの構造、および Dark/Light 両テーマでのリソース整合性を検証します。
    /// </summary>
    /// <param name="themeFileName">検証対象のテーマリソースファイル名</param>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void 大判アルバムアート_ホバークイック操作オーバーレイの構造とテーマリソース定義が正しいこと(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            string themeXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Themes", themeFileName);
            string commonStylesPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
            var themeDict = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(themeXamlPath));
            var commonStylesDict = (ResourceDictionary)XamlReader.Parse(
                File.ReadAllText(commonStylesPath)
                    .Replace(
                        "clr-namespace:AudioEffector.Presentation.Controls\"",
                        "clr-namespace:AudioEffector.Presentation.Controls;assembly=AudioEffector\"",
                        StringComparison.Ordinal));
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var frameElement = Enumerable.Single(
                doc.Descendants(wpfn + "Border"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtFrameBorder", StringComparison.Ordinal));
            var dockButtonStyleElement = Enumerable.Single(
                doc.Descendants(wpfn + "Style"),
                el => string.Equals((string?)el.Attribute(xNs + "Key"), "AlbumArtQuickActionButtonStyle", StringComparison.Ordinal));

            // スペクトラム連動リサイズ（260 <-> 330）が維持されていることを XAML 構造で確認
            var widthAnimations = frameElement
                .Descendants(wpfn + "DoubleAnimation")
                .Where(el => string.Equals((string?)el.Attribute(wpfn + "Storyboard.TargetProperty") ?? (string?)el.Attribute("Storyboard.TargetProperty"), "Width", StringComparison.Ordinal))
                .Select(el => (string?)el.Attribute("To"))
                .ToList();
            Assert.Contains("330", widthAnimations);
            Assert.Contains("260", widthAnimations);

            // 背景クリックボタンと下部クイックアクションドックが兄弟要素であり、誤発火しない構造であることを確認
            var overlayGridElement = Enumerable.Single(
                frameElement.Descendants(wpfn + "Grid"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtOverlayGrid", StringComparison.Ordinal));
            var backdropButtonElement = Enumerable.Single(
                overlayGridElement.Elements(wpfn + "Button"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtBackdropPlayButton", StringComparison.Ordinal));
            var playPauseButtonElement = Enumerable.Single(
                overlayGridElement.Elements(wpfn + "Button"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtPlayPauseButton", StringComparison.Ordinal));
            var dockElement = Enumerable.Single(
                overlayGridElement.Elements(wpfn + "Border"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtQuickActionDock", StringComparison.Ordinal));

            Assert.Empty(backdropButtonElement.Descendants(wpfn + "Button"));
            Assert.Equal("{DynamicResource PlayPauseButtonStyle}", (string?)playPauseButtonElement.Attribute("Style"));
            Assert.Equal("56", (string?)playPauseButtonElement.Attribute("Width"));
            Assert.Equal("56", (string?)playPauseButtonElement.Attribute("Height"));
            Assert.Equal(3, dockElement.Descendants(wpfn + "Button").Count());

            // Act: 実 WPF ツリーとしてインスタンス化し、通常時（非ホバー）の非表示・テーマ適用を検証
            var host = BuildExpandedAlbumArtHost(frameElement, dockButtonStyleElement, themeDict, commonStylesDict, new ExpandedAlbumArtTestViewModel
            {
                CurrentTrack = new Track(TrackId.New(), AudioPath.Create(@"C:\music\test.flac"), "Test Song", "Test Artist", "Test Album", TimeSpan.FromMinutes(3)),
            });
            host.Measure(new Size(400, 400));
            host.Arrange(new Rect(0, 0, 400, 400));
            host.UpdateLayout();

            var frameBorder = Assert.IsType<Border>(host.FindName("ExpandedAlbumArtFrameBorder"));
            var overlayGrid = Assert.IsType<Grid>(host.FindName("ExpandedAlbumArtOverlayGrid"));
            var dockBorder = Assert.IsType<Border>(host.FindName("ExpandedAlbumArtQuickActionDock"));
            var lyricsButton = Assert.IsType<Button>(host.FindName("ExpandedAlbumArtLyricsButton"));

            // Assert: 通常時（非ホバー）は Collapsed で描画負荷を残さず、枠サイズは既定 260x260
            Assert.Equal(260.0, frameBorder.Width, precision: 3);
            Assert.Equal(260.0, frameBorder.Height, precision: 3);
            Assert.Equal(Visibility.Collapsed, overlayGrid.Visibility);
            Assert.False(overlayGrid.IsHitTestVisible);
            Assert.Same(themeDict["OverlaySurfaceBrush"], dockBorder.Background);
            Assert.Same(themeDict["OverlayBorderBrush"], dockBorder.BorderBrush);
            Assert.Same(themeDict["OverlayForegroundBrush"], lyricsButton.Foreground);
        });
    }

    /// <summary>
    /// 大判アルバムアートのホバークイック操作で中央ボタン・余白クリック・下部3ボタンがそれぞれ期待コマンドのみを実行し、
    /// 未再生時（CurrentTrack == null）には安全に非活性・非表示となることを検証します。
    /// </summary>
    [Fact]
    public void 大判アルバムアート_ホバークイック操作の各ボタン押下で正しいコマンドのみ発火し再生が誤発火しないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            string themeXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Themes", "DarkTheme.xaml");
            string commonStylesPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
            var themeDict = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(themeXamlPath));
            var commonStylesDict = (ResourceDictionary)XamlReader.Parse(
                File.ReadAllText(commonStylesPath)
                    .Replace(
                        "clr-namespace:AudioEffector.Presentation.Controls\"",
                        "clr-namespace:AudioEffector.Presentation.Controls;assembly=AudioEffector\"",
                        StringComparison.Ordinal));
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var frameElement = Enumerable.Single(
                doc.Descendants(wpfn + "Border"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtFrameBorder", StringComparison.Ordinal));
            var dockButtonStyleElement = Enumerable.Single(
                doc.Descendants(wpfn + "Style"),
                el => string.Equals((string?)el.Attribute(xNs + "Key"), "AlbumArtQuickActionButtonStyle", StringComparison.Ordinal));

            var track = new Track(TrackId.New(), AudioPath.Create(@"C:\music\sample.flac"), "Sample Track", "Sample Artist", "Sample Album", TimeSpan.FromMinutes(4));
            var vm = new ExpandedAlbumArtTestViewModel { CurrentTrack = track };
            var host = BuildExpandedAlbumArtHost(frameElement, dockButtonStyleElement, themeDict, commonStylesDict, vm);
            host.Measure(new Size(400, 400));
            host.Arrange(new Rect(0, 0, 400, 400));
            host.UpdateLayout();

            var backdropButton = Assert.IsType<Button>(host.FindName("ExpandedAlbumArtBackdropPlayButton"));
            var playPauseButton = Assert.IsType<Button>(host.FindName("ExpandedAlbumArtPlayPauseButton"));
            var lyricsButton = Assert.IsType<Button>(host.FindName("ExpandedAlbumArtLyricsButton"));
            var statsButton = Assert.IsType<Button>(host.FindName("ExpandedAlbumArtStatsButton"));
            var tagsButton = Assert.IsType<Button>(host.FindName("ExpandedAlbumArtTagsButton"));
            var overlayGrid = Assert.IsType<Grid>(host.FindName("ExpandedAlbumArtOverlayGrid"));

            // Act 1: ジャケット余白クリックおよび中央再生ボタン実行
            backdropButton.Command.Execute(backdropButton.CommandParameter);
            playPauseButton.Command.Execute(playPauseButton.CommandParameter);

            // Assert 1: TogglePlayPauseCommand が 2 回発火
            Assert.Equal(2, vm.TogglePlayPauseCount);

            // Act 2: 下部3ボタン（歌詞・統計・タグ）をそれぞれ実行
            lyricsButton.Command.Execute(lyricsButton.CommandParameter);
            statsButton.Command.Execute(statsButton.CommandParameter);
            tagsButton.Command.Execute(tagsButton.CommandParameter);

            // Assert 2: 各拡張タブコマンドのみ発火し、再生/一時停止は誤発火しないこと
            Assert.Equal(2, vm.TogglePlayPauseCount);
            Assert.Equal(RightExtensionPanelType.Lyrics, vm.LastOpenedExtensionTab);
            Assert.Same(track, vm.LastDashboardTrack);
            Assert.Same(track, vm.LastTagsTrack);

            // Act 3: 未再生状態（CurrentTrack == null）へ切替
            vm.CurrentTrack = null;
            host.UpdateLayout();

            // Assert 3: オーバーレイは Collapsed、全操作ボタンが非活性で安全にガードされること
            Assert.Equal(Visibility.Collapsed, overlayGrid.Visibility);
            Assert.False(backdropButton.IsEnabled);
            Assert.False(playPauseButton.IsEnabled);
            Assert.False(lyricsButton.IsEnabled);
            Assert.False(statsButton.IsEnabled);
            Assert.False(tagsButton.IsEnabled);
        });
    }

    /// <summary>
    /// 大判アルバムアートの右クリックコンテキストメニューの全項目バインディング、再生/お気に入り状態に応じたヘッダー切替、
    /// および未再生時（CurrentTrack == null）の非活性ガードを検証します。
    /// </summary>
    [Fact]
    public void 大判アルバムアート_右クリックコンテキストメニューの全項目と状態切替および未再生時ガードが正しいこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            string themeXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Themes", "DarkTheme.xaml");
            string commonStylesPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Themes", "CommonControlStyles.xaml");
            var themeDict = (ResourceDictionary)XamlReader.Parse(File.ReadAllText(themeXamlPath));
            var commonStylesDict = (ResourceDictionary)XamlReader.Parse(
                File.ReadAllText(commonStylesPath)
                    .Replace(
                        "clr-namespace:AudioEffector.Presentation.Controls\"",
                        "clr-namespace:AudioEffector.Presentation.Controls;assembly=AudioEffector\"",
                        StringComparison.Ordinal));
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var frameElement = Enumerable.Single(
                doc.Descendants(wpfn + "Border"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtFrameBorder", StringComparison.Ordinal));
            var dockButtonStyleElement = Enumerable.Single(
                doc.Descendants(wpfn + "Style"),
                el => string.Equals((string?)el.Attribute(xNs + "Key"), "AlbumArtQuickActionButtonStyle", StringComparison.Ordinal));

            var track = new Track(TrackId.New(), AudioPath.Create(@"C:\music\context.flac"), "Context Track", "Context Artist", "Context Album", TimeSpan.FromMinutes(3));
            var vm = new ExpandedAlbumArtTestViewModel
            {
                CurrentTrack = track,
                IsPlaying = false,
                CurrentTrackItem = new ExpandedAlbumArtTrackItemStub { IsFavorite = false },
            };

            var host = BuildExpandedAlbumArtHost(frameElement, dockButtonStyleElement, themeDict, commonStylesDict, vm);
            host.Measure(new Size(400, 400));
            host.Arrange(new Rect(0, 0, 400, 400));
            host.UpdateLayout();

            var frameBorder = Assert.IsType<Border>(host.FindName("ExpandedAlbumArtFrameBorder"));
            var contextMenu = Assert.IsType<ContextMenu>(frameBorder.ContextMenu);
            contextMenu.PlacementTarget = frameBorder;
            contextMenu.DataContext = vm;
            contextMenu.Measure(new Size(400, 400));
            contextMenu.Arrange(new Rect(0, 0, 400, 400));
            contextMenu.UpdateLayout();

            var menuItems = contextMenu.Items.OfType<MenuItem>().ToDictionary(item => item.Name, StringComparer.Ordinal);
            foreach (var item in menuItems.Values)
            {
                item.Measure(new Size(400, 40));
                item.UpdateLayout();
            }
            var separators = contextMenu.Items.OfType<Separator>().ToList();

            // Assert 1: 9 項目 + 3 セパレーターの構成と初期ヘッダー
            Assert.Equal(9, menuItems.Count);
            Assert.Equal(3, separators.Count);
            Assert.Equal("再生", menuItems["ExpandedAlbumArtMenuPlayPause"].Header);
            Assert.Equal("歌詞を表示", menuItems["ExpandedAlbumArtMenuLyrics"].Header);
            Assert.Equal("ダッシュボードを表示", menuItems["ExpandedAlbumArtMenuDashboard"].Header);
            Assert.Equal("タグを表示", menuItems["ExpandedAlbumArtMenuTags"].Header);
            Assert.Equal("歌詞を編集（LRCエディタ）", menuItems["ExpandedAlbumArtMenuLrcEditor"].Header);
            Assert.Equal("お気に入りに追加", menuItems["ExpandedAlbumArtMenuFavorite"].Header);
            Assert.Equal("プレイリストに追加...", menuItems["ExpandedAlbumArtMenuAddToPlaylist"].Header);
            Assert.Equal("プロパティ", menuItems["ExpandedAlbumArtMenuProperties"].Header);
            Assert.Equal("ファイルの場所を開く", menuItems["ExpandedAlbumArtMenuOpenFileLocation"].Header);
            Assert.All(menuItems.Values, item => Assert.True(item.IsEnabled));

            // Act 1: 各メニュー項目を実行
            menuItems["ExpandedAlbumArtMenuPlayPause"].Command.Execute(menuItems["ExpandedAlbumArtMenuPlayPause"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuLyrics"].Command.Execute(menuItems["ExpandedAlbumArtMenuLyrics"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuDashboard"].Command.Execute(menuItems["ExpandedAlbumArtMenuDashboard"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuTags"].Command.Execute(menuItems["ExpandedAlbumArtMenuTags"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuLrcEditor"].Command.Execute(menuItems["ExpandedAlbumArtMenuLrcEditor"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuFavorite"].Command.Execute(menuItems["ExpandedAlbumArtMenuFavorite"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuAddToPlaylist"].Command.Execute(menuItems["ExpandedAlbumArtMenuAddToPlaylist"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuProperties"].Command.Execute(menuItems["ExpandedAlbumArtMenuProperties"].CommandParameter);
            menuItems["ExpandedAlbumArtMenuOpenFileLocation"].Command.Execute(menuItems["ExpandedAlbumArtMenuOpenFileLocation"].CommandParameter);

            // Assert 2: すべての既存コマンドへ現在再生中楽曲が正しく引き渡されること
            Assert.Equal(1, vm.TogglePlayPauseCount);
            Assert.Equal(RightExtensionPanelType.Lyrics, vm.LastOpenedExtensionTab);
            Assert.Same(track, vm.LastDashboardTrack);
            Assert.Same(track, vm.LastTagsTrack);
            Assert.Same(track, vm.LastLrcEditorTrack);
            Assert.Same(track, vm.LastFavoriteTrack);
            Assert.Same(track, vm.Playlist.LastAddToPlaylistTrack);
            Assert.Same(track, vm.LastPropertiesTrack);
            Assert.Same(track, vm.LastOpenFileLocationTrack);

            // Act 2: 再生中 & お気に入り登録済みへ状態変更
            vm.IsPlaying = true;
            vm.CurrentTrackItem!.IsFavorite = true;
            contextMenu.UpdateLayout();

            // Assert 3: ヘッダー文言が「一時停止」「お気に入りから解除」へ切り替わること
            Assert.Equal("一時停止", menuItems["ExpandedAlbumArtMenuPlayPause"].Header);
            Assert.Equal("お気に入りから解除", menuItems["ExpandedAlbumArtMenuFavorite"].Header);

            // Act 3: 未再生状態（CurrentTrack == null, CurrentTrackItem == null）へ切替
            vm.IsPlaying = false;
            vm.CurrentTrackItem = null;
            vm.CurrentTrack = null;
            contextMenu.UpdateLayout();

            // Assert 4: 例外を発生させず全項目が非活性となり、既定ヘッダーへ復帰すること
            Assert.All(menuItems.Values, item => Assert.False(item.IsEnabled));
            Assert.Equal("再生", menuItems["ExpandedAlbumArtMenuPlayPause"].Header);
            Assert.Equal("お気に入りに追加", menuItems["ExpandedAlbumArtMenuFavorite"].Header);
        });
    }

    /// <summary>
    /// 大判アルバムアートオーバーレイに IsKeyboardFocusWithin 競合トリガーが存在せず、
    /// EnterActions の OverlayFadeInStoryboard を ExitActions の RemoveStoryboard で確実に破棄して非ホバー時に Collapsed へ戻ることを検証します。
    /// </summary>
    [Fact]
    public void 大判アルバムアート_ホバー解除時にRemoveStoryboardで完全破棄されフォーカス競合トリガーがないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var overlayGridElement = Enumerable.Single(
                doc.Descendants(wpfn + "Grid"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedAlbumArtOverlayGrid", StringComparison.Ordinal));
            var triggers = overlayGridElement.Descendants(wpfn + "MultiDataTrigger").ToList();

            // Assert 1: MultiDataTrigger は IsMouseOver + HasCurrentTrack の 1 つのみで、IsKeyboardFocusWithin 競合トリガーがないこと
            var singleTrigger = Assert.Single(triggers);
            var conditionBindings = singleTrigger
                .Descendants(wpfn + "Condition")
                .Select(el => (string?)el.Attribute("Binding"))
                .ToList();
            Assert.Contains(conditionBindings, b => b != null && b.Contains("IsMouseOver", StringComparison.Ordinal));
            Assert.Contains(conditionBindings, b => b != null && b.Contains("HasCurrentTrack", StringComparison.Ordinal));
            Assert.DoesNotContain(conditionBindings, b => b != null && b.Contains("IsKeyboardFocusWithin", StringComparison.Ordinal));

            // Assert 2: EnterActions の BeginStoryboard 名と ExitActions の RemoveStoryboard が一致し、HoldEnd の Opacity=0 固着がないこと
            var beginStoryboard = Assert.Single(singleTrigger.Descendants(wpfn + "BeginStoryboard"));
            Assert.Equal("OverlayFadeInStoryboard", (string?)beginStoryboard.Attribute(xNs + "Name"));
            var removeStoryboard = Assert.Single(singleTrigger.Descendants(wpfn + "RemoveStoryboard"));
            Assert.Equal("OverlayFadeInStoryboard", (string?)removeStoryboard.Attribute("BeginStoryboardName"));
            Assert.Empty(singleTrigger.Descendants(wpfn + "MultiDataTrigger.ExitActions").Descendants(wpfn + "BeginStoryboard"));
        });
    }

    private static Grid BuildExpandedAlbumArtHost(
        XElement frameElement,
        XElement dockButtonStyleElement,
        ResourceDictionary themeDict,
        ResourceDictionary commonStylesDict,
        object dataContext)
    {
        var clonedFrame = new XElement(frameElement);
        var clonedStyle = new XElement(dockButtonStyleElement);
        string wrapperXaml =
            "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
            "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
            "xmlns:vm=\"clr-namespace:AudioEffector.Presentation.ViewModels;assembly=AudioEffector\" " +
            "Width=\"400\" Height=\"400\">" +
            "<Grid.Resources>" + clonedStyle.ToString(SaveOptions.DisableFormatting) + "</Grid.Resources>" +
            clonedFrame.ToString(SaveOptions.DisableFormatting) +
            "</Grid>";

        var host = (Grid)XamlReader.Parse(wrapperXaml);
        host.Resources.MergedDictionaries.Add(themeDict);
        host.Resources.MergedDictionaries.Add(commonStylesDict);
        host.DataContext = dataContext;
        return host;
    }

    private sealed class ExpandedAlbumArtTrackItemStub : INotifyPropertyChanged
    {
        private bool _isFavorite;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsFavorite
        {
            get => _isFavorite;
            set
            {
                if (_isFavorite != value)
                {
                    _isFavorite = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
                }
            }
        }
    }

    private sealed class ExpandedAlbumArtSpectrumStub : INotifyPropertyChanged
    {
        private bool _isSpectrumVisible = true;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsSpectrumVisible
        {
            get => _isSpectrumVisible;
            set
            {
                if (_isSpectrumVisible != value)
                {
                    _isSpectrumVisible = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSpectrumVisible)));
                }
            }
        }
    }

    private sealed class ExpandedAlbumArtPlaylistStub
    {
        public Track? LastAddToPlaylistTrack { get; private set; }

        public ICommand ShowAddToPlaylistDialogCommand { get; }

        public ExpandedAlbumArtPlaylistStub()
        {
            ShowAddToPlaylistDialogCommand = new RelayCommand(p => LastAddToPlaylistTrack = p as Track);
        }
    }

    private sealed class ExpandedAlbumArtTestViewModel : INotifyPropertyChanged
    {
        private Track? _currentTrack;
        private ExpandedAlbumArtTrackItemStub? _currentTrackItem;
        private bool _isPlaying;
        private bool _isPlaybackLoading;

        public event PropertyChangedEventHandler? PropertyChanged;

        public ExpandedAlbumArtTestViewModel()
        {
            TogglePlayPauseCommand = new RelayCommand(_ => TogglePlayPauseCount++);
            OpenRightExtensionTabCommand = new RelayCommand(p =>
            {
                if (p is RightExtensionPanelType tab)
                {
                    LastOpenedExtensionTab = tab;
                }
            });
            OpenTrackDashboardCommand = new RelayCommand(p => LastDashboardTrack = p as Track);
            OpenTrackTagsCommand = new RelayCommand(p => LastTagsTrack = p as Track);
            OpenLrcGeneratorCommand = new RelayCommand(p => LastLrcEditorTrack = p as Track);
            ToggleFavoriteCommand = new RelayCommand(p => LastFavoriteTrack = p as Track);
            ShowTrackPropertiesCommand = new RelayCommand(p => LastPropertiesTrack = p as Track);
            OpenFileLocationCommand = new RelayCommand(p => LastOpenFileLocationTrack = p as Track);
        }

        public Track? CurrentTrack
        {
            get => _currentTrack;
            set
            {
                if (!ReferenceEquals(_currentTrack, value))
                {
                    _currentTrack = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentTrack)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasCurrentTrack)));
                }
            }
        }

        public bool HasCurrentTrack => _currentTrack != null;

        public ExpandedAlbumArtTrackItemStub? CurrentTrackItem
        {
            get => _currentTrackItem;
            set
            {
                if (!ReferenceEquals(_currentTrackItem, value))
                {
                    _currentTrackItem = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentTrackItem)));
                }
            }
        }

        public bool IsPlaying
        {
            get => _isPlaying;
            set
            {
                if (_isPlaying != value)
                {
                    _isPlaying = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPlaying)));
                }
            }
        }

        public bool IsPlaybackLoading
        {
            get => _isPlaybackLoading;
            set
            {
                if (_isPlaybackLoading != value)
                {
                    _isPlaybackLoading = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPlaybackLoading)));
                }
            }
        }

        public ExpandedAlbumArtSpectrumStub SpectrumAnalyzer { get; } = new();

        public ExpandedAlbumArtPlaylistStub Playlist { get; } = new();

        public int TogglePlayPauseCount { get; private set; }

        public RightExtensionPanelType? LastOpenedExtensionTab { get; private set; }

        public Track? LastDashboardTrack { get; private set; }

        public Track? LastTagsTrack { get; private set; }

        public Track? LastLrcEditorTrack { get; private set; }

        public Track? LastFavoriteTrack { get; private set; }

        public Track? LastPropertiesTrack { get; private set; }

        public Track? LastOpenFileLocationTrack { get; private set; }

        public ICommand TogglePlayPauseCommand { get; }

        public ICommand OpenRightExtensionTabCommand { get; }

        public ICommand OpenTrackDashboardCommand { get; }

        public ICommand OpenTrackTagsCommand { get; }

        public ICommand OpenLrcGeneratorCommand { get; }

        public ICommand ToggleFavoriteCommand { get; }

        public ICommand ShowTrackPropertiesCommand { get; }

        public ICommand OpenFileLocationCommand { get; }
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

    /// <summary>
    /// 上部コンパクトプレイヤーバーおよび右側パネル（最大化／コンパクト）の主要操作ボタンすべてに
    /// 期待する AutomationProperties.Name（および上部バーの ToolTip）が設定されていることを検証します。
    /// </summary>
    [Fact]
    public void MainWindow_プレイヤーバーおよび右側パネル主要ボタン_AutomationPropertiesNameが設定されていること()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var doc = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        var expectedByCommand = new Dictionary<string, (int ExpectedCount, string ExpectedName)>
        {
            ["{Binding PreviousCommand}"] = (3, "前の曲"),
            ["{Binding TogglePlayPauseCommand}"] = (5, "再生 / 一時停止"),
            ["{Binding NextCommand}"] = (3, "次の曲"),
            ["{Binding ToggleRepeatCommand}"] = (3, "リピート"),
            ["{Binding TogglePlayQueuePanelCommand}"] = (3, "再生キュー"),
            ["{Binding ToggleMuteCommand}"] = (1, "ミュート切り替え"),
            ["{Binding Playlist.ShowAddToPlaylistDialogCommand}"] = (2, "プレイリストに追加"),
            ["{Binding ToggleFavoriteCommand}"] = (2, "お気に入り切り替え")
        };

        var allInteractiveButtons = doc.Descendants()
            .Where(el => el.Name == wpfn + "Button" || el.Name == wpfn + "ToggleButton")
            .ToList();

        // Assert: コマンド別の全ボタンの AutomationProperties.Name を検証
        foreach (var (commandBinding, (expectedCount, expectedName)) in expectedByCommand)
        {
            var buttons = allInteractiveButtons
                .Where(el => string.Equals((string?)el.Attribute("Command"), commandBinding, StringComparison.Ordinal))
                .ToList();
            Assert.Equal(expectedCount, buttons.Count);

            foreach (var button in buttons)
            {
                string? elementName = (string?)button.Attribute(xNs + "Name");
                if (string.Equals(elementName, "ExpandedAlbumArtBackdropPlayButton", StringComparison.Ordinal))
                {
                    Assert.Equal("アルバムアートクリックで再生または一時停止", (string?)button.Attribute("AutomationProperties.Name"));
                    continue;
                }

                Assert.Equal(expectedName, (string?)button.Attribute("AutomationProperties.Name"));
            }
        }

        // Assert: シャッフルトグルボタン 3 箇所（上部バー・右側最大化・右側コンパクト）
        var shuffleButtons = allInteractiveButtons
            .Where(el => el.Name == wpfn + "ToggleButton" &&
                         string.Equals((string?)el.Attribute("IsChecked"), "{Binding IsShuffleEnabled}", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(3, shuffleButtons.Count);
        Assert.All(shuffleButtons, button =>
            Assert.Equal("シャッフル", (string?)button.Attribute("AutomationProperties.Name")));

        // Assert: 上部コンパクトプレイヤーの欠落していた ToolTip（前の曲・次の曲・ミュート切り替え）が補完されていること
        var topBarPrev = allInteractiveButtons.First(el =>
            string.Equals((string?)el.Attribute("Command"), "{Binding PreviousCommand}", StringComparison.Ordinal));
        var topBarNext = allInteractiveButtons.First(el =>
            string.Equals((string?)el.Attribute("Command"), "{Binding NextCommand}", StringComparison.Ordinal));
        var topBarMute = Assert.Single(allInteractiveButtons, el =>
            string.Equals((string?)el.Attribute("Command"), "{Binding ToggleMuteCommand}", StringComparison.Ordinal));

        Assert.Equal("前の曲", (string?)topBarPrev.Attribute("ToolTip"));
        Assert.Equal("次の曲", (string?)topBarNext.Attribute("ToolTip"));
        Assert.Equal("ミュート切り替え", (string?)topBarMute.Attribute("ToolTip"));
    }

    /// <summary>
    /// ResolveRightPanelNarrowLayout が幅しきい値（560px 未満で狭幅遷移・580px 以上で通常復帰）と
    /// ヒステリシス区間（560px〜579.9px で直前状態維持）、および非正値／NaN 入力を正しく判定することを検証します。
    /// </summary>
    [Theory]
    [InlineData(460.0, false, true)]
    [InlineData(559.9, false, true)]
    [InlineData(560.0, false, false)]
    [InlineData(570.0, false, false)]
    [InlineData(700.0, false, false)]
    [InlineData(460.0, true, true)]
    [InlineData(570.0, true, true)]
    [InlineData(579.9, true, true)]
    [InlineData(580.0, true, false)]
    [InlineData(700.0, true, false)]
    [InlineData(0.0, false, false)]
    [InlineData(0.0, true, true)]
    [InlineData(-10.0, true, true)]
    [InlineData(double.NaN, true, true)]
    [InlineData(double.PositiveInfinity, false, false)]
    public void ResolveRightPanelNarrowLayout_幅しきい値とヒステリシス境界_期待される狭幅状態を返す(
        double availableWidth,
        bool currentIsNarrow,
        bool expectedIsNarrow)
    {
        // Arrange
        // (静的判定関数へのパラメータ入力のみ)

        // Act
        bool actual = MainWindow.ResolveRightPanelNarrowLayout(availableWidth, currentIsNarrow);

        // Assert
        Assert.Equal(expectedIsNarrow, actual);
    }

    /// <summary>
    /// CalculateRightPanelTargetWidth がメインコンテンツ幅（1* : 1px : 1*）と左ペイン最小幅（200px）から
    /// 右パネル開時の目標幅を正確に算出し、開閉アニメーション中の中間幅（例: 200px / 0px）を排除できることを検証します（Issue #1211）。
    /// </summary>
    [Theory]
    [InlineData(950.0, 474.5)]
    [InlineData(800.0, 399.5)]
    [InlineData(1350.0, 674.5)]
    [InlineData(1140.0, 569.5)]
    [InlineData(350.0, 149.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(-10.0, 0.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(double.PositiveInfinity, 0.0)]
    public void CalculateRightPanelTargetWidth_メインコンテンツ幅_右ペイン開時の目標幅を返す(
        double mainContentPaneWidth,
        double expectedTargetWidth)
    {
        // Arrange
        // (静的計算関数へのパラメータ入力のみ)

        // Act
        double actual = MainWindow.CalculateRightPanelTargetWidth(mainContentPaneWidth);

        // Assert
        Assert.Equal(expectedTargetWidth, actual, precision: 3);
    }

    /// <summary>
    /// MainWindow.xaml のレスポンシブ判定起点がアニメーション中の RightPaneGrid ではなく
    /// 目標幅が確定している MainContentPaneGrid の SizeChanged に接続されていることを検証します（Issue #1211）。
    /// </summary>
    [Fact]
    public void MainWindowXaml_レスポンシブ判定イベント接続_MainContentPaneGridのSizeChangedを購読しRightPaneGridでは購読しないこと()
    {
        // Arrange
        string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
        Assert.NotNull(repoRoot);
        string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
        var doc = XDocument.Load(mainWindowXamlPath);
        XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        // Act
        var mainContentPaneGrid = Enumerable.Single(
            doc.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "MainContentPaneGrid", StringComparison.Ordinal));
        var rightPaneGrid = Enumerable.Single(
            doc.Descendants(wpfn + "Grid"),
            el => string.Equals((string?)el.Attribute(xNs + "Name"), "RightPaneGrid", StringComparison.Ordinal));

        // Assert
        Assert.Equal("MainContentPaneGrid_SizeChanged", (string?)mainContentPaneGrid.Attribute("SizeChanged"));
        Assert.Null(rightPaneGrid.Attribute("SizeChanged"));
    }

    /// <summary>
    /// Dark / Light 両テーマの WPF STA 環境で MainWindow.xaml の ExpandedRightPanelGrid 実ツリーを構築し、
    /// 右ペイン幅 460px（狭幅）と 700px（通常幅）の双方で縦 1 列／横 2 列レイアウト・アートサムネイル・
    /// Player Pod・Playlist カード幅・スペクトラム展開時高さの収まり・ヒステリシス・
    /// スペクトラム非表示時の通常復帰幅（380px）・PlaybackListBox 仮想化が正しく動作し
    /// BindingError が 0 件であることを検証します（Issue #1211）。
    /// </summary>
    [Theory]
    [InlineData("AudioEffector/Presentation/Themes/DarkTheme.xaml")]
    [InlineData("AudioEffector/Presentation/Themes/LightTheme.xaml")]
    public void ApplyRightPanelResponsiveLayout_幅460pxと700pxの切替_縦1列と横2列へ正しく切り替わりBindingError0件であること(string themeRelativePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string? repoRoot = FindRepositoryRoot(AppContext.BaseDirectory);
            Assert.NotNull(repoRoot);
            string mainWindowXamlPath = Path.Combine(repoRoot!, "AudioEffector", "Presentation", "Views", "MainWindow.xaml");
            var doc = XDocument.Load(mainWindowXamlPath);
            XNamespace wpfn = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

            var neonSliderStyleEl = Enumerable.Single(
                doc.Descendants(wpfn + "Style"),
                el => string.Equals((string?)el.Attribute(xNs + "Key"), "NeonSliderStyle", StringComparison.Ordinal));
            var dockButtonStyleEl = Enumerable.Single(
                doc.Descendants(wpfn + "Style"),
                el => string.Equals((string?)el.Attribute(xNs + "Key"), "AlbumArtQuickActionButtonStyle", StringComparison.Ordinal));
            var expandedGridEl = new XElement(Enumerable.Single(
                doc.Descendants(wpfn + "Grid"),
                el => string.Equals((string?)el.Attribute(xNs + "Name"), "ExpandedRightPanelGrid", StringComparison.Ordinal)));

            // XamlReader.Parse 単体読込で解決できないコードビハインドイベントハンドラ属性を除去
            foreach (var el in expandedGridEl.DescendantsAndSelf())
            {
                el.Attribute("Thumb.DragStarted")?.Remove();
                el.Attribute("Thumb.DragCompleted")?.Remove();
                el.Attribute("LostMouseCapture")?.Remove();
                el.Attribute("MouseLeave")?.Remove();
            }

            string[] sharedDictionaries =
            [
                themeRelativePath,
                "AudioEffector/Presentation/Themes/Icons.xaml",
                "AudioEffector/Presentation/Themes/ScrollBarResources.xaml",
                "AudioEffector/Presentation/Themes/TitleBarResources.xaml",
                "AudioEffector/Presentation/Themes/SpectrumAnalyzerResources.xaml",
                "AudioEffector/Presentation/Themes/CommonControlStyles.xaml",
            ];

            var hostWindow = new Window
            {
                Width = 800,
                Height = 600,
                Left = -10000,
                Top = -10000,
                ShowInTaskbar = false,
            };

            foreach (string relPath in sharedDictionaries)
            {
                string fullPath = Path.Combine(repoRoot!, relPath.Replace('/', Path.DirectorySeparatorChar));
                string rawXaml = File.ReadAllText(fullPath)
                    .Replace(
                        "clr-namespace:AudioEffector.Presentation.Controls\"",
                        "clr-namespace:AudioEffector.Presentation.Controls;assembly=AudioEffector\"",
                        StringComparison.Ordinal);
                hostWindow.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(rawXaml));
            }

            var sliderStyleXml = new XElement(neonSliderStyleEl);
            var dockButtonStyleXml = new XElement(dockButtonStyleEl);

            // XamlReader.Parse 単体読込でデフォルト xmlns が controls 名前空間へ乗っ取られないようプレフィックス付きで正規化
            XNamespace oldControlsNs = "clr-namespace:AudioEffector.Presentation.Controls";
            XNamespace newControlsNs = "clr-namespace:AudioEffector.Presentation.Controls;assembly=AudioEffector";
            XNamespace oldVmNs = "clr-namespace:AudioEffector.Presentation.ViewModels";
            XNamespace newVmNs = "clr-namespace:AudioEffector.Presentation.ViewModels;assembly=AudioEffector";
            foreach (var el in expandedGridEl.DescendantsAndSelf())
            {
                if (el.Name.Namespace == oldControlsNs)
                {
                    el.Name = newControlsNs + el.Name.LocalName;
                }
                else if (el.Name.Namespace == oldVmNs)
                {
                    el.Name = newVmNs + el.Name.LocalName;
                }
            }

            expandedGridEl.SetAttributeValue(XNamespace.Xmlns + "controls", newControlsNs.NamespaceName);
            expandedGridEl.SetAttributeValue(XNamespace.Xmlns + "vm", newVmNs.NamespaceName);

            // BuildExpandedAlbumArtHost と同様にラッパー Grid へ名前空間宣言・ローカルスタイルを集約してパース
            string wrapperXaml =
                "<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
                "xmlns:controls=\"clr-namespace:AudioEffector.Presentation.Controls;assembly=AudioEffector\" " +
                "xmlns:vm=\"clr-namespace:AudioEffector.Presentation.ViewModels;assembly=AudioEffector\">" +
                "<Grid.Resources>" +
                sliderStyleXml.ToString(SaveOptions.DisableFormatting) +
                dockButtonStyleXml.ToString(SaveOptions.DisableFormatting) +
                "</Grid.Resources>" +
                expandedGridEl.ToString(SaveOptions.DisableFormatting) +
                "</Grid>";

            wrapperXaml = wrapperXaml
                .Replace("clr-namespace:AudioEffector.Presentation.ViewModels\"", "clr-namespace:AudioEffector.Presentation.ViewModels;assembly=AudioEffector\"", StringComparison.Ordinal)
                .Replace("assembly=AudioEffector;assembly=AudioEffector", "assembly=AudioEffector", StringComparison.Ordinal);

            var dataContext = new ResponsiveRightPanelTestViewModel();
            hostWindow.DataContext = dataContext;

            using var listener = new BindingErrorTraceListener();
            try
            {
                var wrapperGrid = (Grid)XamlReader.Parse(wrapperXaml);
                var expandedGrid = Assert.IsType<Grid>(wrapperGrid.FindName("ExpandedRightPanelGrid"));
                hostWindow.Content = wrapperGrid;
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();

                var playerSectionGrid = Assert.IsType<Grid>(expandedGrid.FindName("ExpandedPlayerSectionGrid"));
                var artFrameBorder = Assert.IsType<Border>(expandedGrid.FindName("ExpandedAlbumArtFrameBorder"));
                var artQuickDock = Assert.IsType<Border>(expandedGrid.FindName("ExpandedAlbumArtQuickActionDock"));
                var albumInfoPanel = Assert.IsType<StackPanel>(expandedGrid.FindName("ExpandedAlbumInfoPanel"));
                var playerPodCard = Assert.IsType<Border>(expandedGrid.FindName("ExpandedPlayerPodCard"));
                var playlistCardBorder = Assert.IsType<Border>(expandedGrid.FindName("ExpandedPlaylistCardBorder"));
                var emptyStatePanel = Assert.IsType<StackPanel>(expandedGrid.FindName("ExpandedPlaylistEmptyStatePanel"));
                var playbackListBox = Assert.IsType<ListBox>(expandedGrid.FindName("PlaybackListBox"));
                var leftColumn = expandedGrid.ColumnDefinitions[0];
                var rightColumn = expandedGrid.ColumnDefinitions[1];

                // Act 1: 狭幅（460px、スペクトラム展開時相当の総高 428px）へ切替
                bool currentIsNarrow = false;
                currentIsNarrow = MainWindow.ResolveRightPanelNarrowLayout(460.0, currentIsNarrow);
                MainWindow.ApplyRightPanelResponsiveLayout(expandedGrid, currentIsNarrow, isSpectrumVisible: true);
                expandedGrid.Width = 460.0;
                expandedGrid.Height = 428.0;
                expandedGrid.Measure(new Size(460, 428));
                expandedGrid.Arrange(new Rect(0, 0, 460, 428));
                expandedGrid.UpdateLayout();

                // Assert 1: 縦 1 列レイアウト（上段: サムネ＋情報＋操作、下段: フル幅 Playlist カード）
                Assert.True(currentIsNarrow);
                Assert.Equal(GridUnitType.Star, leftColumn.Width.GridUnitType);
                Assert.Equal(0.0, rightColumn.Width.Value, precision: 3);
                Assert.Equal(0, Grid.GetRow(albumInfoPanel));
                Assert.Equal(1, Grid.GetColumn(albumInfoPanel));
                Assert.Equal(1, Grid.GetRow(playerPodCard));
                Assert.Equal(0, Grid.GetColumn(playerPodCard));
                Assert.Equal(2, Grid.GetColumnSpan(playerPodCard));
                Assert.Equal(1, Grid.GetRow(playlistCardBorder));
                Assert.Equal(0, Grid.GetColumn(playlistCardBorder));
                Assert.Equal(80.0, artFrameBorder.MaxWidth, precision: 3);
                Assert.Equal(80.0, artFrameBorder.MaxHeight, precision: 3);
                Assert.Equal(80.0, artFrameBorder.ActualWidth, precision: 3);
                Assert.Equal(80.0, artFrameBorder.ActualHeight, precision: 3);
                Assert.Equal(Visibility.Collapsed, artQuickDock.Visibility);
                Assert.True(double.IsNaN(playerSectionGrid.Width));
                Assert.True(playlistCardBorder.ActualWidth >= 400.0, $"狭幅時に Playlist カード幅が不足しています: {playlistCardBorder.ActualWidth}");
                Assert.True(playlistCardBorder.ActualHeight >= 130.0, $"狭幅・スペクトラム展開時に Playlist カード高さが不足しています: {playlistCardBorder.ActualHeight}");
                Assert.True(emptyStatePanel.ActualHeight > 0 && emptyStatePanel.ActualHeight <= playlistCardBorder.ActualHeight);
                Assert.True(VirtualizingPanel.GetIsVirtualizing(playbackListBox));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(playbackListBox));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(playbackListBox));
                Assert.True(ScrollViewer.GetCanContentScroll(playbackListBox));

                // Act 2: ヒステリシス区間（570px）では狭幅状態を維持
                currentIsNarrow = MainWindow.ResolveRightPanelNarrowLayout(570.0, currentIsNarrow);

                // Assert 2
                Assert.True(currentIsNarrow);

                // Act 3: 通常幅（700px、スペクトラム表示）へ復帰
                currentIsNarrow = MainWindow.ResolveRightPanelNarrowLayout(700.0, currentIsNarrow);
                MainWindow.ApplyRightPanelResponsiveLayout(expandedGrid, currentIsNarrow, isSpectrumVisible: true);
                expandedGrid.Width = 700.0;
                expandedGrid.Height = 560.0;
                expandedGrid.Measure(new Size(700, 560));
                expandedGrid.Arrange(new Rect(0, 0, 700, 560));
                expandedGrid.UpdateLayout();

                // Assert 3: 従来の横 2 列レイアウトへ復帰
                Assert.False(currentIsNarrow);
                Assert.True(leftColumn.Width.IsAuto);
                Assert.Equal(GridUnitType.Star, rightColumn.Width.GridUnitType);
                Assert.Equal(1, Grid.GetRow(albumInfoPanel));
                Assert.Equal(0, Grid.GetColumn(albumInfoPanel));
                Assert.Equal(2, Grid.GetRow(playerPodCard));
                Assert.Equal(0, Grid.GetColumn(playerPodCard));
                Assert.Equal(1, Grid.GetColumnSpan(playerPodCard));
                Assert.Equal(0, Grid.GetRow(playlistCardBorder));
                Assert.Equal(1, Grid.GetColumn(playlistCardBorder));
                Assert.True(double.IsPositiveInfinity(artFrameBorder.MaxWidth));
                Assert.True(double.IsPositiveInfinity(artFrameBorder.MaxHeight));
                Assert.Equal(Visibility.Visible, artQuickDock.Visibility);
                Assert.Equal(340.0, playerSectionGrid.Width, precision: 3);

                // Act 4: スペクトラム非表示（isSpectrumVisible: false）で通常幅へ復帰
                MainWindow.ApplyRightPanelResponsiveLayout(expandedGrid, isNarrow: false, isSpectrumVisible: false);
                expandedGrid.UpdateLayout();

                // Assert 4: 左カラム幅が 380px へ設定されること
                Assert.Equal(380.0, playerSectionGrid.Width, precision: 3);

                // Assert 5: BindingError 0 件
                Assert.False(listener.HasErrors, $"BindingError が検出されました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    private sealed class ResponsiveRightPanelTestViewModel
    {
        public Track CurrentTrack { get; } = new(TrackId.New(), AudioPath.Create(@"C:\music\test.flac"), "Test Song", "Test Artist", "Test Album", TimeSpan.FromMinutes(3));

        public bool HasCurrentTrack => true;

        public bool IsPlaying => false;

        public bool IsPlaybackLoading => false;

        public bool IsAlbumViewMaximized => true;

        public bool IsShuffleEnabled { get; set; }

        public bool IsAlbumRepeat => false;

        public double Progress { get; set; } = 25.0;

        public string CurrentTimeDisplay => "00:45";

        public string TotalTimeDisplay => "03:00";

        public string PlaybackListName { get; set; } = "Test Album";

        public string PlaybackListSubtitle { get; set; } = "Test Artist";

        public int TotalPlaybackListCount => 0;

        public System.Collections.Generic.IReadOnlyList<object> PlaybackListTrackItems { get; } = Array.Empty<object>();

        public System.Windows.Media.ImageSource? NowPlayingImage => null;

        public ResponsiveTrackItemStub CurrentTrackItem { get; } = new();

        public ExpandedAlbumArtSpectrumStub SpectrumAnalyzer { get; } = new();

        public ExpandedAlbumArtPlaylistStub Playlist { get; } = new();

        public ICommand TogglePlayPauseCommand { get; } = new RelayCommand(_ => { });

        public ICommand PreviousCommand { get; } = new RelayCommand(_ => { });

        public ICommand NextCommand { get; } = new RelayCommand(_ => { });

        public ICommand ToggleRepeatCommand { get; } = new RelayCommand(_ => { });

        public ICommand TogglePlayQueuePanelCommand { get; } = new RelayCommand(_ => { });

        public ICommand ToggleFavoriteCommand { get; } = new RelayCommand(_ => { });

        public ICommand OpenRightExtensionTabCommand { get; } = new RelayCommand(_ => { });

        public ICommand OpenTrackDashboardCommand { get; } = new RelayCommand(_ => { });

        public ICommand OpenTrackTagsCommand { get; } = new RelayCommand(_ => { });

        public ICommand OpenLrcGeneratorCommand { get; } = new RelayCommand(_ => { });

        public ICommand ShowTrackPropertiesCommand { get; } = new RelayCommand(_ => { });

        public ICommand OpenFileLocationCommand { get; } = new RelayCommand(_ => { });

        public ICommand PlayTrackCommand { get; } = new RelayCommand(_ => { });
    }

    private sealed class ResponsiveTrackItemStub
    {
        public bool IsFavorite => false;

        public string QualityLabel => "Hi-Res";

        public string QualityInfo => "FLAC 96kHz/24bit";
    }
}
