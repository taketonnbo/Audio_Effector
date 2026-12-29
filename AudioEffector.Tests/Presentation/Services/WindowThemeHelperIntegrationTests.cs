using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Services;

/// <summary>
/// <see cref="WindowThemeHelper"/> と実 WPF <see cref="Window"/> のライフサイクル連動
/// （HWND 初期化・テーマ変更追従・<see cref="Window.Closed"/> 時購読解除・全対象ダイアログへの適用網羅）を検証する結合テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class WindowThemeHelperIntegrationTests
{
    private static readonly IntPtr FakeHwnd = new(0xABCDEF);

    /// <summary>
    /// ウィンドウが開かれた状態でのテーマ変更（Dark ⇔ Light ⇔ System）に即時追従し、
    /// Closed 時にテーマ変更イベント購読が確実に解除されることを検証します。
    /// </summary>
    [Fact]
    public void Attach_テーマ変更とクローズ時_即時追従しClosed後に購読解除されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            EventHandler<ThemeType>? themeChanged = null;
            int subscribeCount = 0;
            int unsubscribeCount = 0;
            var appliedValues = new List<(int Attribute, int Value)>();
            ThemeType currentTheme = ThemeType.Dark;

            var window = new Window();
            using var sut = WindowThemeHelper.Attach(
                window,
                () => currentTheme,
                handler =>
                {
                    subscribeCount++;
                    themeChanged += handler;
                },
                handler =>
                {
                    unsubscribeCount++;
                    themeChanged -= handler;
                },
                _ => FakeHwnd,
                (_, attribute, value) =>
                {
                    appliedValues.Add((attribute, value));
                    return 0;
                },
                theme => theme == ThemeType.System ? ThemeType.Light : theme);

            // Act: Dark -> Light -> System (OS=Light) -> Dark -> Close -> Light (解除後)
            currentTheme = ThemeType.Light;
            themeChanged?.Invoke(null, ThemeType.Light);

            currentTheme = ThemeType.System;
            themeChanged?.Invoke(null, ThemeType.System);

            currentTheme = ThemeType.Dark;
            themeChanged?.Invoke(null, ThemeType.Dark);

            window.Close();

            themeChanged?.Invoke(null, ThemeType.Light);

            // Assert
            Assert.Equal(1, subscribeCount);
            Assert.Equal(1, unsubscribeCount);
            Assert.Null(themeChanged);
            Assert.Equal(
                new[]
                {
                    (WindowThemeHelper.DwmwaUseImmersiveDarkMode, 1), // 初期 Dark (HWND 既存)
                    (WindowThemeHelper.DwmwaUseImmersiveDarkMode, 0), // Light
                    (WindowThemeHelper.DwmwaUseImmersiveDarkMode, 0), // System -> Light
                    (WindowThemeHelper.DwmwaUseImmersiveDarkMode, 1)  // Dark
                },
                appliedValues);
        });
    }

    /// <summary>
    /// HWND 未生成状態で Attach した場合は適用を保留し、SourceInitialized 発生後およびテーマ変更時に
    /// DWM ダークモードが適用されることを検証します。
    /// </summary>
    [Fact]
    public void Attach_HWND未生成時にAttachした場合_SourceInitializedまでは保留され生成後に適用されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            EventHandler<ThemeType>? themeChanged = null;
            var appliedValues = new List<int>();
            var window = new Window
            {
                ShowInTaskbar = false,
                Width = 100,
                Height = 100,
                Left = -10000,
                Top = -10000,
                Visibility = Visibility.Hidden
            };

            using var sut = WindowThemeHelper.Attach(
                window,
                () => ThemeType.Dark,
                handler => themeChanged += handler,
                handler => themeChanged -= handler,
                w => new System.Windows.Interop.WindowInteropHelper(w).Handle,
                (_, _, value) =>
                {
                    appliedValues.Add(value);
                    return 0;
                },
                theme => theme);

            // Assert (HWND 未生成中は未適用)
            Assert.Empty(appliedValues);

            // Act: SourceInitialized を発火させる HWND 生成
            var helper = new System.Windows.Interop.WindowInteropHelper(window);
            IntPtr currentHwnd = helper.EnsureHandle();
            themeChanged?.Invoke(null, ThemeType.Light);
            window.Close();

            // Assert
            Assert.NotEqual(IntPtr.Zero, currentHwnd);
            Assert.Equal(new[] { 1, 0 }, appliedValues);
            Assert.Null(themeChanged);
        });
    }

    /// <summary>
    /// 同一 Window に対して EnableTitleBarThemeCore を複数回呼び出しても重複購読されずべき等に動作し、
    /// Closed 後に購読が解除されることを検証します。
    /// </summary>
    [Fact]
    public void EnableTitleBarThemeCore_同一ウィンドウへ複数回呼び出した場合_重複購読せずべき等に動作すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            EventHandler<ThemeType>? themeChanged = null;
            int subscribeCount = 0;
            int unsubscribeCount = 0;
            var window = new Window();

            // Act
            bool firstResult = WindowThemeHelper.EnableTitleBarThemeCore(
                window,
                () => ThemeType.Dark,
                handler =>
                {
                    subscribeCount++;
                    themeChanged += handler;
                },
                handler =>
                {
                    unsubscribeCount++;
                    themeChanged -= handler;
                },
                static _ => IntPtr.Zero,
                static (_, _, _) => 0,
                static theme => theme);

            bool secondResult = WindowThemeHelper.EnableTitleBarThemeCore(
                window,
                () => ThemeType.Dark,
                handler =>
                {
                    subscribeCount++;
                    themeChanged += handler;
                },
                handler =>
                {
                    unsubscribeCount++;
                    themeChanged -= handler;
                },
                static _ => IntPtr.Zero,
                static (_, _, _) => 0,
                static theme => theme);

            bool isNonCapturing = WindowThemeHelper.IsSubscriptionOnDisposedNonCapturing(window);
            window.Close();

            // Assert
            Assert.True(firstResult);
            Assert.False(secondResult);
            Assert.True(isNonCapturing);
            Assert.Equal(1, subscribeCount);
            Assert.Equal(1, unsubscribeCount);
            Assert.Null(themeChanged);
        });
    }

    /// <summary>
    /// 参照対象ウィンドウが既に回収された状態（WeakReference ターゲット喪失）でテーマ変更通知が届いた場合、
    /// 次回通知時に自動的に購読解除（Detach）され、onDisposed は呼び出されないことを検証します。
    /// </summary>
    [Fact]
    public void AttachForCollectedWindowTesting_ターゲット喪失後の通知時_自動Detachされ一度だけ購読解除されること()
    {
        // Arrange
        EventHandler<ThemeType>? themeChanged = null;
        int subscribeCount = 0;
        int unsubscribeCount = 0;
        int onDisposedCallCount = 0;

        WindowThemeHelper.AttachForCollectedWindowTesting(
            handler =>
            {
                subscribeCount++;
                themeChanged += handler;
            },
            handler =>
            {
                unsubscribeCount++;
                themeChanged -= handler;
            },
            _ => onDisposedCallCount++);

        EventHandler<ThemeType>? capturedHandler = themeChanged;

        // Act: 1 回目で自動 Detach、2 回目の再通知でも二重解除されないこと
        capturedHandler?.Invoke(null, ThemeType.Light);
        capturedHandler?.Invoke(null, ThemeType.Dark);

        // Assert
        Assert.Equal(1, subscribeCount);
        Assert.Equal(1, unsubscribeCount);
        Assert.Equal(0, onDisposedCallCount);
        Assert.Null(themeChanged);
    }

    /// <summary>
    /// カスタムタイトルバー採用ウィンドウ（MainWindow / MiniPlayerWindow）を除くすべての Window 継承サブダイアログが
    /// コンストラクタで WindowThemeHelper.EnableTitleBarTheme(this) を呼び出していることを検証します。
    /// </summary>
    [Fact]
    public void 全サブダイアログ_カスタムタイトルバー以外_EnableTitleBarThemeが呼び出されていること()
    {
        // Arrange
        string rootDir = FindWorkspaceRoot();
        string viewsDir = Path.Combine(rootDir, "AudioEffector", "Presentation", "Views");
        var excludedWindows = new HashSet<string>(StringComparer.Ordinal)
        {
            "MainWindow.xaml.cs",
            "MiniPlayerWindow.xaml.cs"
        };

        var windowCodeBehindFiles = Directory.GetFiles(viewsDir, "*.xaml.cs")
            .Where(path =>
            {
                string content = File.ReadAllText(path);
                return Regex.IsMatch(content, @"public\s+partial\s+class\s+\w+\s*:\s*(System\.Windows\.)?Window\b");
            })
            .ToList();

        // Act
        var targetFiles = windowCodeBehindFiles
            .Where(path => !excludedWindows.Contains(Path.GetFileName(path)))
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToList();

        var missingFiles = targetFiles
            .Where(path => !File.ReadAllText(path).Contains("WindowThemeHelper.EnableTitleBarTheme(this)", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        // Assert (AboutDialog / ShortcutListDialog 追加により 12 → 14 件)
        Assert.Equal(14, targetFiles.Count);
        Assert.True(
            missingFiles.Count == 0,
            $"WindowThemeHelper.EnableTitleBarTheme(this) 未適用のサブダイアログ: {string.Join(", ", missingFiles)}");
    }

    private static string FindWorkspaceRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AudioEffector.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("ソリューションルート (AudioEffector.sln) が見つかりませんでした。");
    }
}
