using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using AudioEffector.Presentation.Converters;
using Xunit;
using Xunit.Sdk;

namespace AudioEffector.Tests.Presentation.Helpers;

/// <summary>
/// <see cref="WpfStaTestHelper"/> の STA 実行・Application 初期化・DispatcherFrame 非同期待機・テーマ読み込み・コンバーターリソース復元を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class WpfStaTestHelperTests
{
    /// <summary>
    /// RunInStaThread が STA アパートメント・DispatcherSynchronizationContext・Application.Current を準備して処理を実行し、終了時に Dispatcher をシャットダウンすることを検証します。
    /// </summary>
    [Fact]
    public void RunInStaThread_単独実行時_STAスレッドとApplicationが初期化され終了時にDispatcherがシャットダウンされること()
    {
        // Arrange
        ApartmentState? observedApartment = null;
        bool hasDispatcherSyncContext = false;
        bool hasApplicationCurrent = false;
        bool packUriResolved = false;
        Dispatcher? capturedDispatcher = null;

        // Act
        WpfStaTestHelper.RunInStaThread(() =>
        {
            observedApartment = Thread.CurrentThread.GetApartmentState();
            hasDispatcherSyncContext = SynchronizationContext.Current is DispatcherSynchronizationContext;
            hasApplicationCurrent = System.Windows.Application.Current != null;
            var packUri = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml", UriKind.Absolute);
            packUriResolved = packUri.Scheme == "pack";
            capturedDispatcher = Dispatcher.CurrentDispatcher;
        });

        // Assert
        Assert.Equal(ApartmentState.STA, observedApartment);
        Assert.True(hasDispatcherSyncContext);
        Assert.True(hasApplicationCurrent);
        Assert.True(packUriResolved);
        Assert.NotNull(capturedDispatcher);
        Assert.True(capturedDispatcher!.HasShutdownFinished);
    }

    /// <summary>
    /// RunInStaThread 内で発生した例外が型およびメッセージを保持したまま呼び出し元へ再送出されることを検証します。
    /// </summary>
    [Fact]
    public void RunInStaThread_処理内で例外発生時_元の例外型とメッセージが再送出されること()
    {
        // Arrange & Act
        var ex = Assert.Throws<InvalidOperationException>(() =>
            WpfStaTestHelper.RunInStaThread(() => throw new InvalidOperationException("STA テスト例外")));

        // Assert
        Assert.Equal("STA テスト例外", ex.Message);
    }

    /// <summary>
    /// RunInStaThreadAsync が STA アパートメント・DispatcherSynchronizationContext・Application.Current を準備して非同期処理を実行し、終了時に Dispatcher をシャットダウンすることを検証します。
    /// </summary>
    [Fact]
    public async Task RunInStaThreadAsync_非同期処理実行時_STAスレッドとApplicationが初期化され終了時にDispatcherがシャットダウンされること()
    {
        // Arrange
        ApartmentState? observedApartment = null;
        bool hasDispatcherSyncContext = false;
        bool hasApplicationCurrent = false;
        Dispatcher? capturedDispatcher = null;
        bool resumedOnStaThread = false;

        // Act
        await WpfStaTestHelper.RunInStaThreadAsync(async () =>
        {
            int staThreadId = Environment.CurrentManagedThreadId;
            observedApartment = Thread.CurrentThread.GetApartmentState();
            hasDispatcherSyncContext = SynchronizationContext.Current is DispatcherSynchronizationContext;
            hasApplicationCurrent = System.Windows.Application.Current != null;
            capturedDispatcher = Dispatcher.CurrentDispatcher;

            await Task.Yield();
            resumedOnStaThread = Environment.CurrentManagedThreadId == staThreadId;
        });

        // Assert
        Assert.Equal(ApartmentState.STA, observedApartment);
        Assert.True(hasDispatcherSyncContext);
        Assert.True(hasApplicationCurrent);
        Assert.True(resumedOnStaThread);
        Assert.NotNull(capturedDispatcher);
        Assert.True(capturedDispatcher!.HasShutdownFinished);
    }

    /// <summary>
    /// RunInStaThreadAsync 内で発生した例外が型およびメッセージを保持したまま呼び出し元へ再送出されることを検証します。
    /// </summary>
    [Fact]
    public async Task RunInStaThreadAsync_非同期処理内で例外発生時_元の例外型とメッセージが再送出されること()
    {
        // Arrange & Act
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await WpfStaTestHelper.RunInStaThreadAsync(async () =>
            {
                await Task.Yield();
                throw new InvalidOperationException("STA 非同期テスト例外");
            }));

        // Assert
        Assert.Equal("STA 非同期テスト例外", ex.Message);
    }

    /// <summary>
    /// WaitForTaskWithDispatcherPump が Dispatcher ポンプを回しながらバックグラウンドからの完了通知をデッドロックせず待機できることを検証します。
    /// </summary>
    [Fact]
    public void WaitForTaskWithDispatcherPump_UIスレッド経由の非同期タスク待機時_デッドロックせず完了まで待機できること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var dispatcher = Dispatcher.CurrentDispatcher;
            bool uiCallbackExecuted = false;
            var task = Task.Run(async () =>
            {
                await Task.Delay(20);
                await dispatcher.InvokeAsync(() => uiCallbackExecuted = true);
            });

            // Act
            WpfStaTestHelper.WaitForTaskWithDispatcherPump(task, TimeSpan.FromSeconds(5));

            // Assert
            Assert.True(task.IsCompletedSuccessfully);
            Assert.True(uiCallbackExecuted);
        });
    }

    /// <summary>
    /// WaitForTaskWithDispatcherPump が未完了タスクに対してタイムアウト時に指定メッセージ付きで失敗することを検証します。
    /// </summary>
    [Fact]
    public void WaitForTaskWithDispatcherPump_タイムアウト超過時_アサーション失敗となること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var tcs = new TaskCompletionSource();
            const string expectedMessage = "テスト用タイムアウトメッセージ";

            // Act
            var ex = Assert.Throws<TrueException>(() =>
                WpfStaTestHelper.WaitForTaskWithDispatcherPump(tcs.Task, TimeSpan.FromMilliseconds(40), expectedMessage));

            // Assert
            Assert.Contains(expectedMessage, ex.Message);
        });
    }

    /// <summary>
    /// CreateThemeDictionary が相対パスおよびファイル名のみの双方でダーク・ライト両テーマを読み込めることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void CreateThemeDictionary_相対パスおよびファイル名指定時_テーマ辞書が読み込まれること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange & Act
            var sut = WpfStaTestHelper.CreateThemeDictionary(themePath);

            // Assert
            Assert.NotNull(sut);
            Assert.True(sut.Contains("NeonCyanBrush"));
            Assert.True(sut.Contains("TextForegroundBrush"));
        });
    }

    /// <summary>
    /// EnsureAppConverterResources が共通コンバーターを Application.Current.Resources へ登録し、Dispose 時に元の状態へ復元することを検証します。
    /// </summary>
    [Fact]
    public void EnsureAppConverterResources_スコープ利用時_コンバーターが登録され破棄時に元の状態へ復元されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var appResources = System.Windows.Application.Current!.Resources;
            const string customMarker = "existing-marker";
            bool hadBoolToVisBefore = appResources.Contains("BoolToVis");
            object? prevBoolToVis = hadBoolToVisBefore ? appResources["BoolToVis"] : null;
            bool hadInvertBoolBefore = appResources.Contains("InvertBool");
            object? prevInvertBool = hadInvertBoolBefore ? appResources["InvertBool"] : null;

            appResources["BoolToVis"] = customMarker;
            appResources.Remove("InvertBool");

            try
            {
                // Act & Assert (スコープ内)
                using (var sut = WpfStaTestHelper.EnsureAppConverterResources())
                {
                    Assert.NotNull(sut);
                    Assert.IsType<BoolToVisConverter>(appResources["BoolToVis"]);
                    Assert.IsType<InvertBoolConverter>(appResources["InvertBool"]);
                    Assert.IsType<NullToVisConverter>(appResources["NullToVis"]);
                }

                // Assert (スコープ破棄後に復元されていること)
                Assert.Equal(customMarker, appResources["BoolToVis"]);
                Assert.False(appResources.Contains("InvertBool"));
            }
            finally
            {
                if (hadBoolToVisBefore)
                {
                    appResources["BoolToVis"] = prevBoolToVis;
                }
                else
                {
                    appResources.Remove("BoolToVis");
                }

                if (hadInvertBoolBefore)
                {
                    appResources["InvertBool"] = prevInvertBool;
                }
                else
                {
                    appResources.Remove("InvertBool");
                }
            }
        });
    }

    /// <summary>
    /// FlushDispatcher が現在の STA Dispatcher に積まれた BeginInvoke 処理をデッドロックせず指定優先度まで消化することを検証します。
    /// </summary>
    [Fact]
    public void FlushDispatcher_非同期BeginInvoke予約時_指定優先度までのキューが消化されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            bool executed = false;
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new Action(() => executed = true));

            // Act
            WpfStaTestHelper.FlushDispatcher(DispatcherPriority.Background);

            // Assert
            Assert.True(executed);
        });
    }

    /// <summary>
    /// FlushDispatcher に無効な DispatcherPriority を渡した場合に ArgumentOutOfRangeException を送出することを検証します。
    /// </summary>
    [Theory]
    [InlineData(DispatcherPriority.Invalid)]
    [InlineData(DispatcherPriority.Inactive)]
    public void FlushDispatcher_不正なDispatcherPriority指定時_ArgumentOutOfRangeExceptionを送出すること(DispatcherPriority priority)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentOutOfRangeException>(() => WpfStaTestHelper.FlushDispatcher(priority));
        });
    }

    /// <summary>
    /// WaitUntilWithDispatcherPump が Dispatcher ポンプを回しながらバックグラウンドからの条件成立を安全に待機できることを検証します。
    /// </summary>
    [Fact]
    public void WaitUntilWithDispatcherPump_バックグラウンド経由で条件成立時_タイムアウトせず待機完了すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var dispatcher = Dispatcher.CurrentDispatcher;
            bool conditionMet = false;
            _ = Task.Run(async () =>
            {
                await Task.Delay(25);
                await dispatcher.InvokeAsync(() => conditionMet = true);
            });

            // Act
            WpfStaTestHelper.WaitUntilWithDispatcherPump(() => conditionMet, TimeSpan.FromSeconds(5));

            // Assert
            Assert.True(conditionMet);
        });
    }

    /// <summary>
    /// WaitUntilWithDispatcherPump が条件未成立のままタイムアウトを超過した際に指定メッセージ付きでアサーション失敗することを検証します。
    /// </summary>
    [Fact]
    public void WaitUntilWithDispatcherPump_条件未成立でタイムアウト超過時_指定メッセージでアサーション失敗となること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            const string expectedMessage = "条件待機タイムアウトテスト";

            // Act
            var ex = Assert.Throws<TrueException>(() =>
                WpfStaTestHelper.WaitUntilWithDispatcherPump(() => false, TimeSpan.FromMilliseconds(40), expectedMessage));

            // Assert
            Assert.Contains(expectedMessage, ex.Message);
        });
    }

    /// <summary>
    /// WaitUntilWithDispatcherPump に null 条件または 0 以下のタイムアウトを渡した場合に適切な例外を送出することを検証します。
    /// </summary>
    [Fact]
    public void WaitUntilWithDispatcherPump_不正な引数指定時_適切な例外を送出すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() =>
                WpfStaTestHelper.WaitUntilWithDispatcherPump(null!, TimeSpan.FromSeconds(1)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                WpfStaTestHelper.WaitUntilWithDispatcherPump(() => true, TimeSpan.Zero));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                WpfStaTestHelper.WaitUntilWithDispatcherPump(() => true, TimeSpan.FromMilliseconds(-10)));
        });
    }

    /// <summary>
    /// InvokeCommandAndFlush が実行可能なコマンドを実行し、ディスパッチ予約された後続処理まで消化したうえで true を返すことを検証します。
    /// </summary>
    [Fact]
    public void InvokeCommandAndFlush_実行可能なコマンド指定時_実行されディスパッチ反映後にTrueを返すこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            object? receivedParameter = null;
            bool dispatched = false;
            var sut = new StubCommand(
                canExecute: _ => true,
                execute: param =>
                {
                    receivedParameter = param;
                    _ = Dispatcher.CurrentDispatcher.BeginInvoke(
                        DispatcherPriority.Background,
                        new Action(() => dispatched = true));
                });

            // Act
            bool invoked = WpfStaTestHelper.InvokeCommandAndFlush(sut, "payload");

            // Assert
            Assert.True(invoked);
            Assert.Equal("payload", receivedParameter);
            Assert.True(dispatched);
        });
    }

    /// <summary>
    /// InvokeCommandAndFlush が null コマンドまたは CanExecute が false のコマンドに対して未実行として false を返すことを検証します。
    /// </summary>
    [Fact]
    public void InvokeCommandAndFlush_コマンドがnullまたは実行不可時_実行されずFalseを返すこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            bool executed = false;
            var disabledCommand = new StubCommand(
                canExecute: _ => false,
                execute: _ => executed = true);

            // Act
            bool nullResult = WpfStaTestHelper.InvokeCommandAndFlush(null);
            bool disabledResult = WpfStaTestHelper.InvokeCommandAndFlush(disabledCommand, "ignored");

            // Assert
            Assert.False(nullResult);
            Assert.False(disabledResult);
            Assert.False(executed);
        });
    }

    /// <summary>
    /// InvokeControlCommandAndFlush が Button と ToggleButton のコマンド実行・ディスパッチ反映・任意の IsChecked 切替・無効時ガードを正しく処理することを検証します。
    /// </summary>
    [Fact]
    public void InvokeControlCommandAndFlush_ButtonとToggleButton指定時_コマンド実行と任意IsChecked切替およびディスパッチ反映が行われること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            object? buttonParam = null;
            bool buttonDispatched = false;
            var button = new Button
            {
                CommandParameter = "btn-arg",
                Command = new StubCommand(
                    canExecute: _ => true,
                    execute: param =>
                    {
                        buttonParam = param;
                        _ = Dispatcher.CurrentDispatcher.BeginInvoke(
                            DispatcherPriority.Background,
                            new Action(() => buttonDispatched = true));
                    })
            };

            bool? observedCheckedWithoutToggle = null;
            bool? observedCheckedWithToggle = null;
            var toggleButton = new ToggleButton
            {
                IsChecked = false
            };
            toggleButton.Command = new StubCommand(
                canExecute: _ => true,
                execute: param =>
                {
                    if (Equals(param, "no-toggle"))
                    {
                        observedCheckedWithoutToggle = toggleButton.IsChecked;
                    }
                    else
                    {
                        observedCheckedWithToggle = toggleButton.IsChecked;
                    }
                });

            var disabledButton = new Button
            {
                IsEnabled = false,
                Command = new StubCommand(_ => true, _ => throw new InvalidOperationException("非活性ボタンは実行されないこと"))
            };

            // Act
            bool buttonResult = WpfStaTestHelper.InvokeControlCommandAndFlush(button);

            toggleButton.CommandParameter = "no-toggle";
            bool toggleDefaultResult = WpfStaTestHelper.InvokeControlCommandAndFlush(toggleButton);

            toggleButton.CommandParameter = "with-toggle";
            bool toggleFlippedResult = WpfStaTestHelper.InvokeControlCommandAndFlush(toggleButton, toggleCheckedState: true);

            bool disabledResult = WpfStaTestHelper.InvokeControlCommandAndFlush(disabledButton);

            // Assert
            Assert.True(buttonResult);
            Assert.Equal("btn-arg", buttonParam);
            Assert.True(buttonDispatched);

            Assert.True(toggleDefaultResult);
            Assert.Equal(false, observedCheckedWithoutToggle);

            Assert.True(toggleFlippedResult);
            Assert.Equal(true, observedCheckedWithToggle);
            Assert.True(toggleButton.IsChecked);

            Assert.False(disabledResult);
            Assert.Throws<ArgumentNullException>(() => WpfStaTestHelper.InvokeControlCommandAndFlush(null!));
        });
    }

    /// <summary>
    /// InvokeMenuItemCommandAndFlush が MenuItem のコマンド実行・ディスパッチ反映・チェック状態切替・無効時ガードを正しく処理することを検証します。
    /// </summary>
    [Fact]
    public void InvokeMenuItemCommandAndFlush_MenuItem指定時_コマンド実行とチェック切替および無効時のガードが機能すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            object? receivedParam = null;
            bool dispatched = false;
            bool observedChecked = false;
            var menuItem = new MenuItem
            {
                IsCheckable = true,
                IsChecked = false,
                CommandParameter = "menu-arg"
            };
            menuItem.Command = new StubCommand(
                canExecute: _ => true,
                execute: param =>
                {
                    receivedParam = param;
                    observedChecked = menuItem.IsChecked;
                    _ = Dispatcher.CurrentDispatcher.BeginInvoke(
                        DispatcherPriority.Background,
                        new Action(() => dispatched = true));
                });

            var disabledMenuItem = new MenuItem
            {
                IsEnabled = false,
                Command = new StubCommand(_ => true, _ => throw new InvalidOperationException("非活性 MenuItem は実行されないこと"))
            };

            var noCommandMenuItem = new MenuItem();

            // Act
            bool invoked = WpfStaTestHelper.InvokeMenuItemCommandAndFlush(menuItem, toggleCheckedState: true);
            bool disabledResult = WpfStaTestHelper.InvokeMenuItemCommandAndFlush(disabledMenuItem);
            bool noCommandResult = WpfStaTestHelper.InvokeMenuItemCommandAndFlush(noCommandMenuItem);

            // Assert
            Assert.True(invoked);
            Assert.Equal("menu-arg", receivedParam);
            Assert.True(observedChecked);
            Assert.True(menuItem.IsChecked);
            Assert.True(dispatched);
            Assert.False(disabledResult);
            Assert.False(noCommandResult);
            Assert.Throws<ArgumentNullException>(() => WpfStaTestHelper.InvokeMenuItemCommandAndFlush(null!));
        });
    }

    private sealed class StubCommand : ICommand
    {
        private readonly Func<object?, bool> _canExecute;
        private readonly Action<object?> _execute;

        public StubCommand(Func<object?, bool> canExecute, Action<object?> execute)
        {
            _canExecute = canExecute;
            _execute = execute;
        }

        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => _canExecute(parameter);

        public void Execute(object? parameter) => _execute(parameter);
    }
}
