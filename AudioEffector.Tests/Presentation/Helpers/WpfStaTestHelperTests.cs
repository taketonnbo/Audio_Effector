using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AudioEffector.Presentation.Converters;
using Xunit;
using Xunit.Sdk;

namespace AudioEffector.Tests.Presentation.Helpers;

/// <summary>
/// <see cref="WpfStaTestHelper"/> の STA 実行・Application 初期化・DispatcherFrame 非同期待機・テーマ読み込み・コンバーターリソース復元を検証するテストクラス
/// </summary>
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
}
