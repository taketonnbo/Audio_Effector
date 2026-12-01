using System.IO;
using System.Text.Json;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using AudioEffector.McpServer.Resources;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using Moq;

namespace AudioEffector.McpServer.Tests.Resources;

public sealed class AudioEffectorResourcesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DataDirectoryProvider _dataDirectoryProvider;
    private readonly JsonTrackRepository _trackRepository;
    private readonly JsonFavoriteRepository _favoriteRepository;
    private readonly JsonListeningStatsRepository _statsRepository;
    private readonly JsonTagRepository _tagRepository;
    private readonly JsonPlaylistRepository _playlistRepository;
    private readonly Mock<IPlaybackControlGateway> _playbackGatewayMock;
    private readonly LibraryApplicationService _libraryService;
    private readonly ListeningStatsApplicationService _listeningStatsService;
    private readonly LibraryStatsApplicationService _libraryStatsService;
    private readonly SmartTagsApplicationService _smartTagsService;
    private readonly PlaylistApplicationService _playlistService;

    public AudioEffectorResourcesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorResourcesTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        _dataDirectoryProvider = new DataDirectoryProvider(_tempDir);
        _trackRepository = new JsonTrackRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _favoriteRepository = new JsonFavoriteRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _statsRepository = new JsonListeningStatsRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _tagRepository = new JsonTagRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _playlistRepository = new JsonPlaylistRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _playbackGatewayMock = new Mock<IPlaybackControlGateway>();

        var eventBusMock = new Mock<IEventBus>();
        var audioServiceMock = new Mock<IAudioService>();
        var fixedNow = new DateTime(2026, 6, 1, 20, 0, 0);

        _libraryService = new LibraryApplicationService(
            _trackRepository,
            _favoriteRepository,
            new Mock<IMetadataExtractor>().Object,
            eventBusMock.Object);
        _listeningStatsService = new ListeningStatsApplicationService(
            _statsRepository,
            audioServiceMock.Object,
            clock: () => fixedNow);
        _libraryStatsService = new LibraryStatsApplicationService(
            _statsRepository,
            clock: () => fixedNow);
        _smartTagsService = new SmartTagsApplicationService(_tagRepository, nextRandomInt: _ => 0);
        _playlistService = new PlaylistApplicationService(
            _playlistRepository,
            _trackRepository,
            eventBusMock.Object);
    }

    public void Dispose()
    {
        _listeningStatsService.Dispose();
        _trackRepository.Dispose();
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // テスト終了時のファイルハンドル解放遅延は無視する
            }
        }
    }

    /// <summary>
    /// WPF 本体が起動中で楽曲を再生している場合、audioeffector://playback/now-playing が appRunning: true と現在の再生状態 JSON を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetNowPlayingAsync_WPF起動中で再生中の場合_再生状態とトラック情報のJSONスナップショットを返す()
    {
        // Arrange
        Guid trackId = Guid.NewGuid();
        var playbackState = new PlaybackStateResponse(
            PlaybackState: "playing",
            Track: new PlayedTrackDto(
                Id: trackId,
                Title: "Blue Note Morning",
                Artist: "Miles Trio",
                Album: "Midnight Sessions",
                DurationSeconds: 225.5,
                DurationString: "03:45",
                FilePath: Path.Combine(_tempDir, "blue.flac")),
            PositionSeconds: 83.2,
            PositionString: "01:23",
            DurationSeconds: 225.5,
            DurationString: "03:45",
            Volume: 0.65,
            IsShuffleEnabled: true,
            IsRepeatEnabled: false,
            UserQueueCount: 2,
            AlbumQueueCount: 5,
            IsMuted: false);

        _playbackGatewayMock
            .Setup(g => g.GetPlaybackStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<PlaybackStateResponse>.Success(playbackState));

        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetNowPlayingAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        Assert.Equal(AudioEffectorResources.URI_PLAYBACK_NOW_PLAYING, textContent.Uri);
        Assert.Equal(AudioEffectorResources.JSON_MIME_TYPE, textContent.MimeType);

        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.True(root.GetProperty("appRunning").GetBoolean());
        Assert.Equal("playing", root.GetProperty("playbackState").GetString());
        Assert.Equal(83.2, root.GetProperty("positionSeconds").GetDouble());
        Assert.Equal("01:23", root.GetProperty("positionString").GetString());
        Assert.Equal(0.65, root.GetProperty("volume").GetDouble());
        Assert.False(root.GetProperty("isMuted").GetBoolean());
        Assert.True(root.GetProperty("isShuffleEnabled").GetBoolean());
        Assert.False(root.GetProperty("isRepeatEnabled").GetBoolean());
        Assert.Equal(2, root.GetProperty("userQueueCount").GetInt32());
        Assert.Equal(5, root.GetProperty("albumQueueCount").GetInt32());

        JsonElement track = root.GetProperty("track");
        Assert.Equal(trackId, track.GetProperty("id").GetGuid());
        Assert.Equal("Blue Note Morning", track.GetProperty("title").GetString());
        Assert.Equal("Miles Trio", track.GetProperty("artist").GetString());
    }

    /// <summary>
    /// WPF 本体が未起動の場合、audioeffector://playback/now-playing がクラッシュせず appRunning: false・playbackState: "stopped"・track: null の安全スナップショットを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetNowPlayingAsync_WPF未起動エラーの場合_クラッシュせずappRunningFalseの安全スナップショットを返す()
    {
        // Arrange
        _playbackGatewayMock
            .Setup(g => g.GetPlaybackStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<PlaybackStateResponse>.Failure(
                McpErrorCodes.WPF_APP_NOT_RUNNING,
                "Audio Effector 本体が起動していません。"));

        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetNowPlayingAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        Assert.Equal(AudioEffectorResources.URI_PLAYBACK_NOW_PLAYING, textContent.Uri);
        Assert.Equal(AudioEffectorResources.JSON_MIME_TYPE, textContent.MimeType);

        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.False(root.GetProperty("appRunning").GetBoolean());
        Assert.Equal("stopped", root.GetProperty("playbackState").GetString());
        Assert.True(root.TryGetProperty("track", out JsonElement trackElement));
        Assert.Equal(JsonValueKind.Null, trackElement.ValueKind);
        Assert.False(root.TryGetProperty("positionSeconds", out _));
    }

    /// <summary>
    /// 再生制御ゲートウェイから予期しない例外が発生した場合でも、audioeffector://playback/now-playing がクラッシュせず安全スナップショットへフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task GetNowPlayingAsync_ゲートウェイが予期しない例外を送出した場合_クラッシュせず安全スナップショットへフォールバックする()
    {
        // Arrange
        _playbackGatewayMock
            .Setup(g => g.GetPlaybackStateAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("IPC pipe failure"));

        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetNowPlayingAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.False(root.GetProperty("appRunning").GetBoolean());
        Assert.Equal("stopped", root.GetProperty("playbackState").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("track").ValueKind);
    }

    /// <summary>
    /// キャンセル要求済みのトークンが渡された場合、OperationCanceledException が適切に伝播することを検証します。
    /// </summary>
    [Fact]
    public async Task GetNowPlayingAsync_キャンセル要求時_OperationCanceledExceptionが伝播する()
    {
        // Arrange
        AudioEffectorResources sut = CreateSut();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.GetNowPlayingAsync(cts.Token));
    }

    /// <summary>
    /// audioeffector://library/summary が総曲数・総アルバム数・アーティスト数・お気に入り数・主要ジャンル・累計再生概要を含む有効な JSON を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetLibrarySummaryAsync_楽曲とお気に入りおよび統計存在時_ライブラリ概要JSONを返す()
    {
        // Arrange
        Track track1 = CreateTrack("Blue Note", "Miles Trio", "Midnight", "Jazz", TimeSpan.FromMinutes(4), sampleRate: 96000, bitsPerSample: 24, fileName: "t1.flac");
        Track track2 = CreateTrack("Autumn Leaves", "Miles Trio", "Midnight", "Jazz", TimeSpan.FromMinutes(3), sampleRate: 44100, bitsPerSample: 16, fileName: "t2.flac");
        Track track3 = CreateTrack("City Lights", "Nova Band", "Nightfall", "Rock", TimeSpan.FromMinutes(5), sampleRate: 44100, bitsPerSample: 16, fileName: "t3.mp3");
        await _trackRepository.SaveRangeAsync([track1, track2, track3]);
        await _favoriteRepository.AddOrUpdateAsync(FavoriteTrackEntry.FromTrack(track1));
        _listeningStatsService.RecordPlaybackCompleted(track1);

        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetLibrarySummaryAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        Assert.Equal(AudioEffectorResources.URI_LIBRARY_SUMMARY, textContent.Uri);
        Assert.Equal(AudioEffectorResources.JSON_MIME_TYPE, textContent.MimeType);

        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.Equal(3, root.GetProperty("totalTrackCount").GetInt32());
        Assert.Equal(2, root.GetProperty("totalAlbumCount").GetInt32());
        Assert.Equal(2, root.GetProperty("totalArtistCount").GetInt32());
        Assert.Equal(1, root.GetProperty("favoriteTrackCount").GetInt32());
        Assert.Equal(720.0, root.GetProperty("totalDurationSeconds").GetDouble());
        Assert.Equal("12:00", root.GetProperty("totalDurationString").GetString());
        Assert.Equal(1, root.GetProperty("hiResTrackCount").GetInt32());
        Assert.Equal(1, root.GetProperty("losslessTrackCount").GetInt32());
        Assert.Equal(1, root.GetProperty("totalPlayCount").GetInt32());

        List<JsonElement> topGenres = root.GetProperty("topGenres").EnumerateArray().ToList();
        Assert.Equal(2, topGenres.Count);
        Assert.Equal("Jazz", topGenres[0].GetProperty("genre").GetString());
        Assert.Equal(2, topGenres[0].GetProperty("trackCount").GetInt32());
        Assert.Equal("Rock", topGenres[1].GetProperty("genre").GetString());
        Assert.Equal(1, topGenres[1].GetProperty("trackCount").GetInt32());
    }

    /// <summary>
    /// ライブラリが空の場合でも、audioeffector://library/summary がクラッシュせず 0 件・空配列の JSON を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetLibrarySummaryAsync_空ライブラリの場合_0件と空配列のJSONを返す()
    {
        // Arrange
        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetLibrarySummaryAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        Assert.Equal(AudioEffectorResources.URI_LIBRARY_SUMMARY, textContent.Uri);
        Assert.Equal(AudioEffectorResources.JSON_MIME_TYPE, textContent.MimeType);

        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.Equal(0, root.GetProperty("totalTrackCount").GetInt32());
        Assert.Equal(0, root.GetProperty("totalAlbumCount").GetInt32());
        Assert.Equal(0, root.GetProperty("favoriteTrackCount").GetInt32());
        Assert.Equal("00:00", root.GetProperty("totalDurationString").GetString());
        Assert.Empty(root.GetProperty("topGenres").EnumerateArray());
    }

    /// <summary>
    /// audioeffector://tags/cloud がライブラリ内楽曲のスマートタグを使用件数降順の JSON で返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetTagsCloudAsync_タグ登録済みの場合_使用件数降順のタグクラウドJSONを返す()
    {
        // Arrange
        Track track1 = CreateTrack("Track 1", "Artist A", "Album A", "Jazz", TimeSpan.FromMinutes(3), fileName: "t1.flac");
        Track track2 = CreateTrack("Track 2", "Artist A", "Album A", "Jazz", TimeSpan.FromMinutes(3), fileName: "t2.flac");
        await _trackRepository.SaveRangeAsync([track1, track2]);

        _smartTagsService.AddTagToTracks([track1.FilePath, track2.FilePath], "#Chill");
        _smartTagsService.AddTagToTrack(track1.FilePath, "#夜作業");

        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetTagsCloudAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        Assert.Equal(AudioEffectorResources.URI_TAGS_CLOUD, textContent.Uri);
        Assert.Equal(AudioEffectorResources.JSON_MIME_TYPE, textContent.MimeType);

        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.Equal(2, root.GetProperty("totalTagCount").GetInt32());
        List<JsonElement> tags = root.GetProperty("tags").EnumerateArray().ToList();
        Assert.Equal(2, tags.Count);
        Assert.Equal("Chill", tags[0].GetProperty("tagName").GetString());
        Assert.Equal(2, tags[0].GetProperty("trackCount").GetInt32());
        Assert.Equal("夜作業", tags[1].GetProperty("tagName").GetString());
        Assert.Equal(1, tags[1].GetProperty("trackCount").GetInt32());
    }

    /// <summary>
    /// ライブラリが空の場合、audioeffector://tags/cloud が 0 件と空配列の JSON を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetTagsCloudAsync_空ライブラリの場合_0件と空配列のJSONを返す()
    {
        // Arrange
        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetTagsCloudAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.Equal(0, root.GetProperty("totalTagCount").GetInt32());
        Assert.Empty(root.GetProperty("tags").EnumerateArray());
    }

    /// <summary>
    /// audioeffector://playlists/list がユーザー作成プレイリスト一覧（ID・名称・曲数・更新日時）を更新日時降順の JSON で返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetPlaylistsListAsync_プレイリスト存在時_更新日時降順のプレイリスト一覧JSONを返す()
    {
        // Arrange
        Track track1 = CreateTrack("Track 1", "Artist A", "Album A", "Jazz", TimeSpan.FromMinutes(3), fileName: "t1.flac");
        Track track2 = CreateTrack("Track 2", "Artist A", "Album A", "Jazz", TimeSpan.FromMinutes(4), fileName: "t2.flac");
        await _trackRepository.SaveRangeAsync([track1, track2]);

        var older = new UserPlaylist(
            PlaylistId.New(),
            "Morning Coffee",
            [track1.Id],
            createdAt: new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc),
            updatedAt: new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc))
        {
            TrackPaths = [track1.FilePath],
        };
        var newer = new UserPlaylist(
            PlaylistId.New(),
            "Night Drive",
            [track1.Id, track2.Id],
            createdAt: new DateTime(2026, 5, 10, 22, 0, 0, DateTimeKind.Utc),
            updatedAt: new DateTime(2026, 5, 20, 22, 0, 0, DateTimeKind.Utc))
        {
            TrackPaths = [track1.FilePath, track2.FilePath],
        };
        await _playlistRepository.SaveAsync(older);
        await _playlistRepository.SaveAsync(newer);

        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetPlaylistsListAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        Assert.Equal(AudioEffectorResources.URI_PLAYLISTS_LIST, textContent.Uri);
        Assert.Equal(AudioEffectorResources.JSON_MIME_TYPE, textContent.MimeType);

        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.Equal(2, root.GetProperty("totalCount").GetInt32());
        List<JsonElement> playlists = root.GetProperty("playlists").EnumerateArray().ToList();
        Assert.Equal(2, playlists.Count);
        Assert.Equal(newer.Id.Value, playlists[0].GetProperty("id").GetGuid());
        Assert.Equal("Night Drive", playlists[0].GetProperty("name").GetString());
        Assert.Equal(2, playlists[0].GetProperty("trackCount").GetInt32());
        Assert.True(playlists[0].TryGetProperty("updatedAt", out _));
        Assert.Equal(older.Id.Value, playlists[1].GetProperty("id").GetGuid());
        Assert.Equal("Morning Coffee", playlists[1].GetProperty("name").GetString());
        Assert.Equal(1, playlists[1].GetProperty("trackCount").GetInt32());
    }

    /// <summary>
    /// プレイリストが 1 件も登録されていない場合、audioeffector://playlists/list が 0 件と空配列の JSON を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetPlaylistsListAsync_プレイリスト未登録時_0件と空配列のJSONを返す()
    {
        // Arrange
        AudioEffectorResources sut = CreateSut();

        // Act
        ResourceContents result = await sut.GetPlaylistsListAsync();

        // Assert
        TextResourceContents textContent = Assert.IsType<TextResourceContents>(result);
        using JsonDocument doc = JsonDocument.Parse(textContent.Text);
        JsonElement root = doc.RootElement;
        Assert.Equal(0, root.GetProperty("totalCount").GetInt32());
        Assert.Empty(root.GetProperty("playlists").EnumerateArray());
    }

    private AudioEffectorResources CreateSut()
    {
        return new AudioEffectorResources(
            _playbackGatewayMock.Object,
            _libraryService,
            _libraryStatsService,
            _smartTagsService,
            _playlistService,
            _trackRepository,
            NullLogger<AudioEffectorResources>.Instance);
    }

    private Track CreateTrack(
        string title,
        string artist,
        string album,
        string genre,
        TimeSpan duration,
        int sampleRate = 44100,
        int bitsPerSample = 16,
        string fileName = "track.flac")
    {
        string ext = Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant();
        bool isLossless = ext is "FLAC" or "WAV" or "ALAC" or "AIFF";
        bool isHiRes = isLossless && (sampleRate > 48000 || bitsPerSample > 16);

        return new Track
        {
            Title = title,
            Artist = artist,
            Album = album,
            Genre = genre,
            Duration = duration,
            Format = ext,
            SampleRate = sampleRate,
            BitsPerSample = bitsPerSample,
            IsLossless = isLossless,
            IsHiRes = isHiRes,
            FilePath = Path.Combine(_tempDir, fileName),
        };
    }
}
