using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="ShortcutInputBox"/> のメディアキー・単一キー・IME処理キーおよび WM_APPCOMMAND 入力割り当てを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class ShortcutInputBoxTests
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private static void RunInStaThread(Action action)
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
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

    /// <summary>
    /// 修飾キーなしの単一アルファベットキー（P）およびハードウェアメディアキー（MediaPlayPause）をエラーなく割り当てられることを検証します。
    /// </summary>
    [Fact]
    public void TryAssignShortcut_単一アルファベットキーとメディアキーを指定した場合_正しく割り当てられること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new ShortcutInputBox();

            // Act
            bool assignedSingle = sut.TryAssignShortcut(Key.P, ModifierKeys.None);
            var singleResult = sut.Shortcut;

            bool assignedMedia = sut.TryAssignShortcut(Key.MediaPlayPause, ModifierKeys.None);
            var mediaResult = sut.Shortcut;

            // Assert
            Assert.True(assignedSingle);
            Assert.NotNull(singleResult);
            Assert.Equal(ShortcutKeyHelper.FromWpfKey(Key.P), singleResult.Key);
            Assert.Equal(ShortcutModifiers.None, singleResult.Modifiers);

            Assert.True(assignedMedia);
            Assert.NotNull(mediaResult);
            Assert.Equal(ShortcutKeyHelper.FromWpfKey(Key.MediaPlayPause), mediaResult.Key);
            Assert.Equal(ShortcutModifiers.None, mediaResult.Modifiers);
        });
    }

    /// <summary>
    /// 修飾キー単体や IME モード切替キーを渡した場合、誤って割り当てられないことを検証します。
    /// </summary>
    [Theory]
    [InlineData(Key.LeftCtrl)]
    [InlineData(Key.ImeConvert)]
    [InlineData(Key.KanaMode)]
    [InlineData(Key.CapsLock)]
    public void TryAssignShortcut_無視対象キーを指定した場合_割り当てを拒否すること(Key ignoredKey)
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new ShortcutInputBox();

            // Act
            bool assigned = sut.TryAssignShortcut(ignoredKey, ModifierKeys.None);

            // Assert
            Assert.False(assigned);
            Assert.Null(sut.Shortcut);
        });
    }

    /// <summary>
    /// InputTextBox がフォーカスを持つ状態で WM_APPCOMMAND を受信した場合、対応するメディアキーが割り当てられることを検証します。
    /// </summary>
    [Fact]
    public void WndProc_フォーカス中にWM_APPCOMMANDを受信した場合_対応するメディアキーが割り当てられること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new ShortcutInputBox();
            var hostWindow = new Window
            {
                Content = sut,
                Width = 320,
                Height = 120,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -2000,
                Top = -2000,
                ShowInTaskbar = false
            };

            try
            {
                hostWindow.Show();
                hostWindow.Activate();

                var inputBox = Assert.IsType<TextBox>(sut.FindName("InputTextBox"));
                Keyboard.Focus(inputBox);

                IntPtr hwnd = new WindowInteropHelper(hostWindow).Handle;
                IntPtr lParam = new IntPtr(ShortcutKeyHelper.APPCOMMAND_MEDIA_PLAY_PAUSE << 16);

                // Act
                SendMessage(hwnd, ShortcutKeyHelper.WM_APPCOMMAND, hwnd, lParam);

                // Assert
                Assert.NotNull(sut.Shortcut);
                Assert.Equal(ShortcutKeyHelper.FromWpfKey(Key.MediaPlayPause), sut.Shortcut.Key);
                Assert.Equal(ShortcutModifiers.None, sut.Shortcut.Modifiers);
                Assert.Equal("MediaPlayPause (再生/一時停止)", inputBox.Text);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// WM_APPCOMMAND の直後に同一メディアキーの PreviewKeyDown が逆順で着信した場合でも、二重割り当てが発生せず 1 回のみ設定されることを検証します。
    /// </summary>
    [Fact]
    public void InputTextBox_PreviewKeyDown_WM_APPCOMMAND直後に同一メディアキーが着信した場合_二重処理を抑止すること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new ShortcutInputBox();
            var hostWindow = new Window
            {
                Content = sut,
                Width = 320,
                Height = 120,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -2000,
                Top = -2000,
                ShowInTaskbar = false
            };

            try
            {
                hostWindow.Show();
                hostWindow.Activate();

                var inputBox = Assert.IsType<TextBox>(sut.FindName("InputTextBox"));
                Keyboard.Focus(inputBox);

                IntPtr hwnd = new WindowInteropHelper(hostWindow).Handle;
                IntPtr lParam = new IntPtr(ShortcutKeyHelper.APPCOMMAND_MEDIA_PLAY_PAUSE << 16);
                var presentationSource = PresentationSource.FromVisual(hostWindow);
                Assert.NotNull(presentationSource);

                // Act (WM_APPCOMMAND → 直後に PreviewKeyDown の逆順着信)
                SendMessage(hwnd, ShortcutKeyHelper.WM_APPCOMMAND, hwnd, lParam);
                var firstAssignedInstance = sut.Shortcut;

                var keyArgs = new KeyEventArgs(Keyboard.PrimaryDevice, presentationSource!, 0, Key.MediaPlayPause)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                };
                inputBox.RaiseEvent(keyArgs);

                // Assert
                Assert.True(keyArgs.Handled);
                Assert.NotNull(firstAssignedInstance);
                Assert.Same(firstAssignedInstance, sut.Shortcut);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    private sealed class DuplicateShortcutContext
    {
        public ShortcutKeyConfig PlayPause { get; set; } = ShortcutKeyHelper.CreateConfig(Key.P, ModifierKeys.Control);
        public ShortcutKeyConfig NextTrack { get; set; } = ShortcutKeyHelper.CreateConfig(Key.N, ModifierKeys.Control);
    }

    /// <summary>
    /// アプリ内の他機能と重複するショートカットを入力した場合、MessageBox を出さずインライン警告が表示され、
    /// 有効な別キー入力で警告が自動クリアされることを検証します。
    /// </summary>
    [Fact]
    public void TryAssignShortcut_アプリ内重複キー入力時_インライン警告が表示され有効キー入力でクリアされること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var context = new DuplicateShortcutContext();
            var sut = new ShortcutInputBox
            {
                DataContext = context,
                Shortcut = context.NextTrack,
                ExternalShortcutInUseChecker = (_, _) => false
            };
            var warningTextBlock = Assert.IsType<TextBlock>(sut.FindName("WarningTextBlock"));

            // Act 1: PlayPause と重複する Ctrl+P を割り当て試行
            bool duplicateAssigned = sut.TryAssignShortcut(Key.P, ModifierKeys.Control);

            // Assert 1: 拒否されインライン警告が表示され、XAML バインディングが維持されること
            Assert.False(duplicateAssigned);
            Assert.True(sut.HasWarning);
            Assert.Contains("既に別の機能に割り当てられています", sut.WarningMessage);
            Assert.Equal(Visibility.Visible, warningTextBlock.Visibility);
            Assert.Equal(sut.WarningMessage, warningTextBlock.Text);
            Assert.NotNull(System.Windows.Data.BindingOperations.GetBinding(warningTextBlock, TextBlock.TextProperty));

            // Act 2: 重複しない Ctrl+K を割り当て
            bool validAssigned = sut.TryAssignShortcut(Key.K, ModifierKeys.Control);

            // Assert 2: 成功しインライン警告がクリアされること
            Assert.True(validAssigned);
            Assert.False(sut.HasWarning);
            Assert.Equal(string.Empty, sut.WarningMessage);
            Assert.Equal(Visibility.Collapsed, warningTextBlock.Visibility);
        });
    }

    /// <summary>
    /// 他アプリ・システムと競合するショートカットを入力した場合、MessageBox を出さずインライン警告が表示され、
    /// Delete キーによるクリア操作で警告が消えることを検証します。
    /// </summary>
    [Fact]
    public void TryAssignShortcut_他アプリ競合キー入力時_インライン警告が表示されクリア操作で消えること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new ShortcutInputBox
            {
                ExternalShortcutInUseChecker = (key, modifiers) => key == Key.F12 && modifiers == ModifierKeys.Control
            };
            var hostWindow = new Window
            {
                Content = sut,
                Width = 320,
                Height = 140,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -2000,
                Top = -2000,
                ShowInTaskbar = false
            };

            try
            {
                hostWindow.Show();
                var warningTextBlock = Assert.IsType<TextBlock>(sut.FindName("WarningTextBlock"));
                var inputBox = Assert.IsType<TextBox>(sut.FindName("InputTextBox"));
                var presentationSource = PresentationSource.FromVisual(hostWindow);
                Assert.NotNull(presentationSource);

                // Act 1: 他アプリ競合キーを割り当て試行
                bool assigned = sut.TryAssignShortcut(Key.F12, ModifierKeys.Control);

                // Assert 1: 拒否されインライン警告が表示されること
                Assert.False(assigned);
                Assert.True(sut.HasWarning);
                Assert.Contains("他のアプリまたはシステムで既に使われている", sut.WarningMessage);
                Assert.Equal(Visibility.Visible, warningTextBlock.Visibility);

                // Act 2: Delete キーでクリア
                var deleteArgs = new KeyEventArgs(Keyboard.PrimaryDevice, presentationSource!, 0, Key.Delete)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                };
                inputBox.RaiseEvent(deleteArgs);

                // Assert 2: 警告が非表示・空にクリアされること
                Assert.True(deleteArgs.Handled);
                Assert.False(sut.HasWarning);
                Assert.Equal(string.Empty, sut.WarningMessage);
                Assert.Equal(Visibility.Collapsed, warningTextBlock.Visibility);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// ダーク・ライト両テーマおよび CommonControlStyles 適用時、ShortcutInputBox の InputTextBox が
    /// 通常時は不透明 ControlBackgroundBrush、フォーカス取得時は ControlBackgroundHighlightBrush、
    /// フォーカス喪失時は ControlBackgroundBrush へ戻ることを検証します（Issue #751）。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void テーマ適用_ダークおよびライトテーマでStandardTextBoxStyle適用時_フォーカス遷移で背景ブラシがテーマトークンへ切り替わること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var sut = new ShortcutInputBox { Label = "再生 / 一時停止" };
            var focusSink = new Button { Content = "Other" };
            var panel = new StackPanel();
            panel.Children.Add(sut);
            panel.Children.Add(focusSink);

            var hostWindow = new Window
            {
                Content = panel,
                Width = 340,
                Height = 160,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -2000,
                Top = -2000,
                ShowInTaskbar = false
            };
            hostWindow.Resources.MergedDictionaries.Add(themeDict);
            hostWindow.Resources.MergedDictionaries.Add(commonStylesDict);

            try
            {
                hostWindow.Show();
                hostWindow.UpdateLayout();
                var inputBox = Assert.IsType<TextBox>(sut.FindName("InputTextBox"));

                // Assert 1: 初期状態は不透明 ControlBackgroundBrush と TextForegroundBrush
                Assert.Same(themeDict["ControlBackgroundBrush"], inputBox.Background);
                Assert.Same(themeDict["TextForegroundBrush"], inputBox.Foreground);

                // Act 2: キーボードフォーカス取得（ショートカット入力待ち）
                inputBox.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, inputBox)
                {
                    RoutedEvent = UIElement.GotKeyboardFocusEvent
                });
                hostWindow.UpdateLayout();

                // Assert 2: テーマ準拠の ControlBackgroundHighlightBrush へ切り替わること
                Assert.Same(themeDict["ControlBackgroundHighlightBrush"], inputBox.Background);
                Assert.Equal("キーを入力してください...", inputBox.Text);

                // Act 3: キーボードフォーカス喪失
                inputBox.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, inputBox, focusSink)
                {
                    RoutedEvent = UIElement.LostKeyboardFocusEvent
                });
                hostWindow.UpdateLayout();

                // Assert 3: 透明ではなく StandardTextBoxStyle の ControlBackgroundBrush へ戻ること
                Assert.Same(themeDict["ControlBackgroundBrush"], inputBox.Background);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }
}
