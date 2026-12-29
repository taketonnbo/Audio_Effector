using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure;
using AudioEffector.McpServer.DependencyInjection;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.McpServer.Tests.Hosting;

[Trait("Category", "Integration")]
public sealed class StdioMcpIntegrationTests : IDisposable
{
    private readonly string _tempDataDir;

    public StdioMcpIntegrationTests()
    {
        _tempDataDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorMcpIntegration_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDataDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDataDir))
        {
            try
            {
                Directory.Delete(_tempDataDir, recursive: true);
            }
            catch (IOException)
            {
                // 子プロセス終了直後のハンドル解放遅延は無視する
            }
        }
    }

    /// <summary>
    /// AudioEffector.McpServer を stdio モードで実プロセス起動し、initialize → tools/list → tools/call（ping / get_server_info / 未知ツールエラー）の一連の通信と stdout 非汚染を検証します。
    /// </summary>
    [Fact]
    public async Task Stdio通信_起動からツール実行とエラー応答まで_JSONRPC往復が成功しstdoutが汚染されない()
    {
        // Arrange: 隔離データディレクトリへ 2 件の楽曲を事前登録する
        await SeedTracksAsync(_tempDataDir, 2);

        using Process sut = StartMcpServerProcess(_tempDataDir);
        var stderrTask = sut.StandardError.ReadToEndAsync();
        var allStdoutLines = new List<string>();

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            // Act & Assert 1: initialize
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"AudioEffector.Tests","version":"1.0.0"}}}""",
                timeoutCts.Token);

            string initLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument initDoc = JsonDocument.Parse(initLine))
            {
                JsonElement root = initDoc.RootElement;
                Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
                Assert.Equal(1, root.GetProperty("id").GetInt32());
                JsonElement serverInfo = root.GetProperty("result").GetProperty("serverInfo");
                Assert.Equal(McpServiceCollectionExtensions.SERVER_NAME, serverInfo.GetProperty("name").GetString());
                Assert.False(string.IsNullOrWhiteSpace(serverInfo.GetProperty("version").GetString()));
            }

            // notifications/initialized を送信
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
                timeoutCts.Token);

            // Act & Assert 2: tools/list
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""",
                timeoutCts.Token);

            string listLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument listDoc = JsonDocument.Parse(listLine))
            {
                JsonElement root = listDoc.RootElement;
                Assert.Equal(2, root.GetProperty("id").GetInt32());
                List<string?> toolNames = root
                    .GetProperty("result")
                    .GetProperty("tools")
                    .EnumerateArray()
                    .Select(t => t.GetProperty("name").GetString())
                    .ToList();
                Assert.Contains("ping", toolNames);
                Assert.Contains("get_server_info", toolNames);
                Assert.Contains("search_tracks", toolNames);
                Assert.Contains("search_albums", toolNames);
                Assert.Contains("search_playlists", toolNames);
                Assert.Contains("create_playlist", toolNames);
                Assert.Contains("add_tracks_to_playlist", toolNames);
                Assert.Contains("remove_tracks_from_playlist", toolNames);
                Assert.Contains("reorder_playlist_track", toolNames);
                Assert.Contains("rename_playlist", toolNames);
                Assert.Contains("delete_playlist", toolNames);
                Assert.Contains("launch_app", toolNames);
                Assert.Contains("get_playback_state", toolNames);
                Assert.Contains("get_playback_queue", toolNames);
                Assert.Contains("enqueue_tracks", toolNames);
                Assert.Contains("pause_playback", toolNames);
                Assert.Contains("resume_playback", toolNames);
                Assert.Contains("stop_playback", toolNames);
                Assert.Contains("next_track", toolNames);
                Assert.Contains("previous_track", toolNames);
                Assert.Contains("set_volume", toolNames);
                Assert.Contains("toggle_mute", toolNames);
                Assert.Contains("seek_playback", toolNames);
                Assert.Contains("play_track", toolNames);
                Assert.Contains("play_album", toolNames);
                Assert.Contains("play_playlist", toolNames);
                Assert.Contains("list_equalizer_presets", toolNames);
                Assert.Contains("get_equalizer_state", toolNames);
                Assert.Contains("apply_equalizer_preset", toolNames);
                Assert.Contains("set_equalizer_bands", toolNames);
                Assert.Contains("save_equalizer_preset", toolNames);
                Assert.Contains("delete_equalizer_preset", toolNames);
                Assert.Contains("list_tags", toolNames);
                Assert.Contains("get_track_tags", toolNames);
                Assert.Contains("add_tags_to_tracks", toolNames);
                Assert.Contains("remove_tags_from_tracks", toolNames);
                Assert.Contains("generate_smart_mix", toolNames);
                Assert.Contains("get_listening_stats", toolNames);
                Assert.Contains("get_top_played_tracks", toolNames);
                Assert.Contains("get_library_stats", toolNames);
                Assert.Contains("favorite_current_track", toolNames);
                Assert.Contains("set_track_favorite", toolNames);
            }

            // Act & Assert 3: tools/call (ping)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"ping","arguments":{"message":"疎通テスト"}}}""",
                timeoutCts.Token);

            string pingLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument pingDoc = JsonDocument.Parse(pingLine))
            {
                JsonElement result = pingDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal("ok", data.GetProperty("status").GetString());
                Assert.Equal("stdio", data.GetProperty("transport").GetString());
                Assert.Equal("疎通テスト", data.GetProperty("echo").GetString());
            }

            // Act & Assert 4: tools/call (get_server_info)
            bool isWpfIpcReady = await new NamedPipeIpcReadinessProbe().IsReadyAsync(timeoutCts.Token);
            string expectedWpfIpcStatus = isWpfIpcReady
                ? SystemTools.WPF_IPC_STATUS_CONNECTED
                : SystemTools.WPF_IPC_STATUS_DISCONNECTED;

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_server_info","arguments":{}}}""",
                timeoutCts.Token);

            string infoLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument infoDoc = JsonDocument.Parse(infoLine))
            {
                JsonElement result = infoDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal(2, data.GetProperty("libraryTrackCount").GetInt32());
                Assert.Equal(_tempDataDir, data.GetProperty("dataDirectory").GetString());
                Assert.Equal(expectedWpfIpcStatus, data.GetProperty("wpfIpcStatus").GetString());
            }

            // Act & Assert 4b: tools/call (search_tracks)
            string firstTrackId;
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":40,"method":"tools/call","params":{"name":"search_tracks","arguments":{"keyword":"統合テスト曲 1","limit":10,"offset":0}}}""",
                timeoutCts.Token);

            string searchLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument searchDoc = JsonDocument.Parse(searchLine))
            {
                JsonElement result = searchDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal(1, data.GetProperty("totalCount").GetInt32());
                Assert.Equal(1, data.GetProperty("count").GetInt32());
                JsonElement track = Assert.Single(data.GetProperty("tracks").EnumerateArray());
                firstTrackId = track.GetProperty("id").GetString()!;
                Assert.Equal("統合テスト曲 1", track.GetProperty("title").GetString());
                Assert.Equal("テストアーティスト", track.GetProperty("artist").GetString());
            }

            // Act & Assert 4b-1b: tools/call (create_playlist → search_playlists で作成済みプレイリストを取得できること)
            string createPlaylistRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 403,
                method = "tools/call",
                @params = new
                {
                    name = "create_playlist",
                    arguments = new
                    {
                        name = "stdio統合プレイリスト",
                        trackIds = new[] { firstTrackId },
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, createPlaylistRequest, timeoutCts.Token);

            Guid createdPlaylistId;
            string createPlaylistLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument createPlaylistDoc = JsonDocument.Parse(createPlaylistLine))
            {
                JsonElement result = createPlaylistDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal(1, data.GetProperty("addedCount").GetInt32());
                JsonElement playlist = data.GetProperty("playlist");
                createdPlaylistId = playlist.GetProperty("id").GetGuid();
                Assert.NotEqual(Guid.Empty, createdPlaylistId);
                Assert.Equal("stdio統合プレイリスト", playlist.GetProperty("name").GetString());
                Assert.Equal(1, playlist.GetProperty("trackCount").GetInt32());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":404,"method":"tools/call","params":{"name":"search_playlists","arguments":{"keyword":"stdio統合プレイリスト","includeTracks":true,"limit":10,"offset":0}}}""",
                timeoutCts.Token);

            string verifyCreatedPlaylistLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument verifyCreatedDoc = JsonDocument.Parse(verifyCreatedPlaylistLine))
            {
                JsonElement result = verifyCreatedDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement playlist = Assert.Single(payloadDoc.RootElement.GetProperty("data").GetProperty("playlists").EnumerateArray());
                Assert.Equal(createdPlaylistId, playlist.GetProperty("id").GetGuid());
                JsonElement singleTrack = Assert.Single(playlist.GetProperty("tracks").EnumerateArray());
                Assert.Equal("統合テスト曲 1", singleTrack.GetProperty("title").GetString());
            }

            // Act & Assert 4b-1c: tools/call (create_playlist 空名バリデーションエラーでも stdout 非汚染)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":405,"method":"tools/call","params":{"name":"create_playlist","arguments":{"name":"   "}}}""",
                timeoutCts.Token);

            string createErrLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument createErrDoc = JsonDocument.Parse(createErrLine))
            {
                JsonElement result = createErrDoc.RootElement.GetProperty("result");
                Assert.True(result.GetProperty("isError").GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.False(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("INVALID_PARAMETER", payloadDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
            }

            // Act & Assert 4b-1d: tools/call (add_tracks_to_playlist → reorder_playlist_track → rename_playlist → remove_tracks_from_playlist)
            string addTrackRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 406,
                method = "tools/call",
                @params = new
                {
                    name = "add_tracks_to_playlist",
                    arguments = new
                    {
                        playlistId = createdPlaylistId.ToString(),
                        filePaths = new[] { Path.Combine(_tempDataDir, "track_2.flac") },
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, addTrackRequest, timeoutCts.Token);

            string addTrackLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument addTrackDoc = JsonDocument.Parse(addTrackLine))
            {
                JsonElement result = addTrackDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(2, payloadDoc.RootElement.GetProperty("data").GetProperty("playlist").GetProperty("trackCount").GetInt32());
            }

            string reorderRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 407,
                method = "tools/call",
                @params = new
                {
                    name = "reorder_playlist_track",
                    arguments = new
                    {
                        playlistId = createdPlaylistId.ToString(),
                        fromIndex = 1,
                        toIndex = 0,
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, reorderRequest, timeoutCts.Token);

            string reorderLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument reorderDoc = JsonDocument.Parse(reorderLine))
            {
                JsonElement result = reorderDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement firstAfterReorder = payloadDoc.RootElement.GetProperty("data").GetProperty("playlist").GetProperty("tracks")[0];
                Assert.Equal("統合テスト曲 2", firstAfterReorder.GetProperty("title").GetString());
            }

            string renameRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 408,
                method = "tools/call",
                @params = new
                {
                    name = "rename_playlist",
                    arguments = new
                    {
                        playlistId = createdPlaylistId.ToString(),
                        newName = "stdio編集済みプレイリスト",
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, renameRequest, timeoutCts.Token);

            string renameLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument renameDoc = JsonDocument.Parse(renameLine))
            {
                JsonElement result = renameDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("stdio編集済みプレイリスト", payloadDoc.RootElement.GetProperty("data").GetProperty("playlist").GetProperty("name").GetString());
            }

            string removeRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 409,
                method = "tools/call",
                @params = new
                {
                    name = "remove_tracks_from_playlist",
                    arguments = new
                    {
                        playlistId = createdPlaylistId.ToString(),
                        indices = new[] { 0 },
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, removeRequest, timeoutCts.Token);

            string removeLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument removeDoc = JsonDocument.Parse(removeLine))
            {
                JsonElement result = removeDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(1, payloadDoc.RootElement.GetProperty("data").GetProperty("playlist").GetProperty("trackCount").GetInt32());
            }

            // Act & Assert 4b-1e: tools/call (delete_playlist → search_playlists で削除が反映されること、および引数未指定エラーで stdout 非汚染)
            string deletePlaylistRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 410,
                method = "tools/call",
                @params = new
                {
                    name = "delete_playlist",
                    arguments = new
                    {
                        playlistId = createdPlaylistId.ToString(),
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, deletePlaylistRequest, timeoutCts.Token);

            string deletePlaylistLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument deletePlaylistDoc = JsonDocument.Parse(deletePlaylistLine))
            {
                JsonElement result = deletePlaylistDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.True(data.GetProperty("deleted").GetBoolean());
                Assert.Equal(createdPlaylistId, data.GetProperty("deletedPlaylistId").GetGuid());
                Assert.Equal("stdio編集済みプレイリスト", data.GetProperty("deletedPlaylistName").GetString());
                Assert.Equal(1, data.GetProperty("deletedTrackCount").GetInt32());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":411,"method":"tools/call","params":{"name":"search_playlists","arguments":{"keyword":"stdio編集済みプレイリスト","limit":10,"offset":0}}}""",
                timeoutCts.Token);

            string verifyDeletedLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument verifyDeletedDoc = JsonDocument.Parse(verifyDeletedLine))
            {
                JsonElement result = verifyDeletedDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(0, payloadDoc.RootElement.GetProperty("data").GetProperty("totalCount").GetInt32());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":412,"method":"tools/call","params":{"name":"delete_playlist","arguments":{}}}""",
                timeoutCts.Token);

            string deleteErrLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument deleteErrDoc = JsonDocument.Parse(deleteErrLine))
            {
                JsonElement result = deleteErrDoc.RootElement.GetProperty("result");
                Assert.True(result.GetProperty("isError").GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.False(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("INVALID_PARAMETER", payloadDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
            }

            // Act & Assert 4b-2: tools/call (search_playlists を search_albums より先に呼び、旧WPF形式と最新お気に入り反映を検証)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":402,"method":"tools/call","params":{"name":"search_playlists","arguments":{"keyword":"WPF保存プレイリスト","includeTracks":true,"limit":10,"offset":0}}}""",
                timeoutCts.Token);

            string searchPlaylistsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument searchPlaylistsDoc = JsonDocument.Parse(searchPlaylistsLine))
            {
                JsonElement result = searchPlaylistsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal(1, data.GetProperty("totalCount").GetInt32());
                Assert.Equal(1, data.GetProperty("count").GetInt32());
                JsonElement playlist = Assert.Single(data.GetProperty("playlists").EnumerateArray());
                Assert.NotEqual(Guid.Empty, playlist.GetProperty("id").GetGuid());
                Assert.Equal("WPF保存プレイリスト", playlist.GetProperty("name").GetString());
                Assert.Equal(2, playlist.GetProperty("trackCount").GetInt32());
                List<JsonElement> tracks = playlist.GetProperty("tracks").EnumerateArray().ToList();
                Assert.Equal(2, tracks.Count);
                Assert.Equal("統合テスト曲 2", tracks[0].GetProperty("title").GetString());
                Assert.False(tracks[0].GetProperty("isFavorite").GetBoolean());
                Assert.Equal("統合テスト曲 1", tracks[1].GetProperty("title").GetString());
                Assert.True(tracks[1].GetProperty("isFavorite").GetBoolean());
            }

            // Act & Assert 4b-3: tools/call (search_albums)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":401,"method":"tools/call","params":{"name":"search_albums","arguments":{"keyword":"テストアルバム","includeTracks":true,"limit":10,"offset":0}}}""",
                timeoutCts.Token);

            string searchAlbumsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument searchAlbumsDoc = JsonDocument.Parse(searchAlbumsLine))
            {
                JsonElement result = searchAlbumsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal(1, data.GetProperty("totalCount").GetInt32());
                Assert.Equal(1, data.GetProperty("count").GetInt32());
                JsonElement album = Assert.Single(data.GetProperty("albums").EnumerateArray());
                Assert.NotEqual(Guid.Empty, album.GetProperty("id").GetGuid());
                Assert.Equal("テストアルバム", album.GetProperty("name").GetString());
                Assert.Equal("テストアーティスト", album.GetProperty("artist").GetString());
                Assert.Equal(2, album.GetProperty("trackCount").GetInt32());
                Assert.Equal(2, album.GetProperty("tracks").GetArrayLength());
            }

            // Act & Assert 4c: tools/call (launch_app 不正 mode パラメータ検証)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":41,"method":"tools/call","params":{"name":"launch_app","arguments":{"mode":"invalid_mode"}}}""",
                timeoutCts.Token);

            string launchErrLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument launchErrDoc = JsonDocument.Parse(launchErrLine))
            {
                JsonElement result = launchErrDoc.RootElement.GetProperty("result");
                Assert.True(result.GetProperty("isError").GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.False(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("INVALID_PARAMETER", payloadDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
            }

            // Act & Assert 4d: tools/call (play_track 引数未指定パラメータ検証)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":42,"method":"tools/call","params":{"name":"play_track","arguments":{}}}""",
                timeoutCts.Token);

            string playErrLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument playErrDoc = JsonDocument.Parse(playErrLine))
            {
                JsonElement result = playErrDoc.RootElement.GetProperty("result");
                Assert.True(result.GetProperty("isError").GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.False(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("INVALID_PARAMETER", payloadDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
            }

            // Act & Assert 4e: tools/call (get_playback_queue 範囲外 limit パラメータ検証)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":43,"method":"tools/call","params":{"name":"get_playback_queue","arguments":{"limit":0}}}""",
                timeoutCts.Token);

            string queueErrLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument queueErrDoc = JsonDocument.Parse(queueErrLine))
            {
                JsonElement result = queueErrDoc.RootElement.GetProperty("result");
                Assert.True(result.GetProperty("isError").GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.False(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("INVALID_PARAMETER", payloadDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
            }

            // Act & Assert 4g: tools/call (enqueue_tracks バリデーションエラーで stdout が汚染されないこと)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":48,"method":"tools/call","params":{"name":"enqueue_tracks","arguments":{}}}""",
                timeoutCts.Token);

            string enqueueErrLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument enqueueErrDoc = JsonDocument.Parse(enqueueErrLine))
            {
                JsonElement root = enqueueErrDoc.RootElement;
                Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
                Assert.Equal(48, root.GetProperty("id").GetInt32());
                JsonElement result = root.GetProperty("result");
                Assert.True(result.GetProperty("isError").GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.False(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("INVALID_PARAMETER", payloadDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
            }

            // Act & Assert 4h: tools/call (save_equalizer_preset → list_equalizer_presets → delete_equalizer_preset が WPF 未起動でも動作し stdout 非汚染であること)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":49,"method":"tools/call","params":{"name":"save_equalizer_preset","arguments":{"name":"stdioカスタムEQ","bandGains":[3.0,2.0,1.0,0.0,0.0,-1.0,-2.0,-2.0,-3.0,-3.0]}}}""",
                timeoutCts.Token);

            string saveEqLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument saveEqDoc = JsonDocument.Parse(saveEqLine))
            {
                JsonElement result = saveEqDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.False(payloadDoc.RootElement.GetProperty("data").GetProperty("overwritten").GetBoolean());
                Assert.Equal("stdioカスタムEQ", payloadDoc.RootElement.GetProperty("data").GetProperty("preset").GetProperty("name").GetString());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":50,"method":"tools/call","params":{"name":"list_equalizer_presets","arguments":{}}}""",
                timeoutCts.Token);

            string listEqLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument listEqDoc = JsonDocument.Parse(listEqLine))
            {
                JsonElement result = listEqDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal(10, data.GetProperty("totalCount").GetInt32());
                Assert.Equal(1, data.GetProperty("customCount").GetInt32());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":51,"method":"tools/call","params":{"name":"delete_equalizer_preset","arguments":{"name":"stdioカスタムEQ"}}}""",
                timeoutCts.Token);

            string deleteEqLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument deleteEqDoc = JsonDocument.Parse(deleteEqLine))
            {
                JsonElement result = deleteEqDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;

                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.True(payloadDoc.RootElement.GetProperty("data").GetProperty("deleted").GetBoolean());
            }

            // Act & Assert 4i: tools/call (add_tags_to_tracks → list_tags → get_track_tags → generate_smart_mix → remove_tags_from_tracks が WPF 未起動でも動作し stdout 非汚染であること)
            string addTagsRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 52,
                method = "tools/call",
                @params = new
                {
                    name = "add_tags_to_tracks",
                    arguments = new
                    {
                        tags = new[] { "#チル", "＃夜作業" },
                        trackIds = new[] { firstTrackId },
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, addTagsRequest, timeoutCts.Token);

            string addTagsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument addTagsDoc = JsonDocument.Parse(addTagsLine))
            {
                JsonElement result = addTagsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(2, payloadDoc.RootElement.GetProperty("data").GetProperty("changedCount").GetInt32());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":53,"method":"tools/call","params":{"name":"list_tags","arguments":{"limit":10}}}""",
                timeoutCts.Token);

            string listTagsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument listTagsDoc = JsonDocument.Parse(listTagsLine))
            {
                JsonElement result = listTagsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(2, payloadDoc.RootElement.GetProperty("data").GetProperty("totalTagCount").GetInt32());
            }

            string getTrackTagsRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 54,
                method = "tools/call",
                @params = new
                {
                    name = "get_track_tags",
                    arguments = new
                    {
                        trackId = firstTrackId,
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, getTrackTagsRequest, timeoutCts.Token);

            string getTrackTagsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument getTrackTagsDoc = JsonDocument.Parse(getTrackTagsLine))
            {
                JsonElement result = getTrackTagsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(2, payloadDoc.RootElement.GetProperty("data").GetProperty("tagCount").GetInt32());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":55,"method":"tools/call","params":{"name":"generate_smart_mix","arguments":{"includeTags":["#チル","夜作業"],"matchMode":"all","saveAsPlaylist":true}}}""",
                timeoutCts.Token);

            string smartMixLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument smartMixDoc = JsonDocument.Parse(smartMixLine))
            {
                JsonElement result = smartMixDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal(1, data.GetProperty("count").GetInt32());
                Assert.True(data.GetProperty("savedAsPlaylist").GetBoolean());
                Assert.NotEqual(Guid.Empty, data.GetProperty("savedPlaylistId").GetGuid());
            }

            string removeTagsRequest = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 56,
                method = "tools/call",
                @params = new
                {
                    name = "remove_tags_from_tracks",
                    arguments = new
                    {
                        tags = new[] { "チル", "夜作業" },
                        trackIds = new[] { firstTrackId },
                    },
                },
            });
            await SendJsonLineAsync(sut.StandardInput, removeTagsRequest, timeoutCts.Token);

            string removeTagsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument removeTagsDoc = JsonDocument.Parse(removeTagsLine))
            {
                JsonElement result = removeTagsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(2, payloadDoc.RootElement.GetProperty("data").GetProperty("changedCount").GetInt32());
            }

            // Act & Assert 4j: tools/call (get_listening_stats / get_top_played_tracks / get_library_stats が WPF 未起動でも動作し stdout 非汚染であること)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":57,"method":"tools/call","params":{"name":"get_listening_stats","arguments":{}}}""",
                timeoutCts.Token);

            string listeningStatsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument listeningStatsDoc = JsonDocument.Parse(listeningStatsLine))
            {
                JsonElement result = listeningStatsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("overall", payloadDoc.RootElement.GetProperty("data").GetProperty("scope").GetString());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":58,"method":"tools/call","params":{"name":"get_top_played_tracks","arguments":{"limit":10}}}""",
                timeoutCts.Token);

            string topPlayedLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument topPlayedDoc = JsonDocument.Parse(topPlayedLine))
            {
                JsonElement result = topPlayedDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("overall", payloadDoc.RootElement.GetProperty("data").GetProperty("scope").GetString());
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":59,"method":"tools/call","params":{"name":"get_library_stats","arguments":{"range":"30d"}}}""",
                timeoutCts.Token);

            string libraryStatsLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument libraryStatsDoc = JsonDocument.Parse(libraryStatsLine))
            {
                JsonElement result = libraryStatsDoc.RootElement.GetProperty("result");
                Assert.False(result.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean());
                string payloadText = result.GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument payloadDoc = JsonDocument.Parse(payloadText);
                Assert.True(payloadDoc.RootElement.GetProperty("ok").GetBoolean());
                JsonElement data = payloadDoc.RootElement.GetProperty("data");
                Assert.Equal("30d", data.GetProperty("range").GetString());
                Assert.Equal(2, data.GetProperty("library").GetProperty("totalTrackCount").GetInt32());
            }

            // Act & Assert 5: 存在しないツール呼び出し（エラー発生時も stdout が有効な JSON-RPC のみであること）
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"non_existent_tool","arguments":{}}}""",
                timeoutCts.Token);

            string unknownLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument unknownDoc = JsonDocument.Parse(unknownLine))
            {
                JsonElement root = unknownDoc.RootElement;
                Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());
                Assert.Equal(5, root.GetProperty("id").GetInt32());
                bool hasError = root.TryGetProperty("error", out _)
                    || (root.TryGetProperty("result", out JsonElement res)
                        && res.TryGetProperty("isError", out JsonElement resErr)
                        && resErr.GetBoolean());
                Assert.True(hasError);
            }

            // Act & Assert 6: stdin EOF でグレースフルシャットダウンし、残余 stdout に空行やゴミが一切出ないこと
            sut.StandardInput.Close();
            while (await sut.StandardOutput.ReadLineAsync(timeoutCts.Token) is { } trailingLine)
            {
                allStdoutLines.Add(trailingLine);
            }

            await sut.WaitForExitAsync(timeoutCts.Token);
            string stderrOutput = await stderrTask;

            Assert.Equal(0, sut.ExitCode);
            Assert.NotEmpty(allStdoutLines);

            // 全フェーズの stdout 行（EOF までの全行）が単独の空行を含まずすべて有効な JSON-RPC 2.0 オブジェクトであることを検証
            foreach (string line in allStdoutLines)
            {
                Assert.False(string.IsNullOrWhiteSpace(line), "stdout に空行または空白行が混入しました。");
                using JsonDocument doc = JsonDocument.Parse(line);
                Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
                Assert.Equal("2.0", doc.RootElement.GetProperty("jsonrpc").GetString());
            }

            // Debug レベル起動時のホストログは stderr 側へ分離出力されていること（stdout 非汚染の補完確認）
            Assert.False(string.IsNullOrWhiteSpace(stderrOutput));
        }
        finally
        {
            if (!sut.HasExited)
            {
                sut.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>
    /// AudioEffector.McpServer を stdio モードで実プロセス起動し、resources/list・resources/read（4 種）・prompts/list・prompts/get（3 種）の JSON-RPC 往復および stdout 非汚染を検証します。
    /// </summary>
    [Fact]
    public async Task Stdio通信_ResourcesとPromptsの一覧取得および読み取り_JSONRPC往復が成功しstdoutが汚染されない()
    {
        // Arrange: 隔離データディレクトリへ楽曲・お気に入り・プレイリスト・スマートタグを事前登録する
        await SeedTracksAsync(_tempDataDir, 2);

        using Process sut = StartMcpServerProcess(_tempDataDir);
        var stderrTask = sut.StandardError.ReadToEndAsync();
        var allStdoutLines = new List<string>();

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            // Act & Assert 1: initialize → notifications/initialized
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"AudioEffector.Tests","version":"1.0.0"}}}""",
                timeoutCts.Token);

            string initLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument initDoc = JsonDocument.Parse(initLine))
            {
                JsonElement capabilities = initDoc.RootElement.GetProperty("result").GetProperty("capabilities");
                Assert.True(capabilities.TryGetProperty("resources", out _));
                Assert.True(capabilities.TryGetProperty("prompts", out _));
            }

            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
                timeoutCts.Token);

            // Act & Assert 2: resources/list（4 種の audioeffector://* リソースが公開されていること）
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":2,"method":"resources/list","params":{}}""",
                timeoutCts.Token);

            string resourcesListLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument resourcesListDoc = JsonDocument.Parse(resourcesListLine))
            {
                Assert.Equal(2, resourcesListDoc.RootElement.GetProperty("id").GetInt32());
                List<JsonElement> resources = resourcesListDoc.RootElement
                    .GetProperty("result")
                    .GetProperty("resources")
                    .EnumerateArray()
                    .ToList();
                List<string?> uris = resources.Select(r => r.GetProperty("uri").GetString()).ToList();

                Assert.Contains("audioeffector://playback/now-playing", uris);
                Assert.Contains("audioeffector://library/summary", uris);
                Assert.Contains("audioeffector://tags/cloud", uris);
                Assert.Contains("audioeffector://playlists/list", uris);
                Assert.All(resources, r => Assert.Equal("application/json", r.GetProperty("mimeType").GetString()));
            }

            // Act & Assert 3: resources/read (audioeffector://playback/now-playing - 起動状態に応じた安全スナップショット)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":3,"method":"resources/read","params":{"uri":"audioeffector://playback/now-playing"}}""",
                timeoutCts.Token);

            string nowPlayingLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument nowPlayingDoc = JsonDocument.Parse(nowPlayingLine))
            {
                JsonElement content = Assert.Single(nowPlayingDoc.RootElement.GetProperty("result").GetProperty("contents").EnumerateArray());
                Assert.Equal("audioeffector://playback/now-playing", content.GetProperty("uri").GetString());
                Assert.Equal("application/json", content.GetProperty("mimeType").GetString());

                using JsonDocument payloadDoc = JsonDocument.Parse(content.GetProperty("text").GetString()!);
                bool appRunning = payloadDoc.RootElement.GetProperty("appRunning").GetBoolean();
                string? playbackState = payloadDoc.RootElement.GetProperty("playbackState").GetString();
                Assert.Contains(playbackState, new[] { "playing", "paused", "stopped" });
                Assert.True(payloadDoc.RootElement.TryGetProperty("track", out JsonElement trackElement));

                if (!appRunning)
                {
                    Assert.Equal("stopped", playbackState);
                    Assert.Equal(JsonValueKind.Null, trackElement.ValueKind);
                }
            }

            // Act & Assert 4: resources/read (audioeffector://library/summary)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":4,"method":"resources/read","params":{"uri":"audioeffector://library/summary"}}""",
                timeoutCts.Token);

            string librarySummaryLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument librarySummaryDoc = JsonDocument.Parse(librarySummaryLine))
            {
                JsonElement content = Assert.Single(librarySummaryDoc.RootElement.GetProperty("result").GetProperty("contents").EnumerateArray());
                Assert.Equal("audioeffector://library/summary", content.GetProperty("uri").GetString());
                using JsonDocument payloadDoc = JsonDocument.Parse(content.GetProperty("text").GetString()!);
                Assert.Equal(2, payloadDoc.RootElement.GetProperty("totalTrackCount").GetInt32());
                Assert.Equal(1, payloadDoc.RootElement.GetProperty("totalAlbumCount").GetInt32());
                Assert.Equal(1, payloadDoc.RootElement.GetProperty("favoriteTrackCount").GetInt32());
            }

            // Act & Assert 5: resources/read (audioeffector://tags/cloud)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":5,"method":"resources/read","params":{"uri":"audioeffector://tags/cloud"}}""",
                timeoutCts.Token);

            string tagsCloudLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument tagsCloudDoc = JsonDocument.Parse(tagsCloudLine))
            {
                JsonElement content = Assert.Single(tagsCloudDoc.RootElement.GetProperty("result").GetProperty("contents").EnumerateArray());
                Assert.Equal("audioeffector://tags/cloud", content.GetProperty("uri").GetString());
                using JsonDocument payloadDoc = JsonDocument.Parse(content.GetProperty("text").GetString()!);
                Assert.Equal(0, payloadDoc.RootElement.GetProperty("totalTagCount").GetInt32());
                Assert.Empty(payloadDoc.RootElement.GetProperty("tags").EnumerateArray());
            }

            // Act & Assert 6: resources/read (audioeffector://playlists/list)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":6,"method":"resources/read","params":{"uri":"audioeffector://playlists/list"}}""",
                timeoutCts.Token);

            string playlistsListLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument playlistsListDoc = JsonDocument.Parse(playlistsListLine))
            {
                JsonElement content = Assert.Single(playlistsListDoc.RootElement.GetProperty("result").GetProperty("contents").EnumerateArray());
                Assert.Equal("audioeffector://playlists/list", content.GetProperty("uri").GetString());
                using JsonDocument payloadDoc = JsonDocument.Parse(content.GetProperty("text").GetString()!);
                Assert.Equal(1, payloadDoc.RootElement.GetProperty("totalCount").GetInt32());
                JsonElement playlist = Assert.Single(payloadDoc.RootElement.GetProperty("playlists").EnumerateArray());
                Assert.Equal("WPF保存プレイリスト", playlist.GetProperty("name").GetString());
                Assert.Equal(2, playlist.GetProperty("trackCount").GetInt32());
            }

            // Act & Assert 7: prompts/list（3 種の定型プロンプトが公開されていること）
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":7,"method":"prompts/list","params":{}}""",
                timeoutCts.Token);

            string promptsListLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument promptsListDoc = JsonDocument.Parse(promptsListLine))
            {
                Assert.Equal(7, promptsListDoc.RootElement.GetProperty("id").GetInt32());
                List<string?> promptNames = promptsListDoc.RootElement
                    .GetProperty("result")
                    .GetProperty("prompts")
                    .EnumerateArray()
                    .Select(p => p.GetProperty("name").GetString())
                    .ToList();

                Assert.Contains("create_mood_playlist", promptNames);
                Assert.Contains("analyze_listening_habits", promptNames);
                Assert.Contains("tune_equalizer_for_current_track", promptNames);
            }

            // Act & Assert 8: prompts/get (create_mood_playlist)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":8,"method":"prompts/get","params":{"name":"create_mood_playlist","arguments":{"mood":"夜のドライブ","trackCount":"12"}}}""",
                timeoutCts.Token);

            string moodPromptLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument moodPromptDoc = JsonDocument.Parse(moodPromptLine))
            {
                JsonElement message = Assert.Single(moodPromptDoc.RootElement.GetProperty("result").GetProperty("messages").EnumerateArray());
                Assert.Equal("user", message.GetProperty("role").GetString());
                string text = message.GetProperty("content").GetProperty("text").GetString()!;
                Assert.Contains("夜のドライブ", text);
                Assert.Contains("12 曲", text);
            }

            // Act & Assert 9: prompts/get (analyze_listening_habits - 引数省略)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":9,"method":"prompts/get","params":{"name":"analyze_listening_habits","arguments":{}}}""",
                timeoutCts.Token);

            string habitsPromptLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument habitsPromptDoc = JsonDocument.Parse(habitsPromptLine))
            {
                JsonElement message = Assert.Single(habitsPromptDoc.RootElement.GetProperty("result").GetProperty("messages").EnumerateArray());
                string text = message.GetProperty("content").GetProperty("text").GetString()!;
                Assert.Contains("audioeffector://library/summary", text);
            }

            // Act & Assert 10: prompts/get (tune_equalizer_for_current_track)
            await SendJsonLineAsync(
                sut.StandardInput,
                """{"jsonrpc":"2.0","id":10,"method":"prompts/get","params":{"name":"tune_equalizer_for_current_track","arguments":{"preference":"低音重視"}}}""",
                timeoutCts.Token);

            string eqPromptLine = await ReadStdoutLineAsync(sut.StandardOutput, allStdoutLines, timeoutCts.Token);
            using (JsonDocument eqPromptDoc = JsonDocument.Parse(eqPromptLine))
            {
                JsonElement message = Assert.Single(eqPromptDoc.RootElement.GetProperty("result").GetProperty("messages").EnumerateArray());
                string text = message.GetProperty("content").GetProperty("text").GetString()!;
                Assert.Contains("低音重視", text);
                Assert.Contains("audioeffector://playback/now-playing", text);
            }

            // Act & Assert 11: グレースフルシャットダウンと全 stdout 行の JSON-RPC 2.0 非汚染検証
            sut.StandardInput.Close();
            while (await sut.StandardOutput.ReadLineAsync(timeoutCts.Token) is { } trailingLine)
            {
                allStdoutLines.Add(trailingLine);
            }

            await sut.WaitForExitAsync(timeoutCts.Token);
            string stderrOutput = await stderrTask;

            Assert.Equal(0, sut.ExitCode);
            Assert.NotEmpty(allStdoutLines);

            foreach (string line in allStdoutLines)
            {
                Assert.False(string.IsNullOrWhiteSpace(line), "stdout に空行または空白行が混入しました。");
                using JsonDocument doc = JsonDocument.Parse(line);
                Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
                Assert.Equal("2.0", doc.RootElement.GetProperty("jsonrpc").GetString());
            }

            Assert.False(string.IsNullOrWhiteSpace(stderrOutput));
        }
        finally
        {
            if (!sut.HasExited)
            {
                sut.Kill(entireProcessTree: true);
            }
        }
    }

    private static async Task SeedTracksAsync(string dataDirectory, int count)
    {
        var services = new ServiceCollection();
        services.AddInfrastructureServices(dataDirectory);
        await using ServiceProvider provider = services.BuildServiceProvider();
        ITrackRepository repo = provider.GetRequiredService<ITrackRepository>();

        var tracks = Enumerable.Range(1, count)
            .Select(i => new Track
            {
                Title = $"統合テスト曲 {i}",
                Artist = "テストアーティスト",
                Album = "テストアルバム",
                FilePath = Path.Combine(dataDirectory, $"track_{i}.flac"),
            })
            .ToList();

        await repo.SaveRangeAsync(tracks);

        // favorites.json に 1 曲目のみ登録（tracks.json の IsFavorite は false のまま）
        IFavoriteRepository favoriteRepo = provider.GetRequiredService<IFavoriteRepository>();
        await favoriteRepo.AddAsync(tracks[0].Id);

        // TrackIds ベースの playlists.json を書き出す
        IPlaylistRepository playlistRepo = provider.GetRequiredService<IPlaylistRepository>();
        await playlistRepo.SaveAsync(new UserPlaylist(
            PlaylistId.New(),
            "WPF保存プレイリスト",
            [tracks[1].Id, tracks[0].Id]));
    }

    private static Process StartMcpServerProcess(string dataDirectory)
    {
        string baseDir = AppContext.BaseDirectory;
        string exePath = Path.Combine(baseDir, "AudioEffector.McpServer.exe");
        string dllPath = Path.Combine(baseDir, "AudioEffector.McpServer.dll");

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = utf8NoBom,
            StandardOutputEncoding = utf8NoBom,
            StandardErrorEncoding = utf8NoBom,
            WorkingDirectory = baseDir,
        };

        if (File.Exists(exePath))
        {
            startInfo.FileName = exePath;
        }
        else
        {
            startInfo.FileName = "dotnet";
            startInfo.ArgumentList.Add(dllPath);
        }

        startInfo.ArgumentList.Add("--transport");
        startInfo.ArgumentList.Add("stdio");
        startInfo.ArgumentList.Add("--data-dir");
        startInfo.ArgumentList.Add(dataDirectory);
        startInfo.ArgumentList.Add("--log-level");
        startInfo.ArgumentList.Add("Debug");

        Process? process = Process.Start(startInfo);
        Assert.NotNull(process);
        return process;
    }

    private static async Task SendJsonLineAsync(StreamWriter stdin, string jsonLine, CancellationToken cancellationToken)
    {
        await stdin.WriteLineAsync(jsonLine.AsMemory(), cancellationToken);
        await stdin.FlushAsync(cancellationToken);
    }

    private static async Task<string> ReadStdoutLineAsync(
        StreamReader stdout,
        List<string> collectedLines,
        CancellationToken cancellationToken)
    {
        string? line = await stdout.ReadLineAsync(cancellationToken);
        Assert.NotNull(line);
        collectedLines.Add(line);
        Assert.False(string.IsNullOrWhiteSpace(line), "stdout に空行または空白行が混入しました。");
        return line;
    }
}
