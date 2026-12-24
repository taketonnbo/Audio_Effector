using System.IO;
using System.Text.Json;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using AudioEffector.McpServer.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using Moq;

namespace AudioEffector.McpServer.Tests.Tools;

[Trait("Category", "Integration")]
public sealed class SmartTagToolsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DataDirectoryProvider _dataDirectoryProvider;
    private readonly JsonTagRepository _tagRepository;
    private readonly JsonTrackRepository _trackRepository;
    private readonly JsonPlaylistRepository _playlistRepository;
    private readonly SmartTagsApplicationService _smartTagsService;
    private readonly PlaylistApplicationService _playlistService;

    public SmartTagToolsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorSmartTagToolsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        _dataDirectoryProvider = new DataDirectoryProvider(_tempDir);
        _tagRepository = new JsonTagRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _trackRepository = new JsonTrackRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        _playlistRepository = new JsonPlaylistRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);

        var eventBus = new Mock<IEventBus>();
        _playlistService = new PlaylistApplicationService(
            _playlistRepository,
            _trackRepository,
            eventBus.Object);
        _smartTagsService = new SmartTagsApplicationService(
            _tagRepository,
            _playlistService,
            nextRandomInt: _ => 0);
    }

    public void Dispose()
    {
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
    /// list_tags がライブラリ内トラックを対象としたタグクラウドを使用件数降順で返却し、limit 絞り込み時も totalTagCount が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task ListTagsAsync_ライブラリ内タグ存在時とlimit指定時_使用件数降順のタグクラウドを返す()
    {
        // Arrange
        Track track1 = CreateTrack("Night Drive", "City Lights", "Midnight", Path.Combine(_tempDir, "t1.flac"));
        Track track2 = CreateTrack("Ocean Breeze", "City Lights", "Midnight", Path.Combine(_tempDir, "t2.flac"));
        await _trackRepository.SaveRangeAsync([track1, track2]);

        _smartTagsService.AddTagToTracks([track1.Id, track2.Id], "#Chill");
        _smartTagsService.AddTagToTracks([track1.Id], "#Drive");
        // ライブラリに存在しない曲のタグは集計対象外になること
        _smartTagsService.AddTagToTracks([TrackId.New()], "#Orphan");

        SmartTagTools sut = CreateSut();

        // Act
        CallToolResult allResult = await sut.ListTagsAsync();
        CallToolResult limitedResult = await sut.ListTagsAsync(limit: 1);

        // Assert
        Assert.False(allResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(allResult))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(2, data.GetProperty("totalTagCount").GetInt32());
            Assert.Equal(2, data.GetProperty("count").GetInt32());
            List<JsonElement> tags = data.GetProperty("tags").EnumerateArray().ToList();
            Assert.Equal("Chill", tags[0].GetProperty("tagName").GetString());
            Assert.Equal(2, tags[0].GetProperty("trackCount").GetInt32());
            Assert.Equal("Drive", tags[1].GetProperty("tagName").GetString());
            Assert.Equal(1, tags[1].GetProperty("trackCount").GetInt32());
        }

        Assert.False(limitedResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(limitedResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(2, data.GetProperty("totalTagCount").GetInt32());
            Assert.Equal(1, data.GetProperty("count").GetInt32());
            JsonElement singleTag = Assert.Single(data.GetProperty("tags").EnumerateArray());
            Assert.Equal("Chill", singleTag.GetProperty("tagName").GetString());
        }
    }

    /// <summary>
    /// list_tags で範囲外の limit を指定した場合、INVALID_PARAMETER エラーを返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(201)]
    public async Task ListTagsAsync_limit範囲外_INVALID_PARAMETERを返す(int invalidLimit)
    {
        // Arrange
        SmartTagTools sut = CreateSut();

        // Act
        CallToolResult result = await sut.ListTagsAsync(limit: invalidLimit);

        // Assert
        AssertError(result, McpErrorCodes.INVALID_PARAMETER);
    }

    /// <summary>
    /// get_track_tags が trackId（優先）または filePath で対象楽曲のスマートタグ一覧を取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task GetTrackTagsAsync_trackIdおよびfilePath指定時_対象楽曲のタグ一覧を返す()
    {
        // Arrange
        Track track1 = CreateTrack("Soft Rain", "Miles Trio", "Blue", Path.Combine(_tempDir, "rain.flac"));
        Track track2 = CreateTrack("Morning Sun", "Miles Trio", "Blue", Path.Combine(_tempDir, "sun.flac"));
        await _trackRepository.SaveRangeAsync([track1, track2]);
        _smartTagsService.AddTagToTracks([track1.Id], "Chill");
        _smartTagsService.AddTagToTracks([track1.Id], "夜作業");
        _smartTagsService.AddTagToTracks([track2.Id], "Morning");

        SmartTagTools sut = CreateSut();

        // Act: 両方指定時は trackId（track1）が優先される
        CallToolResult byIdResult = await sut.GetTrackTagsAsync(
            trackId: track1.Id.Value.ToString(),
            filePath: track2.FilePath);
        CallToolResult byPathResult = await sut.GetTrackTagsAsync(filePath: track2.FilePath);

        // Assert
        Assert.False(byIdResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(byIdResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(track1.Id.Value, data.GetProperty("trackId").GetGuid());
            Assert.Equal("Soft Rain", data.GetProperty("title").GetString());
            Assert.Equal(2, data.GetProperty("tagCount").GetInt32());
            List<string?> tags = data.GetProperty("tags").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert.Equal(["Chill", "夜作業"], tags);
        }

        Assert.False(byPathResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(byPathResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(track2.Id.Value, data.GetProperty("trackId").GetGuid());
            Assert.Equal(1, data.GetProperty("tagCount").GetInt32());
            Assert.Equal("Morning", Assert.Single(data.GetProperty("tags").EnumerateArray()).GetString());
        }
    }

    /// <summary>
    /// get_track_tags でパラメータ不正やトラック未存在時に適切なエラーコードを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetTrackTagsAsync_パラメータ不正または未存在時_適切なエラーを返す()
    {
        // Arrange
        SmartTagTools sut = CreateSut();

        // Act & Assert
        AssertError(await sut.GetTrackTagsAsync(), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTrackTagsAsync(trackId: "not-a-guid"), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTrackTagsAsync(trackId: Guid.Empty.ToString()), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTrackTagsAsync(filePath: "relative\\track.flac"), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GetTrackTagsAsync(trackId: Guid.NewGuid().ToString()), McpErrorCodes.NOT_FOUND);
        AssertError(await sut.GetTrackTagsAsync(filePath: Path.Combine(_tempDir, "missing.flac")), McpErrorCodes.NOT_FOUND);
    }

    /// <summary>
    /// add_tags_to_tracks が複数曲へ複数タグを一括付与・正規化し、既存タグ重複スキップと別リポジトリインスタンスからの最新再読込が機能することを検証します。
    /// </summary>
    [Fact]
    public async Task AddTagsToTracksAsync_複数曲へ一括付与時_正規化と重複スキップおよび永続化が行われる()
    {
        // Arrange
        Track track1 = CreateTrack("Track 1", "Artist A", "Album A", Path.Combine(_tempDir, "a1.flac"));
        Track track2 = CreateTrack("Track 2", "Artist A", "Album A", Path.Combine(_tempDir, "a2.flac"));
        await _trackRepository.SaveRangeAsync([track1, track2]);
        // track1 からは既存の正規表記 "Chill" を事前付与しておく
        _smartTagsService.AddTagToTracks([track1.Id], "Chill");

        SmartTagTools sut = CreateSut();

        // Act: track1 は trackIds と filePaths の双方で重複指定。
        // "  #Chill " は既存 "Chill" と重複スキップ、"  #chill " は大小違いで新規追加、"＃夜作業" と "夜作業" は重複排除
        CallToolResult result = await sut.AddTagsToTracksAsync(
            tags: ["  #Chill ", "  #chill ", "＃夜作業", "夜作業"],
            trackIds: [track1.Id.Value.ToString()],
            filePaths: [track1.FilePath, track2.FilePath]);

        // Assert
        Assert.False(result.IsError ?? false);
        using (JsonDocument doc = ParsePayload(result))
        {
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("add_tags", data.GetProperty("operation").GetString());
            Assert.Equal(2, data.GetProperty("targetTrackCount").GetInt32());
            // 2曲 × 3タグ = 6組のうち track1×Chill は既存スキップのため 5 追加・1 スキップ
            Assert.Equal(5, data.GetProperty("changedCount").GetInt32());
            Assert.Equal(1, data.GetProperty("skippedCount").GetInt32());
            List<string?> normalizedTags = data.GetProperty("normalizedTags").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert.Equal(["Chill", "chill", "夜作業"], normalizedTags);
        }

        // 別プロセス相当の新規リポジトリインスタンスから TrackTags.json を再読込して永続化を検証
        var externalRepo = new JsonTagRepository(_dataDirectoryProvider, JsonFileLockHelper.Default);
        var externalService = new SmartTagsApplicationService(externalRepo);
        Assert.Equal(["Chill", "chill", "夜作業"], externalService.GetTagsForTrack(track1.Id));
        Assert.Equal(["Chill", "chill", "夜作業"], externalService.GetTagsForTrack(track2.Id));
    }

    /// <summary>
    /// add_tags_to_tracks で不正パラメータや未存在トラックが混在する場合、タグを変更せず適切なエラーを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task AddTagsToTracksAsync_不正引数または未存在トラック混在時_変更せずエラーを返す()
    {
        // Arrange
        Track track1 = CreateTrack("Track 1", "Artist A", "Album A", Path.Combine(_tempDir, "a1.flac"));
        await _trackRepository.SaveRangeAsync([track1]);
        SmartTagTools sut = CreateSut();

        // Act & Assert
        AssertError(await sut.AddTagsToTracksAsync(tags: [], trackIds: [track1.Id.Value.ToString()]), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.AddTagsToTracksAsync(tags: ["###"], trackIds: [track1.Id.Value.ToString()]), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.AddTagsToTracksAsync(tags: ["Chill"]), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.AddTagsToTracksAsync(tags: ["Chill"], trackIds: ["invalid"]), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.AddTagsToTracksAsync(tags: ["Chill"], filePaths: ["relative.flac"]), McpErrorCodes.INVALID_PARAMETER);

        // 存在する track1 と存在しない GUID を混在させた場合は NOT_FOUND とし、track1 にもタグを付与しない
        CallToolResult notFoundResult = await sut.AddTagsToTracksAsync(
            tags: ["Chill"],
            trackIds: [track1.Id.Value.ToString(), Guid.NewGuid().ToString()]);
        AssertError(notFoundResult, McpErrorCodes.NOT_FOUND);
        Assert.Empty(_smartTagsService.GetTagsForTrack(track1.Id));
    }

    /// <summary>
    /// remove_tags_from_tracks が複数曲から指定タグを一括削除し、未付与分を skippedCount に集計して永続化することを検証します。
    /// </summary>
    [Fact]
    public async Task RemoveTagsFromTracksAsync_複数曲から一括削除時_削除件数とスキップ件数を返し永続化する()
    {
        // Arrange
        Track track1 = CreateTrack("Track 1", "Artist A", "Album A", Path.Combine(_tempDir, "r1.flac"));
        Track track2 = CreateTrack("Track 2", "Artist A", "Album A", Path.Combine(_tempDir, "r2.flac"));
        await _trackRepository.SaveRangeAsync([track1, track2]);
        _smartTagsService.AddTagToTracks([track1.Id, track2.Id], "Chill");
        _smartTagsService.AddTagToTracks([track1.Id], "Drive");

        SmartTagTools sut = CreateSut();

        // Act 1: 大小違いのタグ指定では削除されないこと
        CallToolResult mismatchResult = await sut.RemoveTagsFromTracksAsync(
            tags: ["#chill", "＃DRIVE"],
            trackIds: [track1.Id.Value.ToString(), track2.Id.Value.ToString()]);
        Assert.False(mismatchResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(mismatchResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(0, data.GetProperty("changedCount").GetInt32());
            Assert.Equal(4, data.GetProperty("skippedCount").GetInt32());
        }

        // Act 2: 完全一致指定で track1 からは Chill/Drive 両方削除、track2 からは Chill のみ削除（Drive は未付与スキップ）
        CallToolResult result = await sut.RemoveTagsFromTracksAsync(
            tags: ["#Chill", "＃Drive"],
            trackIds: [track1.Id.Value.ToString(), track2.Id.Value.ToString()]);

        // Assert
        Assert.False(result.IsError ?? false);
        using (JsonDocument doc = ParsePayload(result))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("remove_tags", data.GetProperty("operation").GetString());
            Assert.Equal(2, data.GetProperty("targetTrackCount").GetInt32());
            Assert.Equal(3, data.GetProperty("changedCount").GetInt32());
            Assert.Equal(1, data.GetProperty("skippedCount").GetInt32());
        }

        Assert.Empty(_smartTagsService.GetTagsForTrack(track1.Id));
        Assert.Empty(_smartTagsService.GetTagsForTrack(track2.Id));
    }

    /// <summary>
    /// generate_smart_mix が AND / OR 条件・excludeTags 除外・maxTracks 上限および saveAsPlaylist=true によるプレイリスト永続化を正しく実行することを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_ANDとORおよび除外タグとプレイリスト保存_期待通りのミックスを生成し永続化する()
    {
        // Arrange
        Track t1 = CreateTrack("Fast Lane", "Band A", "Drive", Path.Combine(_tempDir, "m1.flac"));
        Track t2 = CreateTrack("Slow Ballad", "Band A", "Drive", Path.Combine(_tempDir, "m2.flac"));
        Track t3 = CreateTrack("Highway Star", "Band B", "Drive", Path.Combine(_tempDir, "m3.flac"));
        Track t4 = CreateTrack("Night Study", "Band C", "Chill", Path.Combine(_tempDir, "m4.flac"));
        await _trackRepository.SaveRangeAsync([t1, t2, t3, t4]);

        _smartTagsService.AddTagToTracks([t1.Id, t2.Id, t3.Id], "ドライブ");
        _smartTagsService.AddTagToTracks([t1.Id, t2.Id, t3.Id], "アップテンポ");
        _smartTagsService.AddTagToTracks([t2.Id], "バラード");
        _smartTagsService.AddTagToTracks([t4.Id], "チル");

        SmartTagTools sut = CreateSut();

        // Act 1: AND + excludeTags + maxTracks=1（totalMatchedCount=2, count=1, 未保存）
        CallToolResult andResult = await sut.GenerateSmartMixAsync(
            includeTags: ["#ドライブ", "#アップテンポ"],
            excludeTags: ["#バラード"],
            matchMode: "all",
            maxTracks: 1,
            saveAsPlaylist: false);

        // Assert 1
        Assert.False(andResult.IsError ?? false);
        using (JsonDocument doc = ParsePayload(andResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("all", data.GetProperty("matchMode").GetString());
            Assert.Equal(2, data.GetProperty("totalMatchedCount").GetInt32());
            Assert.Equal(1, data.GetProperty("count").GetInt32());
            Assert.Equal("#ドライブ & #アップテンポ", data.GetProperty("suggestedPlaylistName").GetString());
            Assert.False(data.GetProperty("savedAsPlaylist").GetBoolean());
            Assert.False(data.TryGetProperty("savedPlaylistId", out _));
            JsonElement track = Assert.Single(data.GetProperty("tracks").EnumerateArray());
            Guid returnedId = track.GetProperty("id").GetGuid();
            Assert.True(returnedId == t1.Id.Value || returnedId == t3.Id.Value);
        }

        // Act 2: OR + excludeTags + saveAsPlaylist=true（playlistName 省略で自動命名）
        CallToolResult orSaveResult = await sut.GenerateSmartMixAsync(
            includeTags: ["ドライブ", "チル"],
            excludeTags: ["バラード"],
            matchMode: "any",
            maxTracks: 30,
            saveAsPlaylist: true);

        // Assert 2
        Assert.False(orSaveResult.IsError ?? false);
        Guid savedPlaylistId;
        using (JsonDocument doc = ParsePayload(orSaveResult))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal("any", data.GetProperty("matchMode").GetString());
            Assert.Equal(3, data.GetProperty("totalMatchedCount").GetInt32());
            Assert.Equal(3, data.GetProperty("count").GetInt32());
            Assert.Equal("#ドライブ | #チル", data.GetProperty("suggestedPlaylistName").GetString());
            Assert.True(data.GetProperty("savedAsPlaylist").GetBoolean());
            savedPlaylistId = data.GetProperty("savedPlaylistId").GetGuid();
            Assert.NotEqual(Guid.Empty, savedPlaylistId);
            Assert.Equal("#ドライブ | #チル", data.GetProperty("savedPlaylistName").GetString());
        }

        // 永続化されたプレイリストを PlaylistApplicationService から取得できること
        IReadOnlyList<UserPlaylist> savedPlaylists = await _playlistService.GetAllPlaylistsAsync();
        UserPlaylist saved = Assert.Single(savedPlaylists, p => p.Id.Value == savedPlaylistId);
        Assert.Equal("#ドライブ | #チル", saved.Name);
        Assert.Equal(3, saved.TrackCount);
        Assert.DoesNotContain(t2.Id, saved.TrackIds);
    }

    /// <summary>
    /// generate_smart_mix で一致トラックが 0 件の場合、saveAsPlaylist=true でも空プレイリストを保存せず正常応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_一致0件時_saveAsPlaylist有効でもプレイリストを保存せず正常応答を返す()
    {
        // Arrange
        Track t1 = CreateTrack("Track 1", "Artist", "Album", Path.Combine(_tempDir, "z1.flac"));
        await _trackRepository.SaveRangeAsync([t1]);
        SmartTagTools sut = CreateSut();

        // Act
        CallToolResult result = await sut.GenerateSmartMixAsync(
            includeTags: ["存在しないタグ"],
            saveAsPlaylist: true,
            playlistName: "空ミックス");

        // Assert
        Assert.False(result.IsError ?? false);
        using (JsonDocument doc = ParsePayload(result))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(0, data.GetProperty("totalMatchedCount").GetInt32());
            Assert.Equal(0, data.GetProperty("count").GetInt32());
            Assert.False(data.GetProperty("savedAsPlaylist").GetBoolean());
            Assert.False(data.TryGetProperty("savedPlaylistId", out _));
            Assert.Empty(data.GetProperty("tracks").EnumerateArray());
        }

        Assert.Empty(await _playlistService.GetAllPlaylistsAsync());
    }

    /// <summary>
    /// generate_smart_mix で不正パラメータを指定した場合に INVALID_PARAMETER エラーを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_不正パラメータ指定時_INVALID_PARAMETERを返す()
    {
        // Arrange
        SmartTagTools sut = CreateSut();

        // Act & Assert
        AssertError(await sut.GenerateSmartMixAsync(includeTags: []), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GenerateSmartMixAsync(includeTags: ["   "]), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GenerateSmartMixAsync(includeTags: ["Chill"], excludeTags: ["###"]), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GenerateSmartMixAsync(includeTags: ["Chill"], matchMode: "xor"), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GenerateSmartMixAsync(includeTags: ["Chill"], maxTracks: 0), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GenerateSmartMixAsync(includeTags: ["Chill"], maxTracks: 201), McpErrorCodes.INVALID_PARAMETER);
        AssertError(await sut.GenerateSmartMixAsync(includeTags: ["Chill"], saveAsPlaylist: true, playlistName: "   "), McpErrorCodes.INVALID_PARAMETER);
        AssertError(
            await sut.GenerateSmartMixAsync(
                includeTags: ["Chill"],
                saveAsPlaylist: true,
                playlistName: new string('a', PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH + 1)),
            McpErrorCodes.INVALID_PARAMETER);
    }

    /// <summary>
    /// キャンセル済み CancellationToken を渡した場合に OPERATION_CANCELLED エラーが返ることを検証します。
    /// </summary>
    [Fact]
    public async Task ListTagsAsync_キャンセル要求時_OPERATION_CANCELLEDを返す()
    {
        // Arrange
        SmartTagTools sut = CreateSut();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        CallToolResult result = await sut.ListTagsAsync(cancellationToken: cts.Token);

        // Assert
        AssertError(result, McpErrorCodes.OPERATION_CANCELLED);
    }

    /// <summary>
    /// generate_smart_mix で saveAsPlaylist=true によりプレイリストを保存した場合に IPC プレイリスト同期通知が呼び出されることを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_SaveAsPlaylistがtrue時_IPCプレイリスト同期通知が呼び出される()
    {
        // Arrange
        Track track = CreateTrack("Chill Wave", "Artist A", "Album A", @"C:\Music\chill_wave.flac");
        await _trackRepository.SaveRangeAsync([track]);
        _smartTagsService.AddTagToTracks([track.Id], "Chill");

        var gatewayMock = new Mock<IPlaybackControlGateway>();
        gatewayMock
            .Setup(g => g.NotifyPlaylistsChangedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<bool>.Success(true));

        var dataDirMock = new Mock<IDataDirectoryProvider>();
        dataDirMock.SetupGet(d => d.IsCustomDirectory).Returns(false);

        SmartTagTools sut = CreateSut(gatewayMock.Object, dataDirMock.Object);

        // Act
        CallToolResult result = await sut.GenerateSmartMixAsync(
            includeTags: ["Chill"],
            saveAsPlaylist: true,
            playlistName: "Chill Smart Mix");

        // Assert
        Assert.False(result.IsError ?? false);
        gatewayMock.Verify(g => g.NotifyPlaylistsChangedAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// generate_smart_mix で saveAsPlaylist=false またはカスタムデータディレクトリ使用時は IPC プレイリスト同期通知を呼ばないことを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_SaveAsPlaylistがfalseまたはカスタムディレクトリ時_IPC同期通知を呼ばない()
    {
        // Arrange
        Track track = CreateTrack("Night Drive", "Artist B", "Album B", @"C:\Music\night_drive.flac");
        await _trackRepository.SaveRangeAsync([track]);
        _smartTagsService.AddTagToTracks([track.Id], "Drive");

        var gatewayMock = new Mock<IPlaybackControlGateway>();
        var defaultDirMock = new Mock<IDataDirectoryProvider>();
        defaultDirMock.SetupGet(d => d.IsCustomDirectory).Returns(false);

        var customDirMock = new Mock<IDataDirectoryProvider>();
        customDirMock.SetupGet(d => d.IsCustomDirectory).Returns(true);

        SmartTagTools sutNoSave = CreateSut(gatewayMock.Object, defaultDirMock.Object);
        SmartTagTools sutCustomDir = CreateSut(gatewayMock.Object, customDirMock.Object);

        // Act
        CallToolResult resNoSave = await sutNoSave.GenerateSmartMixAsync(includeTags: ["Drive"], saveAsPlaylist: false);
        CallToolResult resCustomDir = await sutCustomDir.GenerateSmartMixAsync(includeTags: ["Drive"], saveAsPlaylist: true, playlistName: "Custom Mix");

        // Assert
        Assert.False(resNoSave.IsError ?? false);
        Assert.False(resCustomDir.IsError ?? false);
        gatewayMock.Verify(g => g.NotifyPlaylistsChangedAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// generate_smart_mix のプレイリスト保存後に WPF 未起動または IPC 例外が発生しても成功応答と永続化が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_IPC未起動または例外時でも保存成功応答を返す()
    {
        // Arrange
        Track track = CreateTrack("Ambient Sky", "Artist C", "Album C", @"C:\Music\ambient.flac");
        await _trackRepository.SaveRangeAsync([track]);
        _smartTagsService.AddTagToTracks([track.Id], "Ambient");

        var failingGateway = new Mock<IPlaybackControlGateway>();
        failingGateway
            .Setup(g => g.NotifyPlaylistsChangedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<bool>.Failure(McpErrorCodes.WPF_APP_NOT_RUNNING, "WPF not running"));

        SmartTagTools sut = CreateSut(failingGateway.Object);

        // Act
        CallToolResult result = await sut.GenerateSmartMixAsync(
            includeTags: ["Ambient"],
            saveAsPlaylist: true,
            playlistName: "Offline Ambient Mix");

        // Assert
        Assert.False(result.IsError ?? false);
        IReadOnlyList<UserPlaylist> saved = await _playlistService.GetAllPlaylistsAsync();
        Assert.Contains(saved, p => p.Name == "Offline Ambient Mix");
        failingGateway.Verify(g => g.NotifyPlaylistsChangedAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// add_tags_to_tracks および remove_tags_from_tracks で実際に変更が発生した場合のみ IPC スマートタグ同期通知が呼ばれることを検証します。
    /// </summary>
    [Fact]
    public async Task AddAndRemoveTagsToTracksAsync_変更発生時のみIPCスマートタグ同期通知が呼び出される()
    {
        // Arrange
        Track track = CreateTrack("Tag Sync Track", "Artist T", "Album T", @"C:\Music\tag_sync.flac");
        await _trackRepository.SaveRangeAsync([track]);
        string trackId = track.Id.Value.ToString("D");

        var gatewayMock = new Mock<IPlaybackControlGateway>();
        gatewayMock
            .Setup(g => g.NotifySmartTagsChangedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<bool>.Success(true));

        var dataDirMock = new Mock<IDataDirectoryProvider>();
        dataDirMock.SetupGet(d => d.IsCustomDirectory).Returns(false);

        SmartTagTools sut = CreateSut(gatewayMock.Object, dataDirMock.Object);

        // Act 1: 新規付与（changed > 0 → 通知あり）
        CallToolResult addRes = await sut.AddTagsToTracksAsync(["Chill"], trackIds: [trackId]);
        // Act 2: 重複付与（changed == 0 → 通知なし）
        CallToolResult dupAddRes = await sut.AddTagsToTracksAsync(["Chill"], trackIds: [trackId]);
        // Act 3: 削除（changed > 0 → 通知あり）
        CallToolResult removeRes = await sut.RemoveTagsFromTracksAsync(["Chill"], trackIds: [trackId]);
        // Act 4: 未付与タグ削除（changed == 0 → 通知なし）
        CallToolResult noopRemoveRes = await sut.RemoveTagsFromTracksAsync(["Chill"], trackIds: [trackId]);

        // Assert
        Assert.False(addRes.IsError ?? false);
        Assert.False(dupAddRes.IsError ?? false);
        Assert.False(removeRes.IsError ?? false);
        Assert.False(noopRemoveRes.IsError ?? false);
        gatewayMock.Verify(g => g.NotifySmartTagsChangedAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    /// <summary>
    /// カスタム --data-dir 使用時は IPC スマートタグ同期通知をスキップし、WPF 未起動・IPC 例外時でも成功応答と永続化を維持することを検証します。
    /// </summary>
    [Fact]
    public async Task AddAndRemoveTagsToTracksAsync_カスタムディレクトリ時スキップおよびIPC失敗時成功維持()
    {
        // Arrange
        Track track = CreateTrack("Offline Tag Track", "Artist O", "Album O", @"C:\Music\offline_tag.flac");
        await _trackRepository.SaveRangeAsync([track]);
        string trackId = track.Id.Value.ToString("D");

        var customGateway = new Mock<IPlaybackControlGateway>();
        var customDirMock = new Mock<IDataDirectoryProvider>();
        customDirMock.SetupGet(d => d.IsCustomDirectory).Returns(true);
        SmartTagTools sutCustom = CreateSut(customGateway.Object, customDirMock.Object);

        var notRunningGateway = new Mock<IPlaybackControlGateway>();
        notRunningGateway
            .Setup(g => g.NotifySmartTagsChangedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<bool>.Failure(McpErrorCodes.WPF_APP_NOT_RUNNING, "WPF not running"));
        SmartTagTools sutNotRunning = CreateSut(notRunningGateway.Object);

        var throwingGateway = new Mock<IPlaybackControlGateway>();
        throwingGateway
            .Setup(g => g.NotifySmartTagsChangedAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("pipe broken"));
        SmartTagTools sutThrowing = CreateSut(throwingGateway.Object);

        // Act
        CallToolResult customAddRes = await sutCustom.AddTagsToTracksAsync(["CustomTag"], trackIds: [trackId]);
        CallToolResult notRunningAddRes = await sutNotRunning.AddTagsToTracksAsync(["OfflineTag"], trackIds: [trackId]);
        CallToolResult throwingRemoveRes = await sutThrowing.RemoveTagsFromTracksAsync(["OfflineTag"], trackIds: [trackId]);

        // Assert
        Assert.False(customAddRes.IsError ?? false);
        Assert.False(notRunningAddRes.IsError ?? false);
        Assert.False(throwingRemoveRes.IsError ?? false);
        customGateway.Verify(g => g.NotifySmartTagsChangedAsync(It.IsAny<CancellationToken>()), Times.Never);
        notRunningGateway.Verify(g => g.NotifySmartTagsChangedAsync(It.IsAny<CancellationToken>()), Times.Once);
        throwingGateway.Verify(g => g.NotifySmartTagsChangedAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(["CustomTag"], _smartTagsService.GetTagsForTrack(track.Id));
    }

    /// <summary>
    /// generate_smart_mix でプレイリスト名がトリム後 100 文字なら保存成功し、101 文字なら INVALID_PARAMETER（maxLength: 100）、自動生成名が 100 文字超の場合は 100 文字へ切り詰められることを検証します（#1014）。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_プレイリスト名文字数境界_トリム後100文字は成功し101文字は拒否され自動生成名超過時は100文字へ切り詰められる()
    {
        // Arrange
        Track track = CreateTrack("Boundary Mix Track", "Artist B", "Album B", @"C:\Music\boundary_mix.flac");
        await _trackRepository.SaveRangeAsync([track]);
        string longTag1 = new('a', 60);
        string longTag2 = new('b', 60);
        _smartTagsService.AddTagToTracks([track.Id], longTag1);
        _smartTagsService.AddTagToTracks([track.Id], longTag2);

        SmartTagTools sut = CreateSut();
        string exact100 = new('M', 100);
        string padded100 = $"  {exact100}  ";
        string over101 = new('N', 101);

        // Act
        CallToolResult exactRes = await sut.GenerateSmartMixAsync(
            includeTags: [longTag1],
            saveAsPlaylist: true,
            playlistName: padded100);
        CallToolResult overRes = await sut.GenerateSmartMixAsync(
            includeTags: [longTag1],
            saveAsPlaylist: true,
            playlistName: over101);
        CallToolResult autoTruncatedRes = await sut.GenerateSmartMixAsync(
            includeTags: [longTag1, longTag2],
            saveAsPlaylist: true,
            playlistName: null);

        // Assert
        Assert.False(exactRes.IsError ?? false);
        using (JsonDocument doc = ParsePayload(exactRes))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.True(data.GetProperty("savedAsPlaylist").GetBoolean());
            Assert.Equal(exact100, data.GetProperty("savedPlaylistName").GetString());
        }

        Assert.True(overRes.IsError ?? false);
        using (JsonDocument doc = ParsePayload(overRes))
        {
            JsonElement error = doc.RootElement.GetProperty("error");
            Assert.Equal(McpErrorCodes.INVALID_PARAMETER, error.GetProperty("code").GetString());
            Assert.Equal(100, error.GetProperty("details").GetProperty("maxLength").GetInt32());
        }

        Assert.False(autoTruncatedRes.IsError ?? false);
        using (JsonDocument doc = ParsePayload(autoTruncatedRes))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.True(data.GetProperty("savedAsPlaylist").GetBoolean());
            string savedName = data.GetProperty("savedPlaylistName").GetString()!;
            Assert.True(savedName.Length <= 100);
            Assert.Equal(100, savedName.Length);
        }
    }

    private SmartTagTools CreateSut(
        IPlaybackControlGateway? playbackGateway = null,
        IDataDirectoryProvider? dataDirectoryProvider = null)
    {
        return new SmartTagTools(
            _smartTagsService,
            _trackRepository,
            NullLogger<SmartTagTools>.Instance,
            playbackGateway,
            dataDirectoryProvider);
    }

    private static Track CreateTrack(string title, string artist, string album, string filePath)
    {
        return new Track
        {
            Title = title,
            Artist = artist,
            Album = album,
            FilePath = filePath,
            Duration = TimeSpan.FromSeconds(210),
            Format = "FLAC",
            SampleRate = 48000,
            BitsPerSample = 24,
            Bitrate = 1411,
        };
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
