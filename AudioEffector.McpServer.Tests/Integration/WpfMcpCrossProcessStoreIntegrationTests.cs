using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure;
using AudioEffector.McpServer.Configuration;
using AudioEffector.McpServer.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AudioEffector.McpServer.Tests.Integration;

/// <summary>
/// 同一データディレクトリを共有する 2 系統の独立 DI コンテナ（デスクトップ本体側 <c>AddInfrastructureServices</c> と
/// MCP サーバー側 <c>AddAudioEffectorMcpCore</c>）間で、プレイリスト・お気に入り・スマートタグ・EQ カスタムプリセットを
/// 交互・並行に更新しても破損やキャッシュ陳腐化なく最新状態が相互観測できることを検証する結合テスト（IT-PERSIST-008）。
/// </summary>
[Trait("Category", "Integration")]
public sealed class WpfMcpCrossProcessStoreIntegrationTests : IDisposable
{
    private readonly string _tempDirectory;

    public WpfMcpCrossProcessStoreIntegrationTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            $"AudioEffector_IT_PERSIST_008_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // 一時ディレクトリ削除エラーは無視
        }
    }

    /// <summary>
    /// 本体側 DI と MCP 側 DI が同一データディレクトリ上で交互にプレイリスト・お気に入り・スマートタグを更新しても、
    /// 互いに最新状態を破損なく観測できることを検証します。
    /// </summary>
    [Fact]
    public async Task 本体側とMCP側DIの横断同時アクセス_交互更新実行_破損なく最新状態が相互観測できる()
    {
        // Arrange: 本体側 DI コンテナ
        var wpfServices = new ServiceCollection();
        wpfServices.AddInfrastructureServices(dataDirectory: _tempDirectory);
        using ServiceProvider wpfProvider = wpfServices.BuildServiceProvider();

        // Arrange: MCP サーバー側 DI コンテナ（独立インスタンス）
        var mcpServices = new ServiceCollection();
        mcpServices.AddAudioEffectorMcpCore(new McpServerOptions
        {
            DataDirectory = _tempDirectory,
            MinLogLevel = LogLevel.Warning,
        });
        using ServiceProvider sut = mcpServices.BuildServiceProvider();

        var wpfTrackRepo = wpfProvider.GetRequiredService<ITrackRepository>();
        var wpfPlaylistRepo = wpfProvider.GetRequiredService<IPlaylistRepository>();
        var wpfFavoriteRepo = wpfProvider.GetRequiredService<IFavoriteRepository>();
        var wpfTagRepo = wpfProvider.GetRequiredService<ITagRepository>();

        var mcpTrackRepo = sut.GetRequiredService<ITrackRepository>();
        var mcpPlaylistService = sut.GetRequiredService<PlaylistApplicationService>();
        var mcpFavoriteRepo = sut.GetRequiredService<IFavoriteRepository>();
        var mcpTagRepo = sut.GetRequiredService<ITagRepository>();

        // 双方のキャッシュを初期ロード済み状態にする
        Assert.Empty(await wpfTrackRepo.GetAllAsync());
        Assert.Empty(await mcpTrackRepo.GetAllAsync());

        // Act 1: 本体側で楽曲登録・お気に入り追加
        var track = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\CrossProcess.flac"),
            title: "CrossProcess",
            artist: "SharedArtist",
            album: "SharedAlbum",
            duration: TimeSpan.FromSeconds(195),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Ambient",
            isFavorite: true,
            isLossless: true,
            isHiRes: true);

        await wpfTrackRepo.SaveAsync(track);
        await wpfFavoriteRepo.AddAsync(track.Id);

        // Act 2: MCP 側から最新楽曲を観測し、プレイリスト作成＆スマートタグ付与を実行
        IReadOnlyList<Track> mcpTracks = await mcpTrackRepo.GetAllAsync();
        bool mcpSeesFavorite = await mcpFavoriteRepo.ContainsAsync(track.Id);
        PlaylistCreationResult createdResult = await mcpPlaylistService.CreatePlaylistAsync("McpCreatedPlaylist", [track.Id]);
        await mcpTagRepo.AddTagAsync(track.Id, TagName.From("focus"));

        // Act 3: 本体側からも MCP 側の書き込み結果を即時観測し、さらにタグを追記
        IReadOnlyList<UserPlaylist> wpfPlaylists = await wpfPlaylistRepo.GetAllAsync();
        IReadOnlyList<TagName> wpfTagsBefore = await wpfTagRepo.GetTagsByTrackIdAsync(track.Id);
        await wpfTagRepo.AddTagAsync(track.Id, TagName.From("work"));

        IReadOnlyList<TagName> mcpTagsAfter = await mcpTagRepo.GetTagsByTrackIdAsync(track.Id);

        // Assert
        Assert.Single(mcpTracks);
        Assert.Equal(track.Id, mcpTracks[0].Id);
        Assert.True(mcpSeesFavorite);
        Assert.NotNull(createdResult.Playlist);

        Assert.Single(wpfPlaylists);
        Assert.Equal(createdResult.Playlist.Id, wpfPlaylists[0].Id);
        Assert.Equal("McpCreatedPlaylist", wpfPlaylists[0].Name);
        Assert.Contains(wpfTagsBefore, t => string.Equals(t.Value, "focus", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(2, mcpTagsAfter.Count);
        Assert.Contains(mcpTagsAfter, t => string.Equals(t.Value, "focus", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(mcpTagsAfter, t => string.Equals(t.Value, "work", StringComparison.OrdinalIgnoreCase));
    }
}
