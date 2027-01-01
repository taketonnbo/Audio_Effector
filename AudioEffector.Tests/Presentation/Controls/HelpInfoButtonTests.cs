using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AudioEffector.Presentation.Controls;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Controls;

/// <summary>
/// <see cref="HelpInfoButton"/> の開閉挙動・キーボード制御・プロパティ伝播・空コンテンツ抑止を検証するテストクラス。
/// </summary>
[Trait("Category", "Integration")]
public class HelpInfoButtonTests
{
    /// <summary>
    /// 初期化時に既定プロパティ・ToolTip・AutomationProperties.Name が正しく設定されることを検証します。
    /// </summary>
    [Fact]
    public void Constructor_初期化時_既定プロパティとアクセシビリティ名が正しく設定されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange & Act
            var sut = new HelpInfoButton();

            // Assert
            Assert.Equal(string.Empty, sut.Title);
            Assert.Equal(string.Empty, sut.Description);
            Assert.Equal(string.Empty, sut.Note);
            Assert.Equal(string.Empty, sut.DetailLinkText);
            Assert.Null(sut.DetailLinkUri);
            Assert.Null(sut.DetailLinkCommand);
            Assert.Equal(PlacementMode.Bottom, sut.PopupPlacement);
            Assert.Equal(320.0, sut.PopupMaxWidth);
            Assert.Equal(15.0, sut.IconSize);
            Assert.False(sut.HasHelpContent);
            Assert.False(sut.HasTitle);
            Assert.False(sut.HasDescription);
            Assert.False(sut.HasNote);
            Assert.False(sut.HasDetailLink);
            Assert.Equal(HelpInfoButton.DefaultToolTipText, sut.ToolTip);
            Assert.Equal(HelpInfoButton.DefaultToolTipText, AutomationProperties.GetName(sut));
        });
    }

    /// <summary>
    /// コンテンツが空のまま開閉トグルした場合、開状態にならずポップアップが開かないことを検証します。
    /// </summary>
    [Fact]
    public void IsChecked_空コンテンツ時にTrueへ設定した場合_Falseへ戻ること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();

            // Act
            sut.IsChecked = true;

            // Assert
            Assert.False(sut.HasHelpContent);
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// 見出しまたは本文が設定されている場合に開閉トグルが機能し、プロパティ伝播フラグが更新されることを検証します。
    /// </summary>
    [Fact]
    public void IsChecked_コンテンツ設定時にトグルした場合_開閉状態と各Hasフラグが更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "プリアンプ";
            sut.Description = "EQ ブースト時の音割れを防ぎます。";
            sut.Note = "フラット時は無加工です。";
            sut.DetailLinkText = "詳細を開く";
            sut.PopupPlacement = PlacementMode.Left;

            // Assert (フラグ伝播)
            Assert.True(sut.HasHelpContent);
            Assert.True(sut.HasTitle);
            Assert.True(sut.HasDescription);
            Assert.True(sut.HasNote);
            Assert.True(sut.HasDetailLink);
            Assert.Equal(PlacementMode.Left, sut.PopupPlacement);

            // Act (開く)
            sut.IsChecked = true;
            Assert.True(sut.IsChecked);

            // Act (再クリック相当で閉じる)
            sut.IsChecked = false;
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// 開状態で Esc キー押下が起きた場合、ポップアップが閉じ e.Handled が true になることを検証します。
    /// </summary>
    [Fact]
    public void PreviewKeyDown_開状態でEscape押下時_閉じられてイベントが処理済みになること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "ヘルプ";
            sut.Description = "説明本文";
            sut.IsChecked = true;
            Assert.True(sut.IsChecked);

            var presentationSource = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("HelpTest")
            {
                Width = 100,
                Height = 100
            });
            try
            {
                var keyEventArgs = new KeyEventArgs(Keyboard.PrimaryDevice, presentationSource, 0, Key.Escape)
                {
                    RoutedEvent = Keyboard.PreviewKeyDownEvent
                };

                // Act
                sut.RaiseEvent(keyEventArgs);

                // Assert
                Assert.True(keyEventArgs.Handled);
                Assert.False(sut.IsChecked);
            }
            finally
            {
                presentationSource.Dispose();
            }
        });
    }

    /// <summary>
    /// 開状態でコンテンツがすべて空へ変更された場合、自動的に閉じられることを検証します。
    /// </summary>
    [Fact]
    public void Content_開状態で全コンテンツを空にした場合_自動的に閉じられること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.IsChecked = true;
            Assert.True(sut.IsChecked);

            // Act
            sut.Title = string.Empty;

            // Assert
            Assert.False(sut.HasHelpContent);
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// 無効化（IsEnabled = false）された場合、開状態のヘルプが自動的に閉じられることを検証します。
    /// </summary>
    [Fact]
    public void IsEnabled_開状態で無効化された場合_自動的に閉じられること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Description = "説明本文";
            sut.IsChecked = true;
            Assert.True(sut.IsChecked);

            // Act
            sut.IsEnabled = false;

            // Assert
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// ClosePopup 呼び出し時に開状態が解除されることを検証します。
    /// </summary>
    [Fact]
    public void ClosePopup_開状態で呼び出した場合_IsCheckedがFalseになること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.IsChecked = true;

            // Act
            sut.ClosePopup();

            // Assert
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// 詳細リンクボタンクリック時に DetailLinkCommand が実行され、イベント発火後にポップアップが閉じることを検証します。
    /// </summary>
    [Fact]
    public void DetailLinkButton_クリック時_Command実行とイベント発火後に閉じられること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var commandMock = new Mock<ICommand>();
            commandMock.Setup(c => c.CanExecute(null)).Returns(true);

            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.DetailLinkText = "設定を開く";
            sut.DetailLinkCommand = commandMock.Object;

            bool eventRaised = false;
            sut.DetailLinkClicked += (_, _) => eventRaised = true;

            sut.IsChecked = true;
            var linkButton = Assert.IsType<System.Windows.Controls.Button>(
                sut.Template.FindName("PART_DetailLinkButton", sut));

            // Act
            linkButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.True(eventRaised);
            commandMock.Verify(c => c.Execute(null), Times.Once);
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// Popup の閉じるボタンクリック時にポップアップが閉じることを検証します。
    /// </summary>
    [Fact]
    public void CloseButton_クリック時_ポップアップが閉じられること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.IsChecked = true;

            var closeButton = Assert.IsType<System.Windows.Controls.Button>(
                sut.Template.FindName("PART_CloseButton", sut));

            // Act
            closeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// 開状態（IsChecked = true）では再クリックによる再オープン競合防止のため IsHitTestVisible が false になることを検証します。
    /// </summary>
    [Fact]
    public void IsChecked_開状態と閉状態の切替時_IsHitTestVisibleが反転すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";
            Assert.True(sut.IsHitTestVisible);

            // Act (開く)
            sut.IsChecked = true;
            Assert.False(sut.IsHitTestVisible);

            // Act (閉じる)
            sut.IsChecked = false;
            Assert.True(sut.IsHitTestVisible);
        });
    }

    /// <summary>
    /// PopupPlacement に応じて Popup のオフセット方向が切り替わることを検証します。
    /// </summary>
    [Theory]
    [InlineData(PlacementMode.Bottom, 0.0, 4.0)]
    [InlineData(PlacementMode.Top, 0.0, -4.0)]
    [InlineData(PlacementMode.Left, -4.0, 0.0)]
    [InlineData(PlacementMode.Right, 4.0, 0.0)]
    public void PopupPlacement_配置方向指定時_Popupオフセットが追従すること(
        PlacementMode placement,
        double expectedHorizontalOffset,
        double expectedVerticalOffset)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            var popup = Assert.IsType<Popup>(sut.Template.FindName("PART_Popup", sut));

            // Act
            sut.PopupPlacement = placement;

            // Assert
            Assert.Equal(expectedHorizontalOffset, popup.HorizontalOffset);
            Assert.Equal(expectedVerticalOffset, popup.VerticalOffset);
        });
    }

    /// <summary>
    /// DetailLinkUri に相対 URI や http/https 以外のスキームが設定されても例外を投げず安全に抑止されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("/relative/path", UriKind.Relative)]
    [InlineData("file:///C:/Windows/win.ini", UriKind.Absolute)]
    public void DetailLinkButton_相対URIまたは非HTTPスキーム時_例外なくポップアップが開状態を維持すること(string uriText, UriKind kind)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.DetailLinkText = "外部リンク";
            sut.DetailLinkUri = new Uri(uriText, kind);
            sut.IsChecked = true;
            var linkButton = Assert.IsType<System.Windows.Controls.Button>(
                sut.Template.FindName("PART_DetailLinkButton", sut));

            // Act & Assert (例外なし、外部起動せず開状態維持)
            linkButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(sut.IsChecked);
        });
    }

    /// <summary>
    /// DetailLinkCommand が実行不可（CanExecute = false）のとき、DetailLinkUri へフォールバックしないことを検証します。
    /// </summary>
    [Fact]
    public void DetailLinkButton_Command実行不可時_ExecuteおよびURIフォールバックを行わないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var commandMock = new Mock<ICommand>();
            commandMock.Setup(c => c.CanExecute(null)).Returns(false);

            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.DetailLinkText = "リンク";
            sut.DetailLinkCommand = commandMock.Object;
            sut.DetailLinkUri = new Uri("https://example.com");
            sut.IsChecked = true;
            var linkButton = Assert.IsType<System.Windows.Controls.Button>(
                sut.Template.FindName("PART_DetailLinkButton", sut));

            // Act
            linkButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            commandMock.Verify(c => c.Execute(null), Times.Never);
            Assert.True(sut.IsChecked);
        });
    }

    /// <summary>
    /// Unloaded イベント発生時に開状態のヘルプが自動的に閉じられることを検証します。
    /// </summary>
    [Fact]
    public void Unloaded_開状態で発生時_自動的に閉じられること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.IsChecked = true;

            // Act
            sut.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

            // Assert
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// ClosePopup(restoreFocus: true) 呼び出し時に可視・有効なボタンが閉じられエラーなく処理されることを検証します。
    /// </summary>
    [Fact]
    public void ClosePopup_restoreFocus指定時_ポップアップが閉じられること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";
            sut.IsChecked = true;

            // Act
            sut.ClosePopup(restoreFocus: true);

            // Assert
            Assert.False(sut.IsChecked);
        });
    }

    /// <summary>
    /// 開状態の HelpInfoButton がフォーカス保持している場合、MainWindow のブロッキングオーバーレイ判定が true になることを検証します。
    /// </summary>
    [Fact]
    public void IsBlockingOverlayFocusElement_開状態のHelpInfoButton指定時_Trueを返し閉状態ではFalseを返すこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateStyledButton();
            sut.Title = "見出し";

            // Act & Assert (閉状態)
            Assert.False(AudioEffector.Presentation.Views.MainWindow.IsBlockingOverlayFocusElement(sut));

            // Act & Assert (開状態)
            sut.IsChecked = true;
            Assert.True(AudioEffector.Presentation.Views.MainWindow.IsBlockingOverlayFocusElement(sut));
        });
    }

    private static HelpInfoButton CreateStyledButton()
    {
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml")
        });
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml")
        });
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml")
        });

        var button = new HelpInfoButton();
        button.Resources = resources;
        button.Style = (Style)resources["HelpInfoButtonStyle"];
        button.ApplyTemplate();
        return button;
    }
}
