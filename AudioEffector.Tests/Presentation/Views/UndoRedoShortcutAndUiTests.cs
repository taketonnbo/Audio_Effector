using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using AudioEffector.Application.Common;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="MainWindow.HandleUndoRedoKeyInput"/> および <see cref="MainViewModel"/> の Undo / Redo 導線・入力保護・スコープ委譲を検証する結合テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class UndoRedoShortcutAndUiTests
{
    /// <summary>
    /// Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z がそれぞれ Undo / Redo を実行することを検証します
    /// </summary>
    [Fact]
    public void HandleUndoRedoKeyInput_標準ショートカットでUndoとRedoが実行されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = new MainViewModel();
            int value = 1;
            vm.UndoRedoService.Record(new DelegateUndoableOperation(
                "テスト変更",
                _ => { value = 0; return Task.CompletedTask; },
                _ => { value = 1; return Task.CompletedTask; }));

            // Act: Ctrl+Z
            bool handledUndo = MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: null);
            WpfStaTestHelper.FlushDispatcher();

            // Assert
            Assert.True(handledUndo);
            Assert.Equal(0, value);
            Assert.True(vm.CanRedo);

            // Act: Ctrl+Y
            bool handledRedoY = MainWindow.HandleUndoRedoKeyInput(Key.Y, ModifierKeys.Control, vm, focusedElement: null);
            WpfStaTestHelper.FlushDispatcher();

            Assert.True(handledRedoY);
            Assert.Equal(1, value);
            Assert.True(vm.CanUndo);

            // Act: Ctrl+Z → Ctrl+Shift+Z
            Assert.True(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: null));
            WpfStaTestHelper.FlushDispatcher();
            bool handledRedoShiftZ = MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control | ModifierKeys.Shift, vm, focusedElement: null);
            WpfStaTestHelper.FlushDispatcher();

            Assert.True(handledRedoShiftZ);
            Assert.Equal(1, value);
        });
    }

    /// <summary>
    /// 編集可能 TextBox フォーカス中・IME 変換中・コマンドパレット開時・モーダル表示中は横取りしないことを検証します
    /// </summary>
    [Fact]
    public void HandleUndoRedoKeyInput_入力保護条件で横取りしないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = new MainViewModel();
            int undoCount = 0;
            vm.UndoRedoService.Record(new DelegateUndoableOperation(
                "テスト変更",
                _ => { undoCount++; return Task.CompletedTask; },
                _ => Task.CompletedTask));
            var textBox = new TextBox();

            // Act & Assert: 編集可能 TextBox
            Assert.False(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: textBox));
            // Act & Assert: IME 変換中
            Assert.False(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: null, isImeProcessed: true));
            // Act & Assert: モーダル・ダイアログ表示中
            Assert.False(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: null, hasBlockingOverlayOrDialog: true));
            // Act & Assert: コマンドパレット表示中
            vm.CommandPalette.Open(CommandPaletteMode.Command);
            Assert.False(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: null));
            vm.CommandPalette.Close();

            Assert.Equal(0, undoCount);
        });
    }

    /// <summary>
    /// キーリピート中は連続発火せず入力のみ消費することを検証します
    /// </summary>
    [Fact]
    public void HandleUndoRedoKeyInput_キーリピート中は連続発火せず消費すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = new MainViewModel();
            int undoCount = 0;
            vm.UndoRedoService.Record(new DelegateUndoableOperation(
                "テスト変更",
                _ => { undoCount++; return Task.CompletedTask; },
                _ => Task.CompletedTask));

            // Act
            bool handled = MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: null, isRepeat: true);

            // Assert
            Assert.True(handled);
            Assert.Equal(0, undoCount);
        });
    }

    /// <summary>
    /// スコーププロバイダ設定時にアクティブ履歴がローカルへ委譲され、トースト通知および失敗エラー通知が行われることを検証します
    /// </summary>
    [Fact]
    public async Task MainViewModel_ローカルスコープ委譲とトースト通知が機能すること()
    {
        // Arrange
        using var vm = new MainViewModel();
        var localScope = new UndoRedoService();
        int globalCalls = 0;
        int localCalls = 0;

        vm.UndoRedoService.Record(new DelegateUndoableOperation(
            "グローバル操作",
            _ => { globalCalls++; return Task.CompletedTask; },
            _ => Task.CompletedTask));
        localScope.Record(new DelegateUndoableOperation(
            "ローカル操作",
            _ => { localCalls++; return Task.CompletedTask; },
            _ => Task.CompletedTask));

        // Act: ローカルスコープを優先
        vm.SetActiveUndoRedoScopeProvider(() => localScope);
        Assert.Same(localScope, vm.ActiveUndoRedoService);
        Assert.Equal("元に戻す: ローカル操作", vm.UndoMenuHeader);

        UndoRedoExecutionResult localResult = await vm.ExecuteUndoAsync();

        // Assert
        Assert.True(localResult.Succeeded);
        Assert.Equal(1, localCalls);
        Assert.Equal(0, globalCalls);
        Assert.Contains(vm.ToastNotifications, n => n.Type == ToastType.Info && n.Message.Contains("元に戻しました: ローカル操作"));

        // Act: グローバルへ戻して失敗通知を検証
        vm.SetActiveUndoRedoScopeProvider(null);
        Assert.Same(vm.UndoRedoService, vm.ActiveUndoRedoService);
        vm.UndoRedoService.Record(new DelegateUndoableOperation(
            "失敗テスト",
            _ => throw new IOException("raw error"),
            _ => Task.CompletedTask));

        UndoRedoExecutionResult failResult = await vm.ExecuteUndoAsync();

        // Assert
        Assert.False(failResult.Succeeded);
        Assert.Contains(vm.ToastNotifications, n => n.Type == ToastType.Error && n.Message.Contains("元に戻せませんでした"));
    }

    /// <summary>
    /// コマンドパレットに Undo / Redo アクションが登録され CanExecute が履歴状態へ連動して表示・非表示が切り替わることを検証します
    /// </summary>
    [Fact]
    public void CommandPalette_UndoとRedoアクションが登録されCanExecuteが連動すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = new MainViewModel();
            vm.CommandPalette.Open(CommandPaletteMode.Command);
            Assert.DoesNotContain(vm.CommandPalette.Results, r => r.Id == "cmd:undo");
            Assert.DoesNotContain(vm.CommandPalette.Results, r => r.Id == "cmd:redo");

            // Act
            vm.UndoRedoService.Record(new DelegateUndoableOperation("項目操作", _ => Task.CompletedTask, _ => Task.CompletedTask));
            vm.CommandPalette.Open(CommandPaletteMode.Command);
            var undoItemReady = vm.CommandPalette.Results.FirstOrDefault(r => r.Id == "cmd:undo");

            // Assert
            Assert.NotNull(undoItemReady);
            Assert.Contains("項目操作", undoItemReady!.Title);
            Assert.DoesNotContain(vm.CommandPalette.Results, r => r.Id == "cmd:redo");
        });
    }

    /// <summary>
    /// PasswordBox・編集可能 ComboBox では抑止し、読み取り専用 TextBox では Undo が実行されることを検証します
    /// </summary>
    [Fact]
    public void HandleUndoRedoKeyInput_コントロール種別別の入力保護が正しく動作すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = new MainViewModel();
            int undoCount = 0;
            vm.UndoRedoService.Record(new DelegateUndoableOperation(
                "操作",
                _ => { undoCount++; return Task.CompletedTask; },
                _ => Task.CompletedTask));
            var passwordBox = new PasswordBox();
            var editableCombo = new ComboBox { IsEditable = true };
            var readOnlyTextBox = new TextBox { IsReadOnly = true };

            // Act & Assert
            Assert.False(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, passwordBox));
            Assert.False(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, editableCombo));
            Assert.True(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, readOnlyTextBox));
            WpfStaTestHelper.FlushDispatcher();
            Assert.Equal(1, undoCount);

            // 空履歴のリピート時は非対称消費せず false を返すこと
            Assert.False(MainWindow.HandleUndoRedoKeyInput(Key.Z, ModifierKeys.Control, vm, focusedElement: null, isRepeat: true));
        });
    }

    /// <summary>
    /// Ctrl+Z がカスタムショートカットに割り当てられている場合、カスタム側が優先されることを検証します
    /// </summary>
    [Fact]
    public void HandleShortcutOrWorkspaceRefreshKeyInput_カスタム割当時のCtrlZがUndoより優先されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = new MainViewModel();
            int undoCount = 0;
            vm.UndoRedoService.Record(new DelegateUndoableOperation(
                "Undo側",
                _ => { undoCount++; return Task.CompletedTask; },
                _ => Task.CompletedTask));
            var handler = new WindowShortcutHandler();
            handler.UpdateSettings(new AudioEffector.Presentation.Settings.UiSettings
            {
                MuteShortcut = ShortcutKeyHelper.CreateConfig(Key.Z, ModifierKeys.Control)
            });

            // Act
            bool handled = MainWindow.HandleShortcutOrWorkspaceRefreshKeyInput(
                handler,
                Key.Z,
                ModifierKeys.Control,
                vm,
                vm,
                focusedElement: null);

            // Assert
            Assert.True(handled);
            Assert.Equal(0, undoCount);
        });
    }

    /// <summary>
    /// ローカルスコープ A から B へ切替時に A 側の購読が解除され、Cleanup 後は通知されないことを検証します
    /// </summary>
    [Fact]
    public void MainViewModel_スコープ切替とCleanup後に旧スコープ通知が発生しないこと()
    {
        // Arrange
        using var vm = new MainViewModel();
        var scopeA = new UndoRedoService();
        var scopeB = new UndoRedoService();
        int propChangedCount = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CanUndo))
            {
                propChangedCount++;
            }
        };

        // Act: A → B 切替後に A を更新
        vm.SetActiveUndoRedoScopeProvider(() => scopeA);
        vm.SetActiveUndoRedoScopeProvider(() => scopeB);
        propChangedCount = 0;
        scopeA.Record(new DelegateUndoableOperation("A", _ => Task.CompletedTask, _ => Task.CompletedTask));
        Assert.Equal(0, propChangedCount);

        // Act: Cleanup 後に B を更新
        vm.Cleanup();
        scopeB.Record(new DelegateUndoableOperation("B", _ => Task.CompletedTask, _ => Task.CompletedTask));
        Assert.Equal(0, propChangedCount);

        // Cleanup 後の再設定ガード
        vm.SetActiveUndoRedoScopeProvider(() => scopeA);
        scopeA.Record(new DelegateUndoableOperation("A2", _ => Task.CompletedTask, _ => Task.CompletedTask));
        Assert.Equal(0, propChangedCount);
    }
}
