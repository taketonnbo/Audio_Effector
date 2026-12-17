using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using AudioEffector.Presentation;
using AudioEffector.Presentation.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AudioEffector.Tests.Presentation.Services;

/// <summary>
/// <see cref="ToastService"/> の DI 登録・種別発行・最大同時表示件数制限・デバウンス・
/// 手動消去・自動消去・UI スレッドマーシャリング・Dispose 解放を検証するテストクラス
/// </summary>
public sealed class ToastServiceTests
{
    /// <summary>
    /// AddPresentationServices で IToastService が ToastService のシングルトンとして登録されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void DI登録_AddPresentationServices呼び出し時_IToastServiceがToastServiceシングルトンで解決されること()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddPresentationServices();
        using var provider = services.BuildServiceProvider();
        var sut1 = provider.GetService<IToastService>();
        var sut2 = provider.GetService<IToastService>();

        // Assert
        Assert.NotNull(sut1);
        Assert.IsType<ToastService>(sut1);
        Assert.Same(sut1, sut2);
    }

    /// <summary>
    /// ShowSuccess / ShowInfo / ShowWarning / ShowError を呼び出した場合、
    /// 対応する種別・メッセージ・ID・作成日時・表示時間を持つ通知が追加されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void 通知追加_全4種別を発行した場合_正しいToastTypeとプロパティで追加されること()
    {
        // Arrange
        var fixedTime = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        using var sut = new ToastService(
            dispatcherProvider: () => null,
            maxVisibleCount: 4,
            defaultDuration: TimeSpan.FromSeconds(10),
            debounceWindow: TimeSpan.Zero,
            fadeOutDuration: TimeSpan.Zero,
            clock: () => fixedTime);

        // Act
        Guid successId = sut.ShowSuccess("  プレイリストに追加しました  ");
        Guid infoId = sut.ShowInfo("キュー末尾に追加しました", TimeSpan.FromSeconds(5));
        Guid warningId = sut.ShowWarning("一部の曲をスキップしました");
        Guid errorId = sut.ShowError("読み込みに失敗しました");

        // Assert
        Assert.Equal(4, sut.Notifications.Count);
        Assert.Equal(successId, sut.Notifications[0].Id);
        Assert.Equal(ToastType.Success, sut.Notifications[0].Type);
        Assert.Equal("プレイリストに追加しました", sut.Notifications[0].Message);
        Assert.Equal(fixedTime, sut.Notifications[0].CreatedAt);
        Assert.Equal(TimeSpan.FromSeconds(10), sut.Notifications[0].Duration);

        Assert.Equal(infoId, sut.Notifications[1].Id);
        Assert.Equal(ToastType.Info, sut.Notifications[1].Type);
        Assert.Equal(TimeSpan.FromSeconds(5), sut.Notifications[1].Duration);

        Assert.Equal(warningId, sut.Notifications[2].Id);
        Assert.Equal(ToastType.Warning, sut.Notifications[2].Type);

        Assert.Equal(errorId, sut.Notifications[3].Id);
        Assert.Equal(ToastType.Error, sut.Notifications[3].Type);
    }

    /// <summary>
    /// 空文字または空白のみのメッセージを渡した場合、通知が追加されず Guid.Empty が返ることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void 通知追加_空または空白メッセージの場合_追加されずEmptyIdを返すこと(string message)
    {
        // Arrange
        using var sut = new ToastService(() => null, defaultDuration: TimeSpan.FromSeconds(10), fadeOutDuration: TimeSpan.Zero);

        // Act
        Guid id = sut.ShowInfo(message);

        // Assert
        Assert.Equal(Guid.Empty, id);
        Assert.Empty(sut.Notifications);
    }

    /// <summary>
    /// 最大同時表示件数（3 件）を超えて通知を追加した場合、最古の通知から押し出されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void 最大同時表示件数_上限3件を超えて追加した場合_最古の通知が押し出されること()
    {
        // Arrange
        using var sut = new ToastService(
            dispatcherProvider: () => null,
            maxVisibleCount: ToastService.DefaultMaxVisibleCount,
            defaultDuration: TimeSpan.FromSeconds(10),
            debounceWindow: TimeSpan.Zero,
            fadeOutDuration: TimeSpan.Zero);

        // Act
        _ = sut.ShowInfo("通知1");
        Guid id2 = sut.ShowInfo("通知2");
        Guid id3 = sut.ShowInfo("通知3");
        Guid id4 = sut.ShowSuccess("通知4");

        // Assert
        Assert.Equal(3, sut.Notifications.Count);
        Assert.Equal(new[] { id2, id3, id4 }, new[] { sut.Notifications[0].Id, sut.Notifications[1].Id, sut.Notifications[2].Id });
        Assert.Equal(new[] { "通知2", "通知3", "通知4" }, new[] { sut.Notifications[0].Message, sut.Notifications[1].Message, sut.Notifications[2].Message });
    }

    /// <summary>
    /// Dismiss および Clear により対象通知のみまたは全通知が安全に消去されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void 手動消去と全消去_DismissとClear実行時_対象のみまたは全件が安全に削除されること()
    {
        // Arrange
        using var sut = new ToastService(
            dispatcherProvider: () => null,
            defaultDuration: TimeSpan.FromSeconds(10),
            debounceWindow: TimeSpan.Zero,
            fadeOutDuration: TimeSpan.Zero);

        Guid id1 = sut.ShowInfo("通知A");
        Guid id2 = sut.ShowWarning("通知B");
        Guid id3 = sut.ShowError("通知C");

        // Act
        sut.Dismiss(Guid.NewGuid());
        sut.Dismiss(Guid.Empty);
        sut.Dismiss(id2);

        // Assert
        Assert.Equal(2, sut.Notifications.Count);
        Assert.Equal(new[] { id1, id3 }, new[] { sut.Notifications[0].Id, sut.Notifications[1].Id });

        // Act (Clear)
        sut.Clear();

        // Assert
        Assert.Empty(sut.Notifications);
    }

    /// <summary>
    /// 短時間連打デバウンス時間内に同一種別・同一メッセージを連続発行した場合は集約され、
    /// 別種別やデバウンス時間経過後は新規追加されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void 連打デバウンス_短時間の同一種別同一メッセージ連打時_既存通知へ集約され別種別や時間経過後は新規追加されること()
    {
        // Arrange
        DateTimeOffset currentTime = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        using var sut = new ToastService(
            dispatcherProvider: () => null,
            maxVisibleCount: 5,
            defaultDuration: TimeSpan.FromSeconds(10),
            debounceWindow: TimeSpan.FromMilliseconds(500),
            fadeOutDuration: TimeSpan.Zero,
            clock: () => currentTime);

        // Act
        Guid firstId = sut.ShowSuccess("お気に入りに追加しました");
        currentTime = currentTime.AddMilliseconds(200);
        Guid debouncedId = sut.ShowSuccess("お気に入りに追加しました");
        Guid differentTypeId = sut.ShowInfo("お気に入りに追加しました");
        currentTime = currentTime.AddMilliseconds(600);
        Guid afterWindowId = sut.ShowSuccess("お気に入りに追加しました");

        // Assert
        Assert.Equal(firstId, debouncedId);
        Assert.NotEqual(firstId, differentTypeId);
        Assert.NotEqual(firstId, afterWindowId);
        Assert.Equal(3, sut.Notifications.Count);
    }

    /// <summary>
    /// 指定された表示時間およびフェードアウト時間経過後に IsClosing を経由して自動消去されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task 自動消去_表示時間とフェードアウト経過時_IsClosing遷移後にコレクションから除去されること()
    {
        // Arrange
        using var sut = new ToastService(
            dispatcherProvider: () => null,
            defaultDuration: TimeSpan.FromMilliseconds(60),
            debounceWindow: TimeSpan.Zero,
            fadeOutDuration: TimeSpan.FromMilliseconds(40));

        // Act
        _ = sut.ShowSuccess("自動消去テスト");
        Assert.Single(sut.Notifications);
        ToastNotification notification = sut.Notifications[0];

        bool becameClosing = await WaitUntilAsync(() => notification.IsClosing, TimeSpan.FromSeconds(3));
        bool becameEmpty = await WaitUntilAsync(() => sut.Notifications.Count == 0, TimeSpan.FromSeconds(3));

        // Assert
        Assert.True(becameClosing);
        Assert.True(becameEmpty);
    }

    /// <summary>
    /// バックグラウンドスレッドから Show / Dismiss を呼び出した場合でも、
    /// UI スレッド（Dispatcher スレッド）へ安全にマーシャリングされて反映されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task スレッドマーシャリング_バックグラウンドスレッドから呼び出し時_UIスレッドへ安全に反映されること()
    {
        // Arrange
        var readyTcs = new TaskCompletionSource<(Dispatcher Dispatcher, int ThreadId)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var uiThread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            readyTcs.TrySetResult((dispatcher, Environment.CurrentManagedThreadId));
            Dispatcher.Run();
        });
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();

        var (uiDispatcher, uiThreadId) = await readyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            using var sut = new ToastService(
                dispatcherProvider: () => uiDispatcher,
                defaultDuration: TimeSpan.FromSeconds(10),
                debounceWindow: TimeSpan.Zero,
                fadeOutDuration: TimeSpan.Zero);

            int collectionChangedThreadId = -1;
            sut.Notifications.CollectionChanged += (_, _) =>
            {
                collectionChangedThreadId = Environment.CurrentManagedThreadId;
            };

            // Act
            Guid id = await Task.Run(() => sut.ShowInfo("バックグラウンド通知"));
            int countAfterShow = uiDispatcher.Invoke(() => sut.Notifications.Count);
            await Task.Run(() => sut.Dismiss(id));
            int countAfterDismiss = uiDispatcher.Invoke(() => sut.Notifications.Count);

            // Assert
            Assert.NotEqual(Guid.Empty, id);
            Assert.Equal(uiThreadId, collectionChangedThreadId);
            Assert.Equal(1, countAfterShow);
            Assert.Equal(0, countAfterDismiss);
        }
        finally
        {
            uiDispatcher.InvokeShutdown();
            uiThread.Join(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Dispose 呼び出し後は既存通知およびタイマーが解放され、
    /// 後続の Show 呼び出しや多重 Dispose でも例外なく安全に無視されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void Dispose解放_Dispose実行後_通知がクリアされ後続Showや多重Disposeでも例外が発生しないこと()
    {
        // Arrange
        var sut = new ToastService(
            dispatcherProvider: () => null,
            defaultDuration: TimeSpan.FromSeconds(10),
            debounceWindow: TimeSpan.Zero,
            fadeOutDuration: TimeSpan.Zero);
        _ = sut.ShowInfo("破棄前通知");

        // Act
        sut.Dispose();
        sut.Dispose();
        Guid afterDisposeId = sut.ShowSuccess("破棄後通知");

        // Assert
        Assert.Equal(Guid.Empty, afterDisposeId);
        Assert.Empty(sut.Notifications);
    }

    /// <summary>
    /// デバウンス延長後に古い世代の自動消去タイマーコールバックが遅延実行された場合でも、
    /// フェードアウトあり・なしの両経路で延長済み通知が誤消去されず、現行世代でのみ消去されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void デバウンス延長と遅延タイマー_古い世代のタイマーコールバックが遅延実行された場合_延長済み通知が誤消去されないこと(int fadeOutMs)
    {
        // Arrange
        DateTimeOffset currentTime = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        using var sut = new ToastService(
            dispatcherProvider: () => null,
            maxVisibleCount: 3,
            defaultDuration: TimeSpan.FromSeconds(30),
            debounceWindow: TimeSpan.FromMilliseconds(500),
            fadeOutDuration: TimeSpan.FromMilliseconds(fadeOutMs),
            clock: () => currentTime);

        Guid id = sut.ShowSuccess("保存しました");
        Assert.True(sut.TryGetTimerGeneration(id, out long oldGeneration));

        // デバウンス時間内に同一メッセージを再発行し、タイマーを新世代へ延長
        currentTime = currentTime.AddMilliseconds(200);
        Guid extendedId = sut.ShowSuccess("保存しました");
        Assert.Equal(id, extendedId);
        Assert.True(sut.TryGetTimerGeneration(id, out long newGeneration));
        Assert.True(newGeneration > oldGeneration);

        // Act 1: 旧世代タイマーの遅延コールバックが到着しても無視されること
        sut.OnAutoDismissTimerElapsed(id, oldGeneration);

        // Assert 1
        Assert.Single(sut.Notifications);
        Assert.False(sut.Notifications[0].IsClosing);

        // Act 2: 新世代タイマーのコールバックでは期待通り遷移（即時消去または IsClosing = true）すること
        sut.OnAutoDismissTimerElapsed(id, newGeneration);

        // Assert 2
        if (fadeOutMs == 0)
        {
            Assert.Empty(sut.Notifications);
        }
        else
        {
            Assert.Single(sut.Notifications);
            Assert.True(sut.Notifications[0].IsClosing);
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(15);
        }

        return condition();
    }
}
