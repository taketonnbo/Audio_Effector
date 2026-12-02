using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="PlaylistSelectionDialog"/> のプレイリスト未選択時 ADD ボタン無効化および選択時有効化を検証するテストクラス
/// </summary>
public sealed class PlaylistSelectionDialogTests
{
    /// <summary>
    /// ダーク／ライト両テーマで PlaylistSelectionDialog を描画した際、バインディングエラー 0 件で
    /// 未選択時は ADD ボタンが無効かつツールチップが表示され、プレイリスト選択後に有効化されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void PlaylistSelectionDialog_プレイリスト選択状態遷移時_ADDボタンIsEnabledが連動すること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var playlist = new UserPlaylist { Name = "Favorites Mix" };
            var playlists = new ObservableCollection<UserPlaylist> { playlist };
            var track = new Track { Title = "Sample Song", FilePath = @"C:\Music\sample.mp3" };

            PlaylistSelectionDialog? sut = null;
            try
            {
                sut = new PlaylistSelectionDialog(playlists, track)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -2000,
                    Top = -2000,
                    ShowInTaskbar = false,
                    Opacity = 0
                };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Show();
                sut.UpdateLayout();

                var okButton = Assert.IsType<Button>(sut.FindName("OkButton"));
                var listBox = Assert.IsType<ListBox>(sut.FindName("PlaylistsListBox"));

                // Assert 1: 初期状態（未選択）では ADD ボタン無効・ツールチップあり
                Assert.False(sut.CanAdd);
                Assert.False(okButton.IsEnabled);
                Assert.NotNull(okButton.ToolTip);

                // Act: プレイリストを選択
                listBox.SelectedItem = playlist;
                sut.UpdateLayout();

                // Assert 2: 選択後は ADD ボタン有効・ツールチップなし・バインディングエラー 0 件
                Assert.True(sut.CanAdd);
                Assert.Same(playlist, sut.SelectedPlaylist);
                Assert.True(okButton.IsEnabled);
                Assert.Null(okButton.ToolTip);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                sut?.Close();
            }
        });
    }
}
