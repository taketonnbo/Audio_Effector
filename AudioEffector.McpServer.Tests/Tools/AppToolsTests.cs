using System.IO;
using System.Text.Json;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.McpServer.Configuration;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using AudioEffector.McpServer.Tools;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using Moq;

namespace AudioEffector.McpServer.Tests.Tools;

public sealed class AppToolsTests
{
    private static Mock<ISettingsService> CreateSettingsServiceMock(McpLaunchMode defaultLaunchMode = McpLaunchMode.MiniPlayer)
    {
        var mock = new Mock<ISettingsService>();
        mock.Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => SystemAppSettings.Default.WithMcpDefaultLaunchMode(defaultLaunchMode));
        return mock;
    }

    /// <summary>
    /// launch_app ツールで mode 省略かつアプリ設定が既定値（MiniPlayer）の場合、MiniPlayer モードでランチャーを呼び出し正常応答 JSON を返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_mini_player指定時_MiniPlayerモードで起動しlaunchedTrueのJSONを返す()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock(McpLaunchMode.MiniPlayer);
        var loggerMock = new Mock<ILogger<AppTools>>();
        launcherMock
            .Setup(l => l.LaunchAsync(AppLaunchMode.MiniPlayer, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppLaunchResult(
                Launched: true,
                AlreadyRunning: false,
                Mode: WpfAppLauncher.MODE_MINI_PLAYER,
                IpcReady: true));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync();
        string text = GetSingleText(result);

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = JsonDocument.Parse(text);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());

        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("launched").GetBoolean());
        Assert.False(data.GetProperty("alreadyRunning").GetBoolean());
        Assert.Equal("mini_player", data.GetProperty("mode").GetString());
        Assert.True(data.GetProperty("ipcReady").GetBoolean());

        launcherMock.Verify(
            l => l.LaunchAsync(AppLaunchMode.MiniPlayer, true, It.IsAny<CancellationToken>()),
            Times.Once);
        settingsServiceMock.Verify(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// launch_app ツールで mode="normal"（大文字小文字・前後空白含む）および waitForReady=false を指定した場合、Normal モードで起動することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_normal指定時_Normalモードで起動し正常応答JSONを返す()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock(McpLaunchMode.MiniPlayer);
        var loggerMock = new Mock<ILogger<AppTools>>();
        launcherMock
            .Setup(l => l.LaunchAsync(AppLaunchMode.Normal, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppLaunchResult(
                Launched: true,
                AlreadyRunning: false,
                Mode: WpfAppLauncher.MODE_NORMAL,
                IpcReady: false));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync(mode: "  NORMAL  ", waitForReady: false);

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = JsonDocument.Parse(GetSingleText(result));
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());

        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("launched").GetBoolean());
        Assert.False(data.GetProperty("alreadyRunning").GetBoolean());
        Assert.Equal("normal", data.GetProperty("mode").GetString());
        Assert.False(data.GetProperty("ipcReady").GetBoolean());
        settingsServiceMock.Verify(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Audio Effector 本体がすでに起動済みの場合、launched=false・alreadyRunning=true・mode="existing" の正常応答を返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_すでに起動済みの場合_alreadyRunningTrueの正常応答を返す()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock();
        var loggerMock = new Mock<ILogger<AppTools>>();
        launcherMock
            .Setup(l => l.LaunchAsync(AppLaunchMode.MiniPlayer, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppLaunchResult(
                Launched: false,
                AlreadyRunning: true,
                Mode: WpfAppLauncher.MODE_EXISTING,
                IpcReady: false));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync(mode: "mini_player");

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = JsonDocument.Parse(GetSingleText(result));
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());

        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.False(data.GetProperty("launched").GetBoolean());
        Assert.True(data.GetProperty("alreadyRunning").GetBoolean());
        Assert.Equal("existing", data.GetProperty("mode").GetString());
        Assert.False(data.GetProperty("ipcReady").GetBoolean());
    }

    /// <summary>
    /// launch_app ツールで不正な mode 文字列を指定した場合、INVALID_PARAMETER エラーを返しランチャーを呼び出さないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("minimized")]
    [InlineData("fullscreen")]
    public async Task LaunchAppAsync_不正なmode指定時_INVALID_PARAMETERエラーを返す(string invalidMode)
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock();
        var loggerMock = new Mock<ILogger<AppTools>>();
        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync(mode: invalidMode);

        // Assert
        Assert.True(result.IsError);
        using JsonDocument doc = JsonDocument.Parse(GetSingleText(result));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());

        JsonElement error = doc.RootElement.GetProperty("error");
        Assert.Equal(McpErrorCodes.INVALID_PARAMETER, error.GetProperty("code").GetString());
        JsonElement details = error.GetProperty("details");
        Assert.Equal("mode", details.GetProperty("parameter").GetString());

        launcherMock.Verify(
            l => l.LaunchAsync(It.IsAny<AppLaunchMode>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
        settingsServiceMock.Verify(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// launch_app ツールで mode を省略（null または空白）した場合、AppSettings.McpDefaultLaunchMode の設定値に従って起動モードが選択されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(null, McpLaunchMode.Normal, AppLaunchMode.Normal, WpfAppLauncher.MODE_NORMAL)]
    [InlineData("", McpLaunchMode.Normal, AppLaunchMode.Normal, WpfAppLauncher.MODE_NORMAL)]
    [InlineData("   ", McpLaunchMode.Normal, AppLaunchMode.Normal, WpfAppLauncher.MODE_NORMAL)]
    [InlineData(null, McpLaunchMode.MiniPlayer, AppLaunchMode.MiniPlayer, WpfAppLauncher.MODE_MINI_PLAYER)]
    [InlineData("", McpLaunchMode.MiniPlayer, AppLaunchMode.MiniPlayer, WpfAppLauncher.MODE_MINI_PLAYER)]
    public async Task LaunchAppAsync_mode省略時_AppSettingsのMcpDefaultLaunchModeに従って起動モードを選択する(
        string? omittedMode,
        McpLaunchMode configuredMode,
        AppLaunchMode expectedLaunchMode,
        string expectedModeLabel)
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock(configuredMode);
        var loggerMock = new Mock<ILogger<AppTools>>();
        launcherMock
            .Setup(l => l.LaunchAsync(expectedLaunchMode, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppLaunchResult(
                Launched: true,
                AlreadyRunning: false,
                Mode: expectedModeLabel,
                IpcReady: true));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync(mode: omittedMode);

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = JsonDocument.Parse(GetSingleText(result));
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(expectedModeLabel, doc.RootElement.GetProperty("data").GetProperty("mode").GetString());

        settingsServiceMock.Verify(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>()), Times.Once);
        launcherMock.Verify(
            l => l.LaunchAsync(expectedLaunchMode, true, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// launch_app ツールで mode を明示指定した場合、AppSettings.McpDefaultLaunchMode の設定値に関わらず引数の指定が優先されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("mini_player", McpLaunchMode.Normal, AppLaunchMode.MiniPlayer, WpfAppLauncher.MODE_MINI_PLAYER)]
    [InlineData("normal", McpLaunchMode.MiniPlayer, AppLaunchMode.Normal, WpfAppLauncher.MODE_NORMAL)]
    public async Task LaunchAppAsync_mode明示指定時_設定値より引数指定が優先される(
        string explicitMode,
        McpLaunchMode configuredMode,
        AppLaunchMode expectedLaunchMode,
        string expectedModeLabel)
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock(configuredMode);
        var loggerMock = new Mock<ILogger<AppTools>>();
        launcherMock
            .Setup(l => l.LaunchAsync(expectedLaunchMode, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppLaunchResult(
                Launched: true,
                AlreadyRunning: false,
                Mode: expectedModeLabel,
                IpcReady: true));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync(mode: explicitMode);

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = JsonDocument.Parse(GetSingleText(result));
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(expectedModeLabel, doc.RootElement.GetProperty("data").GetProperty("mode").GetString());

        settingsServiceMock.Verify(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>()), Times.Never);
        launcherMock.Verify(
            l => l.LaunchAsync(expectedLaunchMode, true, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// 実 SettingsApplicationService を通じて settings.json の McpDefaultLaunchMode を変更した場合、
    /// MCP サーバ（AppTools）を再生成・再起動せずに最新の既定起動モードが反映されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LaunchAppAsync_設定ファイル更新後_再起動なしで最新の既定起動モードが反映される()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_AppTools_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProviderMock = new Mock<IDataDirectoryProvider>();
            dataDirProviderMock.SetupGet(p => p.IsCustomDirectory).Returns(true);
            dataDirProviderMock.SetupGet(p => p.DataDirectory).Returns(tempDir);
            dataDirProviderMock
                .Setup(p => p.GetFilePath(It.IsAny<string>()))
                .Returns<string>(fileName => Path.Combine(tempDir, fileName));

            var settingsRepoMock = new Mock<ISettingsRepository>();
            using var settingsService = new SettingsApplicationService(
                settingsRepoMock.Object,
                dataDirProviderMock.Object,
                JsonFileLockHelper.Default);

            var observedModes = new List<AppLaunchMode>();
            var launcherMock = new Mock<IAppLauncher>();
            launcherMock
                .Setup(l => l.LaunchAsync(It.IsAny<AppLaunchMode>(), true, It.IsAny<CancellationToken>()))
                .Callback<AppLaunchMode, bool, CancellationToken>((m, _, _) => observedModes.Add(m))
                .ReturnsAsync((AppLaunchMode m, bool _, CancellationToken _) => new AppLaunchResult(
                    Launched: true,
                    AlreadyRunning: false,
                    Mode: m == AppLaunchMode.Normal ? WpfAppLauncher.MODE_NORMAL : WpfAppLauncher.MODE_MINI_PLAYER,
                    IpcReady: true));

            var sut = new AppTools(launcherMock.Object, settingsService, new Mock<ILogger<AppTools>>().Object);

            // Act 1: 初期状態（既定 MiniPlayer）
            CallToolResult firstResult = await sut.LaunchAppAsync();

            // Act 2: WPF 側相当で Normal へ更新後、同一 AppTools インスタンスで再呼び出し
            await settingsService.UpdateSystemSettingsAsync(s => s.WithMcpDefaultLaunchMode(McpLaunchMode.Normal));
            CallToolResult secondResult = await sut.LaunchAppAsync();

            // Act 3: 再び MiniPlayer へ戻して呼び出し
            await settingsService.UpdateSystemSettingsAsync(s => s.WithMcpDefaultLaunchMode(McpLaunchMode.MiniPlayer));
            CallToolResult thirdResult = await sut.LaunchAppAsync();

            // Assert
            Assert.False(firstResult.IsError ?? false);
            Assert.False(secondResult.IsError ?? false);
            Assert.False(thirdResult.IsError ?? false);
            Assert.Equal(
                new[] { AppLaunchMode.MiniPlayer, AppLaunchMode.Normal, AppLaunchMode.MiniPlayer },
                observedModes);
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
    /// mode 省略時の設定読み込みで FileLockTimeoutException が発生した場合、CONFLICT_LOCK_TIMEOUT エラーへ変換されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_設定読み込みロックタイムアウト時_CONFLICT_LOCK_TIMEOUTを返す()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock
            .Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FileLockTimeoutException(@"C:\Secret\settings.json", TimeSpan.FromSeconds(5)));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, new Mock<ILogger<AppTools>>().Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync();
        string text = GetSingleText(result);

        // Assert
        Assert.True(result.IsError);
        Assert.DoesNotContain("Secret", text, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(text);
        Assert.Equal(McpErrorCodes.CONFLICT_LOCK_TIMEOUT, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// AudioEffector.exe が見つからず FileNotFoundException が発生した場合、FILE_NOT_FOUND エラーへ変換しファイルパスを露出しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_実行ファイル未存在時_FILE_NOT_FOUNDを返しパスを露出しない()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock();
        var loggerMock = new Mock<ILogger<AppTools>>();
        launcherMock
            .Setup(l => l.LaunchAsync(It.IsAny<AppLaunchMode>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new FileNotFoundException("Not found", @"C:\SecretPath\AudioEffector.exe"));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync();
        string text = GetSingleText(result);

        // Assert
        Assert.True(result.IsError);
        Assert.DoesNotContain("SecretPath", text, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(text);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(McpErrorCodes.FILE_NOT_FOUND, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// 起動待機がタイムアウトして TimeoutException が発生した場合、IPC_CONNECTION_FAILED エラーへ変換されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_起動待機タイムアウト時_IPC_CONNECTION_FAILEDを返す()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock();
        var loggerMock = new Mock<ILogger<AppTools>>();
        launcherMock
            .Setup(l => l.LaunchAsync(It.IsAny<AppLaunchMode>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("SECRET_TIMEOUT_DETAIL"));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync();
        string text = GetSingleText(result);

        // Assert
        Assert.True(result.IsError);
        Assert.DoesNotContain("SECRET_TIMEOUT_DETAIL", text, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(text);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(McpErrorCodes.IPC_CONNECTION_FAILED, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// プロセス起動失敗等で InvalidOperationException が発生した場合、INTERNAL_ERROR へ変換され内部詳細が露出しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_プロセス起動失敗時_INTERNAL_ERRORを返し内部詳細を露出しない()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock();
        var loggerMock = new Mock<ILogger<AppTools>>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        launcherMock
            .Setup(l => l.LaunchAsync(It.IsAny<AppLaunchMode>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SECRET_PROCESS_START_ERROR"));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync();
        string text = GetSingleText(result);

        // Assert
        Assert.True(result.IsError);
        Assert.DoesNotContain("SECRET_PROCESS_START_ERROR", text, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(text);
        Assert.Equal(McpErrorCodes.INTERNAL_ERROR, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// キャンセル要求時に CancellationToken がランチャーへ伝播され OPERATION_CANCELLED を返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_キャンセル要求時_CancellationTokenを伝播しOPERATION_CANCELLEDを返す()
    {
        // Arrange
        var launcherMock = new Mock<IAppLauncher>();
        var settingsServiceMock = CreateSettingsServiceMock();
        var loggerMock = new Mock<ILogger<AppTools>>();
        using var cts = new CancellationTokenSource();
        CancellationToken passedToken = default;

        launcherMock
            .Setup(l => l.LaunchAsync(It.IsAny<AppLaunchMode>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<AppLaunchMode, bool, CancellationToken>((_, _, ct) => passedToken = ct)
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        var sut = new AppTools(launcherMock.Object, settingsServiceMock.Object, loggerMock.Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync(cancellationToken: cts.Token);

        // Assert
        Assert.Equal(cts.Token, passedToken);
        Assert.True(result.IsError);
        using JsonDocument doc = JsonDocument.Parse(GetSingleText(result));
        Assert.Equal(McpErrorCodes.OPERATION_CANCELLED, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// 実 WpfAppLauncher を経由し、Mutex が確立された後も IPC が応答しない状態で waitForReady=true を指定した場合、IPC_CONNECTION_FAILED エラーを返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LaunchAppAsync_実ランチャーでMutex確立後もIPC未応答の場合_IPC_CONNECTION_FAILEDを返す()
    {
        // Arrange
        bool mutexCreated = false;
        using var launcher = new WpfAppLauncher(
            new McpServerOptions(),
            new Mock<ILogger<WpfAppLauncher>>().Object,
            @"C:\Apps\AudioEffector",
            _ => true,
            () => mutexCreated,
            _ =>
            {
                mutexCreated = true;
                return new DummyLaunchedProcess();
            },
            _ => Task.FromResult(false),
            readyTimeout: TimeSpan.FromMilliseconds(60),
            pollInterval: TimeSpan.FromMilliseconds(10));

        var sut = new AppTools(launcher, CreateSettingsServiceMock().Object, new Mock<ILogger<AppTools>>().Object);

        // Act
        CallToolResult result = await sut.LaunchAppAsync(mode: "mini_player", waitForReady: true);

        // Assert
        Assert.True(mutexCreated);
        Assert.True(result.IsError);
        using JsonDocument doc = JsonDocument.Parse(GetSingleText(result));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(McpErrorCodes.IPC_CONNECTION_FAILED, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    private sealed class DummyLaunchedProcess : WpfAppLauncher.ILaunchedProcess
    {
        public LaunchedProcessIdentity Identity { get; } = new(99999, 1000L);

        public bool HasExited => false;

        public int ExitCode => 0;

        public void Dispose()
        {
        }
    }

    private static string GetSingleText(CallToolResult result)
    {
        TextContentBlock block = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        return block.Text;
    }
}
