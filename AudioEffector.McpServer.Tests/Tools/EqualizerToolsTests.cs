using System.IO;
using System.Text.Json;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using AudioEffector.McpServer.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using Moq;

namespace AudioEffector.McpServer.Tests.Tools;

[Trait("Category", "Integration")]
public sealed class EqualizerToolsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly EqualizerApplicationService _equalizerService;

    public EqualizerToolsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorEqToolsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        var audioEngine = new Mock<IAudioEngine>();
        var settingsRepo = new Mock<ISettingsRepository>();
        var eventBus = new Mock<IEventBus>();
        var dataDirectoryProvider = new DataDirectoryProvider(_tempDir);

        _equalizerService = new EqualizerApplicationService(
            audioEngine.Object,
            settingsRepo.Object,
            eventBus.Object,
            legacyAudioService: null,
            dataDirectoryProvider: dataDirectoryProvider,
            fileLockHelper: JsonFileLockHelper.Default);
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
    /// list_equalizer_presets が組み込みプリセット 9 種と保存済みカスタムプリセットを WPF 未起動時でも取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task ListEqualizerPresetsAsync_組み込みとカスタム存在時_全プリセットと10バンドを返す()
    {
        // Arrange
        float[] customGains = [3.0f, 2.0f, 1.0f, 0.0f, -1.0f, -1.0f, 0.0f, 1.0f, 2.0f, 3.0f];
        await _equalizerService.SaveCustomPresetAsync(EqualizerPreset.Create10Band("Late Night", customGains, isCustom: true));

        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.ListEqualizerPresetsAsync();

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.Equal(10, data.GetProperty("totalCount").GetInt32());
        Assert.Equal(9, data.GetProperty("builtInCount").GetInt32());
        Assert.Equal(1, data.GetProperty("customCount").GetInt32());

        List<JsonElement> presets = data.GetProperty("presets").EnumerateArray().ToList();
        Assert.Contains(presets, p => p.GetProperty("name").GetString() == "Jazz" && !p.GetProperty("isCustom").GetBoolean());
        JsonElement customPreset = Assert.Single(presets, p => p.GetProperty("name").GetString() == "Late Night");
        Assert.True(customPreset.GetProperty("isCustom").GetBoolean());
        Assert.Equal(10, customPreset.GetProperty("bands").GetArrayLength());
        Assert.Equal(3.0f, customPreset.GetProperty("bands")[0].GetProperty("gainDb").GetSingle());
    }

    /// <summary>
    /// get_equalizer_state がゲートウェイから取得した現在のイコライザー状態を統一 JSON で返却することを検証します。
    /// </summary>
    [Fact]
    public async Task GetEqualizerStateAsync_WPF起動中時_現在のイコライザー状態を返す()
    {
        // Arrange
        EqualizerStateResponse expectedState = CreateSampleState("Jazz", isCustom: false, isEnabled: true, preampDb: -2.0f, isLimiterEnabled: true);
        var gateway = new Mock<IPlaybackControlGateway>();
        gateway
            .Setup(g => g.GetEqualizerStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<EqualizerStateResponse>.Success(expectedState));

        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.GetEqualizerStateAsync();

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.Equal("Jazz", data.GetProperty("presetName").GetString());
        Assert.True(data.GetProperty("isEnabled").GetBoolean());
        Assert.Equal(-2.0f, data.GetProperty("preampDb").GetSingle());
        Assert.True(data.GetProperty("isLimiterEnabled").GetBoolean());
        Assert.Equal(10, data.GetProperty("bands").GetArrayLength());
    }

    /// <summary>
    /// get_equalizer_state 実行時に WPF 未起動の場合、WPF_APP_NOT_RUNNING と launch_app 案内を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetEqualizerStateAsync_WPF未起動時_WPF_APP_NOT_RUNNINGを返す()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        gateway
            .Setup(g => g.GetEqualizerStateAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<EqualizerStateResponse>.Failure(
                McpErrorCodes.WPF_APP_NOT_RUNNING,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.WPF_APP_NOT_RUNNING)));

        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.GetEqualizerStateAsync();

        // Assert
        Assert.True(result.IsError);
        using JsonDocument doc = ParsePayload(result);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        JsonElement error = doc.RootElement.GetProperty("error");
        Assert.Equal(McpErrorCodes.WPF_APP_NOT_RUNNING, error.GetProperty("code").GetString());
        Assert.Contains("launch_app", error.GetProperty("message").GetString() ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// apply_equalizer_preset が指定したプリセット名をトリムしてゲートウェイへ渡し、適用後の状態を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task ApplyEqualizerPresetAsync_有効なプリセット名指定時_適用後の状態を返す()
    {
        // Arrange
        EqualizerStateResponse appliedState = CreateSampleState("Rock", isCustom: false, isEnabled: true, preampDb: -4.5f, isLimiterEnabled: true);
        var gateway = new Mock<IPlaybackControlGateway>();
        gateway
            .Setup(g => g.ApplyEqualizerPresetAsync("Rock", It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<EqualizerStateResponse>.Success(appliedState));

        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.ApplyEqualizerPresetAsync("  Rock  ");

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("Rock", doc.RootElement.GetProperty("data").GetProperty("presetName").GetString());
        gateway.Verify(g => g.ApplyEqualizerPresetAsync("Rock", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// apply_equalizer_preset に空文字または空白のみのプリセット名を指定した場合、INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ApplyEqualizerPresetAsync_空プリセット名指定時_INVALID_PARAMETERを返す(string invalidName)
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.ApplyEqualizerPresetAsync(invalidName);

        // Assert
        Assert.True(result.IsError);
        using JsonDocument doc = ParsePayload(result);
        Assert.Equal(McpErrorCodes.INVALID_PARAMETER, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        gateway.Verify(g => g.ApplyEqualizerPresetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// apply_equalizer_preset で存在しないプリセット名が指定された場合、NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task ApplyEqualizerPresetAsync_存在しないプリセット名指定時_NOT_FOUNDを返す()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        gateway
            .Setup(g => g.ApplyEqualizerPresetAsync("NonExistent", It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<EqualizerStateResponse>.Failure(
                McpErrorCodes.NOT_FOUND,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND)));

        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.ApplyEqualizerPresetAsync("NonExistent");

        // Assert
        Assert.True(result.IsError);
        using JsonDocument doc = ParsePayload(result);
        Assert.Equal(McpErrorCodes.NOT_FOUND, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// set_equalizer_bands で 10 バンドゲイン・有効状態・プリアンプ・リミッターを指定した場合、ゲートウェイへ渡され成功応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task SetEqualizerBandsAsync_全パラメータ指定時_ゲートウェイへ委譲し更新後状態を返す()
    {
        // Arrange
        float[] gains = [4.0f, 3.0f, 1.0f, 0.0f, 0.0f, -1.0f, -2.0f, -3.0f, -4.0f, -5.0f];
        EqualizerStateResponse updatedState = CreateSampleState("Custom", isCustom: true, isEnabled: true, preampDb: -3.5f, isLimiterEnabled: false);

        var gateway = new Mock<IPlaybackControlGateway>();
        gateway
            .Setup(g => g.SetEqualizerBandsAsync(gains, null, null, true, -3.5f, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<EqualizerStateResponse>.Success(updatedState));

        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.SetEqualizerBandsAsync(
            bandGains: gains,
            enabled: true,
            preampDb: -3.5f,
            limiterEnabled: false);

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.Equal("Custom", data.GetProperty("presetName").GetString());
        Assert.Equal(-3.5f, data.GetProperty("preampDb").GetSingle());
        Assert.False(data.GetProperty("isLimiterEnabled").GetBoolean());
    }

    /// <summary>
    /// set_equalizer_bands で単一バンド指定（bandIndex + bandGainDb）を行った場合、正常にゲートウェイへ委譲されることを検証します。
    /// </summary>
    [Fact]
    public async Task SetEqualizerBandsAsync_単一バンド指定時_ゲートウェイへ委譲し成功応答を返す()
    {
        // Arrange
        EqualizerStateResponse updatedState = CreateSampleState("Custom", isCustom: true, isEnabled: true, preampDb: 0.0f, isLimiterEnabled: true);
        var gateway = new Mock<IPlaybackControlGateway>();
        gateway
            .Setup(g => g.SetEqualizerBandsAsync(null, 2, 5.5f, null, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<EqualizerStateResponse>.Success(updatedState));

        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.SetEqualizerBandsAsync(bandIndex: 2, bandGainDb: 5.5f);

        // Assert
        Assert.False(result.IsError ?? false);
        gateway.Verify(g => g.SetEqualizerBandsAsync(null, 2, 5.5f, null, null, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// set_equalizer_bands に全パラメータ未指定・片側指定・同時指定・範囲外値を与えた場合、INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task SetEqualizerBandsAsync_不正パラメータ指定時_INVALID_PARAMETERを返す()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);
        float[] valid10 = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        float[] short9 = [0, 0, 0, 0, 0, 0, 0, 0, 0];
        float[] outOfRange = [12.5f, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        // Act
        CallToolResult rEmpty = await sut.SetEqualizerBandsAsync();
        CallToolResult rIndexOnly = await sut.SetEqualizerBandsAsync(bandIndex: 0);
        CallToolResult rGainOnly = await sut.SetEqualizerBandsAsync(bandGainDb: 2.0f);
        CallToolResult rBoth = await sut.SetEqualizerBandsAsync(bandGains: valid10, bandIndex: 0, bandGainDb: 1.0f);
        CallToolResult rShort = await sut.SetEqualizerBandsAsync(bandGains: short9);
        CallToolResult rOutOfRange = await sut.SetEqualizerBandsAsync(bandGains: outOfRange);
        CallToolResult rBadIndex = await sut.SetEqualizerBandsAsync(bandIndex: 10, bandGainDb: 0.0f);
        CallToolResult rBadGain = await sut.SetEqualizerBandsAsync(bandIndex: 0, bandGainDb: -12.1f);
        CallToolResult rBadPreamp = await sut.SetEqualizerBandsAsync(preampDb: 15.0f);
        CallToolResult rNanPreamp = await sut.SetEqualizerBandsAsync(preampDb: float.NaN);

        // Assert
        foreach (CallToolResult res in new[] { rEmpty, rIndexOnly, rGainOnly, rBoth, rShort, rOutOfRange, rBadIndex, rBadGain, rBadPreamp, rNanPreamp })
        {
            Assert.True(res.IsError);
            using JsonDocument doc = ParsePayload(res);
            Assert.Equal(McpErrorCodes.INVALID_PARAMETER, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        gateway.Verify(
            g => g.SetEqualizerBandsAsync(
                It.IsAny<IReadOnlyList<float>?>(),
                It.IsAny<int?>(),
                It.IsAny<float?>(),
                It.IsAny<bool?>(),
                It.IsAny<float?>(),
                It.IsAny<bool?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// save_equalizer_preset が新規カスタムプリセットを presets.json へ永続化し、同名再保存時は overwritten: true で上書き更新することを検証します。
    /// </summary>
    [Fact]
    public async Task SaveEqualizerPresetAsync_新規保存および上書き保存時_presetsJsonへ永続化されOverwrittenが正しく返る()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);
        float[] initialGains = [4.0f, 3.0f, 2.0f, 0.0f, 0.0f, -1.0f, -2.0f, -3.0f, -4.0f, -4.0f];
        float[] updatedGains = [2.0f, 2.0f, 1.0f, 0.0f, 0.0f, 0.0f, -1.0f, -2.0f, -2.0f, -2.0f];

        // Act
        CallToolResult firstResult = await sut.SaveEqualizerPresetAsync("Midnight Warm", initialGains);
        CallToolResult secondResult = await sut.SaveEqualizerPresetAsync("midnight warm", updatedGains);

        // Assert
        Assert.False(firstResult.IsError ?? false);
        using (JsonDocument firstDoc = ParsePayload(firstResult))
        {
            JsonElement data = firstDoc.RootElement.GetProperty("data");
            Assert.False(data.GetProperty("overwritten").GetBoolean());
            Assert.Equal("Midnight Warm", data.GetProperty("preset").GetProperty("name").GetString());
            Assert.True(data.GetProperty("preset").GetProperty("isCustom").GetBoolean());
        }

        Assert.False(secondResult.IsError ?? false);
        using (JsonDocument secondDoc = ParsePayload(secondResult))
        {
            JsonElement data = secondDoc.RootElement.GetProperty("data");
            Assert.True(data.GetProperty("overwritten").GetBoolean());
            Assert.Equal(2.0f, data.GetProperty("preset").GetProperty("bands")[0].GetProperty("gainDb").GetSingle());
        }

        Assert.True(File.Exists(Path.Combine(_tempDir, "presets.json")));
        IReadOnlyList<EqualizerPreset> persisted = await _equalizerService.GetPresetsAsync();
        EqualizerPreset saved = Assert.Single(persisted, p => p.IsCustom);
        Assert.Equal(2.0f, saved.Bands[0].Gain.Value);
    }

    /// <summary>
    /// save_equalizer_preset で組み込みプリセットと同名を指定した場合、上書きを防止して INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData("Flat")]
    [InlineData("rock")]
    [InlineData("BASS BOOST")]
    public async Task SaveEqualizerPresetAsync_組み込みプリセット同名指定時_上書き防止しINVALID_PARAMETERを返す(string builtInName)
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);
        float[] gains = [1, 1, 1, 0, 0, 0, 0, 0, 0, 0];

        // Act
        CallToolResult result = await sut.SaveEqualizerPresetAsync(builtInName, gains);

        // Assert
        Assert.True(result.IsError);
        using JsonDocument doc = ParsePayload(result);
        Assert.Equal(McpErrorCodes.INVALID_PARAMETER, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    /// <summary>
    /// save_equalizer_preset で空名・バンド数不正・範囲外ゲインを指定した場合、INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task SaveEqualizerPresetAsync_不正パラメータ指定時_INVALID_PARAMETERを返す()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);
        float[] validGains = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        // Act
        CallToolResult rEmptyName = await sut.SaveEqualizerPresetAsync("   ", validGains);
        CallToolResult rTooLongName = await sut.SaveEqualizerPresetAsync(new string('A', 101), validGains);
        CallToolResult rBadLength = await sut.SaveEqualizerPresetAsync("Custom", [0, 0, 0]);
        CallToolResult rOutOfRange = await sut.SaveEqualizerPresetAsync("Custom", [0, 0, 0, 0, 0, 0, 0, 0, 0, 13.0f]);

        // Assert
        foreach (CallToolResult res in new[] { rEmptyName, rTooLongName, rBadLength, rOutOfRange })
        {
            Assert.True(res.IsError);
            using JsonDocument doc = ParsePayload(res);
            Assert.Equal(McpErrorCodes.INVALID_PARAMETER, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
    }

    /// <summary>
    /// delete_equalizer_preset が指定したカスタムプリセットを大文字小文字区別なしで削除し、永続ファイルから除去することを検証します。
    /// </summary>
    [Fact]
    public async Task DeleteEqualizerPresetAsync_存在するカスタムプリセット指定時_削除成功を返す()
    {
        // Arrange
        float[] gains = [1, 2, 3, 0, 0, 0, 0, 0, 0, 0];
        await _equalizerService.SaveCustomPresetAsync(EqualizerPreset.Create10Band("My Warm Mix", gains, isCustom: true));

        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult result = await sut.DeleteEqualizerPresetAsync("my warm mix");

        // Assert
        Assert.False(result.IsError ?? false);
        using JsonDocument doc = ParsePayload(result);
        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("deleted").GetBoolean());
        Assert.Equal("My Warm Mix", data.GetProperty("deletedPresetName").GetString());

        IReadOnlyList<EqualizerPreset> remaining = await _equalizerService.GetPresetsAsync();
        Assert.DoesNotContain(remaining, p => p.IsCustom);
    }

    /// <summary>
    /// delete_equalizer_preset で組み込みプリセットを指定した場合は INVALID_PARAMETER、存在しないプリセットを指定した場合は NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task DeleteEqualizerPresetAsync_組み込み指定および未存在指定時_適切なエラーコードを返す()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);

        // Act
        CallToolResult builtInRes = await sut.DeleteEqualizerPresetAsync("Jazz");
        CallToolResult missingRes = await sut.DeleteEqualizerPresetAsync("DoesNotExist");
        CallToolResult emptyRes = await sut.DeleteEqualizerPresetAsync("  ");

        // Assert
        Assert.True(builtInRes.IsError);
        using (JsonDocument doc = ParsePayload(builtInRes))
        {
            Assert.Equal(McpErrorCodes.INVALID_PARAMETER, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        Assert.True(missingRes.IsError);
        using (JsonDocument doc = ParsePayload(missingRes))
        {
            Assert.Equal(McpErrorCodes.NOT_FOUND, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }

        Assert.True(emptyRes.IsError);
        using (JsonDocument doc = ParsePayload(emptyRes))
        {
            Assert.Equal(McpErrorCodes.INVALID_PARAMETER, doc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
    }

    /// <summary>
    /// save_equalizer_preset および delete_equalizer_preset 成功時に IPC プリセット同期通知が呼ばれることを検証します。
    /// </summary>
    [Fact]
    public async Task SaveAndDeleteEqualizerPresetAsync_成功時_IPCプリセット同期通知が呼び出される()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        gateway
            .Setup(g => g.NotifyEqualizerPresetsChangedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<bool>.Success(true));

        var dataDirMock = new Mock<IDataDirectoryProvider>();
        dataDirMock.SetupGet(d => d.IsCustomDirectory).Returns(false);

        var sut = new EqualizerTools(
            _equalizerService,
            gateway.Object,
            NullLogger<EqualizerTools>.Instance,
            dataDirMock.Object);

        float[] gains = [1f, 2f, 0f, -1f, 0f, 1f, 2f, 1f, 0f, -1f];

        // Act
        CallToolResult saveRes = await sut.SaveEqualizerPresetAsync("Sync Custom EQ", gains);
        CallToolResult deleteRes = await sut.DeleteEqualizerPresetAsync("Sync Custom EQ");

        // Assert
        Assert.False(saveRes.IsError ?? false);
        Assert.False(deleteRes.IsError ?? false);
        gateway.Verify(g => g.NotifyEqualizerPresetsChangedAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    /// <summary>
    /// WPF 本体未起動・IPC 例外発生時でもカスタムプリセットの保存・削除および成功応答に影響しないことを検証します。
    /// </summary>
    [Fact]
    public async Task SaveAndDeleteEqualizerPresetAsync_WPF未起動またはIPC例外時_永続化と成功応答に影響しない()
    {
        // Arrange
        var notRunningGateway = new Mock<IPlaybackControlGateway>();
        notRunningGateway
            .Setup(g => g.NotifyEqualizerPresetsChangedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlaybackControlResult<bool>.Failure(McpErrorCodes.WPF_APP_NOT_RUNNING, "WPF not running"));

        var throwingGateway = new Mock<IPlaybackControlGateway>();
        throwingGateway
            .Setup(g => g.NotifyEqualizerPresetsChangedAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("pipe broken"));

        var sutNotRunning = new EqualizerTools(_equalizerService, notRunningGateway.Object, NullLogger<EqualizerTools>.Instance);
        var sutThrowing = new EqualizerTools(_equalizerService, throwingGateway.Object, NullLogger<EqualizerTools>.Instance);

        float[] gains = [0f, 1f, 2f, 1f, 0f, 0f, -1f, -1f, 0f, 1f];

        // Act
        CallToolResult saveRes = await sutNotRunning.SaveEqualizerPresetAsync("Offline EQ", gains);
        CallToolResult deleteRes = await sutThrowing.DeleteEqualizerPresetAsync("Offline EQ");

        // Assert
        Assert.False(saveRes.IsError ?? false);
        Assert.False(deleteRes.IsError ?? false);
        notRunningGateway.Verify(g => g.NotifyEqualizerPresetsChangedAsync(It.IsAny<CancellationToken>()), Times.Once);
        throwingGateway.Verify(g => g.NotifyEqualizerPresetsChangedAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// カスタム --data-dir 使用時は WPF 本体への IPC プリセット同期通知をスキップすることを検証します。
    /// </summary>
    [Fact]
    public async Task SaveAndDeleteEqualizerPresetAsync_カスタムデータディレクトリ時_IPC同期通知をスキップする()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var customDirMock = new Mock<IDataDirectoryProvider>();
        customDirMock.SetupGet(d => d.IsCustomDirectory).Returns(true);

        var sut = new EqualizerTools(
            _equalizerService,
            gateway.Object,
            NullLogger<EqualizerTools>.Instance,
            customDirMock.Object);

        float[] gains = [1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f];

        // Act
        CallToolResult saveRes = await sut.SaveEqualizerPresetAsync("Custom Dir EQ", gains);
        CallToolResult deleteRes = await sut.DeleteEqualizerPresetAsync("Custom Dir EQ");

        // Assert
        Assert.False(saveRes.IsError ?? false);
        Assert.False(deleteRes.IsError ?? false);
        gateway.Verify(g => g.NotifyEqualizerPresetsChangedAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// save_equalizer_preset で任意 preampDb を指定して保存・一覧取得でき、範囲外値は INVALID_PARAMETER になることを検証します（#1279）。
    /// </summary>
    [Fact]
    public async Task SaveEqualizerPresetAsync_PreampDb指定と範囲外検証_正常保存と一覧返却およびエラー判定が行われること()
    {
        // Arrange
        var gateway = new Mock<IPlaybackControlGateway>();
        var sut = new EqualizerTools(_equalizerService, gateway.Object, NullLogger<EqualizerTools>.Instance);
        float[] gains = [2f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 2f];

        // Act 1: 正常な preampDb 指定で保存
        CallToolResult saveRes = await sut.SaveEqualizerPresetAsync("Mcp Preamp Preset", gains, preampDb: -3.5f);

        // Assert 1
        Assert.False(saveRes.IsError ?? false);
        using (JsonDocument doc = ParsePayload(saveRes))
        {
            JsonElement presetEl = doc.RootElement.GetProperty("data").GetProperty("preset");
            Assert.Equal("Mcp Preamp Preset", presetEl.GetProperty("name").GetString());
            Assert.Equal(-3.5f, presetEl.GetProperty("preampDb").GetSingle(), 3);
        }

        // Act 2: list_equalizer_presets 応答にも preampDb が含まれること
        CallToolResult listRes = await sut.ListEqualizerPresetsAsync();
        Assert.False(listRes.IsError ?? false);
        using (JsonDocument listDoc = ParsePayload(listRes))
        {
            JsonElement matched = listDoc.RootElement
                .GetProperty("data")
                .GetProperty("presets")
                .EnumerateArray()
                .Single(e => string.Equals(e.GetProperty("name").GetString(), "Mcp Preamp Preset", StringComparison.Ordinal));
            Assert.Equal(-3.5f, matched.GetProperty("preampDb").GetSingle(), 3);
        }

        // Act 3: 範囲外 preampDb（+15.0 dB / NaN）は INVALID_PARAMETER エラー
        CallToolResult outOfRangeRes = await sut.SaveEqualizerPresetAsync("Invalid Preamp", gains, preampDb: 15.0f);
        CallToolResult nanRes = await sut.SaveEqualizerPresetAsync("NaN Preamp", gains, preampDb: float.NaN);
        Assert.True(outOfRangeRes.IsError);
        Assert.True(nanRes.IsError);
        using (JsonDocument errDoc = ParsePayload(outOfRangeRes))
        {
            Assert.Equal(McpErrorCodes.INVALID_PARAMETER, errDoc.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
    }

    private static EqualizerStateResponse CreateSampleState(
        string presetName,
        bool isCustom,
        bool isEnabled,
        float preampDb,
        bool isLimiterEnabled)
    {
        List<EqualizerBandDto> bands = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES
            .Select((freq, index) => new EqualizerBandDto(index, freq, 0.0f))
            .ToList();

        return new EqualizerStateResponse(
            PresetName: presetName,
            IsCustom: isCustom,
            IsEnabled: isEnabled,
            PreampDb: preampDb,
            IsLimiterEnabled: isLimiterEnabled,
            Bands: bands);
    }

    private static JsonDocument ParsePayload(CallToolResult result)
    {
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        return JsonDocument.Parse(textBlock.Text);
    }
}
