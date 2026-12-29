using System.Windows;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// 仮想化コンテナのリサイクルや別ビジュアルツリー上の要素へ親 <see cref="FrameworkElement.DataContext"/> を安定供給するための <see cref="Freezable"/> ベースバインディングプロキシです。
/// </summary>
public sealed class BindingProxy : Freezable
{
    /// <summary>
    /// <see cref="Data"/> 依存関係プロパティを識別します。
    /// </summary>
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(
            nameof(Data),
            typeof(object),
            typeof(BindingProxy),
            new UIPropertyMetadata(null));

    /// <summary>
    /// バインド先へ中継するデータオブジェクトを取得または設定します。
    /// </summary>
    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <inheritdoc/>
    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
