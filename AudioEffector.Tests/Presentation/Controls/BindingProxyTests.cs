using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using AudioEffector.Presentation.Controls;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Controls;

/// <summary>
/// <see cref="BindingProxy"/> の <see cref="Freezable"/> 継承コンテキスト追従・複製・ビジュアルツリー着脱耐性を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class BindingProxyTests
{
    private sealed class SampleProxyTarget
    {
        public double IconSize { get; init; }

        public ICommand ActionCommand { get; } = new RelayCommand(_ => { });
    }

    private static Window CreateHostWindow(UIElement content)
    {
        return new Window
        {
            Content = content,
            Width = 400,
            Height = 300,
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Opacity = 0,
            ShowInTaskbar = false,
            ShowActivated = false
        };
    }

    /// <summary>
    /// UserControl の Resources に配置した BindingProxy が、DataContext の後付けおよび差し替えに追従して Data を更新することを検証します。
    /// </summary>
    [Fact]
    public void Data_UserControlのDataContext後付けと差し替え時_最新インスタンスへ追従すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange: UserControl.Resources へ登録して InheritanceContext を確立し、ホスト Window 上で DataContext 追従を検証
            var childBorder = new Border();
            var control = new UserControl { Content = childBorder };
            var sut = new BindingProxy();
            control.Resources["Proxy"] = sut;
            BindingOperations.SetBinding(sut, BindingProxy.DataProperty, new Binding());
            childBorder.SetBinding(FrameworkElement.TagProperty, new Binding("Data") { Source = sut });

            var first = new SampleProxyTarget { IconSize = 50.0 };
            var second = new SampleProxyTarget { IconSize = 78.0 };

            var window = CreateHostWindow(control);
            try
            {
                window.Show();
                window.UpdateLayout();

                // Act & Assert 1: 初期状態は null
                Assert.Null(sut.Data);
                Assert.Null(childBorder.Tag);

                // Act & Assert 2: DataContext 後付け
                control.DataContext = first;
                window.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.DataBind);
                Assert.Same(first, sut.Data);
                Assert.Same(first, childBorder.Tag);

                // Act & Assert 3: DataContext 差し替え
                control.DataContext = second;
                window.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.DataBind);
                Assert.Same(second, sut.Data);
                Assert.Same(second, childBorder.Tag);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// Clone を呼び出した際、CreateInstanceCore により BindingProxy が生成され Data が複製されることを検証します。
    /// </summary>
    [Fact]
    public void CreateInstanceCore_Clone呼び出し時_BindingProxyが生成されDataが複製されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var target = new SampleProxyTarget { IconSize = 64.0 };
            var sut = new BindingProxy { Data = target };

            // Act
            var cloned = Assert.IsType<BindingProxy>(sut.Clone());

            // Assert
            Assert.NotSame(sut, cloned);
            Assert.Same(target, cloned.Data);
        });
    }

    /// <summary>
    /// BindingProxy をソースとするバインディングを持つ要素がビジュアルツリーから切り離されて再接続されても、
    /// サイズ・コマンド参照が維持され BindingError が 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void Data_要素がビジュアルツリーから着脱された場合_バインディングが維持されBindingErrorが0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var vm = new SampleProxyTarget { IconSize = 64.0 };
            var hostPanel = new Grid();
            var root = new UserControl
            {
                DataContext = vm,
                Content = hostPanel
            };
            var sut = new BindingProxy();
            root.Resources["Proxy"] = sut;
            BindingOperations.SetBinding(sut, BindingProxy.DataProperty, new Binding());

            var button = new Button();
            button.SetBinding(FrameworkElement.WidthProperty, new Binding("Data.IconSize") { Source = sut });
            button.SetBinding(Button.CommandProperty, new Binding("Data.ActionCommand") { Source = sut });
            hostPanel.Children.Add(button);

            using var listener = new BindingErrorTraceListener();
            var window = CreateHostWindow(root);

            try
            {
                window.Show();
                window.UpdateLayout();

                // Act: 一度ビジュアルツリーから切り離して Dispatcher をフラッシュし、その後再接続
                hostPanel.Children.Remove(button);
                window.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);

                hostPanel.Children.Add(button);
                window.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);

                // Assert
                Assert.False(listener.HasErrors, $"BindingError が検出されました: {string.Join("; ", listener.Errors)}");
                Assert.Equal(64.0, button.Width);
                Assert.Same(vm.ActionCommand, button.Command);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
