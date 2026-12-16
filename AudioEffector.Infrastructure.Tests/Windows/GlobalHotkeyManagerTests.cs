using System;
using System.Collections.Generic;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.Windows;
using Moq;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Windows;

/// <summary>
/// <see cref="GlobalHotkeyManager"/> の登録・解除・安全ガード・競合継続・メッセージ処理・破棄を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class GlobalHotkeyManagerTests
{
    private const uint VkSpace = 0x20;
    private const uint VkP = 0x50;
    private const uint VkUp = 0x26;
    private const uint VkDown = 0x28;
    private const uint VkMediaPlayPause = 0xB3;

    /// <summary>
    /// 修飾キー付きショートカット・ハードウェアメディアキーを登録し、AllowRepeat に応じた MOD_NOREPEAT 制御と WM_HOTKEY 発火が行われることを検証します
    /// </summary>
    [Fact]
    public void RegisterHotkeys_修飾キー付きとメディアキー登録時_MOD_NOREPEAT制御とWM_HOTKEY発火が正しく動作すること()
    {
        // Arrange
        var registeredCalls = new List<(IntPtr Hwnd, int Id, uint Modifiers, uint Vk)>();
        var unregisteredCalls = new List<(IntPtr Hwnd, int Id)>();
        var hwnd = new IntPtr(0x1234);

        using var sut = new GlobalHotkeyManager(
            (h, id, mod, vk) =>
            {
                registeredCalls.Add((h, id, mod, vk));
                return true;
            },
            (h, id) =>
            {
                unregisteredCalls.Add((h, id));
                return true;
            });

        var pressedActions = new List<GlobalHotkeyAction>();
        sut.HotkeyPressed += action => pressedActions.Add(action);
        sut.Attach(hwnd);

        var requests = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.PlayPause,
                "再生 / 一時停止",
                "Ctrl + Shift + P",
                VkP,
                GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Shift,
                IsMediaKey: false,
                AllowRepeat: false),
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.VolumeUp,
                "音量を上げる",
                "Ctrl + Alt + Up",
                VkUp,
                GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Alt,
                IsMediaKey: false,
                AllowRepeat: true),
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.Stop,
                "停止",
                "MediaPlayPause",
                VkMediaPlayPause,
                GlobalHotkeyModifiers.None,
                IsMediaKey: true,
                AllowRepeat: false),
        };

        // Act
        GlobalHotkeyRegistrationSummary summary = sut.RegisterHotkeys(requests);

        bool handledPlayPause = sut.HandleWindowMessage(GlobalHotkeyManager.WmHotkey, new IntPtr(registeredCalls[0].Id));
        bool handledVolumeUp = sut.HandleWindowMessage(GlobalHotkeyManager.WmHotkey, new IntPtr(registeredCalls[1].Id));
        bool handledOtherMsg = sut.HandleWindowMessage(0x0100, new IntPtr(registeredCalls[0].Id));
        bool handledUnknownId = sut.HandleWindowMessage(GlobalHotkeyManager.WmHotkey, new IntPtr(99999));

        // Assert
        Assert.Equal(3, summary.Registered.Count);
        Assert.Empty(summary.Skipped);
        Assert.Empty(summary.Failed);
        Assert.False(summary.HasWarnings);

        Assert.Equal(3, registeredCalls.Count);
        Assert.Equal(
            (uint)(GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Shift) | GlobalHotkeyManager.ModNoRepeat,
            registeredCalls[0].Modifiers);
        Assert.Equal(
            (uint)(GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Alt),
            registeredCalls[1].Modifiers);
        Assert.Equal(GlobalHotkeyManager.ModNoRepeat, registeredCalls[2].Modifiers);

        Assert.True(sut.IsRegistered(VkP, GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Shift));
        Assert.True(sut.IsRegistered(VkMediaPlayPause, GlobalHotkeyModifiers.None));
        Assert.False(sut.IsRegistered(VkDown, GlobalHotkeyModifiers.Control));

        Assert.True(handledPlayPause);
        Assert.True(handledVolumeUp);
        Assert.False(handledOtherMsg);
        Assert.False(handledUnknownId);
        Assert.Equal(new[] { GlobalHotkeyAction.PlayPause, GlobalHotkeyAction.VolumeUp }, pressedActions);
    }

    /// <summary>
    /// 修飾キーなし、または Shift のみの通常単一キーが安全ガードで除外され、OS 登録されないことを検証します
    /// </summary>
    [Fact]
    public void RegisterHotkeys_修飾キーなしまたはShiftのみの通常キー指定時_安全ガードでスキップされること()
    {
        // Arrange
        int registerCallCount = 0;
        var loggerMock = new Mock<IAppLogger>();
        using var sut = new GlobalHotkeyManager(
            (_, _, _, _) =>
            {
                registerCallCount++;
                return true;
            },
            (_, _) => true,
            loggerMock.Object);
        sut.Attach(new IntPtr(0x1000));

        var requests = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.PlayPause,
                "再生 / 一時停止",
                "Space",
                VkSpace,
                GlobalHotkeyModifiers.None,
                IsMediaKey: false,
                AllowRepeat: false),
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.Mute,
                "ミュート切り替え",
                "Shift + P",
                VkP,
                GlobalHotkeyModifiers.Shift,
                IsMediaKey: false,
                AllowRepeat: false),
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.Next,
                "次の曲へ",
                "割り当てなし",
                0,
                GlobalHotkeyModifiers.None,
                IsMediaKey: false,
                AllowRepeat: false),
        };

        // Act
        GlobalHotkeyRegistrationSummary summary = sut.RegisterHotkeys(requests);

        // Assert
        Assert.Equal(0, registerCallCount);
        Assert.Empty(summary.Registered);
        Assert.Empty(summary.Failed);
        Assert.Equal(2, summary.Skipped.Count);
        Assert.All(summary.Skipped, entry => Assert.Equal(GlobalHotkeySkipReason.SingleKeyNotAllowed, entry.Reason));
        Assert.True(summary.HasWarnings);
        Assert.Contains("Space", summary.BuildWarningMessage());
        loggerMock.Verify(l => l.Warn(It.IsAny<string>()), Times.Exactly(2));
    }

    /// <summary>
    /// 他アプリとの競合で一部の RegisterHotKey が失敗しても例外で落とさず警告ログ記録・Failed 返却し、残りのキー登録を継続することを検証します
    /// </summary>
    [Fact]
    public void RegisterHotkeys_一部キーが競合で失敗した場合_例外を投げず残りのキー登録を継続すること()
    {
        // Arrange
        var loggerMock = new Mock<IAppLogger>();
        using var sut = new GlobalHotkeyManager(
            (_, _, _, vk) => vk != VkP,
            (_, _) => true,
            loggerMock.Object);
        sut.Attach(new IntPtr(0x2000));

        var requests = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.PlayPause,
                "再生 / 一時停止",
                "Ctrl + P",
                VkP,
                GlobalHotkeyModifiers.Control,
                IsMediaKey: false,
                AllowRepeat: false),
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.VolumeUp,
                "音量を上げる",
                "Ctrl + Up",
                VkUp,
                GlobalHotkeyModifiers.Control,
                IsMediaKey: false,
                AllowRepeat: true),
        };

        // Act
        GlobalHotkeyRegistrationSummary summary = sut.RegisterHotkeys(requests);

        // Assert
        Assert.Single(summary.Registered);
        Assert.Equal(GlobalHotkeyAction.VolumeUp, summary.Registered[0].Action);
        Assert.Single(summary.Failed);
        Assert.Equal(GlobalHotkeyAction.PlayPause, summary.Failed[0].Action);
        Assert.Equal(GlobalHotkeySkipReason.RegistrationConflict, summary.Failed[0].Reason);
        Assert.True(summary.HasWarnings);
        Assert.Contains("競合", summary.BuildWarningMessage());
        Assert.False(sut.IsRegistered(VkP, GlobalHotkeyModifiers.Control));
        Assert.True(sut.IsRegistered(VkUp, GlobalHotkeyModifiers.Control));
        loggerMock.Verify(l => l.Warn(It.IsAny<string>()), Times.Once);
    }

    /// <summary>
    /// 再登録・Suspend/Resume・UnregisterAll・Dispose の各タイミングで既存ホットキーが漏れなく解除されることを検証します
    /// </summary>
    [Fact]
    public void 再登録とSuspendResumeおよびDispose_登録済みホットキーが確実に解除および復元されること()
    {
        // Arrange
        var activeIds = new HashSet<int>();
        var hwnd = new IntPtr(0x3000);
        var sut = new GlobalHotkeyManager(
            (h, id, _, _) =>
            {
                Assert.Equal(hwnd, h);
                return activeIds.Add(id);
            },
            (h, id) =>
            {
                Assert.Equal(hwnd, h);
                return activeIds.Remove(id);
            });
        sut.Attach(hwnd);

        var firstRequest = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.PlayPause,
                "再生 / 一時停止",
                "Ctrl + P",
                VkP,
                GlobalHotkeyModifiers.Control,
                IsMediaKey: false,
                AllowRepeat: false),
        };
        var secondRequest = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.VolumeUp,
                "音量を上げる",
                "Ctrl + Up",
                VkUp,
                GlobalHotkeyModifiers.Control,
                IsMediaKey: false,
                AllowRepeat: true),
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.VolumeDown,
                "音量を下げる",
                "Ctrl + Down",
                VkDown,
                GlobalHotkeyModifiers.Control,
                IsMediaKey: false,
                AllowRepeat: true),
        };

        // Act & Assert: 初回登録 → 再登録で旧 ID が解除されること
        sut.RegisterHotkeys(firstRequest);
        Assert.Single(activeIds);

        sut.RegisterHotkeys(secondRequest);
        Assert.Equal(2, activeIds.Count);
        Assert.False(sut.IsRegistered(VkP, GlobalHotkeyModifiers.Control));
        Assert.True(sut.IsRegistered(VkUp, GlobalHotkeyModifiers.Control));

        // Act & Assert: ネストした Suspend / Resume で一時解除と復元が行われること
        sut.Suspend();
        sut.Suspend();
        Assert.True(sut.IsSuspended);
        Assert.Empty(activeIds);

        sut.Resume();
        Assert.True(sut.IsSuspended);
        Assert.Empty(activeIds);

        sut.Resume();
        Assert.False(sut.IsSuspended);
        Assert.Equal(2, activeIds.Count);

        // Act & Assert: Dispose（冪等）で全解除され、IsAttached が false になること
        sut.Dispose();
        sut.Dispose();
        Assert.Empty(activeIds);
        Assert.False(sut.IsAttached);
    }

    /// <summary>
    /// ウィンドウハンドル未確定（NoWindowHandle）時の BuildWarningMessage が単一キー除外と混同せず正確な案内文を構築することを検証します
    /// </summary>
    [Fact]
    public void BuildWarningMessage_NoWindowHandleスキップ時_ウィンドウハンドル未確定として正確に案内されること()
    {
        // Arrange
        using var sut = new GlobalHotkeyManager((_, _, _, _) => true, (_, _) => true);
        var requests = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.PlayPause,
                "再生 / 一時停止",
                "Ctrl + Shift + P",
                VkP,
                GlobalHotkeyModifiers.Control | GlobalHotkeyModifiers.Shift,
                IsMediaKey: false,
                AllowRepeat: false),
        };

        // Act
        GlobalHotkeyRegistrationSummary summary = sut.RegisterHotkeys(requests);
        string message = summary.BuildWarningMessage();

        // Assert
        Assert.Single(summary.Skipped);
        Assert.Equal(GlobalHotkeySkipReason.NoWindowHandle, summary.Skipped[0].Reason);
        Assert.Contains("ウィンドウハンドル未確定", message);
        Assert.DoesNotContain("修飾キー", message);
    }

    /// <summary>
    /// Suspend 中の RegisterHotkeys は既存 LastSummary を維持し、Resume 後に最新サマリーで LastSummary と RegistrationSummaryChanged が更新されること、
    /// および HotkeyPressed ハンドラ内からの再入呼び出しが安全に完了することを検証します
    /// </summary>
    [Fact]
    public void Suspend中の再登録とResume通知およびHotkeyPressed再入_最新サマリー同期と再入耐性が正しく動作すること()
    {
        // Arrange
        int lastRegisteredId = 0;
        using var sut = new GlobalHotkeyManager(
            (_, id, _, _) =>
            {
                lastRegisteredId = id;
                return true;
            },
            (_, _) => true);
        sut.Attach(new IntPtr(0x4000));

        var notifiedSummaries = new List<GlobalHotkeyRegistrationSummary>();
        sut.RegistrationSummaryChanged += s => notifiedSummaries.Add(s);

        var initialRequests = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.PlayPause,
                "再生 / 一時停止",
                "Ctrl + P",
                VkP,
                GlobalHotkeyModifiers.Control,
                IsMediaKey: false,
                AllowRepeat: false),
        };
        var updatedRequestsWithSingleKey = new[]
        {
            new GlobalHotkeyRegistrationRequest(
                GlobalHotkeyAction.PlayPause,
                "再生 / 一時停止",
                "Space",
                VkSpace,
                GlobalHotkeyModifiers.None,
                IsMediaKey: false,
                AllowRepeat: false),
        };

        // Act 1: 初回登録 → Suspend 中に単一キーへ変更 → Resume
        sut.RegisterHotkeys(initialRequests);
        int countBeforeSuspend = notifiedSummaries.Count;

        sut.Suspend();
        sut.RegisterHotkeys(updatedRequestsWithSingleKey);

        // Suspend 中は通知が増えず、LastSummary も直前値を保持
        Assert.Equal(countBeforeSuspend, notifiedSummaries.Count);
        Assert.Single(sut.LastSummary.Registered);

        sut.Resume();

        // Assert 1: Resume 後に単一キー除外サマリーが LastSummary およびイベントへ反映されること
        Assert.Equal(countBeforeSuspend + 1, notifiedSummaries.Count);
        Assert.True(sut.LastSummary.HasWarnings);
        Assert.Single(sut.LastSummary.Skipped);
        Assert.Equal(GlobalHotkeySkipReason.SingleKeyNotAllowed, sut.LastSummary.Skipped[0].Reason);

        // Act 2: HotkeyPressed ハンドラ内から UnregisterAll() を再入呼び出ししてもデッドロック・例外が発生しないこと
        sut.RegisterHotkeys(initialRequests);
        bool reentrantCompleted = false;
        sut.HotkeyPressed += _ =>
        {
            sut.UnregisterAll();
            reentrantCompleted = true;
        };

        bool handled = sut.HandleWindowMessage(GlobalHotkeyManager.WmHotkey, new IntPtr(lastRegisteredId));

        // Assert 2
        Assert.True(handled);
        Assert.True(reentrantCompleted);
        Assert.False(sut.IsRegistered(VkP, GlobalHotkeyModifiers.Control));
    }
}
