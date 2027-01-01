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
