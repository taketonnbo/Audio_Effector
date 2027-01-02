using System.Linq;
using System.Windows.Input;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="ShortcutListDialogViewModel"/> のカスタムショートカット 7 項目反映・未設定表示・
/// 標準ショートカット一覧整合・設定画面遷移コマンドを検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class ShortcutListDialogViewModelTests
{
    /// <summary>
    /// カスタムショートカットが設定済み／未設定／修飾キー付き／メディアキーの混在状態であるとき、
    /// 7 項目すべてが正しく整形されて一覧へ反映されることを検証します。
    /// </summary>
    [Fact]
    public void CustomShortcuts_設定済みと未設定混在時_全7項目が正しく整形されること()
    {
        // Arrange
        var settings = new UiSettings
        {
            EnableGlobalShortcuts = true,
            PlayPauseShortcut = ShortcutKeyHelper.CreateConfig(Key.Space, ModifierKeys.Control),
            StopShortcut = new ShortcutKeyConfig(),
            NextShortcut = ShortcutKeyHelper.CreateConfig(Key.MediaNextTrack, ModifierKeys.None),
            PreviousShortcut = ShortcutKeyHelper.CreateConfig(Key.Left, ModifierKeys.Control | ModifierKeys.Alt),
            MuteShortcut = ShortcutKeyHelper.CreateConfig(Key.M, ModifierKeys.Control | ModifierKeys.Shift),
            VolumeUpShortcut = new ShortcutKeyConfig(),
            VolumeDownShortcut = ShortcutKeyHelper.CreateConfig(Key.Down, ModifierKeys.Control),
        };

        // Act
        var sut = new ShortcutListDialogViewModel(settings);

        // Assert
        Assert.True(sut.EnableGlobalShortcuts);
        Assert.Contains("有効", sut.GlobalShortcutsStatusText);
        Assert.Equal(7, sut.CustomShortcuts.Count);

        Assert.Equal("Ctrl + Space", sut.CustomShortcuts[0].KeyDisplay);
        Assert.True(sut.CustomShortcuts[0].IsAssigned);

        Assert.Equal(ShortcutListDialogViewModel.UnassignedLabel, sut.CustomShortcuts[1].KeyDisplay);
        Assert.False(sut.CustomShortcuts[1].IsAssigned);

        Assert.Contains("MediaNextTrack", sut.CustomShortcuts[2].KeyDisplay);
        Assert.True(sut.CustomShortcuts[2].IsAssigned);

        Assert.Equal("Ctrl + Alt + Left", sut.CustomShortcuts[3].KeyDisplay);
        Assert.Equal("Ctrl + Shift + M", sut.CustomShortcuts[4].KeyDisplay);

        Assert.Equal(ShortcutListDialogViewModel.UnassignedLabel, sut.CustomShortcuts[5].KeyDisplay);
        Assert.False(sut.CustomShortcuts[5].IsAssigned);

        Assert.Equal("Ctrl + Down", sut.CustomShortcuts[6].KeyDisplay);
    }

    /// <summary>
    /// 既定の UI 設定（全カスタム未割り当て・グローバル無効）では全 7 項目が「未設定」と表示され、
    /// グローバル状態が無効表示になることを検証します。
    /// </summary>
    [Fact]
    public void CustomShortcuts_既定設定時_全7項目が未設定かつグローバル無効と表示されること()
    {
        // Arrange / Act
        var sut = new ShortcutListDialogViewModel(new UiSettings());

        // Assert
        Assert.False(sut.EnableGlobalShortcuts);
        Assert.Contains("無効", sut.GlobalShortcutsStatusText);
        Assert.Equal(7, sut.CustomShortcuts.Count);
        Assert.All(sut.CustomShortcuts, item =>
        {
            Assert.True(item.IsCustom);
            Assert.False(item.IsAssigned);
            Assert.Equal(ShortcutListDialogViewModel.UnassignedLabel, item.KeyDisplay);
        });
    }

    /// <summary>
    /// 標準ショートカット一覧に現行実装済みの主要操作（Ctrl+K / Ctrl+Shift+P / F5 / Esc / メディアキー）が含まれ、
    /// 未実装のショートカット表記が混入していないことを検証します。
    /// </summary>
    [Fact]
    public void StandardShortcuts_初期化時_現行実装済みキーのみが列挙されること()
    {
        // Arrange / Act
        var sut = new ShortcutListDialogViewModel(new UiSettings());
        string[] keys = sut.StandardShortcuts.Select(i => i.KeyDisplay).ToArray();

        // Assert
        Assert.Contains("Ctrl + Z", keys);
        Assert.Contains("Ctrl + Y / Ctrl + Shift + Z", keys);
        Assert.Contains("Ctrl + K", keys);
        Assert.Contains("Ctrl + Shift + P", keys);
        Assert.Contains("F5", keys);
        Assert.Contains("Esc", keys);
        Assert.Contains("↑ / ↓ / Enter", keys);
        Assert.Contains(keys, k => k.Contains("MediaPlayPause"));

        Assert.DoesNotContain("Ctrl + F", keys);
        Assert.DoesNotContain("F11", keys);
        Assert.DoesNotContain("Ctrl + ,", keys);
    }

    /// <summary>
    /// 「ショートカット設定を開く」コマンド実行時、遷移要求フラグが立ち CloseRequested イベントが発火することを検証します。
    /// </summary>
    [Fact]
    public void OpenShortcutSettingsCommand_実行時_遷移要求フラグがtrueとなり閉じる要求イベントが発火すること()
    {
        // Arrange
        var sut = new ShortcutListDialogViewModel(new UiSettings());
        int closeRequestedCount = 0;
        sut.CloseRequested += (_, _) => closeRequestedCount++;

        // Act
        sut.OpenShortcutSettingsCommand.Execute(null);

        // Assert
        Assert.True(sut.OpenShortcutSettingsRequested);
        Assert.Equal(1, closeRequestedCount);
    }
}
