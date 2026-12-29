using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AudioEffector.Presentation;
using AudioEffector.Presentation.Services;
using AudioEffector.Tests.Presentation.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AudioEffector.Tests.Presentation.Services;

/// <summary>
/// <see cref="DialogService"/> の DI 登録・UI スレッドマーシャリング・フォールバック・オーナー解決・
/// 同期／非同期 API 動作を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class DialogServiceTests
{
    /// <summary>
    /// AddPresentationServices で IDialogService が DialogService のシングルトンとして登録されることを検証します。
    /// </summary>
    [Fact]
    public void DI登録_AddPresentationServices呼び出し時_IDialogServiceがDialogServiceシングルトンで解決されること()
    {
        // Arrange
        var services = new ServiceCollection();

        // Act
        services.AddPresentationServices();
        using var provider = services.BuildServiceProvider();
        var sut1 = provider.GetService<IDialogService>();
        var sut2 = provider.GetService<IDialogService>();

        // Assert
        Assert.NotNull(sut1);
        Assert.IsType<DialogService>(sut1);
        Assert.Same(sut1, sut2);
    }

    /// <summary>
    /// 同一 UI スレッドから ShowMessage / ShowConfirmation / ShowError を呼び出した場合、
    /// 同一スレッドで実行され、各パラメータと戻り値変換が正しく処理されることを検証します。
    /// </summary>
    [Fact]
    public void 同期表示_同一UIスレッドから呼び出した場合_引数転送と戻り値変換が正しく行われること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            int uiThreadId = Environment.CurrentManagedThreadId;
            int executedThreadId = -1;
            DialogService.DialogRequest? lastRequest = null;
            DialogResultType nextResult = DialogResultType.Yes;

            var dispatcher = Dispatcher.CurrentDispatcher;
            var sut = new DialogService(
                () => dispatcher,
                req =>
                {
                    executedThreadId = Environment.CurrentManagedThreadId;
                    lastRequest = req;
                    return nextResult;
                });

            // Act
            bool confirmed = sut.ShowConfirmation("削除しますか？", "確認", DialogIcon.Warning, DialogButtons.YesNo, isDestructive: true);
            nextResult = DialogResultType.No;
            bool rejected = sut.ShowConfirmation("削除しますか？", "確認");
            nextResult = DialogResultType.Ok;
            sut.ShowError("失敗しました", "エラータイトル", "StackTrace...");

            // Assert
            Assert.Equal(uiThreadId, executedThreadId);
            Assert.True(confirmed);
            Assert.False(rejected);
            Assert.NotNull(lastRequest);
            Assert.Equal("失敗しました", lastRequest!.Message);
            Assert.Equal("エラータイトル", lastRequest.Title);
            Assert.Equal(DialogButtons.Ok, lastRequest.Buttons);
            Assert.Equal(DialogIcon.Error, lastRequest.Icon);
            Assert.Equal("StackTrace...", lastRequest.Details);
            Assert.False(lastRequest.IsDestructive);
        });
    }

    /// <summary>
    /// バックグラウンドスレッドから同期および非同期メソッドを呼び出した場合、
    /// 例外を発生させず UI スレッド（Dispatcher スレッド）へマーシャリングされて実行されることを検証します。
    /// </summary>
    [Fact]
    public async Task スレッドマーシャリング_バックグラウンドスレッドから同期および非同期呼び出し時_UIスレッドで安全に実行されること()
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
            int syncExecutedThreadId = -1;
            int asyncExecutedThreadId = -1;
            int callIndex = 0;

            var sut = new DialogService(
                () => uiDispatcher,
                req =>
                {
                    int current = Environment.CurrentManagedThreadId;
                    if (Interlocked.Increment(ref callIndex) == 1)
                    {
                        syncExecutedThreadId = current;
                        return DialogResultType.Ok;
                    }

                    asyncExecutedThreadId = current;
                    return DialogResultType.Yes;
                });

            // Act
            DialogResultType syncResult = await Task.Run(() => sut.ShowMessage("同期通知", "タイトル", DialogButtons.Ok, DialogIcon.Info));
            bool asyncConfirmed = await Task.Run(() => sut.ShowConfirmationAsync("非同期確認", "タイトル", DialogIcon.Question, DialogButtons.YesNo, isDestructive: true));

            // Assert
            Assert.Equal(DialogResultType.Ok, syncResult);
            Assert.True(asyncConfirmed);
            Assert.Equal(uiThreadId, syncExecutedThreadId);
            Assert.Equal(uiThreadId, asyncExecutedThreadId);
        }
        finally
        {
            uiDispatcher.InvokeShutdown();
            uiThread.Join(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Dispatcher が null（ヘッドレス環境）の場合、例外を発生させずボタン構成に応じた安全側フォールバック結果を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(DialogButtons.Ok, DialogResultType.Ok)]
    [InlineData(DialogButtons.YesNo, DialogResultType.No)]
    [InlineData(DialogButtons.OkCancel, DialogResultType.Cancel)]
    public async Task フォールバック_Dispatcherがnullの場合_例外なく安全側結果を返すこと(DialogButtons buttons, DialogResultType expected)
    {
        // Arrange
        bool presenterCalled = false;
        var sut = new DialogService(
            () => null,
            _ =>
            {
                presenterCalled = true;
                return DialogResultType.Yes;
            });

        // Act
        DialogResultType syncResult = sut.ShowMessage("メッセージ", "タイトル", buttons);
        DialogResultType asyncResult = await sut.ShowMessageAsync("メッセージ", "タイトル", buttons);

        // Assert
        Assert.False(presenterCalled);
        Assert.Equal(expected, syncResult);
        Assert.Equal(expected, asyncResult);
    }

    /// <summary>
    /// Dispatcher がシャットダウン済みの場合、例外を発生させず安全側フォールバック結果を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task フォールバック_Dispatcherがシャットダウン済みの場合_例外なく安全側結果を返すこと()
    {
        // Arrange
        Dispatcher? shutdownDispatcher = null;
        var thread = new Thread(() =>
        {
            shutdownDispatcher = Dispatcher.CurrentDispatcher;
            shutdownDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.NotNull(shutdownDispatcher);
        var sut = new DialogService(() => shutdownDispatcher, _ => DialogResultType.Yes);

        // Act
        bool syncConfirm = sut.ShowConfirmation("削除しますか？", "確認");
        bool asyncConfirm = await sut.ShowConfirmationAsync("削除しますか？", "確認");

        // Assert
        Assert.False(syncConfirm);
        Assert.False(asyncConfirm);
    }

    /// <summary>
    /// オーナーウィンドウの有無に応じて WindowStartupLocation と ShowInTaskbar が適切に設定されることを検証します。
    /// </summary>
    [Fact]
    public void ダイアログ構成_オーナー有無に応じたStartupLocationとShowInTaskbarが設定されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var request = new DialogService.DialogRequest("本文", "タイトル", DialogButtons.Ok, DialogIcon.Info, null, false);
            var ownerWindow = new Window
            {
                Width = 200,
                Height = 150,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None
            };

            try
            {
                ownerWindow.Show();

                // Act
                var withOwner = DialogService.CreateConfiguredDialog(request, ownerWindow);
                var withoutOwner = DialogService.CreateConfiguredDialog(request, owner: null);

                // Assert
                Assert.Same(ownerWindow, withOwner.Owner);
                Assert.Equal(WindowStartupLocation.CenterOwner, withOwner.WindowStartupLocation);
                Assert.False(withOwner.ShowInTaskbar);

                Assert.Null(withoutOwner.Owner);
                Assert.Equal(WindowStartupLocation.CenterScreen, withoutOwner.WindowStartupLocation);
                Assert.True(withoutOwner.ShowInTaskbar);
            }
            finally
            {
                ownerWindow.Close();
            }
        });
    }

    /// <summary>
    /// 未表示ウィンドウなど Owner 設定時に InvalidOperationException が発生するオーナーが渡された場合でも、
    /// 例外を送出せず CenterScreen かつ ShowInTaskbar=true へ安全フォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void ダイアログ構成_未表示ウィンドウをOwner指定時_例外なくCenterScreenへフォールバックすること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var request = new DialogService.DialogRequest("本文", "タイトル", DialogButtons.Ok, DialogIcon.Warning, null, false);
            var unshownOwner = new Window
            {
                Width = 200,
                Height = 150
            };

            // Act
            var sut = DialogService.CreateConfiguredDialog(request, unshownOwner);

            // Assert
            Assert.Null(sut.Owner);
            Assert.Equal(WindowStartupLocation.CenterScreen, sut.WindowStartupLocation);
            Assert.True(sut.ShowInTaskbar);
        });
    }

    /// <summary>
    /// ResolveOwnerWindowFromCandidates が「アクティブ可視ウィンドウ優先 → 可視 MainWindow フォールバック →
    /// その他の可視ウィンドウフォールバック → 全非可視時 null」の優先順位でオーナーを選定することを検証します。
    /// </summary>
    [Fact]
    public void オーナー解決_複数ウィンドウ候補存在時_アクティブ優先およびMainWindowフォールバック順で選定されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var mainWindow = CreateOffscreenWindow();
            var secondaryWindow = CreateOffscreenWindow();
            var hiddenWindow = new Window { Width = 100, Height = 100 };

            try
            {
                mainWindow.Show();
                secondaryWindow.Show();

                // Act
                // 1) 非アクティブ想定（ShowActivated=false）の可視ウィンドウ群では MainWindow が優先される
                Window? resolvedMain = DialogService.ResolveOwnerWindowFromCandidates(
                    new[] { hiddenWindow, secondaryWindow, mainWindow },
                    mainWindow);

                // 2) MainWindow が非可視の場合は、その他の可視ウィンドウへフォールバックする
                Window? resolvedFallback = DialogService.ResolveOwnerWindowFromCandidates(
                    new[] { hiddenWindow, secondaryWindow },
                    hiddenWindow);

                // 3) すべての候補が非可視の場合は null を返す
                Window? resolvedNone = DialogService.ResolveOwnerWindowFromCandidates(
                    new[] { hiddenWindow },
                    hiddenWindow);

                // 4) いずれかがアクティブな場合はアクティブな可視ウィンドウが最優先される
                _ = secondaryWindow.Activate();
                Window? resolvedWhenActivated = DialogService.ResolveOwnerWindowFromCandidates(
                    new[] { mainWindow, secondaryWindow },
                    mainWindow);

                // Assert
                Assert.Same(mainWindow, resolvedMain);
                Assert.Same(secondaryWindow, resolvedFallback);
                Assert.Null(resolvedNone);
                Assert.Same(secondaryWindow.IsActive ? secondaryWindow : mainWindow, resolvedWhenActivated);
            }
            finally
            {
                secondaryWindow.Close();
                mainWindow.Close();
            }
        });
    }

    private static Window CreateOffscreenWindow()
    {
        return new Window
        {
            Width = 160,
            Height = 120,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None
        };
    }

    /// <summary>
    /// ShowInput および ShowInputAsync がバックグラウンドスレッドから呼ばれた場合も UI スレッドで実行され、
    /// 引数転送・確定文字列返却・キャンセル時 null 返却が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task 文字入力ダイアログ_バックグラウンドスレッドから同期および非同期呼び出し時_UIスレッド実行と結果返却が動作すること()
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
            int syncExecutedThreadId = -1;
            int asyncExecutedThreadId = -1;
            DialogService.InputDialogRequest? capturedSyncRequest = null;
            int callIndex = 0;

            var sut = new DialogService(
                () => uiDispatcher,
                _ => DialogResultType.Ok,
                req =>
                {
                    int current = Environment.CurrentManagedThreadId;
                    if (Interlocked.Increment(ref callIndex) == 1)
                    {
                        syncExecutedThreadId = current;
                        capturedSyncRequest = req;
                        return "確定テキスト";
                    }

                    asyncExecutedThreadId = current;
                    return null;
                });

            Func<string, string?> validator = v => string.IsNullOrWhiteSpace(v) ? "必須" : null;

            // Act
            string? syncResult = await Task.Run(() => sut.ShowInput("名前を入力:", "新規作成", "既定値", 40, validator));
            string? asyncResult = await Task.Run(() => sut.ShowInputAsync("キャンセル確認:", "入力"));

            // Assert
            Assert.Equal("確定テキスト", syncResult);
            Assert.Null(asyncResult);
            Assert.Equal(uiThreadId, syncExecutedThreadId);
            Assert.Equal(uiThreadId, asyncExecutedThreadId);
            Assert.NotNull(capturedSyncRequest);
            Assert.Equal("名前を入力:", capturedSyncRequest!.Message);
            Assert.Equal("新規作成", capturedSyncRequest.Title);
            Assert.Equal("既定値", capturedSyncRequest.DefaultText);
            Assert.Equal(40, capturedSyncRequest.MaxLength);
            Assert.Same(validator, capturedSyncRequest.Validator);
        }
        finally
        {
            uiDispatcher.InvokeShutdown();
            uiThread.Join(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// Dispatcher が null またはシャットダウン済みの場合、ShowInput / ShowInputAsync は例外を送出せず null を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task 文字入力ダイアログ_Dispatcherがnullまたはシャットダウン済みの場合_例外なくnullを返すこと()
    {
        // Arrange
        bool presenterCalled = false;
        var headlessSut = new DialogService(
            () => null,
            _ => DialogResultType.Ok,
            _ =>
            {
                presenterCalled = true;
                return "unexpected";
            });

        Dispatcher? shutdownDispatcher = null;
        var thread = new Thread(() =>
        {
            shutdownDispatcher = Dispatcher.CurrentDispatcher;
            shutdownDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        var shutdownSut = new DialogService(
            () => shutdownDispatcher,
            _ => DialogResultType.Ok,
            _ =>
            {
                presenterCalled = true;
                return "unexpected";
            });

        // Act
        string? headlessSync = headlessSut.ShowInput("入力:", "タイトル");
        string? headlessAsync = await headlessSut.ShowInputAsync("入力:", "タイトル");
        string? shutdownSync = shutdownSut.ShowInput("入力:", "タイトル");
        string? shutdownAsync = await shutdownSut.ShowInputAsync("入力:", "タイトル");

        // Assert
        Assert.False(presenterCalled);
        Assert.Null(headlessSync);
        Assert.Null(headlessAsync);
        Assert.Null(shutdownSync);
        Assert.Null(shutdownAsync);
    }

    /// <summary>
    /// CreateConfiguredInputDialog がオーナー有無に応じた StartupLocation・ShowInTaskbar および入力パラメータを設定することを検証します。
    /// </summary>
    [Fact]
    public void 文字入力ダイアログ構成_オーナー有無に応じたStartupLocationと入力パラメータが設定されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var request = new DialogService.InputDialogRequest("プロンプト:", "タイトル", "初期文字列", 32, null);
            var ownerWindow = CreateOffscreenWindow();

            try
            {
                ownerWindow.Show();

                // Act
                var withOwner = DialogService.CreateConfiguredInputDialog(request, ownerWindow);
                var withoutOwner = DialogService.CreateConfiguredInputDialog(request, owner: null);

                // Assert
                Assert.Same(ownerWindow, withOwner.Owner);
                Assert.Equal(WindowStartupLocation.CenterOwner, withOwner.WindowStartupLocation);
                Assert.False(withOwner.ShowInTaskbar);
                Assert.Equal("タイトル", withOwner.DialogTitle);
                Assert.Equal("プロンプト:", withOwner.Message);
                Assert.Equal("初期文字列", withOwner.InputText);
                Assert.Equal(32, withOwner.MaxLength);

                Assert.Null(withoutOwner.Owner);
                Assert.Equal(WindowStartupLocation.CenterScreen, withoutOwner.WindowStartupLocation);
                Assert.True(withoutOwner.ShowInTaskbar);
            }
            finally
            {
                ownerWindow.Close();
            }
        });
    }
}
