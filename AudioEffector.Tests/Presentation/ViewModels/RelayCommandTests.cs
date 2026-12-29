using System;
using System.Threading.Tasks;
using System.Windows.Controls;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="RelayCommand"/> のコマンド実行および実行可否判定を検証するテストクラス。
/// </summary>
public class RelayCommandTests
{
    /// <summary>
    /// パラメータ付きコンストラクタで初期化されたコマンドが、渡されたパラメータで実行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void Execute_パラメータ付きアクション_正しく実行される()
    {
        // Arrange
        object? executedParam = null;
        var sut = new RelayCommand(p => executedParam = p);

        // Act
        sut.Execute("test-param");

        // Assert
        Assert.Equal("test-param", executedParam);
    }

    /// <summary>
    /// 引数なしアクションで初期化されたコマンドが実行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void Execute_引数なしアクション_正しく実行される()
    {
        // Arrange
        bool wasCalled = false;
        var sut = new RelayCommand(() => wasCalled = true);

        // Act
        sut.Execute(null);

        // Assert
        Assert.True(wasCalled);
    }

    /// <summary>
    /// canExecute述語が指定された場合、その判定結果を返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CanExecute_述語が指定されている場合_述語の結果を返す(bool canExecuteResult)
    {
        // Arrange
        var sut = new RelayCommand(() => { }, () => canExecuteResult);

        // Act
        var result = sut.CanExecute(null);

        // Assert
        Assert.Equal(canExecuteResult, result);
    }

    /// <summary>
    /// canExecute述語が未指定の場合、常にtrueを返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void CanExecute_述語が未指定の場合_常にTrueを返す()
    {
        // Arrange
        var sut = new RelayCommand(() => { });

        // Act
        var result = sut.CanExecute(null);

        // Assert
        Assert.True(result);
    }

    /// <summary>
    /// executeアクションにnullが渡された場合、ArgumentNullExceptionをスローすることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void コンストラクタ_ExecuteがNullの場合_ArgumentNullExceptionをスローする()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new RelayCommand((Action<object?>)null!));
    }

    /// <summary>
    /// RaiseCanExecuteChanged 呼び出し時に、購読中の CanExecuteChanged イベントが確実に発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void RaiseCanExecuteChanged_イベント購読中に呼び出した場合_CanExecuteChangedが発火すること()
    {
        // Arrange
        var sut = new RelayCommand(() => { });
        int raisedCount = 0;
        object? capturedSender = null;
        EventArgs? capturedArgs = null;
        sut.CanExecuteChanged += (sender, args) =>
        {
            raisedCount++;
            capturedSender = sender;
            capturedArgs = args;
        };

        // Act
        sut.RaiseCanExecuteChanged();

        // Assert
        Assert.Equal(1, raisedCount);
        Assert.Same(sut, capturedSender);
        Assert.Equal(EventArgs.Empty, capturedArgs);
    }

    /// <summary>
    /// CanExecuteChanged の購読解除後に RaiseCanExecuteChanged を呼び出してもイベントが発火しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void RaiseCanExecuteChanged_イベント購読解除後に呼び出した場合_CanExecuteChangedが発火しないこと()
    {
        // Arrange
        var sut = new RelayCommand(() => { });
        int raisedCount = 0;
        EventHandler handler = (_, _) => raisedCount++;
        sut.CanExecuteChanged += handler;
        sut.CanExecuteChanged -= handler;

        // Act
        sut.RaiseCanExecuteChanged();

        // Assert
        Assert.Equal(0, raisedCount);
    }

    /// <summary>
    /// 購読者が存在しない状態で RaiseCanExecuteChanged を呼び出しても例外が発生しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void RaiseCanExecuteChanged_購読者が存在しない場合_例外をスローせず完了すること()
    {
        // Arrange
        var sut = new RelayCommand(() => { });

        // Act
        var exception = Record.Exception(() => sut.RaiseCanExecuteChanged());

        // Assert
        Assert.Null(exception);
    }

    /// <summary>
    /// 非 UI スレッド（スレッドプール）から RaiseCanExecuteChanged を呼び出した場合でも、安全かつ即時に CanExecuteChanged が発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task RaiseCanExecuteChanged_非UIスレッドから呼び出した場合_安全かつ即時にCanExecuteChangedが発火すること()
    {
        // Arrange
        var sut = new RelayCommand(() => { });
        int raisedCount = 0;
        sut.CanExecuteChanged += (_, _) => raisedCount++;

        // Act
        await Task.Run(() => sut.RaiseCanExecuteChanged());

        // Assert
        Assert.Equal(1, raisedCount);
    }

    /// <summary>
    /// 実 WPF Button にバインドされた RelayCommand で RaiseCanExecuteChanged を呼び出した際、
    /// 追加のユーザー入力なしで Button.IsEnabled が即時再評価されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void RaiseCanExecuteChanged_WPFボタンへバインドされた状態で実行可否が変化した場合_ButtonIsEnabledが即時更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            bool canExecute = false;
            var sut = new RelayCommand(() => { }, () => canExecute);
            var button = new Button { Command = sut };

            Assert.False(button.IsEnabled);

            // Act 1: 実行可能へ遷移
            canExecute = true;
            sut.RaiseCanExecuteChanged();

            // Assert 1
            Assert.True(button.IsEnabled);

            // Act 2: 実行不可へ遷移
            canExecute = false;
            sut.RaiseCanExecuteChanged();

            // Assert 2
            Assert.False(button.IsEnabled);
        });
    }
}
