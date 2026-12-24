using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="SmartTagsViewModel"/> のタグ編集（単曲／アルバム全曲・オートコンプリート）・
/// タグクラウド選択・AND/OR リアルタイム集計・スマートミックス即時再生・対象曲ピン留めを検証するテストクラス
/// </summary>
public sealed class SmartTagsViewModelTests
{
    private sealed class ImmediateUiDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();
        public void BeginInvoke(Action action) => action();
    }

    private sealed class InMemoryTagRepository : ITagRepository
    {
        private readonly Dictionary<TrackId, List<TagName>> _data = new();

        public System.Threading.Tasks.Task<IReadOnlyList<TagName>> GetTagsByTrackIdAsync(TrackId trackId, System.Threading.CancellationToken cancellationToken = default)
        {
            if (_data.TryGetValue(trackId, out List<TagName>? tags) && tags.Count > 0)
            {
                return System.Threading.Tasks.Task.FromResult<IReadOnlyList<TagName>>(tags.ToArray());
            }

            return System.Threading.Tasks.Task.FromResult<IReadOnlyList<TagName>>(Array.Empty<TagName>());
        }

        public System.Threading.Tasks.Task<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>> GetAllTagAssignmentsAsync(System.Threading.CancellationToken cancellationToken = default)
        {
            var snapshot = _data.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<TagName>)kvp.Value.ToArray());
            return System.Threading.Tasks.Task.FromResult<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>>(snapshot);
        }

        public System.Threading.Tasks.Task<bool> AddTagAsync(TrackId trackId, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty)
            {
                return System.Threading.Tasks.Task.FromResult(false);
            }

            TagName canonical = ResolveCanonical(tag);
            if (!_data.TryGetValue(trackId, out List<TagName>? tags))
            {
                tags = new List<TagName>();
                _data[trackId] = tags;
            }

            if (tags.Contains(canonical))
            {
                return System.Threading.Tasks.Task.FromResult(false);
            }

            tags.Add(canonical);
            return System.Threading.Tasks.Task.FromResult(true);
        }

        public System.Threading.Tasks.Task<int> AddTagToTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (tag.IsEmpty)
            {
                return System.Threading.Tasks.Task.FromResult(0);
            }

            TagName canonical = ResolveCanonical(tag);
            int added = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (AddTagAsync(id, canonical, cancellationToken).GetAwaiter().GetResult())
                {
                    added++;
                }
            }

            return System.Threading.Tasks.Task.FromResult(added);
        }

        public System.Threading.Tasks.Task<bool> RemoveTagAsync(TrackId trackId, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty || !_data.TryGetValue(trackId, out List<TagName>? tags))
            {
                return System.Threading.Tasks.Task.FromResult(false);
            }

            bool removed = tags.Remove(tag);
            if (removed && tags.Count == 0)
            {
                _data.Remove(trackId);
            }

            return System.Threading.Tasks.Task.FromResult(removed);
        }

        public System.Threading.Tasks.Task<int> RemoveTagFromTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, System.Threading.CancellationToken cancellationToken = default)
        {
            if (tag.IsEmpty)
            {
                return System.Threading.Tasks.Task.FromResult(0);
            }

            int removed = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (RemoveTagAsync(id, tag, cancellationToken).GetAwaiter().GetResult())
                {
                    removed++;
                }
            }

            return System.Threading.Tasks.Task.FromResult(removed);
        }

        private TagName ResolveCanonical(TagName tag)
        {
            foreach (List<TagName> tags in _data.Values)
            {
                foreach (TagName existing in tags)
                {
                    if (existing == tag)
                    {
                        return existing;
                    }
                }
            }

            return tag;
        }
    }

    private sealed class InMemoryPlaylistRepository : IPlaylistRepository
    {
        private readonly List<UserPlaylist> _playlists = new();
        public int SaveCallCount { get; private set; }
        public Func<UserPlaylist, CancellationToken, Task>? OnSaveAsync { get; set; }

        public void Seed(params UserPlaylist[] playlists) => _playlists.AddRange(playlists);

        public Task<IReadOnlyList<UserPlaylist>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<UserPlaylist>>(_playlists.ToList());

        public Task<UserPlaylist?> GetByIdAsync(PlaylistId id, CancellationToken cancellationToken = default)
            => Task.FromResult(_playlists.FirstOrDefault(p => p.Id == id));

        public async Task SaveAsync(UserPlaylist playlist, CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            if (OnSaveAsync != null)
            {
                await OnSaveAsync(playlist, cancellationToken);
            }

            _playlists.RemoveAll(p => p.Id == playlist.Id);
            _playlists.Add(playlist);
        }

        public Task ReplaceAllAsync(IReadOnlyList<UserPlaylist> playlists, CancellationToken cancellationToken = default)
        {
            _playlists.Clear();
            _playlists.AddRange(playlists);
            return Task.CompletedTask;
        }

        public Task<UserPlaylist?> UpdateAsync(PlaylistId id, Func<UserPlaylist, bool> updateAction, CancellationToken cancellationToken = default)
        {
            UserPlaylist? existing = _playlists.FirstOrDefault(p => p.Id == id);
            if (existing == null)
            {
                return Task.FromResult<UserPlaylist?>(null);
            }

            updateAction(existing);
            return Task.FromResult<UserPlaylist?>(existing);
        }

        public Task DeleteAsync(PlaylistId id, CancellationToken cancellationToken = default)
        {
            _playlists.RemoveAll(p => p.Id == id);
            return Task.CompletedTask;
        }

        public Task<UserPlaylist?> DeleteAndReturnAsync(PlaylistId id, CancellationToken cancellationToken = default)
        {
            UserPlaylist? existing = _playlists.FirstOrDefault(p => p.Id == id);
            if (existing != null)
            {
                _playlists.Remove(existing);
            }

            return Task.FromResult(existing);
        }
    }

    private static (PlaylistApplicationService PlaylistService, PlaylistViewModel PlaylistVm, InMemoryPlaylistRepository Repo)
        CreatePlaylistContext(IAudioService audioService, IUiDispatcher dispatcher, params Track[] tracks)
    {
        var playlistRepo = new InMemoryPlaylistRepository();
        var trackRepo = new Mock<ITrackRepository>();
        trackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(tracks);
        var favoriteRepo = new Mock<IFavoriteRepository>();
        var metadataExtractor = new Mock<IMetadataExtractor>();
        var eventBus = new InMemoryEventBus();

        var playlistService = new PlaylistApplicationService(playlistRepo, trackRepo.Object, eventBus);
        var libraryService = new LibraryApplicationService(trackRepo.Object, favoriteRepo.Object, metadataExtractor.Object, eventBus);
        var dialogService = new Mock<IDialogService>();
        var playlistVm = new PlaylistViewModel(
            playlistService,
            libraryService,
            audioService,
            eventBus,
            dialogService.Object,
            uiDispatcher: dispatcher);

        return (playlistService, playlistVm, playlistRepo);
    }

    private static Track CreateTrack(string title, string filePath, string album = "Album A", AlbumId? albumId = null)
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(filePath),
            title: title,
            artist: "Artist A",
            album: album,
            duration: TimeSpan.FromSeconds(200),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Electronic",
            isFavorite: false,
            isLossless: true,
            isHiRes: true,
            albumId: albumId);
    }

    private static LibraryViewModel CreateLibraryWithAlbums(IAudioService audioService, params Album[] albums)
    {
        var trackRepo = new Mock<ITrackRepository>();
        var favoriteRepo = new Mock<IFavoriteRepository>();
        var metadataExtractor = new Mock<IMetadataExtractor>();
        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(trackRepo.Object, favoriteRepo.Object, metadataExtractor.Object, eventBus);
        var settingsService = new Mock<ISettingsService>();
        settingsService.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var libraryVm = new LibraryViewModel(libraryService, audioService, settingsService.Object);
        foreach (Album album in albums)
        {
            libraryVm.Albums.Add(album);
            foreach (Track track in album.Tracks)
            {
                libraryVm.Tracks.Add(track);
            }
        }

        return libraryVm;
    }

    /// <summary>
    /// 単曲スコープおよびアルバム全曲スコープを切り替えて、タグの追加・解除が対象範囲へ正しく反映されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AddAndRemoveTag_単曲とアルバム全曲スコープ切替_指定スコープへ正しく反映されること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("Track 1", @"C:\Music\a1.flac", "Night Album", albumId);
        Track track2 = CreateTrack("Track 2", @"C:\Music\a2.flac", "Night Album", albumId);
        var album = new Album("Night Album", "Artist A", 2026, [track1, track2], albumId);

        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub(), libraryVm);

        // Act: 単曲スコープで追加
        sut.EditScope = TagEditScope.Track;
        sut.TagInputText = "#Solo";
        sut.AddTagCommand.Execute(null);

        // Act: アルバム全曲スコープへ切替して一括追加
        sut.EditScope = TagEditScope.Album;
        sut.TagInputText = "AlbumWide";
        sut.AddTagCommand.Execute(null);

        // Assert (追加)
        Assert.Equal(["Solo", "AlbumWide"], tagService.GetTagsForTrack(track1.Id));
        Assert.Equal(["AlbumWide"], tagService.GetTagsForTrack(track2.Id));
        Assert.Equal(string.Empty, sut.TagInputText);

        // Act: アルバム全曲スコープで一括解除
        sut.RemoveTagCommand.Execute("AlbumWide");

        // Assert (解除)
        Assert.Equal(["Solo"], tagService.GetTagsForTrack(track1.Id));
        Assert.Empty(tagService.GetTagsForTrack(track2.Id));
    }

    /// <summary>
    /// 入力欄へ文字を入力するとオートコンプリート候補が表示され、候補選択で即座にタグ追加されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectSuggestionCommand_入力文字列で候補抽出後_候補選択で即座にタグ追加されること()
    {
        // Arrange
        Track track1 = CreateTrack("Track 1", @"C:\Music\1.flac");
        Track track2 = CreateTrack("Track 2", @"C:\Music\2.flac");
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        tagService.AddTagToTracks([track2.Id], "Chillout");
        tagService.AddTagToTracks([track2.Id], "Classic");

        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub());

        // Act: 大文字・小文字を区別して候補抽出されること
        sut.TagInputText = "ch";
        string[] lowerSuggestions = sut.AutocompleteSuggestions.ToArray();
        sut.TagInputText = "Ch";
        string[] suggestionsBeforeSelect = sut.AutocompleteSuggestions.ToArray();
        sut.SelectSuggestionCommand.Execute(suggestionsBeforeSelect[0]);

        // Assert
        Assert.Empty(lowerSuggestions);
        Assert.Equal(["Chillout"], suggestionsBeforeSelect);
        Assert.Contains("Chillout", sut.TargetTrackTags);
        Assert.Equal(string.Empty, sut.TagInputText);
        Assert.Equal(["Classic"], sut.AutocompleteSuggestions);
        Assert.True(sut.HasAutocompleteSuggestions);
    }

    /// <summary>
    /// 検索クエリが空のときも既付与タグを除外して上限 8 件の候補が表示され、
    /// スコープ切替・タグ削除に応じて候補一覧が最新化されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void UpdateAutocompleteSuggestions_空クエリ時_既付与タグを除外して上限8件の候補が表示されること()
    {
        // Arrange
        Track track1 = CreateTrack("Track 1", @"C:\Music\1.flac");
        Track track2 = CreateTrack("Track 2", @"C:\Music\2.flac");
        Track track3 = CreateTrack("Track 3", @"C:\Music\3.flac");
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        tagService.AddTagToTracks([track1.Id, track2.Id, track3.Id], "Pop");
        tagService.AddTagToTracks([track2.Id, track3.Id], "Ambient");
        tagService.AddTagToTracks([track2.Id, track3.Id], "Jazz");
        tagService.AddTagToTracks([track2.Id], "Blues");
        tagService.AddTagToTracks([track2.Id], "Chill");
        tagService.AddTagToTracks([track2.Id], "Drive");
        tagService.AddTagToTracks([track2.Id], "Electro");
        tagService.AddTagToTracks([track2.Id], "Folk");
        tagService.AddTagToTracks([track2.Id], "House");
        tagService.AddTagToTracks([track2.Id], "Indie");

        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub());

        // Act: 初期表示（空クエリ・単曲スコープでは track1 に付与済みの Pop が除外される）
        sut.Refresh();

        // Assert (単曲スコープ)
        Assert.Equal(string.Empty, sut.TagInputText);
        Assert.True(sut.HasAutocompleteSuggestions);
        Assert.Equal(
            ["Ambient", "Jazz", "Blues", "Chill", "Drive", "Electro", "Folk", "House"],
            sut.AutocompleteSuggestions);

        // Act: アルバム全曲スコープへ切替（既付与除外なし・全体上位 8 件）
        sut.EditScope = TagEditScope.Album;

        // Assert (アルバム全曲スコープ)
        Assert.Equal(
            ["Pop", "Ambient", "Jazz", "Blues", "Chill", "Drive", "Electro", "Folk"],
            sut.AutocompleteSuggestions);

        // Act: 単曲スコープに戻して Pop を解除（track2, track3 に残るため使用件数 2 件として候補へ復帰）
        sut.EditScope = TagEditScope.Track;
        sut.RemoveTagCommand.Execute("Pop");

        // Assert (解除後)
        Assert.Equal(
            ["Ambient", "Jazz", "Pop", "Blues", "Chill", "Drive", "Electro", "Folk"],
            sut.AutocompleteSuggestions);
    }

    /// <summary>
    /// タグクラウドで複数タグ選択と AND / OR 切替を行うと一致曲数・リスト名プレビュー・再生可否がリアルタイム更新され、
    /// 実行時にシャッフル再生と規定記号リスト名で連携されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void GenerateSmartMixCommand_複数タグANDOR切替と実行_一致曲数と記号付きリスト名で即再生されること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("T1", @"C:\Music\1.flac", "Alb", albumId);
        Track track2 = CreateTrack("T2", @"C:\Music\2.flac", "Alb", albumId);
        Track track3 = CreateTrack("T3", @"C:\Music\3.flac", "Alb", albumId);
        var album = new Album("Alb", "Artist", 2026, [track1, track2, track3], albumId);

        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository(), _ => 0);
        tagService.AddTagToTracks([track1.Id], "Chill");
        tagService.AddTagToTracks([track2.Id], "Night");
        tagService.AddTagToTracks([track3.Id], "Drive");

        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub(), libraryVm);

        IReadOnlyList<Track>? requestedTracks = null;
        string? requestedName = null;
        sut.PlaybackRequested += (tracks, _, name, _) =>
        {
            requestedTracks = tracks;
            requestedName = name;
        };

        // Act: Chill & Night (AND -> 0 件なので再生ボタン非活性)
        sut.ToggleTagSelectionCommand.Execute("Chill");
        sut.ToggleTagSelectionCommand.Execute("Night");
        bool canExecuteWhenZero = sut.GenerateSmartMixCommand.CanExecute(null);
        int andCount = sut.MatchedTrackCount;
        string andPreview = sut.PreviewSmartMixName;

        // Act: OR へ切替 (2 件一致 -> 再生可能)
        sut.SetMatchModeCommand.Execute(TagMatchMode.Or);
        bool canExecuteWhenOr = sut.GenerateSmartMixCommand.CanExecute(null);
        int orCount = sut.MatchedTrackCount;
        string orPreview = sut.PreviewSmartMixName;

        sut.GenerateSmartMixCommand.Execute(null);

        // Assert
        Assert.Equal(0, andCount);
        Assert.False(canExecuteWhenZero);
        Assert.Equal("#Chill & #Night", andPreview);

        Assert.Equal(2, orCount);
        Assert.True(canExecuteWhenOr);
        Assert.Equal("#Chill | #Night", orPreview);

        Assert.NotNull(requestedTracks);
        Assert.Equal(2, requestedTracks!.Count);
        Assert.Equal("#Chill | #Night", requestedName);
        audioService.Verify(a => a.SetPlaylist(It.Is<List<Track>>(t => t.Count == 2), It.IsAny<Track>()), Times.Once);
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Once);
    }

    /// <summary>
    /// 右クリック選択等で再生中以外の曲を対象に指定した際、対象曲のタグを独立して編集でき、
    /// 「再生中の曲に戻す」で再生中トラックへ復帰できることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SetTargetTrack_再生中以外の曲を指定時_選択曲のタグを編集でき再生中の曲へ戻せること()
    {
        // Arrange
        Track playingTrack = CreateTrack("Playing", @"C:\Music\playing.flac");
        Track selectedTrack = CreateTrack("Selected", @"C:\Music\selected.flac");
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(playingTrack);

        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub());

        // Act
        sut.SetTargetTrack(selectedTrack);
        sut.TagInputText = "Focus";
        sut.AddTagCommand.Execute(null);

        // Assert (選択曲ピン留め状態)
        Assert.Same(selectedTrack, sut.TargetTrack);
        Assert.True(sut.IsShowingNonPlayingTrack);
        Assert.True(sut.CanReturnToPlayingTrack);
        Assert.Equal(["Focus"], tagService.GetTagsForTrack(selectedTrack.Id));
        Assert.Empty(tagService.GetTagsForTrack(playingTrack.Id));

        // Act: 再生中の曲に戻す
        sut.ReturnToPlayingTrackCommand.Execute(null);

        // Assert
        Assert.Same(playingTrack, sut.TargetTrack);
        Assert.False(sut.IsShowingNonPlayingTrack);
        Assert.Empty(sut.TargetTrackTags);
    }

    /// <summary>
    /// 自操作による AddTag / RemoveTag 実行時に、TagsChanged イベント経由の二重 BeginInvoke リフレッシュが抑止されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AddAndRemoveTag_自操作実行時_TagsChanged経由の二重リフレッシュがスケジュールされないこと()
    {
        // Arrange
        Track track = CreateTrack("Song", @"C:\Music\song.flac");
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);

        int beginInvokeCount = 0;
        var dispatcherMock = new Mock<IUiDispatcher>();
        dispatcherMock.Setup(d => d.Invoke(It.IsAny<Action>())).Callback<Action>(a => a());
        dispatcherMock.Setup(d => d.BeginInvoke(It.IsAny<Action>())).Callback<Action>(a =>
        {
            beginInvokeCount++;
            a();
        });

        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        using var sut = new SmartTagsViewModel(tagService, audioService.Object, dispatcherMock.Object);
        sut.IsActiveView = true;

        // Act
        sut.TagInputText = "Chill";
        sut.AddTagCommand.Execute(null);
        sut.RemoveTagCommand.Execute("Chill");

        // Assert
        Assert.Equal(0, beginInvokeCount);
        Assert.Empty(sut.TargetTrackTags);
    }

    /// <summary>
    /// コンストラクタ実行時には同期集計を行わず、初回表示遷移（IsActiveView = true）時にタグ一覧が反映されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void Constructor_コンストラクタ実行時_同期集計せず初回表示遷移時にタグ一覧が反映されること()
    {
        // Arrange
        Track track = CreateTrack("Lazy Tag Song", @"C:\Music\lazy_tag.flac");
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        tagService.AddTagToTracks([track.Id], "NightDrive");

        // Act 1: コンストラクタ直後はタグクラウド・対象曲タグとも未集計であること
        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub());
        int cloudCountAfterCtor = sut.TagCloudItems.Count;
        int targetTagCountAfterCtor = sut.TargetTrackTags.Count;

        // Act 2: 初回表示遷移時にタグ一覧が反映されること
        sut.IsActiveView = true;

        // Assert
        Assert.Equal(0, cloudCountAfterCtor);
        Assert.Equal(0, targetTagCountAfterCtor);
        Assert.Single(sut.TagCloudItems);
        Assert.Equal(["NightDrive"], sut.TargetTrackTags.ToArray());
    }

    /// <summary>
    /// スマートミックス生成および単一タグからのスマートミックス再生開始時に IToastService.ShowSuccess が発行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void GenerateSmartMixおよびPlaySmartMixForTag_再生開始時_IToastServiceでSuccessトーストが発行されること()
    {
        // Arrange
        Track track = CreateTrack("Drive Song", @"C:\Music\drive.flac");
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        tagService.AddTagToTracks([track.Id], "NightDrive");
        using var toastService = new FakeToastService();

        using var sut = new SmartTagsViewModel(
            tagService,
            audioService.Object,
            new ImmediateUiDispatcherStub(),
            toastService: toastService);
        sut.IsActiveView = true;

        // Act 1: タグ選択してスマートミックス生成・再生
        sut.ToggleTagSelectionCommand.Execute("NightDrive");
        sut.GenerateSmartMix();

        // Act 2: 単一タグ即時再生
        bool played = sut.PlaySmartMixForTag("NightDrive");

        // Assert
        Assert.True(played);
        Assert.Equal(2, toastService.Calls.Count);
        Assert.All(toastService.Calls, c =>
        {
            Assert.Equal(ToastType.Success, c.Type);
            Assert.Contains("スマートミックス", c.Message);
            Assert.Contains("1 曲", c.Message);
        });
    }

    /// <summary>
    /// タグパネル表示中に外部プロセス相当の JsonTagRepository から TrackTags.json が更新された場合、
    /// SyncFromRepository() でタグクラウド・対象曲タグ・選択中タグ（削除済みタグの自動解除含む）が即時同期されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void SyncFromRepository_表示中に外部更新された場合_タグクラウドと対象曲タグおよび選択解除が即時反映されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorSmartTagSyncTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new DataDirectoryProvider(tempDir);
            var wpfTagRepo = new JsonTagRepository(dataDirProvider, JsonFileLockHelper.Default);
            var mcpTagRepo = new JsonTagRepository(dataDirProvider, JsonFileLockHelper.Default);

            var wpfTagService = new SmartTagsApplicationService(wpfTagRepo);
            var mcpTagService = new SmartTagsApplicationService(mcpTagRepo);

            Track track = CreateTrack("External Sync Song", @"C:\Music\ext_sync.flac");
            wpfTagService.AddTagToTracks([track.Id], "OldTag");

            var audioService = new Mock<IAudioService>();
            audioService.SetupGet(a => a.CurrentTrack).Returns(track);

            using var sut = new SmartTagsViewModel(
                wpfTagService,
                audioService.Object,
                new ImmediateUiDispatcherStub());
            sut.IsActiveView = true;
            sut.ToggleTagSelectionCommand.Execute("OldTag");
            Assert.Contains("OldTag", sut.SelectedTags);
            Assert.Equal(["OldTag"], sut.TargetTrackTags.ToArray());

            // 外部プロセス（MCP 相当）で OldTag を削除し、NewMcpTag を付与
            mcpTagService.RemoveTagFromTracks([track.Id], "OldTag");
            mcpTagService.AddTagToTracks([track.Id], "NewMcpTag");

            // Act
            sut.SyncFromRepository();

            // Assert
            Assert.Equal(["NewMcpTag"], sut.TargetTrackTags.ToArray());
            Assert.Single(sut.TagCloudItems);
            Assert.Equal("NewMcpTag", sut.TagCloudItems[0].TagName);
            Assert.Empty(sut.SelectedTags);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// タグパネル非表示中に SyncFromRepository() が呼ばれた場合、即時再描画を遅延し、次回 IsActiveView = true 切替時に最新状態が反映されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void SyncFromRepository_非表示中は遅延予約し次回IsActiveView有効化時に最新状態が反映されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorSmartTagDeferredTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new DataDirectoryProvider(tempDir);
            var wpfTagRepo = new JsonTagRepository(dataDirProvider, JsonFileLockHelper.Default);
            var mcpTagRepo = new JsonTagRepository(dataDirProvider, JsonFileLockHelper.Default);

            var wpfTagService = new SmartTagsApplicationService(wpfTagRepo);
            var mcpTagService = new SmartTagsApplicationService(mcpTagRepo);

            Track track = CreateTrack("Deferred Sync Song", @"C:\Music\deferred_sync.flac");
            var audioService = new Mock<IAudioService>();
            audioService.SetupGet(a => a.CurrentTrack).Returns(track);

            using var sut = new SmartTagsViewModel(
                wpfTagService,
                audioService.Object,
                new ImmediateUiDispatcherStub());
            sut.IsActiveView = true;
            Assert.Empty(sut.TagCloudItems);

            // 非表示へ切替後に MCP 側でタグ追加 → SyncFromRepository() 実行
            sut.IsActiveView = false;
            mcpTagService.AddTagToTracks([track.Id], "DeferredTag");
            sut.SyncFromRepository();

            // 非表示中はまだ UI コレクションを再描画しない
            Assert.Empty(sut.TagCloudItems);

            // Act: タグパネル再表示
            sut.IsActiveView = true;

            // Assert
            Assert.Single(sut.TagCloudItems);
            Assert.Equal("DeferredTag", sut.TagCloudItems[0].TagName);
            Assert.Equal(["DeferredTag"], sut.TargetTrackTags.ToArray());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// タグクラウド・選択状態・AND/OR フィルタリングで、大文字・小文字のみ異なるタグ（Chill / chill）が
    /// 別個のタグとして独立表示・集計・選択・抽出されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void タグクラウドと選択状態_Chillとchillが大文字小文字区別で別タグとして独立管理されること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("Track 1", @"C:\Music\case1.flac", "Case Album", albumId);
        Track track2 = CreateTrack("Track 2", @"C:\Music\case2.flac", "Case Album", albumId);
        var album = new Album("Case Album", "Artist A", 2026, [track1, track2], albumId);

        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub(), libraryVm);
        sut.IsActiveView = true;

        // Act 1: 1 曲目に '  Chill  '、2 曲目に 'chill' を登録
        sut.TagInputText = "  Chill  ";
        sut.AddTagCommand.Execute(null);
        sut.TagInputText = "  Chill  ";
        sut.AddTagCommand.Execute(null);
        sut.SetTargetTrack(track2);
        sut.TagInputText = "chill";
        sut.AddTagCommand.Execute(null);

        // Assert 1: 2 つの別タグ #Chill (1) / #chill (1) として集計され、コードポイント順 ('C' < 'c')
        Assert.Equal(2, sut.TagCloudItems.Count);
        Assert.Equal("Chill", sut.TagCloudItems[0].TagName);
        Assert.Equal(1, sut.TagCloudItems[0].TrackCount);
        Assert.Equal("chill", sut.TagCloudItems[1].TagName);
        Assert.Equal(1, sut.TagCloudItems[1].TrackCount);
        Assert.Equal(["Chill"], tagService.GetTagsForTrack(track1.Id));
        Assert.Equal(["chill"], tagService.GetTagsForTrack(track2.Id));

        // Act 2: "Chill" のみ選択すると "Chill" のチップだけが選択状態となり 1 曲一致
        sut.ToggleTagSelectionCommand.Execute("Chill");
        Assert.True(sut.TagCloudItems[0].IsSelected);
        Assert.False(sut.TagCloudItems[1].IsSelected);
        Assert.Equal(1, sut.MatchedTrackCount);

        // Act 3: "chill" も追加選択すると AND は 0 曲、OR は 2 曲
        sut.ToggleTagSelectionCommand.Execute("chill");
        Assert.Equal(2, sut.SelectedTags.Count);
        Assert.Equal(0, sut.MatchedTrackCount);
        sut.SetMatchModeCommand.Execute(TagMatchMode.Or);
        Assert.Equal(2, sut.MatchedTrackCount);
    }

    /// <summary>
    /// タグ未選択時および一致曲数 0 件時に SaveSmartMixAsPlaylistCommand.CanExecute が false になり、
    /// 条件一致 1 曲以上で true に遷移することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SaveSmartMixAsPlaylistCommand_タグ未選択および一致曲0件時_CanExecuteがfalseであること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("T1", @"C:\Music\save_can1.flac", "Alb", albumId);
        Track track2 = CreateTrack("T2", @"C:\Music\save_can2.flac", "Alb", albumId);
        var album = new Album("Alb", "Artist", 2026, [track1, track2], albumId);

        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository());
        tagService.AddTagToTracks([track1.Id], "Chill");
        tagService.AddTagToTracks([track2.Id], "Night");

        using var sut = new SmartTagsViewModel(tagService, audioService.Object, new ImmediateUiDispatcherStub(), libraryVm);
        sut.IsActiveView = true;

        // Assert 1: タグ未選択時は非活性
        Assert.False(sut.CanSaveSmartMixAsPlaylist);
        Assert.False(sut.SaveSmartMixAsPlaylistCommand.CanExecute(null));

        // Act 2: Chill & Night (AND -> 0 曲一致)
        sut.ToggleTagSelectionCommand.Execute("Chill");
        sut.ToggleTagSelectionCommand.Execute("Night");

        // Assert 2: 一致 0 曲時は非活性
        Assert.Equal(0, sut.MatchedTrackCount);
        Assert.False(sut.CanSaveSmartMixAsPlaylist);
        Assert.False(sut.SaveSmartMixAsPlaylistCommand.CanExecute(null));

        // Act 3: OR へ切替 (2 曲一致)
        sut.SetMatchModeCommand.Execute(TagMatchMode.Or);

        // Assert 3: 一致 1 曲以上で活性
        Assert.Equal(2, sut.MatchedTrackCount);
        Assert.True(sut.CanSaveSmartMixAsPlaylist);
        Assert.True(sut.SaveSmartMixAsPlaylistCommand.CanExecute(null));
    }

    /// <summary>
    /// スマートミックス保存成功時に、一致楽曲を含む通常プレイリストが作成され、
    /// 成功トースト通知およびプレイリスト一覧最新化が行われることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveSmartMixAsPlaylistAsync_保存成功時_プレイリスト永続化とトースト通知と一覧最新化が行われること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("T1", @"C:\Music\save_ok1.flac", "Alb", albumId);
        Track track2 = CreateTrack("T2", @"C:\Music\save_ok2.flac", "Alb", albumId);
        Track track3 = CreateTrack("T3", @"C:\Music\save_ok3.flac", "Alb", albumId);
        var album = new Album("Alb", "Artist", 2026, [track1, track2, track3], albumId);

        var dispatcher = new ImmediateUiDispatcherStub();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        var (playlistService, playlistVm, playlistRepo) = CreatePlaylistContext(audioService.Object, dispatcher, track1, track2, track3);
        using var _ = playlistVm;
        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository(), playlistService, _ => 0);
        tagService.AddTagToTracks([track1.Id, track2.Id], "Chill");
        tagService.AddTagToTracks([track3.Id], "Drive");
        using var toastService = new FakeToastService();

        using var sut = new SmartTagsViewModel(
            tagService,
            audioService.Object,
            dispatcher,
            libraryVm,
            toastService,
            playlistVm);
        sut.IsActiveView = true;
        sut.ToggleTagSelectionCommand.Execute("Chill");

        // Act
        UserPlaylist? saved = await sut.SaveSmartMixAsPlaylistAsync();

        // Assert
        Assert.NotNull(saved);
        Assert.Equal("Smart Mix: #Chill", saved!.Name);
        Assert.Equal(2, saved.TrackIds.Count);
        Assert.Equal(
            new[] { track1.Id, track2.Id }.OrderBy(x => x.Value),
            saved.TrackIds.OrderBy(x => x.Value));
        Assert.Equal(1, playlistRepo.SaveCallCount);
        Assert.Contains(playlistVm.UserPlaylists, p => p.Id == saved.Id && p.Name == "Smart Mix: #Chill");
        Assert.Contains(playlistVm.FilteredPlaylists, p => p.Model.Id == saved.Id);
        Assert.False(sut.IsSavingSmartMix);
        Assert.True(sut.CanSaveSmartMixAsPlaylist);

        Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Success, toastService.Calls[0].Type);
        Assert.Equal("プレイリスト「Smart Mix: #Chill」（2 曲）を保存しました", toastService.Calls[0].Message);
    }

    /// <summary>
    /// 同名プレイリストが既に存在する場合（大文字・小文字違いを含む）は重複保存せず、
    /// Warning トースト通知で安全にスキップすることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveSmartMixAsPlaylistAsync_同名プレイリストが既に存在する場合_重複保存せずWarningトーストを発行すること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("T1", @"C:\Music\save_dup1.flac", "Alb", albumId);
        var album = new Album("Alb", "Artist", 2026, [track1], albumId);

        var dispatcher = new ImmediateUiDispatcherStub();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        var (playlistService, playlistVm, playlistRepo) = CreatePlaylistContext(audioService.Object, dispatcher, track1);
        using var _ = playlistVm;
        playlistRepo.Seed(new UserPlaylist(PlaylistId.New(), "smart mix: #chill", [track1.Id]));

        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository(), playlistService);
        tagService.AddTagToTracks([track1.Id], "Chill");
        using var toastService = new FakeToastService();

        using var sut = new SmartTagsViewModel(
            tagService,
            audioService.Object,
            dispatcher,
            libraryVm,
            toastService,
            playlistVm);
        sut.IsActiveView = true;
        sut.ToggleTagSelectionCommand.Execute("Chill");

        // Act
        UserPlaylist? saved = await sut.SaveSmartMixAsPlaylistAsync();

        // Assert
        Assert.Null(saved);
        Assert.Equal(0, playlistRepo.SaveCallCount);
        Assert.False(sut.IsSavingSmartMix);
        Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Warning, toastService.Calls[0].Type);
        Assert.Contains("既に存在します", toastService.Calls[0].Message);
    }

    /// <summary>
    /// プレイリスト保存処理で例外が発生した際、例外を外部へ漏らさず Error トーストを発行し、
    /// 保存中フラグが確実に解除されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveSmartMixAsPlaylistAsync_保存処理で例外発生時_Errorトーストを発行し保存中状態が解除されること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("T1", @"C:\Music\save_err1.flac", "Alb", albumId);
        var album = new Album("Alb", "Artist", 2026, [track1], albumId);

        var dispatcher = new ImmediateUiDispatcherStub();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        var (playlistService, playlistVm, playlistRepo) = CreatePlaylistContext(audioService.Object, dispatcher, track1);
        using var _ = playlistVm;
        playlistRepo.OnSaveAsync = (_, _) => throw new IOException("disk full");

        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository(), playlistService);
        tagService.AddTagToTracks([track1.Id], "Chill");
        using var toastService = new FakeToastService();

        using var sut = new SmartTagsViewModel(
            tagService,
            audioService.Object,
            dispatcher,
            libraryVm,
            toastService,
            playlistVm);
        sut.IsActiveView = true;
        sut.ToggleTagSelectionCommand.Execute("Chill");

        // Act
        UserPlaylist? saved = await sut.SaveSmartMixAsPlaylistAsync();

        // Assert
        Assert.Null(saved);
        Assert.False(sut.IsSavingSmartMix);
        Assert.True(sut.CanSaveSmartMixAsPlaylist);
        Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Error, toastService.Calls[0].Type);
        Assert.False(string.IsNullOrWhiteSpace(toastService.Calls[0].Message));
    }

    /// <summary>
    /// プレイリスト保存実行中は二重実行が防止され（IsSavingSmartMix == true / CanExecute == false）、
    /// 完了後に再び実行可能状態へ戻ることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveSmartMixAsPlaylistAsync_保存実行中_二重実行が防止され完了後に復帰すること()
    {
        // Arrange
        var albumId = AlbumId.New();
        Track track1 = CreateTrack("T1", @"C:\Music\save_reentry1.flac", "Alb", albumId);
        var album = new Album("Alb", "Artist", 2026, [track1], albumId);

        var dispatcher = new ImmediateUiDispatcherStub();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track1);

        var saveStartedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSaveTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var (playlistService, playlistVm, playlistRepo) = CreatePlaylistContext(audioService.Object, dispatcher, track1);
        using var _ = playlistVm;
        playlistRepo.OnSaveAsync = async (_, _) =>
        {
            saveStartedTcs.TrySetResult(true);
            await releaseSaveTcs.Task;
        };

        using var libraryVm = CreateLibraryWithAlbums(audioService.Object, album);
        var tagService = new SmartTagsApplicationService(new InMemoryTagRepository(), playlistService);
        tagService.AddTagToTracks([track1.Id], "Chill");
        using var toastService = new FakeToastService();

        using var sut = new SmartTagsViewModel(
            tagService,
            audioService.Object,
            dispatcher,
            libraryVm,
            toastService,
            playlistVm);
        sut.IsActiveView = true;
        sut.ToggleTagSelectionCommand.Execute("Chill");

        // Act 1: 1 回目を開始して保存処理中で待機
        Task<UserPlaylist?> firstTask = sut.SaveSmartMixAsPlaylistAsync();
        await saveStartedTcs.Task;

        bool isSavingDuringFlight = sut.IsSavingSmartMix;
        bool canExecuteDuringFlight = sut.SaveSmartMixAsPlaylistCommand.CanExecute(null);
        UserPlaylist? secondResult = await sut.SaveSmartMixAsPlaylistAsync();

        // Act 2: 保存完了を開放
        releaseSaveTcs.TrySetResult(true);
        UserPlaylist? firstResult = await firstTask;

        // Assert
        Assert.True(isSavingDuringFlight);
        Assert.False(canExecuteDuringFlight);
        Assert.Null(secondResult);
        Assert.NotNull(firstResult);
        Assert.Equal(1, playlistRepo.SaveCallCount);
        Assert.False(sut.IsSavingSmartMix);
        Assert.True(sut.CanSaveSmartMixAsPlaylist);
    }
}
