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
/// <see cref="PlaylistSelectionDialog"/> のプレイリスト未選択時追加ボタン無効化・選択時有効化・検索・Empty State を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlaylistSelectionDialogTests
{
    /// <summary>
    /// ダーク／ライト両テーマで PlaylistSelectionDialog を描画した際、バインディングエラー 0 件で
    /// 未選択時は追加ボタンが無効かつツールチップが表示され、プレイリスト選択後に有効化されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void PlaylistSelectionDialog_プレイリスト選択状態遷移時_追加ボタンIsEnabledが連動すること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var playlist = new UserPlaylist(AudioEffector.Domain.ValueObjects.PlaylistId.New(), "Favorites Mix");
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
                var cancelButton = Assert.IsType<Button>(sut.FindName("CancelButton"));
                var listBox = Assert.IsType<ListBox>(sut.FindName("PlaylistsListBox"));

                // Assert 1: 初期状態（未選択）では追加ボタン無効・ツールチップあり・日本語UI統一
                Assert.Equal("プレイリストに追加", sut.Title);
                Assert.Equal("追加", okButton.Content);
                Assert.Equal("キャンセル", cancelButton.Content);
                Assert.Contains("Sample Song", sut.HeaderText);
                Assert.False(sut.CanAdd);
                Assert.False(okButton.IsEnabled);
                Assert.NotNull(okButton.ToolTip);

                // Act: プレイリストを選択
                listBox.SelectedItem = sut.FilteredPlaylists[0];
                sut.UpdateLayout();

                // Assert 2: 選択後は追加ボタン有効・ツールチップなし・バインディングエラー 0 件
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

    /// <summary>
    /// 検索フィルタ・0件／検索ヒット0件の Empty State 出し分け・複数曲見出し表示および選択解除ガードを検証します（#738）。
    /// </summary>
    [Fact]
    public void PlaylistSelectionDialog_検索フィルタとEmptyStateおよび複数曲見出し_正しく動作すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var pl1 = new UserPlaylist(AudioEffector.Domain.ValueObjects.PlaylistId.New(), "Jazz Night");
            var pl2 = new UserPlaylist(AudioEffector.Domain.ValueObjects.PlaylistId.New(), "Rock Drive");
            var track = new Track { Title = "Blue Note", FilePath = string.Empty };

            PlaylistSelectionDialog? sut = null;
            try
            {
                sut = new PlaylistSelectionDialog(new ObservableCollection<UserPlaylist> { pl1, pl2 }, track, trackCount: 5)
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

                // Assert: 複数曲見出し
                Assert.Equal("「Blue Note」ほか 4 曲を追加するプレイリストを選択:", sut.HeaderText);
                Assert.Equal(2, sut.FilteredPlaylists.Count);
                Assert.False(sut.IsEmpty);

                // Act 1: 選択後に絞り込み結果に残る場合は選択状態が維持される
                sut.SelectedPlaylist = pl1;
                Assert.True(sut.CanAdd);

                sut.SearchKeyword = "Jazz";
                Assert.Single(sut.FilteredPlaylists);
                Assert.Same(pl1, sut.SelectedPlaylist);
                Assert.True(sut.CanAdd);

                // Act 2: 選択項目が絞り込みから外れると選択が解除される
                sut.SearchKeyword = "Rock";
                Assert.Single(sut.FilteredPlaylists);
                Assert.Same(pl2, sut.FilteredPlaylists[0].Model);
                Assert.Null(sut.SelectedPlaylist);
                Assert.False(sut.CanAdd);

                // Act 3: 検索ヒット 0 件の Empty State → クリアで全件復帰
                sut.SearchKeyword = "NoMatch";
                Assert.True(sut.IsEmpty);
                Assert.False(sut.HasNoPlaylists);
                Assert.Equal("該当するプレイリストがありません", sut.EmptyTitle);

                sut.SearchKeyword = string.Empty;
                Assert.Equal(2, sut.FilteredPlaylists.Count);
                Assert.False(sut.IsEmpty);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                sut?.Close();
            }

            // Act & Assert: プレイリスト 0 件時の Empty State
            PlaylistSelectionDialog? emptyDialog = null;
            try
            {
                emptyDialog = new PlaylistSelectionDialog(new ObservableCollection<UserPlaylist>(), track)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -2000,
                    Top = -2000,
                    ShowInTaskbar = false,
                    Opacity = 0
                };
                emptyDialog.Resources.MergedDictionaries.Add(themeDict);
                emptyDialog.Show();
                emptyDialog.UpdateLayout();

                Assert.True(emptyDialog.IsEmpty);
                Assert.True(emptyDialog.HasNoPlaylists);
                Assert.Equal("プレイリストがありません", emptyDialog.EmptyTitle);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                emptyDialog?.Close();
            }
        });
    }
}
