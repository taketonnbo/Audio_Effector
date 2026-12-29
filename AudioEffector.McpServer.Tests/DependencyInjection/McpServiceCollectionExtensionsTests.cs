using System.IO;
using System.Reflection;
using System.Xml.Linq;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Repositories;
using AudioEffector.McpServer;
using AudioEffector.McpServer.Configuration;
using AudioEffector.McpServer.DependencyInjection;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace AudioEffector.McpServer.Tests.DependencyInjection;

[Trait("Category", "Integration")]
public sealed class McpServiceCollectionExtensionsTests : IDisposable
{
    private readonly string _tempDataDir;

    public McpServiceCollectionExtensionsTests()
    {
        _tempDataDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorMcpTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDataDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDataDir))
        {
            Directory.Delete(_tempDataDir, recursive: true);
        }
    }

    /// <summary>
    /// AddAudioEffectorMcpCore により WPF 非依存で主要アプリケーションサービス・リポジトリ・IUiDispatcher を解決できることを検証します。
    /// </summary>
    [Fact]
    public void AddAudioEffectorMcpCore_データディレクトリ指定時_主要サービスをWPF非依存で解決できる()
    {
        // Arrange
        var sut = new ServiceCollection();
        var options = new McpServerOptions
        {
            DataDirectory = _tempDataDir,
            MinLogLevel = LogLevel.Warning,
        };

        // Act
        sut.AddAudioEffectorMcpCore(options);
        using ServiceProvider provider = sut.BuildServiceProvider();

        var dataDirectoryProvider = provider.GetRequiredService<IDataDirectoryProvider>();
        var uiDispatcher = provider.GetRequiredService<IUiDispatcher>();
        var trackRepository = provider.GetRequiredService<ITrackRepository>();
        var playlistRepository = provider.GetRequiredService<IPlaylistRepository>();
        var favoriteRepository = provider.GetRequiredService<IFavoriteRepository>();
        var settingsRepository = provider.GetRequiredService<ISettingsRepository>();
        var recentTrackRepository = provider.GetRequiredService<IRecentTrackRepository>();
        var listeningStatsRepository = provider.GetRequiredService<IListeningStatsRepository>();
        var tagRepository = provider.GetRequiredService<ITagRepository>();
        var libraryService = provider.GetRequiredService<LibraryApplicationService>();
        var playlistService = provider.GetRequiredService<PlaylistApplicationService>();
        var equalizerService = provider.GetRequiredService<EqualizerApplicationService>();
        var smartTagsService = provider.GetRequiredService<SmartTagsApplicationService>();
        var listeningStatsService = provider.GetRequiredService<ListeningStatsApplicationService>();
        var libraryStatsService = provider.GetRequiredService<LibraryStatsApplicationService>();
        var settingsService = provider.GetRequiredService<ISettingsService>();
        var ipcReadinessProbe = provider.GetRequiredService<IIpcReadinessProbe>();
        var launchCoordinator = provider.GetRequiredService<IAppLaunchCoordinator>();
        var appLauncher = provider.GetRequiredService<IAppLauncher>();
        var playbackGateway = provider.GetRequiredService<IPlaybackControlGateway>();

        // Assert
        Assert.True(dataDirectoryProvider.IsCustomDirectory);
        Assert.Equal(_tempDataDir, dataDirectoryProvider.DataDirectory);
        Assert.IsType<ImmediateUiDispatcher>(uiDispatcher);
        Assert.NotNull(trackRepository);
        Assert.NotNull(playlistRepository);
        Assert.NotNull(favoriteRepository);
        Assert.NotNull(settingsRepository);
        Assert.NotNull(recentTrackRepository);
        Assert.NotNull(listeningStatsRepository);
        Assert.NotNull(tagRepository);
        Assert.NotNull(libraryService);
        Assert.NotNull(playlistService);
        Assert.NotNull(equalizerService);
        Assert.NotNull(smartTagsService);
        Assert.NotNull(listeningStatsService);
        Assert.NotNull(libraryStatsService);
        Assert.NotNull(settingsService);
        Assert.IsType<NamedPipeIpcReadinessProbe>(ipcReadinessProbe);
        Assert.IsType<SessionFileAppLaunchCoordinator>(launchCoordinator);
        Assert.IsType<WpfAppLauncher>(appLauncher);
        Assert.IsType<IpcPlaybackControlGateway>(playbackGateway);
    }

    /// <summary>
    /// AddAudioEffectorMcpCore によりトランスポート非依存で MCP Resources（4 種）および MCP Prompts（3 種）が自動登録されることを検証します。
    /// </summary>
    [Fact]
    public void AddAudioEffectorMcpCore_既定構成_ResourcesとPromptsがアセンブリから自動登録される()
    {
        // Arrange
        var sut = new ServiceCollection();
        var options = new McpServerOptions
        {
            DataDirectory = _tempDataDir,
            MinLogLevel = LogLevel.Warning,
        };

        // Act
        sut.AddAudioEffectorMcpCore(options);
        using ServiceProvider provider = sut.BuildServiceProvider();
        var mcpOptions = provider.GetRequiredService<IOptions<ModelContextProtocol.Server.McpServerOptions>>().Value;

        // Assert
        Assert.NotNull(mcpOptions.ResourceCollection);
        Assert.NotNull(mcpOptions.PromptCollection);

        List<string> resourceUris = mcpOptions.ResourceCollection
            .Select(r => r.ProtocolResourceTemplate?.UriTemplate ?? r.ProtocolResource?.Uri ?? string.Empty)
            .ToList();
        Assert.Contains("audioeffector://playback/now-playing", resourceUris);
        Assert.Contains("audioeffector://library/summary", resourceUris);
        Assert.Contains("audioeffector://tags/cloud", resourceUris);
        Assert.Contains("audioeffector://playlists/list", resourceUris);

        List<string> promptNames = mcpOptions.PromptCollection
            .Select(p => p.ProtocolPrompt.Name)
            .ToList();
        Assert.Contains("create_mood_playlist", promptNames);
        Assert.Contains("analyze_listening_habits", promptNames);
        Assert.Contains("tune_equalizer_for_current_track", promptNames);
    }

    /// <summary>
    /// StdioMcpHostRunner.BuildHost で構築されたホストのコンソールロガーが全ログレベルを stderr へ強制していることを検証します。
    /// </summary>
    [Fact]
    public void BuildHost_既定設定_全ログレベルがstderr出力へ強制される()
    {
        // Arrange
        var options = new McpServerOptions
        {
            DataDirectory = _tempDataDir,
            MinLogLevel = LogLevel.Debug,
        };

        // Act
        using IHost sut = StdioMcpHostRunner.BuildHost(options);
        var consoleOptions = sut.Services.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value;

        // Assert
        Assert.Equal(LogLevel.Trace, consoleOptions.LogToStandardErrorThreshold);
    }

    /// <summary>
    /// StdioMcpHostRunner.RunAsync がキャンセル要求時に例外を投げず終了コード 0 でグレースフルシャットダウンすることを検証します。
    /// </summary>
    [Fact]
    public async Task RunAsync_キャンセル要求時_例外なく終了コード0でシャットダウンする()
    {
        // Arrange
        var sut = new StdioMcpHostRunner();
        var options = new McpServerOptions
        {
            DataDirectory = _tempDataDir,
        };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        int exitCode = await sut.RunAsync(options, cts.Token);

        // Assert
        Assert.Equal(0, exitCode);
    }

    /// <summary>
    /// nlog.mcp.config が %LocalAppData%\AudioEffector\logs\mcp-server.log へ分離されており stdout を汚染する Console ターゲットを含まないことを検証します
    /// </summary>
    [Fact]
    public void NLogMcpConfig_出力設定確認_Consoleターゲットを含まず専用ログファイルへ分離されている()
    {
        // Arrange
        const string expectedLogFile = "${specialfolder:folder=LocalApplicationData}/AudioEffector/logs/mcp-server.log";
        const string expectedArchiveFile = "${specialfolder:folder=LocalApplicationData}/AudioEffector/logs/mcp-server.{#}.log";
        string configPath = Path.Combine(AppContext.BaseDirectory, Program.NLOG_CONFIG_FILE_NAME);

        // Act
        Assert.True(File.Exists(configPath), $"設定ファイルが見つかりません: {configPath}");
        XDocument doc = XDocument.Load(configPath);
        XNamespace ns = "http://www.nlog-project.org/schemas/NLog.xsd";
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        var targets = doc.Descendants(ns + "target").ToList();

        // Assert
        Assert.Contains(targets, t =>
            string.Equals(t.Attribute("fileName")?.Value, expectedLogFile, StringComparison.Ordinal)
            && string.Equals(t.Attribute("archiveFileName")?.Value, expectedArchiveFile, StringComparison.Ordinal));
        Assert.DoesNotContain(targets, t =>
        {
            string? type = t.Attribute(xsi + "type")?.Value;
            return string.Equals(type, "Console", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "ColoredConsole", StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>
    /// GetServerVersion がアセンブリの InformationalVersion（メタデータ除去済み）と一致するバージョン文字列を返すことを検証します
    /// </summary>
    [Fact]
    public void GetServerVersion_McpServerアセンブリ指定時_メタデータ除去済みバージョンを返す()
    {
        // Arrange
        var assembly = typeof(McpServiceCollectionExtensions).Assembly;
        string? infoVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        Assert.False(string.IsNullOrWhiteSpace(infoVersion));
        string expected = infoVersion!.Split('+')[0];

        // Act
        string version = McpServiceCollectionExtensions.GetServerVersion(assembly);

        // Assert
        Assert.Equal(expected, version);
        Assert.DoesNotContain("+", version, StringComparison.Ordinal);
    }
}
