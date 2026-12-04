using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="CommandPaletteViewModel"/> の3モード検索・実行・キーボード選択遷移・件数上限・ショートカット競合抑止を検証するテストクラス
/// </summary>
public sealed class CommandPaletteViewModelTests
{
    /// <summary>
    /// 通常モードの検索入力で楽曲・アルバム・アーティスト・プレイリストが横断絞り込みされ、確定時に各コールバックが呼ばれてパレットが閉じることを検証します
    /// </summary>
    [Fact]
    public void 通常検索_キーワード入力と確定実行_4種別すべてが横断検索でき対応コールバックが呼ばれること()
    {
        // Arrange
        var track = new Track { Title = "Midnight Jazz", Artist = "Blue Quartet", Album = "Night Session", FilePath = @"C:\music\midnight.flac" };
        var album = new Album { Title = "Night Session", Artist = "Blue Quartet", Tracks = new() { track } };
        var playlist = new UserPlaylist(PlaylistId.New(), "Night Drive Mix", [track.Id]);

        Track? selectedTrack = null;
        Album? selectedAlbum = null;
        string? selectedArtist = null;
        UserPlaylist? selectedPlaylist = null;

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => [track],
            albumsProvider: () => [album],
            playlistsProvider: () => [playlist],
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => Array.Empty<CommandPaletteActionDescriptor>(),
            onTrackSelected: t => selectedTrack = t,
            onAlbumSelected: a => selectedAlbum = a,
            onArtistSelected: ar => selectedArtist = ar,
            onPlaylistSelected: p => selectedPlaylist = p,
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.Zero);

        // Act & Assert: 通常モードで "Night" を検索するとプレイリスト・アルバム・楽曲がヒットする
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = "Night";
        Assert.Equal(CommandPaletteMode.Search, sut.CurrentMode);
        Assert.Equal("検索", sut.ModeBadgeText);
        Assert.Contains(sut.Results, r => r.Kind == CommandPaletteItemKind.Playlist && r.Title == "Night Drive Mix");
        Assert.Contains(sut.Results, r => r.Kind == CommandPaletteItemKind.Album && r.Title == "Night Session");
        Assert.Contains(sut.Results, r => r.Kind == CommandPaletteItemKind.Track && r.Title == "Midnight Jazz");

        // Act & Assert: 楽曲項目を確定すると再生コールバックが呼ばれて閉じる
        var trackItem = sut.Results.First(r => r.Kind == CommandPaletteItemKind.Track);
        Assert.True(sut.ExecuteItem(trackItem));
        Assert.Same(track, selectedTrack);
        Assert.False(sut.IsOpen);

        // Act & Assert: アルバム確定
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = "Night Session";
        var albumItem = sut.Results.First(r => r.Kind == CommandPaletteItemKind.Album);
        Assert.True(sut.ExecuteItem(albumItem));
        Assert.Same(album, selectedAlbum);

        // Act & Assert: アーティスト確定
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = "Blue Quartet";
        var artistItem = sut.Results.First(r => r.Kind == CommandPaletteItemKind.Artist);
        Assert.True(sut.ExecuteItem(artistItem));
        Assert.Equal("Blue Quartet", selectedArtist);

        // Act & Assert: プレイリスト確定
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = "Night Drive";
        var playlistItem = sut.Results.First(r => r.Kind == CommandPaletteItemKind.Playlist);
        Assert.True(sut.ExecuteItem(playlistItem));
        Assert.Same(playlist, selectedPlaylist);
    }

    /// <summary>
    /// コマンドモード（&gt; / ＞ プレフィックス）で実行可能コマンドのみが絞り込まれ、確定時にアクションが実行されることを検証します
    /// </summary>
    [Theory]
    [InlineData(">テーマ")]
    [InlineData("＞テーマ")]
    public void コマンドモード_プレフィックス入力と確定実行_該当コマンドが絞り込み実行され実行不可コマンドは除外されること(string query)
    {
        // Arrange
        int themeToggleCount = 0;
        int disabledRunCount = 0;

        CommandPaletteActionDescriptor[] commands =
        [
            new()
            {
                Id = "cmd:theme",
                Title = "テーマを切り替え (Dark / Light)",
                Subtitle = "外観",
                Keywords = "theme dark light",
                Execute = () => themeToggleCount++
            },
            new()
            {
                Id = "cmd:disabled",
                Title = "テーマ無効コマンド",
                Subtitle = "無効",
                CanExecute = () => false,
                Execute = () => disabledRunCount++
            }
        ];

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => Array.Empty<Track>(),
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => commands,
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.Zero);

        // Act
        sut.Open(CommandPaletteMode.Command);
        sut.QueryText = query;

        // Assert
        Assert.Equal(CommandPaletteMode.Command, sut.CurrentMode);
        Assert.Equal("コマンド", sut.ModeBadgeText);
        Assert.Single(sut.Results);
        Assert.Equal("cmd:theme", sut.Results[0].Id);

        // Act: 選択中コマンドを実行
        sut.ExecuteSelectedCommand.Execute(null);

        // Assert
        Assert.Equal(1, themeToggleCount);
        Assert.Equal(0, disabledRunCount);
        Assert.False(sut.IsOpen);
    }

    /// <summary>
    /// タグモード（# / ＃ プレフィックス）でスマートタグが絞り込まれ、確定時にタグコールバックが呼ばれることを検証します
    /// </summary>
    [Theory]
    [InlineData("#作業用", "作業用BGM")]
    [InlineData("＃ジャズ", "ジャズ")]
    public void タグモード_プレフィックス入力と確定実行_一致タグが絞り込まれスマートミックス起動コールバックが呼ばれること(
        string query,
        string expectedTag)
    {
        // Arrange
        string? executedTag = null;
        (string TagName, int TrackCount)[] tags =
        [
            ("作業用BGM", 12),
            ("ジャズ", 8),
            ("ランニング", 5)
        ];

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => Array.Empty<Track>(),
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => tags,
            commandsProvider: () => Array.Empty<CommandPaletteActionDescriptor>(),
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: tag => executedTag = tag,
            searchDebounceDelay: TimeSpan.Zero);

        // Act
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = query;

        // Assert
        Assert.Equal(CommandPaletteMode.Tag, sut.CurrentMode);
        Assert.Equal("タグ", sut.ModeBadgeText);
        Assert.Single(sut.Results);
        Assert.Equal("#" + expectedTag, sut.Results[0].Title);

        // Act
        sut.ExecuteSelectedCommand.Execute(null);

        // Assert
        Assert.Equal(expectedTag, executedTag);
        Assert.False(sut.IsOpen);
    }

    /// <summary>
    /// 上下キーによる選択移動が先頭・末尾で循環し、候補0件時にも安全に無操作となることを検証します
    /// </summary>
    [Fact]
    public void キーボード選択遷移_上下移動実行時_先頭と末尾で循環し空候補時も例外が発生しないこと()
    {
        // Arrange
        Track[] tracks =
        [
            new Track { Title = "Track A", Artist = "Artist", FilePath = @"C:\a.flac" },
            new Track { Title = "Track B", Artist = "Artist", FilePath = @"C:\b.flac" },
            new Track { Title = "Track C", Artist = "Artist", FilePath = @"C:\c.flac" }
        ];

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => tracks,
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => Array.Empty<CommandPaletteActionDescriptor>(),
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.Zero);

        // Act & Assert: 候補あり時の循環移動
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = "Track";
        Assert.Equal(3, sut.Results.Count);
        Assert.Equal(0, sut.SelectedIndex);

        sut.MoveSelectionUp();
        Assert.Equal(2, sut.SelectedIndex);
        Assert.Same(sut.Results[2], sut.SelectedItem);

        sut.MoveSelectionDown();
        Assert.Equal(0, sut.SelectedIndex);
        Assert.Same(sut.Results[0], sut.SelectedItem);

        sut.MoveSelectionDown();
        Assert.Equal(1, sut.SelectedIndex);

        // Act & Assert: 一致なし時
        sut.QueryText = "存在しない曲名XYZ";
        Assert.Empty(sut.Results);
        Assert.Equal(-1, sut.SelectedIndex);
        Assert.Null(sut.SelectedItem);
        Assert.True(sut.IsEmptyStateVisible);
        Assert.Equal("一致する候補がありません", sut.EmptyStateMessage);
        Assert.Equal("0 件", sut.StatusSummaryText);

        sut.MoveSelectionUp();
        sut.MoveSelectionDown();
        Assert.Equal(-1, sut.SelectedIndex);
        Assert.False(sut.ExecuteItem(sut.SelectedItem));
    }

    /// <summary>
    /// 50件を超える候補が一致した場合に最大50件へ制限され、総一致件数がステータスサマリに表示されることを検証します
    /// </summary>
    [Fact]
    public void 検索件数上限_120件一致時_上位50件へ制限され総一致件数サマリが表示されること()
    {
        // Arrange
        Track[] tracks = Enumerable.Range(1, 120)
            .Select(i => new Track
            {
                Title = $"Symphony No.{i:D3}",
                Artist = "Orchestra",
                FilePath = $@"C:\music\symphony_{i:D3}.flac"
            })
            .ToArray();

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => tracks,
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => Array.Empty<CommandPaletteActionDescriptor>(),
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.Zero);

        // Act
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = "Symphony";

        // Assert
        Assert.Equal(CommandPaletteViewModel.MaxResultCount, sut.Results.Count);
        Assert.Equal("上位 50 件を表示（全 120 件一致）", sut.StatusSummaryText);
    }

    /// <summary>
    /// デバウンス付き非同期検索で連続入力された場合、最終入力に一致する候補のみが反映されることを検証します
    /// </summary>
    [Fact]
    public async Task デバウンス検索_連続入力時_最新クエリの結果のみが非同期で反映されること()
    {
        // Arrange
        Track[] tracks =
        [
            new Track { Title = "Alpha Song", Artist = "Artist A", FilePath = @"C:\alpha.flac" },
            new Track { Title = "Omega Song", Artist = "Artist O", FilePath = @"C:\omega.flac" }
        ];

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => tracks,
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => Array.Empty<CommandPaletteActionDescriptor>(),
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.FromMilliseconds(30));

        // Act
        sut.Open(CommandPaletteMode.Search);
        sut.QueryText = "Alpha";
        sut.QueryText = "Omega";

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline
            && !(sut.Results.Count == 1 && sut.Results[0].Title == "Omega Song"))
        {
            await Task.Delay(15);
        }

        // Assert
        Assert.Single(sut.Results);
        Assert.Equal("Omega Song", sut.Results[0].Title);
    }

    /// <summary>
    /// MainWindow のコマンドパレットキー判定が Ctrl+K / Ctrl+Shift+P / 矢印 / Enter / Esc を処理し、表示中の Space 等をメディアショートカットから保護することを検証します
    /// </summary>
    [Fact]
    public void HandleCommandPaletteKeyInput_ショートカットおよび表示中キー入力_期待通りの結果と競合抑止を返すこと()
    {
        // Arrange
        int executedCount = 0;
        CommandPaletteActionDescriptor[] commands =
        [
            new() { Id = "cmd:1", Title = "First Command", Execute = () => executedCount++ },
            new() { Id = "cmd:2", Title = "Second Command", Execute = () => executedCount += 10 }
        ];

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => Array.Empty<Track>(),
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => commands,
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.Zero);

        // Act & Assert: 閉じた状態の Space は通常ショートカットへ委譲
        Assert.Equal(
            MainWindow.CommandPaletteKeyHandlingResult.NotHandled,
            MainWindow.HandleCommandPaletteKeyInput(Key.Space, ModifierKeys.None, sut));

        // Act & Assert: Ctrl+K で通常検索モードを開く
        Assert.Equal(
            MainWindow.CommandPaletteKeyHandlingResult.Handled,
            MainWindow.HandleCommandPaletteKeyInput(Key.K, ModifierKeys.Control, sut));
        Assert.True(sut.IsOpen);
        Assert.Equal(CommandPaletteMode.Search, sut.CurrentMode);

        // Act & Assert: パレット表示中の Space はメディアショートカットを発火させず文字入力へ通過
        Assert.Equal(
            MainWindow.CommandPaletteKeyHandlingResult.PassToTextInput,
            MainWindow.HandleCommandPaletteKeyInput(Key.Space, ModifierKeys.None, sut));

        // Act & Assert: Ctrl+Shift+P でコマンドモードへ切替
        Assert.Equal(
            MainWindow.CommandPaletteKeyHandlingResult.Handled,
            MainWindow.HandleCommandPaletteKeyInput(Key.P, ModifierKeys.Control | ModifierKeys.Shift, sut));
        Assert.Equal(CommandPaletteMode.Command, sut.CurrentMode);
        Assert.Equal(0, sut.SelectedIndex);

        // Act & Assert: Down → Enter で 2 番目のコマンドを実行して閉じる
        Assert.Equal(
            MainWindow.CommandPaletteKeyHandlingResult.Handled,
            MainWindow.HandleCommandPaletteKeyInput(Key.Down, ModifierKeys.None, sut));
        Assert.Equal(1, sut.SelectedIndex);

        Assert.Equal(
            MainWindow.CommandPaletteKeyHandlingResult.Handled,
            MainWindow.HandleCommandPaletteKeyInput(Key.Enter, ModifierKeys.None, sut));
        Assert.Equal(10, executedCount);
        Assert.False(sut.IsOpen);

        // Act & Assert: 再度開いて Esc で閉じる
        MainWindow.HandleCommandPaletteKeyInput(Key.K, ModifierKeys.Control, sut);
        Assert.True(sut.IsOpen);
        Assert.Equal(
            MainWindow.CommandPaletteKeyHandlingResult.Handled,
            MainWindow.HandleCommandPaletteKeyInput(Key.Escape, ModifierKeys.None, sut));
        Assert.False(sut.IsOpen);
    }

    /// <summary>
    /// 日本語 IME 変換処理中（isImeProcessed=true）の Enter / 上下矢印 / Esc がコマンドパレットに横取りされず、
    /// 候補誤実行・選択移動・クローズが発生しないことを検証します
    /// </summary>
    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Down)]
    [InlineData(Key.Up)]
    [InlineData(Key.Escape)]
    public void HandleCommandPaletteKeyInput_IME変換処理中キー入力時_横取りせず文字入力へ通過すること(Key imeResolvedKey)
    {
        // Arrange
        int executedCount = 0;
        CommandPaletteActionDescriptor[] commands =
        [
            new() { Id = "cmd:1", Title = "First Command", Execute = () => executedCount++ },
            new() { Id = "cmd:2", Title = "Second Command", Execute = () => executedCount += 10 }
        ];

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => Array.Empty<Track>(),
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => commands,
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.Zero);

        sut.Open(CommandPaletteMode.Command);
        Assert.True(sut.IsOpen);
        Assert.Equal(0, sut.SelectedIndex);

        // Act
        MainWindow.CommandPaletteKeyHandlingResult result = MainWindow.HandleCommandPaletteKeyInput(
            imeResolvedKey,
            ModifierKeys.None,
            sut,
            isImeProcessed: true);

        // Assert
        Assert.Equal(MainWindow.CommandPaletteKeyHandlingResult.PassToTextInput, result);
        Assert.True(sut.IsOpen);
        Assert.Equal(0, sut.SelectedIndex);
        Assert.Equal(0, executedCount);
    }

    /// <summary>
    /// デバウンス付き非同期コマンド検索時に CanExecute がバックグラウンドスレッドではなく呼び出し元スレッドで事前評価されることを検証します
    /// </summary>
    [Fact]
    public async Task デバウンスコマンド検索_非同期実行時_CanExecuteが呼び出し元スレッドで事前評価されること()
    {
        // Arrange
        int callingThreadId = Environment.CurrentManagedThreadId;
        var evaluatedThreadIds = new List<int>();
        CommandPaletteActionDescriptor[] commands =
        [
            new()
            {
                Id = "cmd:theme",
                Title = "テーマ切替",
                CanExecute = () =>
                {
                    evaluatedThreadIds.Add(Environment.CurrentManagedThreadId);
                    return true;
                },
                Execute = () => { }
            }
        ];

        using var sut = new CommandPaletteViewModel(
            tracksProvider: () => Array.Empty<Track>(),
            albumsProvider: () => Array.Empty<Album>(),
            playlistsProvider: () => Array.Empty<UserPlaylist>(),
            tagsProvider: () => Array.Empty<(string, int)>(),
            commandsProvider: () => commands,
            onTrackSelected: _ => { },
            onAlbumSelected: _ => { },
            onArtistSelected: _ => { },
            onPlaylistSelected: _ => { },
            onTagSelected: _ => { },
            searchDebounceDelay: TimeSpan.FromMilliseconds(20));

        // Act
        sut.Open(CommandPaletteMode.Command);
        evaluatedThreadIds.Clear();
        sut.QueryText = ">テーマ";

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && sut.Results.Count != 1)
        {
            await Task.Delay(15);
        }

        // Assert
        Assert.Single(sut.Results);
        Assert.NotEmpty(evaluatedThreadIds);
        Assert.All(evaluatedThreadIds, id => Assert.Equal(callingThreadId, id));
    }
}
