using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// RecentViewModelの履歴記録・重複制御・上限トリミング・検索・削除・再生・ライブラリ同期を検証するテストクラス
/// </summary>
public sealed class RecentViewModelTests : IDisposable
{
    private readonly List<IDisposable> _disposables = new();

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (IDisposable disposable in _disposables)
        {
            disposable.Dispose();
        }

        _disposables.Clear();
    }

    private static Track CreateTrack(string title, string artist = "Artist A", string album = "Album A")
    {
        return new Track
        {
            FilePath = $@"C:\music\{artist}\{album}\{title}.flac",
            Title = title,
            Artist = artist,
            Album = album,
            Duration = TimeSpan.FromMinutes(3),
        };
    }

    private (RecentViewModel Sut, InMemoryRecentRepository Repo, StubAudioService Audio, LibraryViewModel Library) CreateSut(
        Func<DateTime>? clock = null,
        IEnumerable<RecentTrackEntry>? initialEntries = null,
        bool isActiveView = true,
        IEnumerable<Track>? initialTracks = null)
    {
        var trackRepo = new InMemoryTrackRepository();
        if (initialTracks != null)
        {
            trackRepo.SaveRangeAsync(initialTracks).GetAwaiter().GetResult();
        }

        var libraryService = new LibraryApplicationService(
            trackRepo,
            new InMemoryFavoriteRepository(),
            new TagLibMetadataExtractor(),
            new InMemoryEventBus());
        var audio = new StubAudioService();
        _disposables.Add(audio);
        var settings = new StubSettingsService();
        var library = new LibraryViewModel(libraryService, audio, settings);
        var repo = new InMemoryRecentRepository();
        if (initialEntries != null)
        {
            repo.Seed(initialEntries);
        }

        var statsRepoMock = new Moq.Mock<IListeningStatsRepository>();
        var listeningStatsService = new ListeningStatsApplicationService(statsRepoMock.Object, audio, recentTrackRepository: repo);
        _disposables.Add(listeningStatsService);
        var sut = new RecentViewModel(
            listeningStatsService,
            library,
            audio,
            clock ?? (() => new DateTime(2026, 9, 11, 21, 0, 0)),
            libraryService: libraryService);
        if (isActiveView)
        {
            sut.IsActiveView = true;
        }
        return (sut, repo, audio, library);
    }

    /// <summary>
    /// 楽曲再生イベントが発生した際、履歴先頭に追加され同一曲の再再生時は重複せず先頭へ移動することを検証します。
    /// </summary>
    [Fact]
    public void RecordTrack_同一曲を再再生した場合_重複せず先頭へ更新される()
    {
        // Arrange
        var (sut, repo, audio, library) = CreateSut();
        try
        {
            var t1 = CreateTrack("Track 1");
            var t2 = CreateTrack("Track 2");

            // Act
            audio.RaiseTrackChanged(t1);
            audio.RaiseTrackChanged(t2);
            audio.RaiseTrackChanged(t1);

            // Assert
            Assert.Equal(2, sut.FilteredEntries.Count);
            Assert.Equal("Track 1", sut.FilteredEntries[0].Title);
            Assert.Equal("Track 2", sut.FilteredEntries[1].Title);
            Assert.Equal(2, repo.SavedEntries.Count);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>
    /// 履歴件数が上限100件を超えた場合、古い履歴が削除され100件に維持されることを検証します。
    /// </summary>
    [Fact]
    public void RecordTrack_上限100件を超えた場合_古い履歴が削除され100件に維持される()
    {
        // Arrange
        var (sut, _, _, library) = CreateSut();
        try
        {
            // Act
            for (int i = 1; i <= 105; i++)
            {
                sut.RecordTrack(CreateTrack($"Track {i}"));
            }

            // Assert
            Assert.Equal(RecentViewModel.MaxHistoryCount, sut.FilteredEntries.Count);
            Assert.Equal("Track 105", sut.FilteredEntries[0].Title);
            Assert.Equal("Track 6", sut.FilteredEntries[^1].Title);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>
    /// 検索キーワードを入力した際、該当する履歴エントリのみに絞り込まれることを検証します。
    /// </summary>
    [Fact]
    public void SearchKeyword_キーワード入力時_該当する履歴のみに絞り込まれる()
    {
        // Arrange
        var (sut, _, _, library) = CreateSut();
        try
        {
            sut.RecordTrack(CreateTrack("Get Lucky", "Daft Punk", "RAM"));
            sut.RecordTrack(CreateTrack("Midnight City", "M83", "Hurry Up"));

            // Act
            sut.SearchKeyword = "midnight";

            // Assert
            Assert.Single(sut.FilteredEntries);
            Assert.Equal("Midnight City", sut.FilteredEntries[0].Title);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>
    /// 個別削除および全クリアを実行した際、表示と永続化データの双方から削除され選択状態もクリアされることを検証します。
    /// </summary>
    [Fact]
    public void RemoveEntryAndClearHistory_削除実行時_一覧と保存先から削除される()
    {
        // Arrange
        var (sut, repo, _, library) = CreateSut();
        try
        {
            sut.RecordTrack(CreateTrack("Track 1"));
            sut.RecordTrack(CreateTrack("Track 2"));
            sut.SelectedEntry = sut.FilteredEntries[0];

            // Act
            sut.RemoveEntry(sut.FilteredEntries[0]);
            int afterSingleRemove = sut.FilteredEntries.Count;
            RecentTrackItemViewModel? selectedAfterRemove = sut.SelectedEntry;
            sut.ClearHistory();

            // Assert
            Assert.Equal(1, afterSingleRemove);
            Assert.Null(selectedAfterRemove);
            Assert.Empty(sut.FilteredEntries);
            Assert.Empty(repo.SavedEntries);
            Assert.True(sut.IsEmpty);
            Assert.False(sut.HasHistory);
            Assert.Null(sut.SelectedEntry);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>
    /// 検索フィルタで選択中エントリが表示対象外になった場合、SelectedEntryがnullへクリアされることを検証します。
    /// </summary>
    [Fact]
    public void SearchKeyword_選択中エントリが絞り込み対象外になった場合_SelectedEntryがnullになる()
    {
        // Arrange
        var (sut, _, _, library) = CreateSut();
        try
        {
            sut.RecordTrack(CreateTrack("Get Lucky", "Daft Punk", "RAM"));
            sut.RecordTrack(CreateTrack("Midnight City", "M83", "Hurry Up"));
            sut.SelectedEntry = sut.FilteredEntries[0];

            // Act
            sut.SearchKeyword = "Daft";

            // Assert
            Assert.Single(sut.FilteredEntries);
            Assert.Null(sut.SelectedEntry);
            Assert.True(sut.HasHistory);
            Assert.False(sut.IsEmpty);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>
    /// PlayFromHistoryを実行した際、SetPlaylist→PlaybackRequested→PlayTrackの順に表示履歴先頭から再生開始されることを検証します。
    /// </summary>
    [Fact]
    public void PlayFromHistory_履歴存在時_先頭曲から規定の順序で再生が開始される()
    {
        // Arrange
        var (sut, _, audio, library) = CreateSut();
        try
        {
            var t1 = CreateTrack("Track 1");
            var t2 = CreateTrack("Track 2");
            sut.RecordTrack(t1);
            sut.RecordTrack(t2);

            var callOrder = new List<string>();
            audio.OnSetPlaylist = () => callOrder.Add("SetPlaylist");
            audio.OnPlayTrack = () => callOrder.Add("PlayTrack");

            IReadOnlyList<Track>? requestedTracks = null;
            Track? requestedStart = null;
            string? requestedName = null;
            string? requestedSubtitle = null;
            sut.PlaybackRequested += (tracks, start, name, subtitle) =>
            {
                callOrder.Add("PlaybackRequested");
                requestedTracks = tracks;
                requestedStart = start;
                requestedName = name;
                requestedSubtitle = subtitle;
            };

            // Act
            sut.PlayFromHistory();

            // Assert
            Assert.Equal(new[] { "SetPlaylist", "PlaybackRequested", "PlayTrack" }, callOrder);
            Assert.NotNull(requestedTracks);
            Assert.Equal(2, requestedTracks!.Count);
            Assert.Same(t2, requestedStart);
            Assert.Equal("最近再生した曲", requestedName);
            Assert.Equal("2 曲", requestedSubtitle);
            Assert.Same(t2, audio.LastStartTrack);
            Assert.True(audio.PlayCalled);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>
    /// PlayEntryで履歴の2曲目を指定した際、SetPlaylist→PlaybackRequested→PlayTrackの順に指定曲から再生開始されることを検証します。
    /// </summary>
    [Fact]
    public void PlayEntry_2曲目の履歴エントリ指定時_指定曲を開始位置として規定の順序で再生される()
    {
        // Arrange
        var (sut, _, audio, library) = CreateSut();
        try
        {
            var t1 = CreateTrack("Track 1");
            var t2 = CreateTrack("Track 2");
            sut.RecordTrack(t1);
            sut.RecordTrack(t2);
            var secondEntry = sut.FilteredEntries[1]; // Track 1

            var callOrder = new List<string>();
            audio.OnSetPlaylist = () => callOrder.Add("SetPlaylist");
            audio.OnPlayTrack = () => callOrder.Add("PlayTrack");

            Track? requestedStart = null;
            sut.PlaybackRequested += (_, start, _, _) =>
            {
                callOrder.Add("PlaybackRequested");
                requestedStart = start;
            };

            // Act
            sut.PlayEntry(secondEntry);

            // Assert
            Assert.Equal(new[] { "SetPlaylist", "PlaybackRequested", "PlayTrack" }, callOrder);
            Assert.Same(t1, requestedStart);
            Assert.Same(t1, audio.LastStartTrack);
            Assert.Equal(new[] { t2, t1 }, audio.LastPlaylist);
            Assert.True(audio.PlayCalled);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>
    /// 履歴読み込み後にライブラリへ同一ファイルパスのトラックが追加された際、履歴エントリが新しいイミュータブルインスタンスでライブラリ実体へ差し替わることを検証します。
    /// </summary>
    [Fact]
    public void OnLibraryTracksChanged_ライブラリへ同一ファイルパスの曲追加時_新しいエントリでTrack実体が同期される()
    {
        // Arrange
        var persistedTrack = CreateTrack("Midnight City", "M83", "Hurry Up");
        var playedAt = new DateTime(2026, 9, 11, 21, 15, 0);
        var initialEntry = new RecentTrackEntry(persistedTrack.Id, playedAt);
        var (sut, _, _, library) = CreateSut(initialEntries: new[] { initialEntry }, initialTracks: new[] { persistedTrack });
        try
        {
            var beforeEntry = sut.FilteredEntries[0];
            sut.SelectedEntry = beforeEntry;

            var libraryTrack = new Track(
                id: persistedTrack.Id,
                filePath: AudioPath.Create(@"D:\Moved\Midnight City.flac"),
                title: "Midnight City",
                artist: "M83",
                album: "Hurry Up",
                duration: TimeSpan.FromMinutes(3));
            libraryTrack.SetFavorite(true);

            // Act
            library.Tracks.Add(libraryTrack);

            // Assert
            Assert.Single(sut.FilteredEntries);
            var afterEntry = sut.FilteredEntries[0];
            Assert.NotSame(beforeEntry, afterEntry);
            Assert.Same(libraryTrack, afterEntry.Model);
            Assert.Same(libraryTrack, afterEntry.Track.Model);
            Assert.True(afterEntry.Track.IsFavorite);
            Assert.Equal(playedAt, afterEntry.PlayedAt);
            Assert.Same(afterEntry, sut.SelectedEntry);
        }
        finally
        {
            sut.Dispose();
            library.Dispose();
        }
    }

    /// <summary>別画面で追加された履歴を曲の追加と削除で保持し、全消去で削除することを検証します</summary>
    [Fact]
    public async Task 履歴の更新_画面の読み込み後に別インスタンスが追加した曲を保持する()
    {
        // Arrange
        var (owner, _, audio, library) = CreateSut();
        using var ownedLibrary = library;
        using var ownedView = owner;
        var directory = System.IO.Directory.CreateTempSubdirectory();
        try
        {
            var path = System.IO.Path.Combine(directory.FullName, "RecentTracks.json");
            var repository = new AudioEffector.Infrastructure.Repository.JsonRecentTrackRepository(path);
            using var statsService = new ListeningStatsApplicationService(new Moq.Mock<IListeningStatsRepository>().Object, audio, recentTrackRepository: repository);
            using var sut = new RecentViewModel(statsService, library, audio);
            var other = new AudioEffector.Infrastructure.Repository.JsonRecentTrackRepository(path);
            var externalTrackId = CreateTrack("External").Id;
            await other.RecordPlayedAsync(externalTrackId, DateTime.Now);

            // Act
            var local = CreateTrack("Local");
            sut.RecordTrack(local);
            sut.RemoveEntry(local);

            // Assert
            Assert.Equal(externalTrackId, Assert.Single(await other.GetRecentAsync()).TrackId);
            sut.ClearHistory();
            Assert.Empty(await other.GetRecentAsync());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>ロック作成が拒否されても画面を初期化し再生を継続できることを検証します</summary>
    [Fact]
    public void 履歴の読込_アクセス拒否でも表示を初期化できる()
    {
        // Arrange
        var (owner, _, audio, library) = CreateSut();
        using var ownedLibrary = library;
        using var ownedView = owner;
        var repository = new Moq.Mock<IRecentTrackRepository>();
        repository.Setup(r => r.GetRecentAsync(Moq.It.IsAny<int?>(), Moq.It.IsAny<CancellationToken>()))
            .Throws(new UnauthorizedAccessException());
        using var statsService = new ListeningStatsApplicationService(new Moq.Mock<IListeningStatsRepository>().Object, audio, recentTrackRepository: repository.Object);

        // Act
        using var sut = new RecentViewModel(statsService, library, audio);

        // Assert
        Assert.True(sut.IsEmpty);
    }

    /// <summary>
    /// 統合リスニング統計リポジトリ（IListeningStatsRepository）使用時、100件を超えて記録しても表示側のみ100件に絞り、
    /// 永続化側の全曲統計や日時毎再生イベントは切り捨てられず履歴削除でも保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task 統合リポジトリ連携_100件超記録および履歴クリア実行時_表示100件制限と全曲統計保全を両立すること()
    {
        // Arrange
        var (owner, _, audio, library) = CreateSut();
        using var ownedLibrary = library;
        using var ownedView = owner;
        var directory = System.IO.Directory.CreateTempSubdirectory();
        try
        {
            string statsPath = System.IO.Path.Combine(directory.FullName, "ListeningStats.json");
            var statsRepo = new AudioEffector.Infrastructure.Repository.JsonListeningStatsRepository(statsPath);
            var baseTime = new DateTime(2026, 11, 29, 0, 0, 0);
            int tick = 0;

            var firstTrack = CreateTrack("StatTrack 1");
            await statsRepo.RecordPlaybackAsync(firstTrack.Id, baseTime, firstTrack.Duration);

            using var statsService = new ListeningStatsApplicationService(statsRepo, audio);
            using var sut = new RecentViewModel(statsService, library, audio, () => baseTime.AddMinutes(++tick));

            // Act 1: 105曲を記録（表示は100件に絞られる）
            sut.RecordTrack(firstTrack);
            for (int i = 2; i <= 105; i++)
            {
                sut.RecordTrack(CreateTrack($"StatTrack {i}"));
            }

            // Assert 1: 表示は100件だが、永続化側の全105曲統計・PlayEventsは切り捨てられない
            Assert.Equal(RecentViewModel.MaxHistoryCount, sut.FilteredEntries.Count);
            var statsAfterRecord = await statsRepo.GetAllTrackStatsAsync();
            var recordsAfterRecord = await statsRepo.GetPlayRecordsAsync();
            Assert.Equal(105, statsAfterRecord.Count);
            Assert.Equal(1, statsAfterRecord.Single(s => s.TrackId == firstTrack.Id).PlayCount);
            Assert.Single(recordsAfterRecord);

            // Act 2: 履歴クリア
            sut.ClearHistory();

            // Assert 2: 履歴表示は空になるが、統計本体とPlayEventsは保持される
            Assert.Empty(sut.FilteredEntries);
            var statsAfterClear = await statsRepo.GetAllTrackStatsAsync();
            var recordsAfterClear = await statsRepo.GetPlayRecordsAsync();
            Assert.Equal(105, statsAfterClear.Count);
            Assert.Equal(1, statsAfterClear.Single(s => s.TrackId == firstTrack.Id).PlayCount);
            Assert.Single(recordsAfterClear);
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>
    /// ListeningStatsApplicationService.ResetAllStats 実行時、StatsReset イベント経由で最近再生した曲一覧が即座に空状態へ同期され、
    /// Dispose 後は再通知されても例外や不要更新が発生しないことを検証します。
    /// </summary>
    [Fact]
    public void StatsResetイベント受信時_統合リポジトリと最近再生した曲一覧が即座に空状態へ同期されDispose後は影響しないこと()
    {
        // Arrange
        var (owner, _, audio, library) = CreateSut();
        using var ownedLibrary = library;
        using var ownedView = owner;
        var directory = System.IO.Directory.CreateTempSubdirectory();
        try
        {
            string statsPath = System.IO.Path.Combine(directory.FullName, "ListeningStats.json");
            var statsRepo = new AudioEffector.Infrastructure.Repository.JsonListeningStatsRepository(statsPath);
            using var statsService = new ListeningStatsApplicationService(statsRepo, audio);
            using var sut = new RecentViewModel(statsService, library, audio);

            var track = CreateTrack("Reset Target");
            sut.RecordTrack(track);
            statsService.RecordPlaybackCompleted(track);
            Assert.Single(sut.FilteredEntries);
            Assert.True(sut.HasHistory);

            // Act 1: 全リセット実行
            bool succeeded = statsService.ResetAllStats();

            // Assert 1: 即座に空状態へ同期される
            Assert.True(succeeded);
            Assert.Empty(sut.FilteredEntries);
            Assert.True(sut.IsEmpty);
            Assert.False(sut.HasHistory);

            // Act 2: Dispose 後の再リセットでも例外なく無視される
            sut.Dispose();
            Assert.True(statsService.ResetAllStats());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private sealed class InMemoryRecentRepository : IRecentTrackRepository
    {
        public List<RecentTrackEntry> SavedEntries { get; private set; } = new();

        public void Seed(IEnumerable<RecentTrackEntry> entries) => SavedEntries = entries.ToList();

        public Task<IReadOnlyList<RecentTrackEntry>> GetRecentAsync(int? maxCount = null, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<RecentTrackEntry> result = maxCount.HasValue
                ? SavedEntries.Take(Math.Max(0, maxCount.Value)).ToList()
                : SavedEntries.ToList();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<RecentTrackEntry>> RecordPlayedAsync(
            TrackId trackId,
            DateTime playedAt,
            int? maxCount = null,
            CancellationToken cancellationToken = default)
        {
            SavedEntries.RemoveAll(e => e.TrackId == trackId);
            SavedEntries.Insert(0, new RecentTrackEntry(trackId, playedAt));
            if (maxCount.HasValue && maxCount.Value >= 0 && SavedEntries.Count > maxCount.Value)
            {
                SavedEntries.RemoveRange(maxCount.Value, SavedEntries.Count - maxCount.Value);
            }

            return Task.FromResult<IReadOnlyList<RecentTrackEntry>>(SavedEntries.ToList());
        }

        public Task<IReadOnlyList<RecentTrackEntry>> RemoveAsync(TrackId trackId, CancellationToken cancellationToken = default)
        {
            SavedEntries.RemoveAll(e => e.TrackId == trackId);
            return Task.FromResult<IReadOnlyList<RecentTrackEntry>>(SavedEntries.ToList());
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            SavedEntries.Clear();
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryTrackRepository : ITrackRepository
    {
        private readonly List<Track> _tracks = new();
        public Task<IReadOnlyList<Track>> GetAllAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Track>>(_tracks);
        public Task<IReadOnlyList<Track>> GetAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Track>>(_tracks.Where(t => t.IsAvailable).ToList());
        public Task<Track?> GetByIdAsync(TrackId id, CancellationToken cancellationToken = default) => Task.FromResult(_tracks.FirstOrDefault(t => t.Id.Equals(id)));
        public Task<Track?> GetByPathAsync(AudioPath path, CancellationToken cancellationToken = default) => Task.FromResult(_tracks.FirstOrDefault(t => string.Equals(t.FilePath, path.Value, StringComparison.OrdinalIgnoreCase)));
        public Task SaveAsync(Track track, CancellationToken cancellationToken = default) { _tracks.Add(track); return Task.CompletedTask; }
        public Task SaveRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default) { _tracks.AddRange(tracks); return Task.CompletedTask; }
        public Task UpsertRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default) { foreach (var t in tracks) { _tracks.RemoveAll(x => x.Id.Equals(t.Id)); _tracks.Add(t); } return Task.CompletedTask; }
        public Task SyncAvailabilityAsync(IEnumerable<Track> availableTracks, CancellationToken cancellationToken = default) { foreach (var t in _tracks) t.MarkUnavailable(); foreach (var t in availableTracks) { t.MarkAvailable(); _tracks.RemoveAll(x => x.Id.Equals(t.Id)); _tracks.Add(t); } return Task.CompletedTask; }
        public Task DeleteAsync(TrackId id, CancellationToken cancellationToken = default) { _tracks.RemoveAll(t => t.Id.Equals(id)); return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken = default) { _tracks.Clear(); return Task.CompletedTask; }
        public Task<IReadOnlyList<Track>> SearchAsync(string keyword, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Track>>(_tracks);
    }

    private sealed class InMemoryFavoriteRepository : IFavoriteRepository
    {
        private readonly List<FavoriteTrackEntry> _entries = new();
        public Task<IReadOnlyList<FavoriteTrackEntry>> GetAllAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<FavoriteTrackEntry>>(_entries.ToList());
        public Task AddAsync(TrackId trackId, CancellationToken cancellationToken = default) { if (!_entries.Any(e => e.TrackId == trackId)) _entries.Add(new FavoriteTrackEntry(trackId)); return Task.CompletedTask; }
        public Task RemoveAsync(TrackId trackId, CancellationToken cancellationToken = default) { _entries.RemoveAll(e => e.TrackId == trackId); return Task.CompletedTask; }
        public Task SaveAllAsync(IReadOnlyList<FavoriteTrackEntry> entries, CancellationToken cancellationToken = default) { _entries.Clear(); _entries.AddRange(entries); return Task.CompletedTask; }
        public Task<bool> ContainsAsync(TrackId trackId, CancellationToken cancellationToken = default) => Task.FromResult(_entries.Any(e => e.TrackId == trackId));
    }

    private sealed class StubSettingsService : ISettingsService
    {
        private AppSettings _settings = AppSettings.Default;
        private AudioEffector.Application.Settings.SystemAppSettings _systemSettings = AudioEffector.Application.Settings.SystemAppSettings.Default;
        public AppSettings LoadSettings() => _settings;
        public void UpdateSettings(System.Func<AppSettings, AppSettings> update) => _settings = update(_settings);
        public Task UpdateSettingsAsync(System.Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default)
        {
            _settings = update(_settings);
            return Task.CompletedTask;
        }
        public void SaveSettings(AppSettings settings) => _settings = settings;
        public Task<AppSettings> LoadSettingsAsync(CancellationToken cancellationToken = default) => Task.FromResult(_settings);
        public Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default) { _settings = settings; return Task.CompletedTask; }
        public AudioEffector.Application.Settings.SystemAppSettings LoadSystemSettings() => _systemSettings;
        public void SaveSystemSettings(AudioEffector.Application.Settings.SystemAppSettings settings) => _systemSettings = settings;
        public Task<AudioEffector.Application.Settings.SystemAppSettings> LoadSystemSettingsAsync(CancellationToken cancellationToken = default) => Task.FromResult(_systemSettings);
        public Task SaveSystemSettingsAsync(AudioEffector.Application.Settings.SystemAppSettings settings, CancellationToken cancellationToken = default) { _systemSettings = settings; return Task.CompletedTask; }
        public void UpdateSystemSettings(System.Func<AudioEffector.Application.Settings.SystemAppSettings, AudioEffector.Application.Settings.SystemAppSettings> update) => _systemSettings = update(_systemSettings);
        public Task UpdateSystemSettingsAsync(System.Func<AudioEffector.Application.Settings.SystemAppSettings, AudioEffector.Application.Settings.SystemAppSettings> update, CancellationToken cancellationToken = default) { _systemSettings = update(_systemSettings); return Task.CompletedTask; }
        public List<EqualizerPreset> LoadPresets() => new();
        public void SavePresets(List<EqualizerPreset> presets) { }
    }

    private sealed class StubAudioService : IAudioService
    {
        public List<Track> LastPlaylist { get; private set; } = new();
        public Track? LastStartTrack { get; private set; }
        public bool PlayCalled { get; private set; }
        public Action? OnSetPlaylist { get; set; }
        public Action? OnPlayTrack { get; set; }

        public event Action<Track?>? TrackChanged;
        public event Action<bool>? PlaybackStateChanged { add { } remove { } }
        public event Action? PlaybackStopped { add { } remove { } }
        public event EventHandler? PlaylistEnded { add { } remove { } }
        public event Action<Track>? TrackPlaybackEnded { add { } remove { } }
        public event EventHandler<FftEventArgs>? FftCalculated { add { } remove { } }
        public event Action<List<Track>>? PlaylistChanged { add { } remove { } }
        public event Action<float>? VolumeChanged { add { } remove { } }
        public event Action<bool>? ShuffleChanged { add { } remove { } }
        public event Action<bool>? RepeatChanged { add { } remove { } }
        public event Action<string>? QueueSourceNameChanged { add { } remove { } }

        public void RaiseTrackChanged(Track? track) => TrackChanged?.Invoke(track);

        public IReadOnlyList<Track> UserQueue => Array.Empty<Track>();
        public IReadOnlyList<Track> AlbumQueue => LastPlaylist;
        public Track? CurrentTrack => LastStartTrack;
        public bool IsPlaying => PlayCalled;
        public bool IsPaused => false;
        public bool IsShuffleEnabled { get; set; }
        public bool IsRepeatEnabled { get; set; }
        public TimeSpan CurrentTime => TimeSpan.Zero;
        public TimeSpan TotalTime => TimeSpan.Zero;
        public float Volume { get; set; } = 0.5f;
        public float[] Frequencies { get; } = new float[10];

        public void ClearUserQueue() { }
        public void MoveUserQueueItem(int fromIndex, int toIndex) { }
        public void MoveAlbumQueueItem(int fromIndex, int toIndex) { }
        public void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex) { }
        public void SetPlaylist(List<Track> tracks, Track? startTrack = null)
        {
            OnSetPlaylist?.Invoke();
            LastPlaylist = tracks.ToList();
            LastStartTrack = startTrack ?? LastPlaylist.FirstOrDefault();
        }
        public void EnqueueTracks(IReadOnlyList<Track> tracks, bool playNext) { }
        public void RemoveTrack(Track track) { }
        public void PlayTrack(Track track)
        {
            OnPlayTrack?.Invoke();
            LastStartTrack = track;
            PlayCalled = true;
        }
        public void PlayTrack(Track track, bool insertAtBeginning)
        {
            OnPlayTrack?.Invoke();
            LastStartTrack = track;
            PlayCalled = true;
        }
        public Task<bool> PlayTrackAsync(Track track, CancellationToken cancellationToken = default)
        {
            PlayTrack(track);
            return Task.FromResult(true);
        }
        public Task<Track?> PlayPlaylistAsync(IReadOnlyList<Track> tracks, Track? startTrack = null, bool? shuffle = null, bool? repeat = null, string? sourceName = null, int? startTrackIndex = null, CancellationToken cancellationToken = default)
        {
            if (shuffle.HasValue) IsShuffleEnabled = shuffle.Value;
            if (repeat.HasValue) IsRepeatEnabled = repeat.Value;
            SetPlaylist(tracks.ToList(), startTrack);
            Track? started = startTrack ?? (tracks.Count > 0 ? tracks[0] : null);
            if (started != null) PlayTrack(started);
            return Task.FromResult(started);
        }
        public void TogglePlayPause() => PlayCalled = !PlayCalled;
        public bool Pause() { PlayCalled = false; return true; }
        public Task<bool> ResumeAsync(CancellationToken cancellationToken = default) { PlayCalled = true; return Task.FromResult(true); }
        public void Next() { }
        public Task<NextTrackResult> NextAsync(CancellationToken cancellationToken = default) => Task.FromResult(NextTrackResult.StoppedAtEnd);
        public void Previous() { }
        public Task<bool> PreviousAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public void Stop(bool internalStop = false) => PlayCalled = false;
        public void SeekTo(double percentage) { }
        public void PauseForSeek() { }
        public void ResumeAfterSeek() { }
        public void SetGain(int bandIndex, float gain) { }
        public void UpdateAudioProperties(int sampleRate, int bufferSizeMs) { }
        public void Dispose() { }
    }

    /// <summary>
    /// コンストラクタ実行時に履歴リポジトリを同期読み込みせず、初回表示遷移（IsActiveView = true）時に
    /// 遅延読み込みされること、および初回表示前の再生記録で既存履歴が欠損しないことを検証します。
    /// </summary>
    [Fact]
    public void IsActiveView_コンストラクタで同期読込せず初回表示と先行再生記録で履歴が正しく維持されること()
    {
        // Arrange
        var existingTrack = CreateTrack("Old Track");
        var newTrack = CreateTrack("New Track");
        var initial = new[] { new RecentTrackEntry(existingTrack.Id, new DateTime(2026, 9, 10, 12, 0, 0)) };

        var (sutLazy, _, _, libLazy) = CreateSut(initialEntries: initial, isActiveView: false, initialTracks: [existingTrack]);
        var (sutPreRecord, repoPreRecord, audioPreRecord, libPreRecord) = CreateSut(initialEntries: initial, isActiveView: false, initialTracks: [existingTrack]);
        try
        {
            // Assert 1: コンストラクタ直後は未ロード・空表示であること
            Assert.False(sutLazy.IsLoaded);
            Assert.Empty(sutLazy.FilteredEntries);

            // Act 1: 初回表示遷移で既存履歴が読み込まれること
            sutLazy.IsActiveView = true;
            Assert.True(sutLazy.IsLoaded);
            Assert.Equal("Old Track", Assert.Single(sutLazy.FilteredEntries).Title);

            // Act 2: 初回表示前に再生イベントが発生した場合も既存履歴を欠損させず先頭へマージ永続化すること
            Assert.False(sutPreRecord.IsLoaded);
            audioPreRecord.RaiseTrackChanged(newTrack);

            // Assert 2
            Assert.True(sutPreRecord.IsLoaded);
            Assert.Equal(["New Track", "Old Track"], sutPreRecord.FilteredEntries.Select(e => e.Title).ToArray());
            Assert.Equal([newTrack.Id, existingTrack.Id], repoPreRecord.SavedEntries.Select(e => e.TrackId).ToArray());
        }
        finally
        {
            sutLazy.Dispose();
            libLazy.Dispose();
            sutPreRecord.Dispose();
            libPreRecord.Dispose();
        }
    }

    /// <summary>
    /// ClearHistory 実行時に再生履歴が空になり、IToastService.ShowInfo でクリア完了トーストが発行されることを検証します。
    /// </summary>
    [Fact]
    public void ClearHistory_履歴クリア完了時_IToastServiceでInfoトーストが発行されること()
    {
        // Arrange
        var track = CreateTrack("Played Song");
        var repo = new InMemoryRecentRepository();
        repo.Seed([new RecentTrackEntry(track.Id, new DateTime(2026, 9, 10, 12, 0, 0))]);
        using var audio = new StubAudioService();
        using var toastService = new FakeToastService();
        var (_, _, _, libraryVm) = CreateSut(isActiveView: false);
        libraryVm.Tracks.Add(track);
        using var _libDisposable = libraryVm;
        using var statsService = new ListeningStatsApplicationService(new Moq.Mock<IListeningStatsRepository>().Object, audio, recentTrackRepository: repo);
        using var sut = new RecentViewModel(statsService, libraryVm, audio, () => new DateTime(2026, 9, 10, 12, 0, 0), toastService: toastService);
        sut.IsActiveView = true;

        // Act
        sut.ClearHistory();

        // Assert
        Assert.Empty(sut.FilteredEntries);
        var toast = Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Info, toast.Type);
        Assert.Contains("再生履歴をクリアしました", toast.Message);
    }

    /// <summary>
    /// RecentView を実 WPF ウィンドウにホストした際、Track.IsPlaying / Track.IsFavorite のデータバインディングエラーが 0 件であり、
    /// 共有 TrackItemViewModel の状態更新が RecentTrackItemViewModel 経由でライブ反映されることを検証します。
    /// </summary>
    [Fact]
    public void RecentView_実WPFホストでバインディングエラー0件かつIsPlayingとIsFavoriteの動的変更が反映されること()
    {
        Exception? threadException = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                var bindingErrors = new List<string>();
                using var listener = new BindingErrorCaptureListener(bindingErrors);
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
                PresentationTraceSources.DataBindingSource.Listeners.Add(listener);

                try
                {
                    EnsureGlobalConverterResources();

                    var track = CreateTrack("Binding Verified Song");
                    var (sut, repo, audio, library) = CreateSut(isActiveView: false);
                    using var _libDisp = library;
                    using var _sutDisp = sut;
                    library.Tracks.Add(track);
                    var sharedItem = library.GetOrCreateTrackItem(track);
                    repo.Seed([new RecentTrackEntry(track.Id, new DateTime(2026, 9, 10, 12, 0, 0))]);
                    sut.IsActiveView = true;

                    var view = new RecentView { DataContext = sut };
                    var host = new Window
                    {
                        Width = 800,
                        Height = 400,
                        Opacity = 0,
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Content = view,
                    };

                    try
                    {
                        host.Show();
                        host.UpdateLayout();
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

                        var entry = Assert.Single(sut.FilteredEntries);
                        Assert.Same(sharedItem, entry.Track);
                        Assert.False(entry.Track.IsPlaying);
                        Assert.False(entry.Track.IsFavorite);

                        var notifiedProps = new List<string?>();
                        entry.Track.PropertyChanged += (_, e) => notifiedProps.Add(e.PropertyName);

                        sharedItem.IsPlaying = true;
                        sharedItem.SetFavorite(true);
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

                        Assert.True(entry.Track.IsPlaying);
                        Assert.True(entry.Track.IsFavorite);
                        Assert.Contains(nameof(TrackItemViewModel.IsPlaying), notifiedProps);
                        Assert.Contains(nameof(TrackItemViewModel.IsFavorite), notifiedProps);
                        Assert.Empty(bindingErrors);
                    }
                    finally
                    {
                        view.DataContext = null;
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                        host.Close();
                    }
                }
                finally
                {
                    PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                }
            }
            catch (Exception ex)
            {
                threadException = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(threadException).Throw();
        }
    }

    private static readonly object AppResourcesLock = new();

    private static void EnsureGlobalConverterResources()
    {
        lock (AppResourcesLock)
        {
            if (System.Windows.Application.Current == null)
            {
                _ = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }

            var resources = System.Windows.Application.Current!.Resources;
            if (!resources.Contains("BoolToVis"))
            {
                resources["BoolToVis"] = new AudioEffector.Presentation.Converters.BoolToVisConverter();
            }

            if (!resources.Contains("InvertBool"))
            {
                resources["InvertBool"] = new AudioEffector.Presentation.Converters.InvertBoolConverter();
            }

            if (!resources.Contains("NullToVis"))
            {
                resources["NullToVis"] = new AudioEffector.Presentation.Converters.NullToVisConverter();
            }
        }
    }

    private sealed class BindingErrorCaptureListener : TraceListener
    {
        private readonly List<string> _messages;
        public BindingErrorCaptureListener(List<string> messages) => _messages = messages;
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message) &&
                message.Contains("BindingExpression path error", StringComparison.OrdinalIgnoreCase))
            {
                _messages.Add(message);
            }
        }
    }
}
