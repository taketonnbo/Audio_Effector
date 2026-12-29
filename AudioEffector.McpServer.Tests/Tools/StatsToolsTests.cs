using System.IO;
using System.Text.Json;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.McpServer.Protocol;
using AudioEffector.McpServer.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using Moq;

namespace AudioEffector.McpServer.Tests.Tools;

[Trait("Category", "Integration")]
public sealed class StatsToolsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DataDirectoryProvider _dataDirectoryProvider;
    private readonly JsonListeningStatsRepository _statsRepository;
    private readonly JsonTrackRepository _trackRepository;
    private readonly JsonFavoriteRepository _favoriteRepository;
    private readonly Mock<IAudioService> _audioServiceMock;
    private readonly ListeningStatsApplicationService _listeningStatsService;
    private readonly LibraryStatsApplicationService _libraryStatsService;
    private readonly LibraryApplicationService _libraryService;
    private DateTime _currentTime;

    public StatsToolsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorStatsToolsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _currentTime = new DateTime(2026, 5, 20, 21, 30, 0);

        _dataDirectoryProvider = new DataDirectoryProvider(_tempDir);
        _statsRepository = new JsonListeningStatsRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _trackRepository = new JsonTrackRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _favoriteRepository = new JsonFavoriteRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _audioServiceMock = new Mock<IAudioService>();

        _listeningStatsService = new ListeningStatsApplicationService(
            _statsRepository,
            _audioServiceMock.Object,
            clock: () => _currentTime);
        _libraryStatsService = new LibraryStatsApplicationService(
            _statsRepository,
            clock: () => _currentTime);
        _libraryService = new LibraryApplicationService(
            _trackRepository,
            _favoriteRepository,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object);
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
    /// get_listening_stats で引数省略時に全体サマリ（総再生回数・記録済み曲数・直近再生トラック・trackId 解決）が返却されることを検証します。
    /// </summary>
    [Fact]
    public async Task GetListeningStatsAsync_引数省略時_全体リスニング統計サマリと直近再生トラックを返す()
    {
        // Arrange
        Track t1 = CreateTrack("Blue Note", "Miles Trio", "Midnight", Path.Combine(_tempDir, "t1.flac"), TimeSpan.FromMinutes(4));
        Track t2 = CreateTrack("Autumn Leaves", "Miles Trio", "Midnight", Path.Combine(_tempDir, "t2.flac"), TimeSpan.FromMinutes(3));
        await _trackRepository.SaveRangeAsync([t1, t2]);

        _currentTime = new DateTime(2026, 5, 19, 20, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(t1);
        _currentTime = new DateTime(2026, 5, 20, 21, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(t1);
        _currentTime = new DateTime(2026, 5, 20, 21, 15, 0);
        _listeningStatsService.RecordPlaybackCompleted(t2);

        StatsTools sut = CreateSut();

        // Act
        CallToolResult result = await sut.GetListeningStatsAsync();

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.Equal("overall", data.GetProperty("scope").GetString());
        Assert.False(data.TryGetProperty("track", out _));

        JsonElement summary = data.GetProperty("summary");
        Assert.Equal(3, summary.GetProperty("totalPlayCount").GetInt32());
        Assert.Equal(2, summary.GetProperty("recordedTrackCount").GetInt32());
        Assert.Equal(3, summary.GetProperty("playEventCount").GetInt32());
        Assert.Equal(660.0, summary.GetProperty("totalListeningSeconds").GetDouble());
        Assert.Equal("11:00", summary.GetProperty("totalListeningDurationString").GetString());
        Assert.Equal(new DateTime(2026, 5, 20, 21, 15, 0), summary.GetProperty("lastPlayedAt").GetDateTime());

        List<JsonElement> recentTracks = summary.GetProperty("recentTracks").EnumerateArray().ToList();
        Assert.Equal(2, recentTracks.Count);
        Assert.Equal(t2.Id.Value, recentTracks[0].GetProperty("trackId").GetGuid());
        Assert.Equal("Autumn Leaves", recentTracks[0].GetProperty("title").GetString());
        Assert.Equal(1, recentTracks[0].GetProperty("playCount").GetInt32());
        Assert.Equal(t1.Id.Value, recentTracks[1].GetProperty("trackId").GetGuid());
        Assert.Equal(2, recentTracks[1].GetProperty("playCount").GetInt32());
    }

    /// <summary>
    /// get_listening_stats で trackId（優先）または filePath 指定時に対象トラックの統計を返し、未再生トラックでも 0 件の正常応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetListeningStatsAsync_trackIdおよびfilePath指定時_対象トラック統計を返し未再生曲は0件で返す()
    {
        // Arrange
        Track played = CreateTrack("Played Song", "Artist A", "Album A", Path.Combine(_tempDir, "played.flac"), TimeSpan.FromSeconds(180));
        Track unplayed = CreateTrack("Unplayed Song", "Artist A", "Album A", Path.Combine(_tempDir, "unplayed.flac"), TimeSpan.FromSeconds(210));
        await _trackRepository.SaveRangeAsync([played, unplayed]);

        _currentTime = new DateTime(2026, 5, 20, 18, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(played);
        _currentTime = new DateTime(2026, 5, 20, 19, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(played);

        StatsTools sut = CreateSut();

        // Act: 両方指定時は trackId 優先（played）、filePath のみ指定時は unplayed
        CallToolResult byIdResult = await sut.GetListeningStatsAsync(
            trackId: played.Id.Value.ToString(),
            filePath: unplayed.FilePath);
        CallToolResult byPathResult = await sut.GetListeningStatsAsync(filePath: unplayed.FilePath);

        // Assert
        Assert.False(byIdResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(byIdResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("track", data.GetProperty("scope").GetString());
            Assert.False(data.TryGetProperty("summary", out _));
            JsonElement track = data.GetProperty("track");
            Assert.Equal(played.Id.Value, track.GetProperty("trackId").GetGuid());
            Assert.Equal("Played Song", track.GetProperty("title").GetString());
            Assert.Equal(2, track.GetProperty("playCount").GetInt32());
            Assert.Equal(360.0, track.GetProperty("totalListeningSeconds").GetDouble());
            Assert.Equal("06:00", track.GetProperty("totalListeningDurationString").GetString());
            Assert.Equal(new DateTime(2026, 5, 20, 19, 0, 0), track.GetProperty("lastPlayedAt").GetDateTime());
        }

        Assert.False(byPathResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(byPathResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("track", data.GetProperty("scope").GetString());
            JsonElement track = data.GetProperty("track");
            Assert.Equal(unplayed.Id.Value, track.GetProperty("trackId").GetGuid());
            Assert.Equal(0, track.GetProperty("playCount").GetInt32());
            Assert.Equal(0.0, track.GetProperty("totalListeningSeconds").GetDouble());
            Assert.Equal("00:00", track.GetProperty("totalListeningDurationString").GetString());
            Assert.False(track.TryGetProperty("lastPlayedAt", out _));
        }
    }

    /// <summary>
    /// get_listening_stats が再生履歴 0 件時でもエラーとせず空の正常応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetListeningStatsAsync_データ0件時_空の正常応答を返す()
    {
        // Arrange
        StatsTools sut = CreateSut();

        // Act
        CallToolResult result = await sut.GetListeningStatsAsync();

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        JsonElement summary = doc.RootElement.GetProperty("data").GetProperty("summary");
        Assert.Equal(0, summary.GetProperty("totalPlayCount").GetInt32());
        Assert.Equal(0, summary.GetProperty("recordedTrackCount").GetInt32());
        Assert.Equal(0, summary.GetProperty("playEventCount").GetInt32());
        Assert.False(summary.TryGetProperty("lastPlayedAt", out _));
        Assert.Empty(summary.GetProperty("recentTracks").EnumerateArray());
    }

    /// <summary>
    /// get_listening_stats で不正パラメータや未存在トラック指定時に適切なエラーコードを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetListeningStatsAsync_パラメータ不正または未存在時_適切なエラーを返す()
    {
        // Arrange
        StatsTools sut = CreateSut();

        // Act & Assert
        AssertError(await sut.GetListeningStatsAsync(trackId: "invalid-guid"), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetListeningStatsAsync(trackId: Guid.Empty.ToString()), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetListeningStatsAsync(filePath: "relative\\song.flac"), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetListeningStatsAsync(trackId: Guid.NewGuid().ToString()), McpErrorCodes.NOT_FOUND);
        AssertError(await sut.GetListeningStatsAsync(filePath: Path.Combine(_tempDir, "missing.flac")), McpErrorCodes.NOT_FOUND);
    }

    /// <summary>
    /// WPF 側（別リポジトリインスタンス）が ListeningStats.json を更新した直後に、既存の StatsTools インスタンスから再起動なしで最新統計を参照できることを検証します。
    /// </summary>
    [Fact]
    public async Task GetListeningStatsAsync_外部プロセス相当の更新後_再起動なしで最新統計が反映される()
    {
        // Arrange: まず空の状態で 1 度ロードしてキャッシュを構築させる
        Track track = CreateTrack("Fresh Track", "Artist X", "Album X", Path.Combine(_tempDir, "fresh.flac"), TimeSpan.FromSeconds(200));
        await _trackRepository.SaveRangeAsync([track]);
        StatsTools sut = CreateSut();

        CallToolResult beforeResult = await sut.GetListeningStatsAsync(trackId: track.Id.Value.ToString());
        using (JsonDocument doc = ParsePayload(beforeResult))
        {
            Assert.Equal(0, doc.RootElement.GetProperty("data").GetProperty("track").GetProperty("playCount").GetInt32());
        }

        // Act: 別プロセス（WPF 本体）相当の別リポジトリインスタンスで再生統計を更新する
        var externalRepo = new JsonListeningStatsRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        using var externalService = new ListeningStatsApplicationService(
            externalRepo,
            new Mock<IAudioService>().Object,
            clock: () => new DateTime(2026, 5, 20, 22, 0, 0));
        externalService.RecordPlaybackCompleted(track);
        externalService.RecordPlaybackCompleted(track);

        // 既存インスタンスのまま再取得
        CallToolResult afterResult = await sut.GetListeningStatsAsync(trackId: track.Id.Value.ToString());

        // Assert
        Assert.False(afterResult.IsError ?? false);
        using JsonDocument afterDoc = ParsePayload(afterResult);
        JsonElement trackData = afterDoc.RootElement.GetProperty("data").GetProperty("track");
        Assert.Equal(2, trackData.GetProperty("playCount").GetInt32());
        Assert.Equal(400.0, trackData.GetProperty("totalListeningSeconds").GetDouble());
    }

    /// <summary>
    /// get_top_played_tracks が全体ランキングおよび albumId 絞り込みランキングを順位・trackId 付きで返却することを検証します。
    /// </summary>
    [Fact]
    public async Task GetTopPlayedTracksAsync_全体およびalbumId絞り込み時_再生回数降順でtrackId付きランキングを返す()
    {
        // Arrange
        Track a1 = CreateTrack("Alpha 1", "Artist A", "Album Alpha", Path.Combine(_tempDir, "a1.flac"), TimeSpan.FromSeconds(180));
        Track a2 = CreateTrack("Alpha 2", "Artist A", "Album Alpha", Path.Combine(_tempDir, "a2.flac"), TimeSpan.FromSeconds(200));
        Track b1 = CreateTrack("Beta 1", "Artist B", "Album Beta", Path.Combine(_tempDir, "b1.flac"), TimeSpan.FromSeconds(240));
        await _trackRepository.SaveRangeAsync([a1, a2, b1]);

        IReadOnlyList<Album> albums = await _libraryService.GetAllAlbumsAsync();
        Album alphaAlbum = Assert.Single(albums, a => a.Name == "Album Alpha");

        // 再生回数: b1=4回, a2=3回, a1=1回
        for (int i = 0; i < 4; i++)
        {
            _listeningStatsService.RecordPlaybackCompleted(b1);
        }

        for (int i = 0; i < 3; i++)
        {
            _listeningStatsService.RecordPlaybackCompleted(a2);
        }

        _listeningStatsService.RecordPlaybackCompleted(a1);

        StatsTools sut = CreateSut();

        // Act
        CallToolResult overallResult = await sut.GetTopPlayedTracksAsync(limit: 2);
        CallToolResult albumResult = await sut.GetTopPlayedTracksAsync(limit: 10, albumId: alphaAlbum.Id.Value.ToString());

        // Assert 1: 全体ランキング（limit=2 -> b1, a2）
        Assert.False(overallResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(overallResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("overall", data.GetProperty("scope").GetString());
            Assert.Equal(2, data.GetProperty("limit").GetInt32());
            Assert.Equal(2, data.GetProperty("count").GetInt32());
            List<JsonElement> tracks = data.GetProperty("tracks").EnumerateArray().ToList();
            Assert.Equal(1, tracks[0].GetProperty("rank").GetInt32());
            Assert.Equal(b1.Id.Value, tracks[0].GetProperty("trackId").GetGuid());
            Assert.Equal(4, tracks[0].GetProperty("playCount").GetInt32());
            Assert.Equal(2, tracks[1].GetProperty("rank").GetInt32());
            Assert.Equal(a2.Id.Value, tracks[1].GetProperty("trackId").GetGuid());
            Assert.Equal(3, tracks[1].GetProperty("playCount").GetInt32());
        }

        // Assert 2: アルバム絞り込みランキング（Alpha 内のみ -> a2, a1）
        Assert.False(albumResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(albumResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("album", data.GetProperty("scope").GetString());
            Assert.Equal(alphaAlbum.Id.Value, data.GetProperty("albumId").GetGuid());
            Assert.Equal("Album Alpha", data.GetProperty("albumName").GetString());
            Assert.Equal(2, data.GetProperty("count").GetInt32());
            List<JsonElement> tracks = data.GetProperty("tracks").EnumerateArray().ToList();
            Assert.Equal(a2.Id.Value, tracks[0].GetProperty("trackId").GetGuid());
            Assert.Equal(a1.Id.Value, tracks[1].GetProperty("trackId").GetGuid());
        }
    }

    /// <summary>
    /// get_top_played_tracks がデータ 0 件時に空配列の正常応答を返し、不正パラメータや未存在 albumId でエラーを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetTopPlayedTracksAsync_空データと異常系_空応答および適切なエラーを返す()
    {
        // Arrange
        StatsTools sut = CreateSut();

        // Act 1: 空データ
        CallToolResult emptyResult = await sut.GetTopPlayedTracksAsync();

        // Assert 1
        Assert.False(emptyResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(emptyResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(0, data.GetProperty("count").GetInt32());
            Assert.Empty(data.GetProperty("tracks").EnumerateArray());
        }

        // Act & Assert 2: 異常系
        AssertError(await sut.GetTopPlayedTracksAsync(limit: 0), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTopPlayedTracksAsync(limit: -5), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTopPlayedTracksAsync(limit: 101), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTopPlayedTracksAsync(albumId: "not-a-guid"), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTopPlayedTracksAsync(albumId: Guid.Empty.ToString()), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTopPlayedTracksAsync(albumId: Guid.NewGuid().ToString()), McpErrorCodes.NOT_FOUND);
    }

    /// <summary>
    /// get_library_stats がライブラリ全体構成（ジャンル分布・音質分布・フォーマット分布）と期間別リスニング統計（all / 7d）を正確に返却することを検証します。
    /// </summary>
    [Fact]
    public async Task GetLibraryStatsAsync_全期間および7d指定時_ライブラリ構成と期間別統計を正確に返す()
    {
        // Arrange
        Track hiResJazz = CreateTrack(
            "HiRes Jazz",
            "Miles Trio",
            "Midnight",
            Path.Combine(_tempDir, "hires.flac"),
            TimeSpan.FromMinutes(5),
            genre: "Jazz",
            format: "FLAC",
            isLossless: true,
            isHiRes: true);
        Track losslessRock = CreateTrack(
            "Lossless Rock",
            "Rock Band",
            "Thunder",
            Path.Combine(_tempDir, "lossless.flac"),
            TimeSpan.FromMinutes(4),
            genre: "Rock",
            format: "FLAC",
            isLossless: true,
            isHiRes: false);
        Track mp3Jazz = CreateTrack(
            "MP3 Jazz",
            "Miles Trio",
            "Midnight",
            Path.Combine(_tempDir, "mp3.mp3"),
            TimeSpan.FromMinutes(3),
            genre: "Jazz",
            format: "MP3",
            isLossless: false,
            isHiRes: false);

        await _trackRepository.SaveRangeAsync([hiResJazz, losslessRock, mp3Jazz]);
        await _favoriteRepository.AddAsync(hiResJazz.Id);

        // 20 日前の再生（7d 範囲外、all 範囲内）
        _currentTime = new DateTime(2026, 4, 30, 14, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(losslessRock);

        // 2 日前の再生（7d 範囲内）
        _currentTime = new DateTime(2026, 5, 18, 22, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(hiResJazz);
        _listeningStatsService.RecordPlaybackCompleted(hiResJazz);

        // 基準日時を 2026-05-20 に戻す
        _currentTime = new DateTime(2026, 5, 20, 21, 30, 0);
        StatsTools sut = CreateSut();

        // Act
        CallToolResult allResult = await sut.GetLibraryStatsAsync(range: "all");
        CallToolResult recent7dResult = await sut.GetLibraryStatsAsync(range: "7D");

        // Assert 1: 全期間 + ライブラリ構成
        Assert.False(allResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(allResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("all", data.GetProperty("range").GetString());
            Assert.False(data.TryGetProperty("startInclusive", out _));
            Assert.False(data.TryGetProperty("endExclusive", out _));

            JsonElement library = data.GetProperty("library");
            Assert.Equal(3, library.GetProperty("totalTrackCount").GetInt32());
            Assert.Equal(2, library.GetProperty("totalAlbumCount").GetInt32());
            Assert.Equal(2, library.GetProperty("totalArtistCount").GetInt32());
            Assert.Equal(1, library.GetProperty("favoriteTrackCount").GetInt32());
            Assert.Equal(720.0, library.GetProperty("totalDurationSeconds").GetDouble());
            Assert.Equal("12:00", library.GetProperty("totalDurationString").GetString());

            JsonElement quality = library.GetProperty("qualityDistribution");
            Assert.Equal(1, quality.GetProperty("hiResTrackCount").GetInt32());
            Assert.Equal(1, quality.GetProperty("losslessTrackCount").GetInt32());
            Assert.Equal(1, quality.GetProperty("standardTrackCount").GetInt32());
            Assert.Equal(33.33, quality.GetProperty("hiResRatioPercent").GetDouble());
            Assert.Equal(66.67, quality.GetProperty("losslessOrHigherRatioPercent").GetDouble());

            List<JsonElement> genres = library.GetProperty("genreDistribution").EnumerateArray().ToList();
            Assert.Equal(2, genres.Count);
            Assert.Equal("Jazz", genres[0].GetProperty("genre").GetString());
            Assert.Equal(2, genres[0].GetProperty("trackCount").GetInt32());
            Assert.Equal("Rock", genres[1].GetProperty("genre").GetString());
            Assert.Equal(1, genres[1].GetProperty("trackCount").GetInt32());

            JsonElement listening = data.GetProperty("listening");
            Assert.True(listening.GetProperty("hasData").GetBoolean());
            Assert.Equal(3, listening.GetProperty("totalPlayCount").GetInt32());
            Assert.Equal(40.0, listening.GetProperty("dailyAverageListeningSeconds").GetDouble());
            Assert.Equal("00:40", listening.GetProperty("dailyAverageListeningDurationString").GetString());
            Assert.Equal(2, listening.GetProperty("uniqueTrackCount").GetInt32());
            Assert.Equal("Miles Trio", listening.GetProperty("topArtistName").GetString());
        }

        // Assert 2: 7d 指定時は 20 日前の再生が除外され、直近 2 回のみ集計される
        Assert.False(recent7dResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(recent7dResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("7d", data.GetProperty("range").GetString());
            Assert.Equal(new DateTime(2026, 5, 14, 0, 0, 0), data.GetProperty("startInclusive").GetDateTime());
            Assert.Equal(new DateTime(2026, 5, 21, 0, 0, 0), data.GetProperty("endExclusive").GetDateTime());

            JsonElement listening = data.GetProperty("listening");
            Assert.True(listening.GetProperty("hasData").GetBoolean());
            Assert.Equal(2, listening.GetProperty("totalPlayCount").GetInt32());
            Assert.Equal(Math.Round(600.0 / 7.0, 3), listening.GetProperty("dailyAverageListeningSeconds").GetDouble());
            Assert.Equal("01:25", listening.GetProperty("dailyAverageListeningDurationString").GetString());
            Assert.Equal(1, listening.GetProperty("uniqueTrackCount").GetInt32());
            Assert.Equal(22, listening.GetProperty("peakHour").GetInt32());
            JsonElement topTrack = Assert.Single(listening.GetProperty("topTracks").EnumerateArray());
            Assert.Equal(hiResJazz.Id.Value, topTrack.GetProperty("trackId").GetGuid());
        }
    }

    /// <summary>
    /// get_library_stats が空ライブラリ・空再生履歴時に 0 件の正常応答を返し、不正な range 指定時に INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetLibraryStatsAsync_空データと不正range時_空応答およびINVALID_PARAMETERを返す()
    {
        // Arrange
        StatsTools sut = CreateSut();

        // Act 1: 空データ
        CallToolResult emptyResult = await sut.GetLibraryStatsAsync();

        // Assert 1
        Assert.False(emptyResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(emptyResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            JsonElement library = data.GetProperty("library");
            Assert.Equal(0, library.GetProperty("totalTrackCount").GetInt32());
            Assert.Empty(library.GetProperty("genreDistribution").EnumerateArray());
            Assert.Empty(library.GetProperty("formatDistribution").EnumerateArray());

            JsonElement listening = data.GetProperty("listening");
            Assert.False(listening.GetProperty("hasData").GetBoolean());
            Assert.Equal(0, listening.GetProperty("totalPlayCount").GetInt32());
            Assert.Equal(0.0, listening.GetProperty("dailyAverageListeningSeconds").GetDouble());
            Assert.Equal("00:00", listening.GetProperty("dailyAverageListeningDurationString").GetString());
            Assert.Empty(listening.GetProperty("topTracks").EnumerateArray());
        }

        // Act & Assert 2: 不正 range
        AssertError(await sut.GetLibraryStatsAsync(range: ""), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetLibraryStatsAsync(range: "   "), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetLibraryStatsAsync(range: "14d"), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetLibraryStatsAsync(range: "invalid"), McpErrorCodes.INVALID_PARAMETER);
    }

    /// <summary>
    /// 経過日数 1 日（当日再生のみ）のとき、get_library_stats の日平均再生時間が累計再生時間と一致することを検証します（CN-STAT-004）。
    /// </summary>
    [Fact]
    public async Task GetLibraryStatsAsync_経過日数1日の当日再生時_日平均再生時間が累計再生時間と一致すること()
    {
        // Arrange
        Track track = CreateTrack(
            "Single Day Track",
            "Daily Artist",
            "Daily Album",
            Path.Combine(_tempDir, "single_day.flac"),
            TimeSpan.FromMinutes(6));
        await _trackRepository.SaveRangeAsync([track]);

        _currentTime = new DateTime(2026, 5, 20, 21, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(track);
        StatsTools sut = CreateSut();

        // Act
        CallToolResult result = await sut.GetLibraryStatsAsync(range: "all");

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        JsonElement listening = doc.RootElement.GetProperty("data").GetProperty("listening");
        Assert.Equal(360.0, listening.GetProperty("totalListeningSeconds").GetDouble());
        Assert.Equal(360.0, listening.GetProperty("dailyAverageListeningSeconds").GetDouble());
        Assert.Equal("06:00", listening.GetProperty("dailyAverageListeningDurationString").GetString());
    }

    /// <summary>
    /// get_library_stats の期間別 TOP N ランキング（曲・アーティスト・アルバム）が累計再生時間降順で整列され、
    /// RatioPercent が累計再生時間基準で 1 位 100%・下位単調減少となることを検証します（CN-STAT-005）。
    /// </summary>
    [Fact]
    public async Task GetLibraryStatsAsync_再生回数より累計再生時間が長い項目存在時_累計再生時間降順とRatioPercentが整合すること()
    {
        // Arrange
        Track shortTrack = CreateTrack(
            "Short Song",
            "Short Artist",
            "Short Album",
            Path.Combine(_tempDir, "short.flac"),
            TimeSpan.FromMinutes(1));
        Track longTrack = CreateTrack(
            "Long Song",
            "Long Artist",
            "Long Album",
            Path.Combine(_tempDir, "long.flac"),
            TimeSpan.FromMinutes(10));
        await _trackRepository.SaveRangeAsync([shortTrack, longTrack]);

        // Short Song: 1分×3回 = 3分
        _currentTime = new DateTime(2026, 5, 20, 18, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(shortTrack);
        _currentTime = new DateTime(2026, 5, 20, 18, 5, 0);
        _listeningStatsService.RecordPlaybackCompleted(shortTrack);
        _currentTime = new DateTime(2026, 5, 20, 18, 10, 0);
        _listeningStatsService.RecordPlaybackCompleted(shortTrack);

        // Long Song: 10分×1回 = 10分
        _currentTime = new DateTime(2026, 5, 20, 19, 0, 0);
        _listeningStatsService.RecordPlaybackCompleted(longTrack);

        StatsTools sut = CreateSut();

        // Act
        CallToolResult result = await sut.GetLibraryStatsAsync(range: "all");

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        JsonElement listening = doc.RootElement.GetProperty("data").GetProperty("listening");
        Assert.Equal("Long Artist", listening.GetProperty("topArtistName").GetString());
        Assert.Equal(1, listening.GetProperty("topArtistPlayCount").GetInt32());

        List<JsonElement> topTracks = listening.GetProperty("topTracks").EnumerateArray().ToList();
        Assert.Equal(2, topTracks.Count);
        Assert.Equal("Long Song", topTracks[0].GetProperty("title").GetString());
        Assert.Equal(100.0, topTracks[0].GetProperty("ratioPercent").GetDouble());
        Assert.Equal("Short Song", topTracks[1].GetProperty("title").GetString());
        Assert.Equal(30.0, topTracks[1].GetProperty("ratioPercent").GetDouble());

        List<JsonElement> topArtists = listening.GetProperty("topArtists").EnumerateArray().ToList();
        Assert.Equal(2, topArtists.Count);
        Assert.Equal("Long Artist", topArtists[0].GetProperty("artistName").GetString());
        Assert.Equal(100.0, topArtists[0].GetProperty("ratioPercent").GetDouble());
        Assert.Equal("Short Artist", topArtists[1].GetProperty("artistName").GetString());
        Assert.Equal(30.0, topArtists[1].GetProperty("ratioPercent").GetDouble());

        List<JsonElement> topAlbums = listening.GetProperty("topAlbums").EnumerateArray().ToList();
        Assert.Equal(2, topAlbums.Count);
        Assert.Equal("Long Album", topAlbums[0].GetProperty("albumTitle").GetString());
        Assert.Equal(100.0, topAlbums[0].GetProperty("ratioPercent").GetDouble());
        Assert.Equal("Short Album", topAlbums[1].GetProperty("albumTitle").GetString());
        Assert.Equal(30.0, topAlbums[1].GetProperty("ratioPercent").GetDouble());
    }

    private StatsTools CreateSut() =>
        new(
            _listeningStatsService,
            _libraryStatsService,
            _libraryService,
            _trackRepository,
            NullLogger<StatsTools>.Instance,
            clock: () => _currentTime);

    private static Track CreateTrack(
        string title,
        string artist,
        string album,
        string filePath,
        TimeSpan duration,
        string genre = "Jazz",
        string format = "FLAC",
        bool isLossless = true,
        bool isHiRes = false)
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(filePath),
            title: title,
            artist: artist,
            album: album,
            duration: duration,
            format: format,
            genre: genre,
            isLossless: isLossless,
            isHiRes: isHiRes);
    }

    private static JsonDocument ParsePayload(CallToolResult result)
    {
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        return JsonDocument.Parse(textBlock.Text);
    }

    private static void AssertError(CallToolResult result, string expectedCode)
    {
        Assert.True(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }
}
