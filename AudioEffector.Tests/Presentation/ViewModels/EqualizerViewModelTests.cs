using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Ipc;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="EqualizerViewModel"/> のバンド初期化、プリセット適用、音量変更、リセットコマンドの検証を行うテストクラス。
/// </summary>
public sealed class EqualizerViewModelTests
{
    private readonly Mock<IAudioEngine> _audioEngineMock = new();
    private readonly Mock<ISettingsRepository> _settingsRepoMock = new();
    private AppSettings _persistedSettings = AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f));
    private readonly Mock<ISettingsService> _settingsServiceMock = new();
    private readonly Mock<IAudioService> _legacyAudioServiceMock = new();
    private readonly InMemoryEventBus _eventBus = new();

    private readonly EqualizerApplicationService _equalizerAppService;
    private readonly AudioApplicationService _audioAppService;

    public EqualizerViewModelTests()
    {
        _settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => _persistedSettings = update(_persistedSettings))
            .Returns(Task.CompletedTask);
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _persistedSettings);
        _settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        _audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _audioEngineMock.Setup(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _equalizerAppService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            _settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);

        var trackRepoMock = new Mock<ITrackRepository>();
        _audioAppService = new AudioApplicationService(
            _audioEngineMock.Object,
            trackRepoMock.Object,
            _eventBus,
            playbackOrderStrategy: null,
            legacyAudioService: _legacyAudioServiceMock.Object);
    }

    /// <summary>
    /// コンストラクタ呼び出し時、規定の10バンドが適切な周波数で初期化されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void コンストラクタ_初期化時_10バンドが規定周波数で生成される()
    {
        // Arrange & Act
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        // Assert
        Assert.Equal(10, sut.Bands.Count);
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(i, sut.Bands[i].Index);
            Assert.Equal(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[i], sut.Bands[i].Frequency);
            Assert.Equal(0.0f, sut.Bands[i].Gain);
        }
    }

    /// <summary>
    /// SelectedPresetが設定された際、プリセットのバンドゲインが適用され設定が保存されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SelectedPreset_設定時_プリセットが適用され設定が保存される()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        var preset = EqualizerPreset.CreateFlat("Bass Boost");
        preset.UpdateBandGain(0, Gain.FromDecibels(6.0f));
        preset.UpdateBandGain(1, Gain.FromDecibels(4.0f));

        // Act
        sut.SelectedPreset = preset;
        await Task.Delay(50);

        // Assert
        Assert.Same(preset, sut.SelectedPreset);
        Assert.False(sut.IsCustom);
        Assert.True(_persistedSettings.Equalizer.LastUsedEffectPreset == "Bass Boost");
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce());
    }

    /// <summary>
    /// Volume変更時、オーディオサービスへの音量反映と設定の保存が行われることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void Volume_変更時_AudioServiceへの反映と設定保存が行われる()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        // Act
        sut.Volume = 0.8;       

        // Assert
        Assert.Equal(0.8, sut.Volume, 2);
        Assert.True(Math.Abs(_persistedSettings.Playback.Volume.Value - 0.8f) < 0.01f);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce());
    }

    /// <summary>
    /// STAスレッドでApplicationが初期化・シャットダウンされた後でも、Volume変更時に正常に音量反映と設定保存が行われることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact(Timeout = 5000)]
    public async Task Volume_STAスレッド終了後のシャットダウン済みDispatcher環境下_デッドロックせず音量反映と設定保存が行われる()
    {
        // Arrange
        WpfStaTestHelper.RunInStaThread(() => { });

        // Act & Assert
        await Task.Run(Volume_変更時_AudioServiceへの反映と設定保存が行われる);
    }

    /// <summary>
    /// バイパス切替時にバンドゲインを保持したまま IsEqualizerEnabled が反転し、設定へ永続化されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ToggleBypassCommand_実行時_バンド値を保持したままバイパス状態が切り替わり設定保存される()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        sut.Bands[0].Gain = 5.0f;

        // Act
        sut.ToggleBypassCommand.Execute(null);

        // Assert
        Assert.False(sut.IsEqualizerEnabled);
        Assert.Equal("BYPASS", sut.BypassStatusText);
        Assert.Equal(5.0f, sut.Bands[0].Gain, 3);
        Assert.False(_persistedSettings.Equalizer.IsEqualizerEnabled);
    }

    /// <summary>
    /// A/B 比較スロット切替および A→B / B→A コピーにより独立したゲイン設定の切替と複製ができることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task AB比較スロット_切替とコピー実行時_各スロットのゲインが保持および複製される()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        sut.Bands[0].Gain = 6.0f;
        sut.Bands[5].Gain = 3.0f;

        // Act: A -> B 切替して B を別値へ変更後、A へ戻す
        await sut.SelectSlotAsync("B");
        Assert.Equal("B", sut.ActiveSlot);
        Assert.True(sut.IsSlotBActive);
        Assert.Equal(0.0f, sut.Bands[0].Gain, 3);

        sut.Bands[0].Gain = -4.0f;
        await sut.SelectSlotAsync("A");

        // Assert: A の値が復元されていること
        Assert.Equal("A", sut.ActiveSlot);
        Assert.True(sut.IsSlotAActive);
        Assert.Equal(6.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(3.0f, sut.Bands[5].Gain, 3);

        // Act: A→B コピーして B へ切替
        await sut.CopySlotAsync("AtoB");
        await sut.SelectSlotAsync("B");

        // Assert: B に A の値がコピーされていること
        Assert.Equal(6.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(3.0f, sut.Bands[5].Gain, 3);
    }

    /// <summary>
    /// Auto Gain ON / OFF いずれの環境でも、A/B 比較スロット切替時に各スロットの PREAMP 値が独立して保持・復元され、
    /// Auto Gain による上書きを受けずに DSP パイプラインへ反映されること、および A→B / B→A コピー時に PREAMP も複製されることを検証します（#1255）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AB比較スロット_PREAMP個別設定と交互切替およびコピー時_スロットごとのPREAMPが独立保持複製されDSPへ反映されること(bool enableAutoGain)
    {
        // Arrange
        var appliedPreampHistory = new List<float>();
        _audioEngineMock.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Callback<float, CancellationToken>((db, _) => appliedPreampHistory.Add(db))
            .Returns(Task.CompletedTask);

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;
        sut.IsAutoGainEnabled = enableAutoGain;

        // Act 1: スロット A にバンドと PREAMP -2.0 dB を設定 → A→B コピー → B へ切替
        sut.Bands[0].Gain = 4.0f;
        sut.PreampDb = -2.0f;
        Assert.Equal(-2.0f, sut.SlotAPreampDb, 3);

        await sut.CopySlotAsync("AtoB");
        Assert.Equal(-2.0f, sut.SlotBPreampDb, 3);

        await sut.SelectSlotAsync("B");
        Assert.Equal("B", sut.ActiveSlot);
        Assert.Equal(4.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(-2.0f, sut.PreampDb, 3);

        // Act 2: スロット B のバンド・PREAMP を別値（-1.0 dB / +1.5 dB）へ変更後、A ⇄ B を交互切替
        sut.Bands[0].Gain = 1.0f;
        sut.PreampDb = -1.0f;
        Assert.Equal(-1.0f, sut.SlotBPreampDb, 3);
        Assert.Equal(-2.0f, sut.SlotAPreampDb, 3);

        appliedPreampHistory.Clear();
        await sut.SelectSlotAsync("A");

        // Assert 1: A 復帰時に Auto Gain による上書きなく -2.0 dB とバンド値が復元され、DSP へ即時反映されること
        Assert.Equal("A", sut.ActiveSlot);
        Assert.Equal(4.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(-2.0f, sut.PreampDb, 3);
        Assert.Equal("-2.0 dB", sut.PreampDbText);
        Assert.Equal(-2.0f, _persistedSettings.Equalizer.PreampGain.Value, 3);
        Assert.Contains(appliedPreampHistory, v => Math.Abs(v - (-2.0f)) < 0.001f);

        // Act 3: 再度 B へ切替 → B の -1.0 dB が復元され、B の PREAMP を +1.5 dB に変更して B→A コピー（非アクティブ側コピー）
        appliedPreampHistory.Clear();
        await sut.SelectSlotAsync("B");
        Assert.Equal(1.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(-1.0f, sut.PreampDb, 3);
        Assert.Contains(appliedPreampHistory, v => Math.Abs(v - (-1.0f)) < 0.001f);

        sut.PreampDb = 1.5f;
        await sut.CopySlotAsync("BtoA");
        Assert.Equal(1.5f, sut.SlotAPreampDb, 3);

        await sut.SelectSlotAsync("A");
        Assert.Equal(1.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(1.5f, sut.PreampDb, 3);

        // Act 4: スロット A アクティブ状態で B を別値へ戻したのち、A アクティブ中に B→A（アクティブ側への直接コピー）
        await sut.SelectSlotAsync("B");
        sut.Bands[2].Gain = -3.0f;
        sut.PreampDb = -4.5f;
        await sut.SelectSlotAsync("A");
        Assert.Equal(1.5f, sut.PreampDb, 3);

        appliedPreampHistory.Clear();
        await sut.CopySlotAsync("BtoA");

        // Assert 2: アクティブ側スロット A へ B のバンドおよび PREAMP -4.5 dB が即時反映されること
        Assert.Equal(-3.0f, sut.Bands[2].Gain, 3);
        Assert.Equal(-4.5f, sut.PreampDb, 3);
        Assert.Equal(-4.5f, sut.SlotAPreampDb, 3);
        Assert.Contains(appliedPreampHistory, v => Math.Abs(v - (-4.5f)) < 0.001f);
    }

    /// <summary>
    /// UpdateSettingsAsync が非同期ディスク I/O で遅延している最中に A ⇄ B を連続切替（B → A）しても、
    /// スロット A / B の 10 バンドゲイン・PREAMP が相互上書きで破損せず、最終選択スロット A の状態が UI・DSP・設定で一貫することを検証します（#1255）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task AB比較スロット_非同期永続化遅延中の連続切替時_スロット状態とDSPおよび永続化設定が破損せず最新スロットへ収束すること()
    {
        // Arrange
        var delayedUpdateGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool delayNextSettingsUpdate = false;
        var appliedPreampHistory = new List<float>();

        _audioEngineMock.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Callback<float, CancellationToken>((db, _) => appliedPreampHistory.Add(db))
            .Returns(Task.CompletedTask);

        _settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<AppSettings, AppSettings>, CancellationToken>(async (update, _) =>
            {
                if (delayNextSettingsUpdate)
                {
                    delayNextSettingsUpdate = false;
                    await delayedUpdateGate.Task;
                }

                _persistedSettings = update(_persistedSettings);
            });

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;

        // スロット A と B に独立した値を準備（アクティブ: A）
        sut.Bands[0].Gain = 4.0f;
        sut.PreampDb = -2.0f;
        await sut.SelectSlotAsync("B");
        sut.Bands[0].Gain = 1.0f;
        sut.PreampDb = -1.0f;
        await sut.SelectSlotAsync("A");
        Assert.Equal(-2.0f, sut.SlotAPreampDb, 3);
        Assert.Equal(-1.0f, sut.SlotBPreampDb, 3);

        // Act: SelectSlotAsync("B") の UpdateSettingsAsync を遅延させた状態で、完了前に SelectSlotAsync("A") を連続実行
        appliedPreampHistory.Clear();
        delayNextSettingsUpdate = true;
        Task switchToBTask = sut.SelectSlotAsync("B");

        // B 切替の UI 状態は await 前に同期確定していること
        Assert.Equal("B", sut.ActiveSlot);
        Assert.Equal(1.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(-1.0f, sut.PreampDb, 3);

        // B の永続化完了前に素早く A へ戻す
        Task switchBackToATask = sut.SelectSlotAsync("A");
        await switchBackToATask;

        // 遅延していた B の永続化を解放して完了を待つ
        delayedUpdateGate.TrySetResult(true);
        await switchToBTask;

        // Assert: スロット A / B ともに破損せず、UI・DSP 最終値・永続化設定がすべて最新スロット A（+4.0 dB / -2.0 dB）へ収束していること
        Assert.Equal("A", sut.ActiveSlot);
        Assert.Equal(4.0f, sut.Bands[0].Gain, 3);
        Assert.Equal(-2.0f, sut.PreampDb, 3);
        Assert.Equal(4.0f, sut.SlotAGains[0], 3);
        Assert.Equal(-2.0f, sut.SlotAPreampDb, 3);
        Assert.Equal(1.0f, sut.SlotBGains[0], 3);
        Assert.Equal(-1.0f, sut.SlotBPreampDb, 3);
        Assert.Equal(-2.0f, _persistedSettings.Equalizer.PreampGain.Value, 3);
        Assert.NotEmpty(appliedPreampHistory);
        Assert.Equal(-2.0f, appliedPreampHistory[^1], 3);
    }

    /// <summary>
    /// 方向省略時の CopySlotAsync、組み込みプリセット選択後のスロット往復による HasUnsavedChanges / IsCustom 復帰、
    /// およびプリセット切替・AutoEQ 取込・外部 EqualizerParametersChangedEvent 受信時にアクティブスロットのみ PREAMP が同期され非アクティブ側が維持されることを検証します（#1255）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task AB比較スロット_方向省略コピーやプリセット切替および外部パラメータ同期時_未保存状態と非アクティブスロットPREAMPが一貫維持されること()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string key, string value, CancellationToken _) => storedValues[key] = value)
            .Returns(Task.CompletedTask);
        settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? current);
                string? next = updater(current);
                if (string.Equals(current, next, StringComparison.Ordinal))
                {
                    return false;
                }

                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return true;
            });
        var eqService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);

        using var sut = new EqualizerViewModel(
            eqService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;
        sut.IsAutoGainEnabled = false;

        // Act 1: 組み込み Rock をスロット A で適用 -> B へ切替（別値） -> A へ復帰すると未保存状態が false へ復帰すること
        EqualizerPreset rockPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
        sut.SelectedPreset = rockPreset;
        await Task.Delay(30);
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);

        await sut.SelectSlotAsync("B");
        sut.Bands[0].Gain = -5.0f;
        sut.PreampDb = -3.0f;
        Assert.True(sut.HasUnsavedChanges);
        Assert.True(sut.IsCustom);
        Assert.Equal(-3.0f, sut.SlotBPreampDb, 3);

        await sut.SelectSlotAsync("A");
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);
        Assert.Equal("Rock", sut.DisplayPresetName);
        Assert.Equal(-3.0f, sut.SlotBPreampDb, 3);

        // Act 2: 方向省略 CopySlotAsync()（A アクティブ中なので A→B）で PREAMP もコピーされること
        sut.PreampDb = 2.0f;
        await sut.CopySlotAsync();
        Assert.Equal(2.0f, sut.SlotBPreampDb, 3);

        // Act 3: スロット B の PREAMP を -5.5 dB に設定後、A に戻って AutoEQ 取込および外部 EqualizerParametersChangedEvent 受信
        await sut.SelectSlotAsync("B");
        sut.PreampDb = -5.5f;
        await sut.SelectSlotAsync("A");

        string autoEqText = """
            Preamp: -1.5 dB
            Filter 1: ON PK Fc 100 Hz Gain 2.0 dB Q 1.41
            """;
        Result<AutoEqParseResult> importResult = await sut.ImportAutoEqProfileTextAsync(autoEqText, "SlotSyncAutoEq");
        Assert.True(importResult.IsSuccess);
        Assert.Equal(-1.5f, sut.SlotAPreampDb, 3);
        Assert.Equal(-5.5f, sut.SlotBPreampDb, 3);

        await sut.HandleAsync(new EqualizerParametersChangedEvent(
            IsEnabled: true,
            PreampDb: -4.0f,
            IsLimiterEnabled: true));
        Assert.Equal(-4.0f, sut.SlotAPreampDb, 3);
        Assert.Equal(-5.5f, sut.SlotBPreampDb, 3);
    }

    /// <summary>
    /// カスタムプリセットを作成・選択・削除した直後に SelectedPreset が null にならず
    /// Presets コレクション内の組み込み Flat インスタンスが選択され、組み込み削除ガードが有効に働くことを検証します（#1256）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task カスタムプリセット作成選択削除直後_SelectedPresetがnullにならずPresets内Flatインスタンスへ遷移し削除ガードが維持されること()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string key, string value, CancellationToken _) => storedValues[key] = value)
            .Returns(Task.CompletedTask);
        settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? current);
                string? next = updater(current);
                if (string.Equals(current, next, StringComparison.Ordinal))
                {
                    return false;
                }

                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return true;
            });
        var eqService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);
        var dialogService = new FakeDialogService { ConfirmationResult = true };

        using var sut = new EqualizerViewModel(
            eqService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        await sut.InitializationTask;

        // Act 1: 新規作成・選択
        sut.Bands[0].Gain = 4.0f;
        sut.Bands[3].Gain = -2.0f;
        await sut.SaveAsNewPresetAsync("ST_EQ_002_Custom");
        await Task.Delay(30);
        Assert.Equal("ST_EQ_002_Custom", sut.SelectedPreset?.Name);
        Assert.True(sut.CanDeleteSelectedPreset);
        Assert.True(sut.DeletePresetCommand.CanExecute(null));

        // 削除時の SelectedPreset 遷移履歴とコレクション順序を記録
        var selectionChanges = new List<EqualizerPreset?>();
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EqualizerViewModel.SelectedPreset))
            {
                selectionChanges.Add(sut.SelectedPreset);
            }
        };

        // Act 2: リネームして削除（ST-EQ-002 フルフロー）
        await sut.RenameSelectedPresetAsync("ST_EQ_002_Renamed");
        Assert.Equal("ST_EQ_002_Renamed", sut.SelectedPreset?.Name);

        selectionChanges.Clear();
        await sut.DeleteSelectedPresetAsync();

        // Assert: 一度も null を経由せず Presets 内 Flat インスタンスが選択され、組み込み削除ガードが効くこと
        EqualizerPreset flatInPresets = Assert.Single(sut.Presets, p => !p.IsCustom && p.Name == "Flat");
        Assert.DoesNotContain(sut.Presets, p => p.Name == "ST_EQ_002_Renamed");
        Assert.DoesNotContain(sut.Presets, p => p.Name == "ST_EQ_002_Custom");
        Assert.DoesNotContain(null, selectionChanges);
        Assert.Same(flatInPresets, sut.SelectedPreset);
        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.False(sut.CanDeleteSelectedPreset);
        Assert.False(sut.DeletePresetCommand.CanExecute(null));
        Assert.Equal("デフォルトプリセットは削除できません", sut.DeletePresetToolTip);
        Assert.All(sut.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
        Assert.Equal(0.0f, sut.PreampDb, 3);
    }

    /// <summary>
    /// Auto Gain 有効時にバンドゲインをブーストすると PreampDb が自動で減衰され、設定へ永続化されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AutoGain有効時_バンドブーストに連動してPreampDbが自動減衰され永続化される()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        // Act
        sut.Bands[2].Gain = 7.5f;

        // Assert
        Assert.True(sut.IsAutoGainEnabled);
        Assert.Equal(-7.5f, sut.PreampDb, 3);
        Assert.Equal(-7.5f, _persistedSettings.Equalizer.PreampGain.Value, 3);
    }

    /// <summary>
    /// 起動時に保存済みのバイパス・プリアンプ・Auto Gain・リミッター設定が復元され、ピーク更新でクリップ警告が反映されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void コンストラクタとピーク更新_保存済み設定が復元されクリップ閾値超過で警告が有効になる()
    {
        // Arrange
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default
            .WithPlayback(p => p.WithVolume(0.6f))
            .WithEqualizer(eq => eq
                .WithIsEqualizerEnabled(false)
                .WithPreampDb(-3.5f)
                .WithEnableAutoGain(false)
                .WithEnableLimiter(false)));
        _audioEngineMock.Setup(e => e.GetEqualizerPeakLevel()).Returns(1.02f);

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        // Act
        sut.RefreshOutputPeakLevel();

        // Assert
        Assert.False(sut.IsEqualizerEnabled);
        Assert.Equal(-3.5f, sut.PreampDb, 3);
        Assert.False(sut.IsAutoGainEnabled);
        Assert.False(sut.IsLimiterEnabled);
        Assert.Equal(1.0, sut.OutputPeakLevel, 3);
        Assert.True(sut.IsClipping);
    }

    /// <summary>
    /// Dispose 後に RefreshOutputPeakLevel を呼び出しても例外をスローせず、DSP ピーク取得を行わないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void RefreshOutputPeakLevel_Dispose後に呼び出した場合_安全に無視されること()
    {
        // Arrange
        _audioEngineMock.Setup(e => e.GetEqualizerPeakLevel()).Returns(0.99f);
        var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        sut.Dispose();

        // Act
        sut.RefreshOutputPeakLevel();

        // Assert
        Assert.Equal(0.0, sut.OutputPeakLevel, 3);
        Assert.False(sut.IsClipping);
        _audioEngineMock.Verify(e => e.GetEqualizerPeakLevel(), Times.Never);
    }

    /// <summary>
    /// 選択中スロットに対して SelectSlotCommand を再実行しても選択状態が維持され破綻しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SelectSlotCommand_選択中スロットを再実行した場合_選択状態が維持されること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        // Act
        await sut.SelectSlotAsync("A");
        await sut.SelectSlotAsync("B");
        await sut.SelectSlotAsync("B");

        // Assert
        Assert.Equal("B", sut.ActiveSlot);
        Assert.False(sut.IsSlotAActive);
        Assert.True(sut.IsSlotBActive);
    }

    /// <summary>
    /// タブ切替コマンドでスライダー／カーブタブが切り替わり設定へ永続化され、起動時に復元されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectTabCommand_タブ切替時_状態が切り替わり設定保存および復元が行われること()
    {
        // Arrange
        var persistedUiSettings = new UiSettings
        {
            EqualizerSelectedTab = "Curve",
            ShowEqualizerSpectrumOverlay = false
        };
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => persistedUiSettings);
        uiSettingsMock.Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(action => action(persistedUiSettings));

        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f)));

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            uiSettingsService: uiSettingsMock.Object);

        // Assert: 初期復元
        Assert.True(sut.IsCurveTabSelected);
        Assert.False(sut.IsSlidersTabSelected);
        Assert.False(sut.IsSpectrumOverlayEnabled);

        // Act: スライダータブへ切替・スペクトラム重ね合わせ有効化
        sut.SelectTabCommand.Execute("Sliders");
        sut.IsSpectrumOverlayEnabled = true;

        // Assert
        Assert.True(sut.IsSlidersTabSelected);
        Assert.False(sut.IsCurveTabSelected);
        Assert.Equal("Sliders", persistedUiSettings.EqualizerSelectedTab);
        Assert.True(persistedUiSettings.ShowEqualizerSpectrumOverlay);
    }

    /// <summary>
    /// BandViewModel の ResetGainCommand 実行時にゲインが 0dB にリセットされ GainText が更新されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void BandViewModel_ResetGainCommand実行時_ゲインが0dBへリセットされること()
    {
        // Arrange
        var sut = new BandViewModel { Index = 5, Frequency = 1000f, Gain = 4.5f };
        Assert.Equal("+4.5", sut.GainText);

        // Act
        sut.ResetGainCommand.Execute(null);

        // Assert
        Assert.Equal(0.0f, sut.Gain, 3);
        Assert.Equal("0.0", sut.GainText);
    }

    /// <summary>
    /// カーブタブ非表示またはスペクトラム重ね合わせ OFF 時はスペクトラム更新がスキップされ、表示＆ON 時のみ FFT 更新されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void RefreshSpectrumOverlay_カーブタブ表示状態とトグルに応じて更新またはスキップされること()
    {
        // Arrange
        int sampleRate = 44100;
        _legacyAudioServiceMock
            .Setup(s => s.TryGetLatestFftMagnitudes(It.IsAny<double[]>(), out sampleRate))
            .Callback((double[] dest, out int sr) =>
            {
                Array.Fill(dest, 0.25);
                sr = 44100;
            })
            .Returns(true);

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        sut.IsViewActive = true;

        // Act 1: スライダータブ表示中はスキップ
        sut.SelectedTab = "Sliders";
        bool updatedOnSliders = sut.RefreshSpectrumOverlay();

        // Act 2: カーブタブ＋オーバーレイ ON で更新
        sut.SelectedTab = "Curve";
        sut.IsSpectrumOverlayEnabled = true;
        bool updatedOnCurve = sut.RefreshSpectrumOverlay();

        // Act 3: オーバーレイ OFF でスキップ
        sut.IsSpectrumOverlayEnabled = false;
        bool updatedWhenOff = sut.RefreshSpectrumOverlay();

        // Assert
        Assert.False(updatedOnSliders);
        Assert.True(updatedOnCurve);
        Assert.False(updatedWhenOff);
    }

    /// <summary>
    /// IsViewActive が false の場合はスペクトラム更新がスキップされ、再生停止（FFT 取得不可）時はバーが 0 へ減衰収束することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void RefreshSpectrumOverlay_画面非アクティブ時はスキップされ再生停止時は0へ収束すること()
    {
        // Arrange
        bool isPlaying = true;
        int sampleRate = 44100;
        _legacyAudioServiceMock
            .Setup(s => s.TryGetLatestFftMagnitudes(It.IsAny<double[]>(), out sampleRate))
            .Returns((double[] dest, out int sr) =>
            {
                if (!isPlaying)
                {
                    sr = 0;
                    return false;
                }

                Array.Fill(dest, 0.3);
                sr = 44100;
                return true;
            });

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        sut.SelectedTab = "Curve";
        sut.IsSpectrumOverlayEnabled = true;

        // Act 1: 画面非アクティブ時はスキップ
        sut.IsViewActive = false;
        bool updatedWhileHidden = sut.RefreshSpectrumOverlay();

        // Act 2: アクティブ時に更新後、停止して減衰収束させる
        sut.IsViewActive = true;
        bool updatedWhilePlaying = sut.RefreshSpectrumOverlay();
        isPlaying = false;
        for (int i = 0; i < 40; i++)
        {
            sut.RefreshSpectrumOverlay();
        }

        bool updatedAfterSettled = sut.RefreshSpectrumOverlay();

        // Assert
        Assert.False(updatedWhileHidden);
        Assert.True(updatedWhilePlaying);
        Assert.False(updatedAfterSettled);
        Assert.All(sut.SpectrumBars, v => Assert.Equal(0.0, v, 5));
    }

    /// <summary>
    /// AutoEQ プロファイル取込時に Auto Gain が有効でもプロファイル記載の PreampDb が二重適用されず正確に反映されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ImportAutoEqProfileTextAsync_Preamp記載ありの場合_AutoGainに上書きされず反映されること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        const string autoEq = """
            Preamp: -4.2 dB
            Filter 1: ON PK Fc 1000 Hz Gain 6.0 dB Q 1.0
            """;

        // Act
        var result = await sut.ImportAutoEqProfileTextAsync(autoEq, "HD600");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(-4.2f, sut.PreampDb, 3);
        Assert.Equal(-4.2f, _persistedSettings.Equalizer.PreampGain.Value, 3);
        Assert.Equal("HD600", sut.SelectedPreset?.Name);
    }

    /// <summary>
    /// 自動切替トグルを ON にした際、設定が永続化され EqualizerAutoSwitchService のステータス表示が ViewModel へ反映されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task IsAutoSwitchEnabled_ON切替時_設定永続化とステータス表示更新が行われること()
    {
        // Arrange
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<AudioEffector.Domain.ValueObjects.TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AudioEffector.Domain.ValueObjects.TagName>());
        var monitorMock = new Mock<IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetDefaultOutputDevice()).Returns(new AudioOutputDeviceInfo("dev-hp", "Sony Headphones"));

        _persistedSettings = _persistedSettings.WithEqualizer(eq => eq.WithDevicePresetMappings(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Sony Headphones"] = "Jazz" }));
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _persistedSettings);

        using var autoSwitchService = new EqualizerAutoSwitchService(
            _equalizerAppService,
            _settingsServiceMock.Object,
            tagRepoMock.Object,
            monitorMock.Object);

        var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            autoSwitchService,
            smartTagsService);

        // Act
        sut.IsAutoSwitchEnabled = true;
        await autoSwitchService.EvaluateAndApplyAsync();

        // Assert
        Assert.True(_persistedSettings.Equalizer.EnableAutoSwitch);
        Assert.Equal("Sony Headphones", sut.AutoSwitchDeviceName);
        Assert.Equal("Jazz", sut.AutoSwitchAppliedPreset);
        Assert.Contains("出力機器", sut.AutoSwitchReasonText);
    }

    /// <summary>
    /// PlaybackIpcCommandHandler の set_equalizer_bands によりバンド・バイパス・プリアンプ・リミッターを変更した際、AutoGain 有効環境でも EqualizerViewModel の各表示プロパティがリアルタイム同期されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task HandleAsync_IPC経由のset_equalizer_bands実行時_バイパスとプリアンプとリミッターがViewModelへリアルタイム同期されること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        Assert.True(sut.IsAutoGainEnabled);

        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = new LibraryApplicationService(
            trackRepo.Object,
            new Mock<IFavoriteRepository>().Object,
            new Mock<IMetadataExtractor>().Object,
            _eventBus);

        var ipcHandler = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            _legacyAudioServiceMock.Object,
            ImmediateUiDispatcher.Instance,
            equalizerService: _equalizerAppService);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_EQUALIZER_BANDS,
            BandGains: [6.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f],
            IsEqualizerEnabled: false,
            PreampDb: -2.0f,
            IsLimiterEnabled: false);

        // Act
        AppIpcResponse response = await ipcHandler.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(6.0f, sut.Bands[0].Gain);
        Assert.False(sut.IsEqualizerEnabled);
        Assert.Equal("BYPASS", sut.BypassStatusText);
        Assert.Equal(-2.0f, sut.PreampDb);
        Assert.Equal("-2.0 dB", sut.PreampDbText);
        Assert.False(sut.IsLimiterEnabled);
        Assert.DoesNotContain(sut.Presets, p => string.Equals(p.Name, "Custom", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// ViewModel のバイパス・プリアンプ・リミッター setter 操作時に自己イベント抑止が機能し、二重適用や無限ループが発生しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void パラメータSetter_UI操作で変更時_二重適用や無限ループが発生しないこと()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);

        _audioEngineMock.Invocations.Clear();

        // Act
        sut.IsEqualizerEnabled = false;
        sut.PreampDb = -3.5f;
        sut.IsLimiterEnabled = false;

        // Assert
        _audioEngineMock.Verify(e => e.SetEqualizerEnabledAsync(false, It.IsAny<CancellationToken>()), Times.Once);
        _audioEngineMock.Verify(e => e.SetEqualizerPreampAsync(-3.5f, It.IsAny<CancellationToken>()), Times.Once);
        _audioEngineMock.Verify(e => e.SetEqualizerLimiterEnabledAsync(false, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// MCP 経由で新規保存したカスタムプリセットを apply_equalizer_preset で適用した際、EqualizerViewModel.Presets へ追加されて SelectedPreset が同期され、一時プリセット名（Custom / Slot A / Slot B）は混入しないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task HandleAsync_MCPで新規保存したカスタムプリセット適用時_PresetsとSelectedPresetが同期され一時名は混入しないこと()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorEqVmSync_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new DataDirectoryProvider(tempDir);
            var eqService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                _settingsRepoMock.Object,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                JsonFileLockHelper.Default);

            using var sut = new EqualizerViewModel(
                eqService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);

            // MCP 側で新規カスタムプリセットを presets.json へ保存
            float[] lateNightGains = [3.0f, 2.0f, 1.0f, 0.0f, 0.0f, -1.0f, -2.0f, -3.0f, -4.0f, -5.0f];
            await eqService.SaveCustomPresetAsync(EqualizerPreset.Create10Band("Late Night", lateNightGains, isCustom: true));

            var trackRepo = new Mock<ITrackRepository>();
            var libraryService = new LibraryApplicationService(
                trackRepo.Object,
                new Mock<IFavoriteRepository>().Object,
                new Mock<IMetadataExtractor>().Object,
                _eventBus);

            var ipcHandler = new PlaybackIpcCommandHandler(
                trackRepo.Object,
                libraryService,
                _legacyAudioServiceMock.Object,
                ImmediateUiDispatcher.Instance,
                equalizerService: eqService);

            // Act 1: apply_equalizer_preset で新規カスタムプリセットを適用
            AppIpcResponse applyResponse = await ipcHandler.HandleAsync(
                new AppIpcRequest(AppIpcServer.COMMAND_APPLY_EQUALIZER_PRESET, PresetName: "Late Night"));

            // Act 2: 一時名（Custom / Slot A / Slot B）のイベントが流れても Presets に混入しないことを確認
            await _eventBus.PublishAsync(new EqualizerPresetChangedEvent(EqualizerPreset.Create10Band("Custom", lateNightGains, isCustom: true)));
            await _eventBus.PublishAsync(new EqualizerPresetChangedEvent(EqualizerPreset.Create10Band("Slot A", lateNightGains, isCustom: true)));
            await _eventBus.PublishAsync(new EqualizerPresetChangedEvent(EqualizerPreset.Create10Band("Slot B", lateNightGains, isCustom: true)));

            // Assert
            Assert.True(applyResponse.Ok);
            Assert.Contains(sut.Presets, p => p.IsCustom && string.Equals(p.Name, "Late Night", StringComparison.Ordinal));
            Assert.NotNull(sut.SelectedPreset);
            Assert.Equal("Late Night", sut.SelectedPreset!.Name);
            Assert.DoesNotContain(sut.Presets, p => string.Equals(p.Name, "Custom", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sut.Presets, p => string.Equals(p.Name, "Slot A", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sut.Presets, p => string.Equals(p.Name, "Slot B", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch (IOException)
                {
                    // 一時ファイルハンドル解放遅延は無視する
                }
            }
        }
    }

    /// <summary>
    /// ToggleBypassCommand 実行および SelectedPreset 変更時に、ヘッダー状態チップ用プロパティ（HeaderStatusText / HeaderStatusToolTip）が
    /// PropertyChanged 通知付きで同期更新されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void HeaderStatusTextとHeaderStatusToolTip_バイパス切替およびプリセット変更時_表示テキストとプリセット名が連動すること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        var changedProperties = new List<string>();
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null)
            {
                changedProperties.Add(e.PropertyName);
            }
        };

        var rockPreset = EqualizerPreset.Create10Band("Rock", [4, 3, 2, 0, -1, 0, 2, 3, 4, 4]);

        // Act 1: プリセット選択
        sut.SelectedPreset = rockPreset;
        string onText = sut.HeaderStatusText;
        string onToolTip = sut.HeaderStatusToolTip;

        // Act 2: ToggleBypassCommand でバイパス（OFF）へ切替
        sut.ToggleBypassCommand.Execute(null);
        string offText = sut.HeaderStatusText;
        string offToolTip = sut.HeaderStatusToolTip;

        // Assert
        Assert.Equal("EQ ON", onText);
        Assert.Contains("Rock", onToolTip, StringComparison.Ordinal);
        Assert.Equal("EQ OFF", offText);
        Assert.Contains("Rock", offToolTip, StringComparison.Ordinal);
        Assert.False(sut.IsEqualizerEnabled);
        Assert.Contains(nameof(EqualizerViewModel.HeaderStatusText), changedProperties);
        Assert.Contains(nameof(EqualizerViewModel.HeaderStatusToolTip), changedProperties);
    }

    /// <summary>
    /// カスタムプリセット削除確認で「いいえ」を選択した場合、日本語の破壊的操作確認が表示されプリセットが削除されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteSelectedPresetAsync_確認ダイアログでいいえ選択時_カスタムプリセットが削除されないこと()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        var customPreset = EqualizerPreset.Create10Band("My Custom", [1, 0, 0, 0, 0, 0, 0, 0, 0, 1], isCustom: true);
        sut.Presets.Add(customPreset);
        sut.SelectedPreset = customPreset;

        // Act
        await sut.DeleteSelectedPresetAsync();

        // Assert
        Assert.Contains(customPreset, sut.Presets);
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("プリセットの削除", call.Title);
        Assert.Contains("My Custom", call.Message);
        Assert.True(call.IsDestructive);
        Assert.Equal(DialogIcon.Warning, call.Icon);
    }

    /// <summary>
    /// カスタムプリセット削除確認で「はい」を選択した場合、カスタムプリセットが削除されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteSelectedPresetAsync_確認ダイアログではい選択時_カスタムプリセットが削除されること()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string key, string value, CancellationToken _) => storedValues[key] = value)
            .Returns(Task.CompletedTask);
        settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? current);
                string? next = updater(current);
                if (string.Equals(current, next, StringComparison.Ordinal))
                {
                    return false;
                }

                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return true;
            });
        var equalizerAppService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);

        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new EqualizerViewModel(
            equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        var customPreset = EqualizerPreset.Create10Band("My Custom", [1, 0, 0, 0, 0, 0, 0, 0, 0, 1], isCustom: true);
        await equalizerAppService.SaveCustomPresetAsync(customPreset);
        sut.Presets.Add(customPreset);
        sut.SelectedPreset = customPreset;

        // Act
        await sut.DeleteSelectedPresetAsync();

        // Assert
        Assert.DoesNotContain(customPreset, sut.Presets);
        Assert.Single(dialogService.Calls);
    }

    /// <summary>
    /// EQ プリセットの保存・エクスポート・インポート・AutoEQ 取込・削除の各完了時に適切なトースト通知が発行されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task プリセット操作_保存エクスポートインポートAutoEQ削除時_各トースト通知が発行されること()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string key, string value, CancellationToken _) => storedValues[key] = value)
            .Returns(Task.CompletedTask);
        settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? current);
                string? next = updater(current);
                if (string.Equals(current, next, StringComparison.Ordinal))
                {
                    return false;
                }

                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return true;
            });

        var equalizerAppService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var toastService = new FakeToastService();

        using var sut = new EqualizerViewModel(
            equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService,
            toastService: toastService);

        string tempFile = Path.Combine(Path.GetTempPath(), $"eq_toast_test_{Guid.NewGuid():N}.json");
        try
        {
            // Act 1: 新規保存
            sut.SaveAsNewPresetCommand.Execute("My Toast EQ");
            await Task.Delay(50);

            // Act 2: エクスポート
            Result exportRes = await sut.ExportCurrentPresetToFileAsync(tempFile);

            // Act 3: インポート
            Result<int> importRes = await sut.ImportPresetsFromFileAsync(tempFile);

            // Act 4: AutoEQ 取込
            const string autoEqText = """
                Preamp: -2.0 dB
                GraphicEQ: 31 1.0; 62 0.5; 125 0.0; 250 0.0; 500 0.0; 1000 0.0; 2000 0.5; 4000 1.0; 8000 1.5; 16000 1.0
                """;
            Result<AutoEqParseResult> autoEqRes = await sut.ImportAutoEqProfileTextAsync(autoEqText, "ToastAutoEQ");

            // Act 5: 削除
            await sut.DeleteSelectedPresetAsync();

            // Assert
            Assert.True(exportRes.IsSuccess);
            Assert.True(importRes.IsSuccess);
            Assert.True(autoEqRes.IsSuccess);
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("保存しました"));
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("エクスポートしました"));
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("インポートしました"));
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("ToastAutoEQ"));
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Info && c.Message.Contains("削除しました"));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// デフォルトプリセット選択時は DeletePresetCommand.CanExecute が false かつ説明ツールチップが表示され、
    /// カスタムプリセット選択時は true に切り替わることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeletePresetCommand_デフォルトとカスタムプリセット切替時_CanExecuteとツールチップが正しく切り替わること()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        var defaultPreset = EqualizerPreset.CreateFlat();
        var customPreset = EqualizerPreset.Create10Band("User EQ", [1, 0, 0, 0, 0, 0, 0, 0, 0, 1], isCustom: true);
        sut.Presets.Add(defaultPreset);
        sut.Presets.Add(customPreset);

        int canExecuteChangedCount = 0;
        sut.DeletePresetCommand.CanExecuteChanged += (_, _) => canExecuteChangedCount++;

        // Act 1: デフォルトプリセットを選択
        sut.SelectedPreset = defaultPreset;

        // Assert 1: 削除不可・理由ツールチップ表示・直接呼び出しでも確認ダイアログなし
        Assert.False(sut.CanDeleteSelectedPreset);
        Assert.False(sut.DeletePresetCommand.CanExecute(null));
        Assert.Equal("デフォルトプリセットは削除できません", sut.DeletePresetToolTip);
        await sut.DeleteSelectedPresetAsync();
        Assert.Empty(dialogService.Calls);

        // Act 2: カスタムプリセットを選択
        sut.SelectedPreset = customPreset;

        // Assert 2: 削除可能・CanExecuteChanged 発火
        Assert.True(sut.CanDeleteSelectedPreset);
        Assert.True(sut.DeletePresetCommand.CanExecute(null));
        Assert.Contains("削除", sut.DeletePresetToolTip);
        Assert.True(canExecuteChangedCount >= 1);
    }

    /// <summary>
    /// SaveAsNewPresetCommand（NEW SAVE）を名前未指定で実行した際に IDialogService.ShowInput が日本語タイトル・プロンプトで呼び出され、
    /// 組み込みプリセット名および既存カスタムプリセット名との衝突拒否・キャンセル時未保存・新規追加が機能することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveAsNewPresetCommand_名前未指定実行時_IDialogServiceのShowInput経由で検証と新規保存が行われること()
    {
        // Arrange
        var dialogService = new FakeDialogService { InputResult = null };
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        var builtInPreset = EqualizerPreset.CreateFlat();
        var customPreset = EqualizerPreset.Create10Band("My Custom EQ", [1, 0, 0, 0, 0, 0, 0, 0, 0, 1], isCustom: true);
        sut.Presets.Add(builtInPreset);
        sut.Presets.Add(customPreset);

        // Act 1: キャンセル時は保存されない
        sut.SaveAsNewPresetCommand.Execute(null);
        await Task.Delay(50);

        // Act 2: 確定時は新規保存される
        dialogService.InputResult = "Night Acoustic";
        sut.SaveAsNewPresetCommand.Execute(null);
        await Task.Delay(50);

        // Assert
        Assert.Equal(2, dialogService.InputCalls.Count);
        var call = dialogService.InputCalls[1];
        Assert.Equal("新規プリセットの保存", call.Title);
        Assert.Equal("プリセット名を入力してください:", call.Message);
        Assert.NotNull(call.Validator);
        Assert.NotNull(call.Validator!("   "));
        Assert.NotNull(call.Validator!(new string('a', EqualizerViewModel.PresetNameMaxLength + 1)));
        Assert.NotNull(call.Validator!(builtInPreset.Name.ToLowerInvariant()));
        Assert.NotNull(call.Validator!(customPreset.Name));
        Assert.Null(call.Validator!("Brand New EQ"));
        Assert.Contains(sut.Presets, p => p.IsCustom && p.Name == "Night Acoustic");
        Assert.Equal("Night Acoustic", sut.SelectedPreset?.Name);
    }

    /// <summary>
    /// SavePresetCommand（SAVE）が組み込みプリセット選択時は無効化され、
    /// カスタムプリセット選択時は現在の 10 バンドゲインを即時上書き保存・永続化することを検証します（CN-EQ-009, CN-EQ-INV-001）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task SavePresetCommand_組み込み選択時は無効でカスタム選択時は現在のゲインを上書き保存できること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqOverwrite_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);
            using var toastService = new FakeToastService();

            var customPreset = EqualizerPreset.Create10Band("Studio Warm", [1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f], isCustom: true);
            await equalizerService.SaveCustomPresetAsync(customPreset);

            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object,
                toastService: toastService);
            await sut.InitializationTask;

            // Act 1: 組み込みプリセット選択時は SAVE 無効
            sut.SelectedPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Flat");
            Assert.False(sut.CanOverwriteSelectedPreset);
            Assert.False(sut.SavePresetCommand.CanExecute(null));
            Assert.Contains("上書きできません", sut.SavePresetToolTip);

            // Act 2: カスタムプリセット選択 → ゲイン変更 → SAVE 上書き保存
            sut.SelectedPreset = sut.Presets.First(p => p.IsCustom && p.Name == "Studio Warm");
            Assert.True(sut.CanOverwriteSelectedPreset);
            Assert.True(sut.SavePresetCommand.CanExecute(null));

            sut.Bands[0].Gain = 6.5f;
            sut.Bands[9].Gain = -4.0f;
            await sut.OverwriteSelectedPresetAsync();

            // Assert: 永続化され ID と名称が維持されていること
            IReadOnlyList<EqualizerPreset> reloaded = await equalizerService.GetPresetsAsync();
            EqualizerPreset saved = Assert.Single(reloaded, p => p.IsCustom && p.Name == "Studio Warm");
            Assert.Equal(customPreset.Id, saved.Id);
            Assert.Equal(6.5f, saved.Bands[0].Gain.Value, 3);
            Assert.Equal(-4.0f, saved.Bands[9].Gain.Value, 3);
            Assert.Equal("Studio Warm", sut.SelectedPreset?.Name);
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("上書き保存しました"));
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
    /// RenamePresetCommand（RENAME）が組み込みプリセット選択時は無効化され、
    /// カスタムプリセット選択時は名称入力ダイアログ経由で名称変更・一覧更新・選択状態維持・自動切替ルール参照名追従が行われることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RenamePresetCommand_組み込み選択時は無効でカスタム選択時は名称変更と自動切替ルール追従が行われること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqVmRename_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            _persistedSettings = _persistedSettings.WithEqualizer(eq => eq
                .WithLastUsedEffectPreset("Old Custom")
                .WithTagPresetMappings(new Dictionary<string, string> { ["focus"] = "Old Custom" }));

            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);
            var dialogService = new FakeDialogService { InputResult = "Renamed Custom" };
            using var toastService = new FakeToastService();

            var custom1 = EqualizerPreset.Create10Band("Old Custom", [2f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 2f], isCustom: true);
            var custom2 = EqualizerPreset.Create10Band("Other Custom", [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f], isCustom: true);
            await equalizerService.SaveCustomPresetAsync(custom1);
            await equalizerService.SaveCustomPresetAsync(custom2);

            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object,
                dialogService: dialogService,
                toastService: toastService);
            await sut.InitializationTask;

            // Act 1: 組み込みプリセット選択時は RENAME 無効
            sut.SelectedPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
            Assert.False(sut.CanRenameSelectedPreset);
            Assert.False(sut.RenamePresetCommand.CanExecute(null));
            await sut.RenameSelectedPresetAsync();
            Assert.Empty(dialogService.InputCalls);

            // Act 2: カスタムプリセット選択 → RENAME 実行
            sut.SelectedPreset = sut.Presets.First(p => p.IsCustom && p.Name == "Old Custom");
            Assert.True(sut.CanRenameSelectedPreset);
            Assert.True(sut.RenamePresetCommand.CanExecute(null));
            await sut.RenameSelectedPresetAsync();

            // Assert: ダイアログ検証・一覧更新・選択維持・参照名追従
            var inputCall = Assert.Single(dialogService.InputCalls);
            Assert.Equal("プリセット名の変更", inputCall.Title);
            Assert.NotNull(inputCall.Validator);
            Assert.NotNull(inputCall.Validator!("   "));
            Assert.NotNull(inputCall.Validator!("Rock"));
            Assert.NotNull(inputCall.Validator!("Other Custom"));
            Assert.Null(inputCall.Validator!("Old Custom")); // 自身の名称は許可
            Assert.Null(inputCall.Validator!("Renamed Custom"));

            Assert.DoesNotContain(sut.Presets, p => p.Name == "Old Custom");
            Assert.Contains(sut.Presets, p => p.IsCustom && p.Name == "Renamed Custom");
            Assert.Equal("Renamed Custom", sut.SelectedPreset?.Name);
            Assert.Equal(custom1.Id, sut.SelectedPreset?.Id);
            Assert.Equal("Renamed Custom", _persistedSettings.Equalizer.LastUsedEffectPreset);
            Assert.Equal("Renamed Custom", _persistedSettings.Equalizer.TagPresetMappings["focus"]);
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("Renamed Custom"));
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
    /// 組み込み 9 プリセットすべてについて、SAVE（上書き）・RENAME（名称変更）・DELETE（削除）のコマンドがいずれも無効化され、
    /// 直接メソッド呼び出しでも抑止されることを検証します（CN-EQ-INV-001）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task 組み込み9プリセット_全種でSAVEとRENAMEとDELETEが無効化され操作が抑止されること()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true, InputResult = "ShouldNotRun" };
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        await sut.InitializationTask;

        List<EqualizerPreset> builtIns = sut.Presets.Where(p => !p.IsCustom).ToList();
        Assert.Equal(9, builtIns.Count);

        // Act & Assert
        foreach (EqualizerPreset builtIn in builtIns)
        {
            sut.SelectedPreset = builtIn;
            Assert.False(sut.CanOverwriteSelectedPreset);
            Assert.False(sut.SavePresetCommand.CanExecute(null));
            Assert.False(sut.CanRenameSelectedPreset);
            Assert.False(sut.RenamePresetCommand.CanExecute(null));
            Assert.False(sut.CanDeleteSelectedPreset);
            Assert.False(sut.DeletePresetCommand.CanExecute(null));

            await sut.OverwriteSelectedPresetAsync();
            await sut.RenameSelectedPresetAsync("HackedName");
            await sut.DeleteSelectedPresetAsync();
        }

        Assert.Empty(dialogService.Calls);
        Assert.Empty(dialogService.InputCalls);
    }

    /// <summary>
    /// ReloadPresetsPreservingStateAsync を実行した際、現在適用中のバンドゲイン・プリアンプ・IsCustom および DSP 状態を上書きせずに
    /// プリセット一覧のみを最新化することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ReloadPresetsPreservingStateAsync_カスタム調整中にプリセット一覧を再読込した場合_適用中バンドゲインとDSP状態を維持したまま一覧のみ更新されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqReload_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider);

            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);

            await sut.InitializationTask;

            // 現在のバンドゲインをユーザー手動調整状態にする
            sut.Bands[0].Gain = 4.5f;
            sut.Bands[5].Gain = -3.0f;
            sut.PreampDb = -2.0f;
            float[] expectedGains = sut.Bands.Select(b => b.Gain).ToArray();
            bool expectedIsCustom = sut.IsCustom;
            float expectedPreamp = sut.PreampDb;

            // 外部プロセス（MCP サーバ等）によるカスタムプリセット追加を模擬
            var externalPreset = EqualizerPreset.Create10Band(
                "MCP External Preset",
                [1f, 2f, 3f, 0f, 0f, 0f, 0f, -1f, -2f, -3f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(externalPreset);

            _audioEngineMock.Invocations.Clear();
            _legacyAudioServiceMock.Invocations.Clear();

            // Act
            await sut.ReloadPresetsPreservingStateAsync();

            // Assert: プリセット一覧が最新化されること
            Assert.Contains(sut.Presets, p => p.IsCustom && p.Name == "MCP External Preset");

            // Assert: 適用中のバンドゲイン・プリアンプ・IsCustom・DSP 状態が一切上書きされないこと
            Assert.Equal(expectedGains, sut.Bands.Select(b => b.Gain).ToArray());
            Assert.Equal(expectedPreamp, sut.PreampDb);
            Assert.Equal(expectedIsCustom, sut.IsCustom);
            _audioEngineMock.Verify(
                e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()),
                Times.Never);
            _audioEngineMock.Verify(
                e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()),
                Times.Never);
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
    /// 選択中のカスタムプリセットが外部から削除された状態で ReloadPresetsPreservingStateAsync を実行した場合、
    /// バンドゲインを維持したまま SelectedPreset が null となり削除コマンドが無効化されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ReloadPresetsPreservingStateAsync_選択中カスタムプリセットが外部削除された場合_バンドゲインを維持したままSelectedPresetがNullになること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqReloadDel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider);

            var customPreset = EqualizerPreset.Create10Band(
                "ToBeDeleted",
                [2f, 2f, 1f, 0f, 0f, 0f, 0f, 0f, 1f, 2f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(customPreset);

            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);

            await sut.InitializationTask;
            var gainAppliedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            sut.Bands[0].PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(BandViewModel.Gain) && Math.Abs(sut.Bands[0].Gain - 2f) < 0.001f)
                {
                    gainAppliedTcs.TrySetResult(true);
                }
            };
            sut.SelectedPreset = sut.Presets.First(p => p.Name == "ToBeDeleted");
            if (Math.Abs(sut.Bands[0].Gain - 2f) >= 0.001f)
            {
                await gainAppliedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
            float[] expectedGains = sut.Bands.Select(b => b.Gain).ToArray();
            Assert.True(sut.CanDeleteSelectedPreset);

            // 外部からカスタムプリセットを削除
            await equalizerService.DeleteCustomPresetAsync(customPreset.Name);
            _audioEngineMock.Invocations.Clear();

            // Act
            await sut.ReloadPresetsPreservingStateAsync();

            // Assert
            Assert.DoesNotContain(sut.Presets, p => p.Name == "ToBeDeleted");
            Assert.Null(sut.SelectedPreset);
            Assert.False(sut.CanDeleteSelectedPreset);
            Assert.False(sut.DeletePresetCommand.CanExecute(null));
            Assert.Equal(expectedGains, sut.Bands.Select(b => b.Gain).ToArray());
            _audioEngineMock.Verify(
                e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()),
                Times.Never);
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
    /// SyncPresetsFromRepositoryAsync 実行時に、現在適用中のバンドゲイン・プリアンプを破壊せず外部追加されたカスタムプリセットを反映し、
    /// 選択中カスタムプリセットが大文字小文字違いで上書きされた場合も選択維持されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task SyncPresetsFromRepositoryAsync_外部追加と上書き時にDSP状態を維持したまま一覧が最新化されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorEqSyncTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider);

            var initialCustom = EqualizerPreset.Create10Band(
                "My Custom EQ",
                [1f, 2f, 3f, 0f, 0f, 0f, 0f, 0f, 0f, 0f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(initialCustom);

            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);

            await sut.InitializationTask;
            sut.SelectedPreset = sut.Presets.First(p => p.Name == "My Custom EQ");
            sut.PreampDb = 3.5f;
            float[] expectedGains = sut.Bands.Select(b => b.Gain).ToArray();

            // 外部（MCP 等）から新規カスタムプリセット追加および選択中プリセットの大文字小文字違い上書き
            var addedCustom = EqualizerPreset.Create10Band(
                "MCP Added EQ",
                [-1f, 0f, 1f, 2f, 1f, 0f, 0f, 0f, 0f, 0f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(addedCustom);

            var overwrittenCustom = EqualizerPreset.Create10Band(
                "my custom eq",
                [-3f, -2f, -1f, 0f, 1f, 2f, 3f, 2f, 1f, 0f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(overwrittenCustom);
            _audioEngineMock.Invocations.Clear();

            // Act
            await sut.SyncPresetsFromRepositoryAsync();

            // Assert
            Assert.Contains(sut.Presets, p => p.Name == "MCP Added EQ");
            Assert.NotNull(sut.SelectedPreset);
            Assert.Equal("my custom eq", sut.SelectedPreset!.Name);
            Assert.True(sut.CanDeleteSelectedPreset);
            Assert.Equal(3.5f, sut.PreampDb);
            Assert.Equal(expectedGains, sut.Bands.Select(b => b.Gain).ToArray());
            _audioEngineMock.Verify(
                e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()),
                Times.Never);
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
    /// DeleteSelectedPresetAsync で選択中カスタムプリセットを削除した際、組み込み Flat（全バンド 0.0 dB / PREAMP 0.0 dB）へ遷移し、
    /// 削除対象プリセットが一覧から除外され、カスタム操作ボタンが無効化されることを検証します（#1254）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task DeleteSelectedPresetAsync_選択中カスタムプリセット削除時_組み込みFlatへ遷移し全バンドとプリアンプが0dBへリセットされること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqDelFlat_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider);

            var customPreset = EqualizerPreset.Create10Band(
                "KeepMyGains",
                [4.5f, 3.0f, 1.5f, 0f, -1.0f, 0f, 1.0f, 2.0f, 3.5f, 5.0f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(customPreset);

            var dialogService = new FakeDialogService { ConfirmationResult = true };
            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object,
                dialogService: dialogService);

            await sut.InitializationTask;
            var gainAppliedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            sut.Bands[0].PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(BandViewModel.Gain) && Math.Abs(sut.Bands[0].Gain - 4.5f) < 0.001f)
                {
                    gainAppliedTcs.TrySetResult(true);
                }
            };
            sut.SelectedPreset = sut.Presets.First(p => p.IsCustom && p.Name == "KeepMyGains");
            if (Math.Abs(sut.Bands[0].Gain - 4.5f) >= 0.001f)
            {
                await gainAppliedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }

            sut.PreampDb = -3.0f;
            _audioEngineMock.Invocations.Clear();

            // Act
            await sut.DeleteSelectedPresetAsync();

            // Assert
            Assert.DoesNotContain(sut.Presets, p => p.Name == "KeepMyGains");
            Assert.NotNull(sut.SelectedPreset);
            Assert.False(sut.SelectedPreset.IsCustom);
            Assert.Equal("Flat", sut.SelectedPreset.Name);
            Assert.False(sut.IsCustom);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("Flat", sut.DisplayPresetName);
            Assert.False(sut.ShowCustomPresetDisplay);
            Assert.False(sut.CanDeleteSelectedPreset);
            Assert.False(sut.CanOverwriteSelectedPreset);
            Assert.False(sut.CanRenameSelectedPreset);
            Assert.All(sut.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
            Assert.Equal(0.0f, sut.PreampDb, 3);
            _audioEngineMock.Verify(
                e => e.SetEqualizerAllGainsAsync(
                    It.Is<float[]>(g => g.Length == 10 && g.All(v => Math.Abs(v) < 0.0001f)),
                    It.IsAny<CancellationToken>()),
                Times.AtLeastOnce);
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
    /// 自動切替サービス接続状態で、参照中カスタムプリセットの SAVE 上書き・RENAME・DELETE および MCP IPC 同期
    /// （SyncPresetsFromRepositoryAsync）が即座に自動切替へ再評価・反映され、削除時も現在設定が安全維持されることを検証します（CN-EQ-INV-005）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task 自動切替連携_カスタムプリセットの編集削除およびIPC同期時_即時再評価と現在設定の安全維持が行われること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqVmAutoSwitch_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));

            _persistedSettings = AppSettings.Default.WithEqualizer(eq => eq
                .WithEnableAutoSwitch(true)
                .WithGenrePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Electronic"] = "Club Custom"
                }));

            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);

            var customPreset = EqualizerPreset.Create10Band(
                "Club Custom",
                [2.0f, 1.0f, 0f, 0f, 0f, 0f, 0f, 0f, 1.0f, 2.0f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(customPreset);

            var track = new Track
            {
                FilePath = @"C:\Music\elec.flac",
                Title = "Synth",
                Artist = "Artist",
                Album = "Album",
                Genre = "Electronic"
            };
            var tagRepoMock = new Mock<ITagRepository>();
            tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(track.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TagName>());
            _legacyAudioServiceMock.SetupGet(a => a.CurrentTrack).Returns(track);

            using var autoSwitchService = new EqualizerAutoSwitchService(
                equalizerService,
                _settingsServiceMock.Object,
                tagRepoMock.Object,
                audioService: _legacyAudioServiceMock.Object,
                eventBus: _eventBus);

            var dialogService = new FakeDialogService { ConfirmationResult = true };
            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object,
                autoSwitchService: autoSwitchService,
                dialogService: dialogService);

            await sut.InitializationTask;
            await autoSwitchService.EvaluateAndApplyAsync();
            Assert.Equal("Club Custom", sut.AutoSwitchAppliedPreset);

            // Act 1: 外部（MCP 等）でプリセットファイルが更新され、IPC 同期（SyncPresetsFromRepositoryAsync）が呼ばれた場合
            var externalUpdated = new EqualizerPreset(
                customPreset.Id,
                "Club Custom",
                EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Select((f, idx) =>
                    new FrequencyBand(f, Gain.FromDecibels(idx == 0 ? 7.0f : 0f))),
                isCustom: true);
            var externalEqService = new EqualizerApplicationService(
                new Mock<IAudioEngine>().Object,
                settingsRepo,
                new InMemoryEventBus(),
                dataDirectoryProvider: dataDirProvider);
            await externalEqService.SaveCustomPresetAsync(externalUpdated);

            await sut.SyncPresetsFromRepositoryAsync();

            // Assert 1: IPC 同期を契機に即時再評価され、最新ゲインが DSP および UI へ反映されること
            Assert.Equal(7.0f, equalizerService.CurrentPreset.Bands[0].Gain.Value, 3);
            Assert.Equal(7.0f, sut.Bands[0].Gain, 3);
            Assert.Equal("Club Custom", sut.AutoSwitchAppliedPreset);

            // Act 2: UI から RENAME 実行 → 自動切替ステータスが新名称へ即時更新され、Presets に重複が生じないこと
            sut.SelectedPreset = sut.Presets.First(p => p.IsCustom && p.Name == "Club Custom");
            await sut.RenameSelectedPresetAsync("Club Night");
            Assert.Equal("Club Night", sut.AutoSwitchAppliedPreset);
            Assert.Single(sut.Presets, p => p.Name == "Club Night");
            Assert.DoesNotContain(sut.Presets, p => p.Name == "Club Custom");

            // Act 3: UI から DELETE 実行 → 一致ルールなし時は Flat（全バンド 0.0 dB / PREAMP 0.0 dB）へ遷移し、
            // Presets から完全除去され自動切替ステータスが即時更新されること
            _audioEngineMock.Invocations.Clear();
            await sut.DeleteSelectedPresetAsync();

            Assert.NotNull(sut.SelectedPreset);
            Assert.False(sut.SelectedPreset.IsCustom);
            Assert.Equal("Flat", sut.SelectedPreset.Name);
            Assert.False(sut.IsCustom);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("Flat", sut.DisplayPresetName);
            Assert.False(sut.ShowCustomPresetDisplay);
            Assert.DoesNotContain(sut.Presets, p => p.Name == "Club Night");
            Assert.All(sut.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
            Assert.Equal(0.0f, sut.PreampDb, 3);
            Assert.Equal("-", sut.AutoSwitchAppliedPreset);
            Assert.Equal("一致ルールなし（手動維持）", sut.AutoSwitchReasonText);
            _audioEngineMock.Verify(
                e => e.SetEqualizerAllGainsAsync(
                    It.Is<float[]>(g => g.Length == 10 && g.All(v => Math.Abs(v) < 0.0001f)),
                    It.IsAny<CancellationToken>()),
                Times.AtLeastOnce);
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
    /// カスタムプリセットの新規保存・上書き保存・リネーム・削除・手動変更および AutoEQ 取込時に、
    /// HasUnsavedChanges・HeaderStatusToolTip・ResolveDisplayPresetName が正しく切り替わることを検証します（#1202）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task カスタムプリセット管理とAutoEQ取込_保存選択リネーム手動編集削除で表示プリセット名が正しく遷移すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqStatus_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);
            var dialogService = new FakeDialogService { ConfirmationResult = true };

            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object,
                dialogService: dialogService);
            await sut.InitializationTask;

            // Act 1: バンド手動変更 -> 未保存編集（Custom）
            sut.Bands[0].Gain = 4.0f;
            Assert.True(sut.HasUnsavedChanges);
            Assert.Equal("Custom", sut.ResolveDisplayPresetName());
            Assert.Contains("Custom", sut.HeaderStatusToolTip, StringComparison.Ordinal);

            // Act 2: 新規保存 -> 保存済みカスタムプリセット名表示
            await sut.SaveAsNewPresetAsync("ST_Custom_EQ");
            await Task.Delay(50);
            Assert.True(sut.IsCustom);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("ST_Custom_EQ", sut.ResolveDisplayPresetName());
            Assert.Contains("ST_Custom_EQ", sut.HeaderStatusToolTip, StringComparison.Ordinal);

            // Act 3: 再度手動変更 -> Custom、上書き保存 -> ST_Custom_EQ
            sut.Bands[1].Gain = 3.0f;
            Assert.True(sut.HasUnsavedChanges);
            Assert.Equal("Custom", sut.ResolveDisplayPresetName());
            await sut.OverwriteSelectedPresetAsync();
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("ST_Custom_EQ", sut.ResolveDisplayPresetName());

            // Act 4: リネーム -> 新名称表示
            await sut.RenameSelectedPresetAsync("ST_Renamed_EQ");
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("ST_Renamed_EQ", sut.ResolveDisplayPresetName());
            Assert.Contains("ST_Renamed_EQ", sut.HeaderStatusToolTip, StringComparison.Ordinal);

            // Act 5: 削除 -> 組み込み Flat（全バンド 0.0 dB / PREAMP 0.0 dB）へ遷移
            await sut.DeleteSelectedPresetAsync();
            Assert.NotNull(sut.SelectedPreset);
            Assert.False(sut.SelectedPreset.IsCustom);
            Assert.Equal("Flat", sut.SelectedPreset.Name);
            Assert.False(sut.IsCustom);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("Flat", sut.DisplayPresetName);
            Assert.False(sut.ShowCustomPresetDisplay);
            Assert.Equal("Flat", sut.ResolveDisplayPresetName());
            Assert.Contains("Flat", sut.HeaderStatusToolTip, StringComparison.Ordinal);
            Assert.All(sut.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
            Assert.Equal(0.0f, sut.PreampDb, 3);

            // Act 6: AutoEQ インポート -> インポートしたカスタムプリセット名表示
            string autoEqText = """
                Preamp: -2.0 dB
                Filter 1: ON PK Fc 100 Hz Gain 2.0 dB Q 1.41
                """;
            Result<AutoEqParseResult> importResult = await sut.ImportAutoEqProfileTextAsync(autoEqText, "ST_AutoEQ_Test");
            Assert.True(importResult.IsSuccess);
            Assert.True(sut.IsCustom);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("ST_AutoEQ_Test", sut.ResolveDisplayPresetName());
            Assert.Contains("ST_AutoEQ_Test", sut.HeaderStatusToolTip, StringComparison.Ordinal);

            // Act 7: 外部から異なるゲインの一時プリセット "Custom" イベント受信 -> Custom 表示（選択参照は維持）
            float[] changedGains = [9f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f];
            await _eventBus.PublishAsync(new EqualizerPresetChangedEvent(EqualizerPreset.Create10Band("Custom", changedGains, isCustom: true)));
            Assert.Equal("ST_AutoEQ_Test", sut.SelectedPreset?.Name);
            Assert.True(sut.HasUnsavedChanges);
            Assert.Equal("Custom", sut.ResolveDisplayPresetName());

            // Act 8: 外部から保存済みプリセット適用イベント受信 -> 保存済みプリセット名へ復帰
            EqualizerPreset builtInRock = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
            await _eventBus.PublishAsync(new EqualizerPresetChangedEvent(builtInRock));
            Assert.Equal("Rock", sut.SelectedPreset?.Name);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("Rock", sut.ResolveDisplayPresetName());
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
    /// 選択中プリセットに対するバンド手動変更で HasUnsavedChanges が true になり、
    /// 保存済みと同一値に戻すと false へ自動復帰することを検証します（#1202）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task HasUnsavedChanges_手動変更でtrueになり保存値へ戻すとfalseに復帰すること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        var preset = EqualizerPreset.Create10Band("Custom Warm", [2f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 2f], isCustom: true);
        sut.Presets.Add(preset);

        // Act 1: カスタムプリセット選択
        sut.SelectedPreset = preset;
        await Task.Delay(50);
        Assert.False(sut.HasUnsavedChanges);
        Assert.Equal("Custom Warm", sut.ResolveDisplayPresetName());

        // Act 2: バンド手動変更
        sut.Bands[0].Gain = 5.0f;
        Assert.True(sut.HasUnsavedChanges);
        Assert.Equal("Custom", sut.ResolveDisplayPresetName());

        // Act 3: 元の値へ戻す
        sut.Bands[0].Gain = 2.0f;
        Assert.False(sut.HasUnsavedChanges);
        Assert.Equal("Custom Warm", sut.ResolveDisplayPresetName());
    }

    /// <summary>
    /// AutoEQ 取込でカスタムプリセットを適用した状態でフォルダスキャン・一覧再読込・自動切替評価を行っても、
    /// 適用中プリセット・全 10 バンド・プリアンプ値が Flat へ戻らず維持されることを検証します（#1252）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ImportAutoEqProfileTextAsyncとフォルダスキャン_未再生状態でのスキャンと自動切替評価後_適用プリセットとバンドおよびプリアンプがFlatへ戻らないこと()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inMemorySettingsRepo = new Mock<ISettingsRepository>();
        inMemorySettingsRepo
            .Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        inMemorySettingsRepo
            .Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? previous);
                string? next = updater(previous);
                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return !string.Equals(previous, next, StringComparison.Ordinal);
            });

        var equalizerAppService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            inMemorySettingsRepo.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var metadataExtractorMock = new Mock<IMetadataExtractor>();
        var fileSystemMock = new Mock<IFileSystemService>();
        fileSystemMock.Setup(f => f.DirectoryExists(It.IsAny<string>())).Returns(true);
        fileSystemMock.Setup(f => f.FileExists(It.IsAny<string>())).Returns(true);
        fileSystemMock.Setup(f => f.GetFileLength(It.IsAny<string>())).Returns(4096L);
        fileSystemMock.Setup(f => f.TryGetFileMetadata(It.IsAny<string>())).Returns((DateTime.UtcNow, (long?)4096L));
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());

        var libraryAppService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            metadataExtractorMock.Object,
            _eventBus,
            fileSystemService: fileSystemMock.Object);
        using var autoSwitchService = new EqualizerAutoSwitchService(
            equalizerAppService,
            _settingsServiceMock.Object,
            tagRepoMock.Object,
            deviceMonitor: null,
            audioService: _legacyAudioServiceMock.Object,
            eventBus: _eventBus);

        using var sut = new EqualizerViewModel(
            equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            autoSwitchService: autoSwitchService,
            libraryService: libraryAppService,
            uiSettingsService: uiSettingsMock.Object);
        await sut.InitializationTask;

        string samplePath = @"C:\Music\ScanTest\01_Track.wav";
        using var libraryVm = new LibraryViewModel(
            libraryAppService,
            _legacyAudioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: path => new Track(
                TrackId.New(),
                path,
                title: "Scan Track",
                artist: "Test Artist",
                album: "Test Album",
                duration: TimeSpan.FromSeconds(30)),
            fileEnumerator: _ => [samplePath],
            fileSystemService: fileSystemMock.Object,
            uiSettingsService: uiSettingsMock.Object,
            audioApplicationService: _audioAppService);
        using var folderVm = new FolderViewModel(
            _settingsServiceMock.Object,
            libraryVm,
            fileSystemService: fileSystemMock.Object);

        string autoEqText = """
            Preamp: -2.0 dB
            Filter 1: ON PK Fc 62.5 Hz Gain 3.0 dB Q 1.41
            Filter 2: ON PK Fc 1000 Hz Gain -1.5 dB Q 1.41
            """;

        // Act 1: AutoEQ プリセットを取り込んで適用
        Result<AutoEqParseResult> importResult = await sut.ImportAutoEqProfileTextAsync(autoEqText, "ST_AutoEQ_Test");
        Assert.True(importResult.IsSuccess);
        float[] gainsBeforeScan = sut.Bands.Select(b => b.Gain).ToArray();
        float preampBeforeScan = sut.PreampDb;

        // Act 2: フォルダスキャンを実行（未再生・停止状態）
        LibrarySyncResult syncResult = await libraryVm.LoadLibraryAsync(@"C:\Music\ScanTest");

        // Act 3: ワークスペースリフレッシュ相当のプリセット一覧再読込および自動切替再評価（OFF / ON ルールなし）
        await sut.ReloadPresetsPreservingStateAsync();
        await autoSwitchService.EvaluateAndApplyAsync();
        sut.IsAutoSwitchEnabled = true;
        await autoSwitchService.EvaluateAndApplyAsync();

        // Assert: スキャン・リフレッシュ・自動切替評価の前後で ST_AutoEQ_Test と全バンド・プリアンプが維持されること
        Assert.Equal(1, syncResult.TotalTrackCount);
        Assert.NotNull(sut.SelectedPreset);
        Assert.Equal("ST_AutoEQ_Test", sut.SelectedPreset.Name);
        Assert.Equal("ST_AutoEQ_Test", sut.ResolveDisplayPresetName());
        Assert.False(sut.HasUnsavedChanges);
        Assert.Equal(gainsBeforeScan, sut.Bands.Select(b => b.Gain).ToArray());
        Assert.Equal(preampBeforeScan, sut.PreampDb, 3);
        Assert.Equal(-2.0f, sut.PreampDb, 3);
        Assert.Equal("ST_AutoEQ_Test", _persistedSettings.Equalizer.LastUsedEffectPreset);
    }

    /// <summary>
    /// Auto Gain 有効状態で明示 Preamp 指定付きの AutoEQ を取り込んだ際、自己イベント競合で
    /// Auto Gain 算出値へ上書きされず指定 PreampDb が DSP および設定へ維持されることを検証します（#1252）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ImportAutoEqProfileTextAsync_AutoGain有効時でも指定PreampDbが自己イベント競合で上書きされないこと()
    {
        // Arrange
        var recordedPreampCalls = new List<float>();
        _audioEngineMock
            .Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Callback<float, CancellationToken>((db, _) => recordedPreampCalls.Add(db))
            .Returns(Task.CompletedTask);

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;
        Assert.True(sut.IsAutoGainEnabled);
        recordedPreampCalls.Clear();

        string autoEqText = """
            Preamp: -2.0 dB
            Filter 1: ON PK Fc 62.5 Hz Gain 5.0 dB Q 1.41
            """;

        // Act
        Result<AutoEqParseResult> importResult = await sut.ImportAutoEqProfileTextAsync(autoEqText, "ST_AutoEQ_Preamp");

        // Assert: AutoGain の -5.0 dB ではなく AutoEQ 指定の -2.0 dB のみが適用・永続化されること
        Assert.True(importResult.IsSuccess);
        Assert.Equal("ST_AutoEQ_Preamp", sut.SelectedPreset?.Name);
        Assert.Equal(-2.0f, sut.PreampDb, 3);
        Assert.Equal(-2.0f, _persistedSettings.Equalizer.PreampGain.Value, 3);
        Assert.Single(recordedPreampCalls);
        Assert.Equal(-2.0f, recordedPreampCalls[0], 3);
    }

    /// <summary>
    /// LoadPresetsAsync が大文字小文字差異を含む LastUsedEffectPreset を復元でき、
    /// 再読込途中でバインディング経由の Flat 書き戻しが発生しても不要な Flat 適用や設定上書きを抑止することを検証します（#1252）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadPresetsAsync_大文字小文字差異のあるLastUsedEffectPresetを復元し再読込中のFlat書き戻しを抑止すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"ae_eq_load_case_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            var appliedGainSnapshots = new List<float[]>();
            _audioEngineMock
                .Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
                .Callback<float[], CancellationToken>((gains, _) => appliedGainSnapshots.Add((float[])gains.Clone()))
                .Returns(Task.CompletedTask);

            var persistedPresetHistory = new List<string?>();
            _settingsServiceMock
                .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) =>
                {
                    _persistedSettings = update(_persistedSettings);
                    persistedPresetHistory.Add(_persistedSettings.Equalizer.LastUsedEffectPreset);
                })
                .Returns(Task.CompletedTask);

            var eqService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                _settingsRepoMock.Object,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider);

            float[] expectedGains = [0.5f, 3.0f, 0.6f, 0.1f, -0.2f, -1.5f, -0.3f, 0f, 0f, 0f];
            var customPreset = EqualizerPreset.Create10Band("ST_AutoEQ_Test", expectedGains, isCustom: true);
            await eqService.SaveCustomPresetAsync(customPreset);

            using var sut = new EqualizerViewModel(
                eqService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);
            await sut.InitializationTask;

            // 初期化完了後に別プリセットを選択したうえで、小文字表記の LastUsedEffectPreset を再設定する
            sut.SelectedPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
            await Task.Delay(30);
            _persistedSettings = _persistedSettings.WithEqualizer(eq => eq.WithLastUsedEffectPreset("st_autoeq_test"));
            appliedGainSnapshots.Clear();
            persistedPresetHistory.Clear();

            // 再読込途中の Add で ComboBox バインディングが先頭要素（Flat）へ一時書き戻す挙動を模擬する
            int midReloadWriteBackCount = 0;
            void OnPresetsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add
                    && sut.Presets.Count == 1
                    && !sut.Presets[0].IsCustom)
                {
                    midReloadWriteBackCount++;
                    sut.SelectedPreset = sut.Presets[0];
                }
            }

            sut.Presets.CollectionChanged += OnPresetsChanged;
            try
            {
                // Act
                await sut.LoadPresetsAsync();
                await Task.Delay(30);
            }
            finally
            {
                sut.Presets.CollectionChanged -= OnPresetsChanged;
            }

            // Assert: 大文字小文字非区別フォールバックで ST_AutoEQ_Test とバンドゲインが復元され、途中 Flat の適用・永続化がないこと
            Assert.Equal(1, midReloadWriteBackCount);
            Assert.NotNull(sut.SelectedPreset);
            Assert.Equal("ST_AutoEQ_Test", sut.SelectedPreset.Name);
            Assert.Equal("ST_AutoEQ_Test", sut.ResolveDisplayPresetName());
            Assert.Equal(expectedGains, sut.Bands.Select(b => b.Gain).ToArray());
            Assert.DoesNotContain(appliedGainSnapshots, gains => gains.All(g => Math.Abs(g) < 0.0001f));
            Assert.Contains(appliedGainSnapshots, gains => gains.SequenceEqual(expectedGains));
            Assert.DoesNotContain(persistedPresetHistory, name => string.Equals(name, "Flat", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("ST_AutoEQ_Test", _persistedSettings.Equalizer.LastUsedEffectPreset);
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
    /// Flat 選択状態からバンドゲインまたはプリアンプを手動変更すると未保存 Custom 表示へ同期し、
    /// 同一プリセットを SelectPresetCommand で再選択した際に保存値（Flat）へ復帰することを検証します（#1254）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task バンドおよびプリアンプ手動変更時_未保存Custom表示になり同一プリセット再選択で保存値へ復帰すること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;
        sut.IsAutoGainEnabled = false;
        var flatPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Flat");
        sut.SelectedPreset = flatPreset;
        await Task.Delay(30);

        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.False(sut.HasUnsavedChanges);

        // Act 1: バンド手動変更 -> Custom 表示
        sut.Bands[0].Gain = 4.5f;

        // Assert 1
        Assert.True(sut.HasUnsavedChanges);
        Assert.Equal("Custom", sut.DisplayPresetName);
        Assert.True(sut.ShowCustomPresetDisplay);
        Assert.Same(flatPreset, sut.SelectedPreset);

        // Act 2: 同一プリセット Flat を SelectPresetCommand で再選択 -> Flat へ再適用復帰
        sut.SelectPresetCommand.Execute(flatPreset);
        await Task.Delay(30);

        // Assert 2
        Assert.False(sut.HasUnsavedChanges);
        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.Equal(0.0f, sut.Bands[0].Gain, 3);

        // Act 3: プリアンプ手動変更 -> Custom 表示
        sut.PreampDb = -3.5f;

        // Assert 3
        Assert.True(sut.HasUnsavedChanges);
        Assert.Equal("Custom", sut.DisplayPresetName);
        Assert.True(sut.ShowCustomPresetDisplay);

        // Act 4: プリアンプを元の基準値 0.0 dB へ戻す -> Flat へ自動復帰
        sut.PreampDb = 0.0f;

        // Assert 4
        Assert.False(sut.HasUnsavedChanges);
        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
    }

    /// <summary>
    /// 適用中のカスタムプリセット削除時に、組み込み Flat（全バンド 0.0 dB / PREAMP 0.0 dB）へ遷移し、
    /// LastUsedEffectPreset が Flat として永続化されることを検証します（#1254）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteSelectedPresetAsync_適用中カスタム削除時_Flatへ遷移し全バンドとプリアンプが0dBになること()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string key, string value, CancellationToken _) => storedValues[key] = value)
            .Returns(Task.CompletedTask);
        settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? current);
                string? next = updater(current);
                if (string.Equals(current, next, StringComparison.Ordinal))
                {
                    return false;
                }

                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return true;
            });
        var eqService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);
        var dialogService = new FakeDialogService { ConfirmationResult = true };

        using var sut = new EqualizerViewModel(
            eqService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        await sut.InitializationTask;

        var customPreset = EqualizerPreset.Create10Band("DeleteTarget", [4, 2, 0, -2, 3, 1, 0, 2, 4, 5], isCustom: true);
        await eqService.SaveCustomPresetAsync(customPreset);
        sut.Presets.Add(customPreset);
        sut.IsAutoGainEnabled = false;
        sut.SelectedPreset = customPreset;
        await Task.Delay(30);
        sut.PreampDb = -4.5f;

        var selectionTrace = new List<EqualizerPreset?>();
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EqualizerViewModel.SelectedPreset))
            {
                selectionTrace.Add(sut.SelectedPreset);
            }
        };

        // Act
        await sut.DeleteSelectedPresetAsync();

        // Assert: 削除過程で一度も null にならず Flat へ遷移し、全バンド 0.0 dB / PREAMP 0.0 dB / 設定永続化されること
        Assert.DoesNotContain(customPreset, sut.Presets);
        Assert.DoesNotContain(null, selectionTrace);
        Assert.NotNull(sut.SelectedPreset);
        Assert.False(sut.SelectedPreset.IsCustom);
        Assert.Equal("Flat", sut.SelectedPreset.Name);
        Assert.Same(sut.Presets.First(p => !p.IsCustom && p.Name == "Flat"), sut.SelectedPreset);
        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);
        Assert.False(sut.CanDeleteSelectedPreset);
        Assert.All(sut.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
        Assert.Equal(0.0f, sut.PreampDb, 3);
        Assert.Equal("Flat", _persistedSettings.Equalizer.LastUsedEffectPreset);
    }

    /// <summary>
    /// RESET コマンド実行時に、Auto Gain が OFF かつプリアンプが非ゼロの状態からでも
    /// Flat（全バンド 0.0 dB / PREAMP 0.0 dB）へ確実にリセットされることを検証します（#1254）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ResetPresetCommand_非ゼロプリアンプとバンド編集状態から_Flatへ遷移し全バンドとプリアンプが0dBになること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;

        sut.IsAutoGainEnabled = false;
        sut.Bands[0].Gain = 5.0f;
        sut.PreampDb = -6.0f;
        Assert.True(sut.HasUnsavedChanges);

        // Act
        sut.ResetPresetCommand.Execute(null);
        await Task.Delay(50);

        // Assert
        Assert.NotNull(sut.SelectedPreset);
        Assert.Equal("Flat", sut.SelectedPreset.Name);
        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.False(sut.HasUnsavedChanges);
        Assert.All(sut.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
        Assert.Equal(0.0f, sut.PreampDb, 3);
    }

    /// <summary>
    /// Auto Gain OFF でプリアンプを手動変更後に同一プリセットを再選択した場合に PreampDb が基準値へ復帰すること、
    /// 保存済み状態で Auto Gain を OFF→ON へ切り替えた後にバンド変更→元値戻しで HasUnsavedChanges / IsCustom が正しく復帰することを検証します（#1254）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task 同一プリセット再選択とAutoGain切替時_PreampDb基準値とIsCustom状態が一貫して復帰すること()
    {
        // Arrange
        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;
        sut.IsAutoGainEnabled = false;
        var flatPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Flat");
        sut.SelectedPreset = flatPreset;
        await Task.Delay(30);

        // Act 1: Auto Gain OFF でプリアンプを手動変更し、同一プリセット Flat を再選択
        sut.PreampDb = -3.5f;
        Assert.True(sut.HasUnsavedChanges);
        Assert.True(sut.IsCustom);

        sut.SelectPresetCommand.Execute(flatPreset);
        await Task.Delay(30);

        // Assert 1: PreampDb が基準値 0.0 dB へ復帰し、Flat・IsCustom=false へ戻ること
        Assert.Equal(0.0f, sut.PreampDb, 3);
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);
        Assert.Equal("Flat", sut.DisplayPresetName);

        // Act 2: バンド手動変更後に元の値へ戻すと組み込みプリセットでは IsCustom も false へ復帰すること
        sut.Bands[0].Gain = 4.0f;
        Assert.True(sut.HasUnsavedChanges);
        Assert.True(sut.IsCustom);
        sut.Bands[0].Gain = 0.0f;
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);

        // Act 3: 保存済み Rock 選択中に Auto Gain を OFF → ON へ切替 -> バンド変更 -> 元値戻し
        var rockPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
        sut.SelectedPreset = rockPreset;
        await Task.Delay(30);
        Assert.False(sut.HasUnsavedChanges);

        sut.IsAutoGainEnabled = true;
        float expectedAutoGainPreamp = EqualizerSettings.CalculateAutoGainPreampDb(rockPreset.Bands.Select(b => b.Gain.Value));
        Assert.Equal(expectedAutoGainPreamp, sut.PreampDb, 3);
        Assert.False(sut.HasUnsavedChanges);

        float originalBand0 = rockPreset.Bands[0].Gain.Value;
        sut.Bands[0].Gain = originalBand0 + 3.0f;
        Assert.True(sut.HasUnsavedChanges);
        Assert.True(sut.IsCustom);

        sut.Bands[0].Gain = originalBand0;

        // Assert 3: 元のバンドゲインへ戻すと HasUnsavedChanges=false / IsCustom=false / Rock 表示へ正常復帰すること
        Assert.Equal(expectedAutoGainPreamp, sut.PreampDb, 3);
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);
        Assert.Equal("Rock", sut.DisplayPresetName);
    }

    /// <summary>
    /// スマート自動切替 ON かつ次優先順位ルール（ジャンル一致）が存在する状態で、
    /// タグ参照中のカスタムプリセットを削除した際、Flat へ上書きされず次優先順位プリセット（Rock）へフォールバック維持されることを検証します（#1254）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task DeleteSelectedPresetAsync_自動切替の次優先順位ルール存在時_Flatへ上書きせずフォールバック先を維持すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqDelAutoFallback_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var equalizerService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);

            var tagCustomPreset = EqualizerPreset.Create10Band(
                "TagPriorityCustom",
                [6.0f, 4.0f, 2.0f, 0f, -1.0f, 0f, 1.0f, 2.0f, 3.0f, 4.0f],
                isCustom: true);
            await equalizerService.SaveCustomPresetAsync(tagCustomPreset);

            _persistedSettings = AppSettings.Default.WithEqualizer(eq => eq
                .WithEnableAutoSwitch(true)
                .WithTagPresetMappings(new Dictionary<string, string>(StringComparer.Ordinal) { ["Night"] = "TagPriorityCustom" })
                .WithGenrePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Rock"] = "Rock" }));

            var currentTrack = new Track
            {
                FilePath = @"C:\Music\night_rock.flac",
                Title = "Night Rock",
                Artist = "Artist",
                Album = "Album",
                Genre = "Rock"
            };
            var tagRepoMock = new Mock<ITagRepository>();
            tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(currentTrack.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync([new TagName("Night")]);
            _legacyAudioServiceMock.SetupGet(a => a.CurrentTrack).Returns(currentTrack);

            using var autoSwitchService = new EqualizerAutoSwitchService(
                equalizerService,
                _settingsServiceMock.Object,
                tagRepoMock.Object,
                audioService: _legacyAudioServiceMock.Object,
                eventBus: _eventBus);

            var dialogService = new FakeDialogService { ConfirmationResult = true };
            using var sut = new EqualizerViewModel(
                equalizerService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object,
                autoSwitchService: autoSwitchService,
                dialogService: dialogService);

            await sut.InitializationTask;
            await autoSwitchService.EvaluateAndApplyAsync();
            Assert.Equal("TagPriorityCustom", sut.SelectedPreset?.Name);
            Assert.Equal("TagPriorityCustom", sut.AutoSwitchAppliedPreset);

            // Act: タグ参照中のカスタムプリセットを削除
            await sut.DeleteSelectedPresetAsync();

            // Assert: Flat へ上書きされず、次優先順位のジャンル一致ルール（Rock）が維持され、削除対象のみ一覧から除去されること
            EqualizerPreset builtInRock = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
            Assert.DoesNotContain(sut.Presets, p => p.Name == "TagPriorityCustom");
            Assert.NotNull(sut.SelectedPreset);
            Assert.Equal("Rock", sut.SelectedPreset.Name);
            Assert.Equal("Rock", sut.DisplayPresetName);
            Assert.False(sut.HasUnsavedChanges);
            Assert.False(sut.ShowCustomPresetDisplay);
            Assert.Equal("Rock", sut.AutoSwitchAppliedPreset);
            Assert.Equal(builtInRock.Bands.Select(b => b.Gain.Value).ToArray(), sut.Bands.Select(b => b.Gain).ToArray());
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
    /// カスタムプリセットの NEW SAVE / SAVE（上書き保存）時に現在の PreampDb も保存され、
    /// 別プリセット経由後に再選択すると Auto Gain ON でも保存済み PreampDb が優先復元され、
    /// 復元後の手動バンド変更時は Auto Gain が追従することを検証します（#1279）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task カスタムプリセット保存と適用_PreampDbが保存されAutoGainONでも優先復元され手動編集時のみAutoGain追従すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqVmPreampSave_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var appliedPreampHistory = new List<float>();
            _audioEngineMock.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
                .Callback<float, CancellationToken>((db, _) => appliedPreampHistory.Add(db))
                .Returns(Task.CompletedTask);

            var eqService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);

            using var sut = new EqualizerViewModel(
                eqService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);
            await sut.InitializationTask;
            Assert.True(sut.IsAutoGainEnabled);

            // Act 1: バンド(+4.0 dB) と手動 PREAMP(-1.5 dB) を設定して NEW SAVE
            sut.Bands[0].Gain = 4.0f;
            sut.PreampDb = -1.5f;
            await sut.SaveAsNewPresetAsync("CustomPreampSave");
            await Task.Delay(50);

            Assert.Equal("CustomPreampSave", sut.SelectedPreset?.Name);
            Assert.Equal(-1.5f, sut.SelectedPreset?.PreampDb);
            Assert.Equal(-1.5f, sut.PreampDb, 3);
            Assert.False(sut.HasUnsavedChanges);

            // Act 2: PREAMP のみ手動変更 (-5.0 dB) -> 未保存扱い -> SAVE（上書き保存）
            sut.PreampDb = -5.0f;
            Assert.True(sut.HasUnsavedChanges);
            await sut.OverwriteSelectedPresetAsync();
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal(-5.0f, sut.SelectedPreset?.PreampDb);

            // Act 3: 組み込み Rock へ切替（Auto Gain で別値へ変化）後、再び CustomPreampSave を選択
            EqualizerPreset builtInRock = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
            sut.SelectedPreset = builtInRock;
            await Task.Delay(50);
            Assert.NotEqual(-5.0f, sut.PreampDb);

            appliedPreampHistory.Clear();
            EqualizerPreset savedCustom = sut.Presets.First(p => p.IsCustom && p.Name == "CustomPreampSave");
            sut.SelectedPreset = savedCustom;
            await Task.Delay(50);

            // Assert 1: Auto Gain ON でも保存済み -5.0 dB が優先復元され、二重 DSP 適用が起きないこと
            Assert.Equal(-5.0f, sut.PreampDb, 3);
            Assert.Equal("-5.0 dB", sut.PreampDbText);
            Assert.Equal(-5.0f, _persistedSettings.Equalizer.PreampGain.Value, 3);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Single(appliedPreampHistory, v => Math.Abs(v - (-5.0f)) < 0.001f);

            // Act 4: 復元後に手動でバンドを +7.0 dB へ変更 -> Auto Gain が追従して -7.0 dB になり未保存編集になること
            sut.Bands[1].Gain = 7.0f;
            Assert.Equal(-7.0f, sut.PreampDb, 3);
            Assert.True(sut.HasUnsavedChanges);

            // Act 5: 外部（自動切替等）から EqualizerPresetChangedEvent で保存済みカスタムプリセット適用時も -5.0 dB が復元されること
            await eqService.ApplyPresetAsync(savedCustom);
            Assert.Equal(-5.0f, sut.PreampDb, 3);
            Assert.False(sut.HasUnsavedChanges);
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
    /// Auto Gain OFF 時にも保存済み PreampDb を持つカスタムプリセットが復元され、
    /// その状態で Auto Gain を ON へ切り替えて保存済み PreampDb から乖離した場合は未保存編集として検知されることを検証します（#1279）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task AutoGainOFF時のカスタムプリセット適用とAutoGain切替_保存済みPreampDbが復元されAutoGainONで乖離時は未保存編集となること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqVmAutoGainToggle_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var eqService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);

            var customPreset = EqualizerPreset.Create10Band(
                "CustomAutoGainToggle",
                [4.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f],
                isCustom: true,
                preampDb: -1.5f);
            await eqService.SaveCustomPresetAsync(customPreset);

            using var sut = new EqualizerViewModel(
                eqService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);
            await sut.InitializationTask;

            // Act 1: Auto Gain OFF で組み込みプリセットへ切替後、保存済みカスタムプリセットを再選択
            sut.IsAutoGainEnabled = false;
            sut.PreampDb = 1.0f;
            EqualizerPreset savedCustom = sut.Presets.First(p => p.IsCustom && p.Name == "CustomAutoGainToggle");
            sut.SelectedPreset = savedCustom;
            await Task.Delay(50);

            // Assert 1: Auto Gain OFF でも保存済み -1.5 dB が復元され未保存編集なし
            Assert.Equal(-1.5f, sut.PreampDb, 3);
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("CustomAutoGainToggle", sut.ResolveDisplayPresetName());

            // Act 2: Auto Gain を OFF -> ON へ切替（Band0=+4.0 dB のため -4.0 dB へ自動計算され -1.5 dB から乖離）
            sut.IsAutoGainEnabled = true;

            // Assert 2: 未保存編集として検知され Custom 表示になること
            Assert.Equal(-4.0f, sut.PreampDb, 3);
            Assert.True(sut.HasUnsavedChanges);
            Assert.True(sut.IsCustom);
            Assert.Equal("Custom", sut.ResolveDisplayPresetName());

            // Act 3: 保存済み PreampDb（-1.5 dB）へ戻すと未保存編集が解消されること
            sut.PreampDb = -1.5f;
            Assert.False(sut.HasUnsavedChanges);
            Assert.Equal("CustomAutoGainToggle", sut.ResolveDisplayPresetName());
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
    /// PreampDb が未保存（null）の旧カスタムプリセットでは Auto Gain ON で従来通り自動計算が行われ、
    /// 適用直後の基準値から PreampDb を手動変更した場合のみ #1254 仕様どおり未保存編集になることを検証します（#1279 / #1254）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task PreampDb未保存の旧カスタムプリセット_AutoGainONで自動計算され適用基準値からの手動変更時のみ未保存編集になること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqVmLegacyPreamp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirProvider = new StaticDataDirectoryProvider(tempDir);
            using var settingsRepo = new JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
            var eqService = new EqualizerApplicationService(
                _audioEngineMock.Object,
                settingsRepo,
                _eventBus,
                _legacyAudioServiceMock.Object,
                dataDirProvider,
                settingsService: _settingsServiceMock.Object);

            var legacyCustom = EqualizerPreset.Create10Band(
                "LegacyCustomNoPreamp",
                [6.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f],
                isCustom: true,
                preampDb: null);
            await eqService.SaveCustomPresetAsync(legacyCustom);

            using var sut = new EqualizerViewModel(
                eqService,
                _audioAppService,
                _eventBus,
                _settingsServiceMock.Object,
                _legacyAudioServiceMock.Object);
            await sut.InitializationTask;
            Assert.True(sut.IsAutoGainEnabled);

            // Act 1: PreampDb == null の旧カスタムプリセットを選択
            EqualizerPreset loadedLegacy = sut.Presets.First(p => p.IsCustom && p.Name == "LegacyCustomNoPreamp");
            Assert.Null(loadedLegacy.PreampDb);
            sut.SelectedPreset = loadedLegacy;
            await Task.Delay(50);

            // Assert 1: 従来通り Auto Gain（-6.0 dB）が計算され、適用直後は未保存編集にならない
            Assert.Equal(-6.0f, sut.PreampDb, 3);
            Assert.False(sut.HasUnsavedChanges);

            // Act 2: PreampDb 手動変更 -> #1254 仕様どおり未保存編集になり、適用基準値へ戻すと解消される
            sut.PreampDb = -2.0f;
            Assert.True(sut.HasUnsavedChanges);

            sut.PreampDb = -6.0f;
            Assert.False(sut.HasUnsavedChanges);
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
    /// A/B 比較スロットごとに選択プリセット・基準プリアンプ・未保存編集状態が完全独立管理され、
    /// スロット A で設定したプリセットがスロット B へ引き継がれないこと、
    /// 往復しても各スロットのプリセットが保持されること、およびコピー時のみ反対スロットへ複製されることを検証します（#1290）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task AB比較スロット切替とコピー_各スロットのプリセットが独立保持され反対スロットへ引き継がれないこと()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? current);
                string? next = updater(current);
                if (string.Equals(current, next, StringComparison.Ordinal))
                {
                    return false;
                }

                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return true;
            });
        var eqService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);

        var customPreset = EqualizerPreset.Create10Band(
            "MyCustomEQ",
            [5.0f, 3.0f, 1.0f, 0.0f, -1.0f, 0.0f, 1.0f, 2.0f, 3.0f, 4.0f],
            isCustom: true,
            preampDb: -2.0f);
        await eqService.SaveCustomPresetAsync(customPreset);

        using var sut = new EqualizerViewModel(
            eqService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;
        sut.IsAutoGainEnabled = false;

        EqualizerPreset flatPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Flat");
        EqualizerPreset rockPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
        EqualizerPreset jazzPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Jazz");
        EqualizerPreset loadedCustom = sut.Presets.First(p => p.IsCustom && p.Name == "MyCustomEQ");

        // Act 1: スロット A で Rock を選択 -> B へ切替 -> B は初期プリセット Flat のまま（Rock は引き継がれない）
        sut.SelectedPreset = rockPreset;
        await Task.Delay(30);

        await sut.SelectSlotAsync("B");
        Assert.Equal("B", sut.ActiveSlot);
        Assert.Same(flatPreset, sut.SelectedPreset);
        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);

        // Act 2: スロット B で Jazz を選択 -> A へ戻る -> A の Rock がそのまま残っていること
        sut.SelectedPreset = jazzPreset;
        await Task.Delay(30);

        await sut.SelectSlotAsync("A");
        Assert.Same(rockPreset, sut.SelectedPreset);
        Assert.Equal("Rock", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.False(sut.HasUnsavedChanges);
        Assert.False(sut.IsCustom);

        // Act 3: 再び B へ戻る -> B の Jazz がそのまま残っていること
        await sut.SelectSlotAsync("B");
        Assert.Same(jazzPreset, sut.SelectedPreset);
        Assert.Equal("Jazz", sut.DisplayPresetName);
        Assert.False(sut.HasUnsavedChanges);

        // Act 4: A でカスタムプリセットを選択 -> B は Jazz のまま -> A→B コピー時のみ B もカスタムプリセットになること
        await sut.SelectSlotAsync("A");
        sut.SelectedPreset = loadedCustom;
        await Task.Delay(30);

        await sut.SelectSlotAsync("B");
        Assert.Same(jazzPreset, sut.SelectedPreset);
        Assert.Equal("Jazz", sut.DisplayPresetName);

        await sut.SelectSlotAsync("A");
        await sut.CopySlotAsync("AtoB");
        await sut.SelectSlotAsync("B");
        Assert.Same(loadedCustom, sut.SelectedPreset);
        Assert.Equal("MyCustomEQ", sut.DisplayPresetName);
        Assert.False(sut.ShowCustomPresetDisplay);
        Assert.False(sut.HasUnsavedChanges);

        // Act 5: B のみ手動編集 -> A へ戻ると MyCustomEQ 維持 -> B へ戻ると Custom 維持
        sut.Bands[0].Gain = -4.0f;
        Assert.True(sut.HasUnsavedChanges);
        Assert.Equal("Custom", sut.DisplayPresetName);

        await sut.SelectSlotAsync("A");
        Assert.Equal("MyCustomEQ", sut.DisplayPresetName);
        Assert.False(sut.HasUnsavedChanges);

        await sut.SelectSlotAsync("B");
        Assert.True(sut.HasUnsavedChanges);
        Assert.Equal("Custom", sut.DisplayPresetName);

        // Act 6: B→A コピー時は A にも未保存編集済み状態が複製されること
        await sut.CopySlotAsync("BtoA");
        await sut.SelectSlotAsync("A");
        Assert.True(sut.HasUnsavedChanges);
        Assert.Equal("Custom", sut.DisplayPresetName);
    }

    /// <summary>
    /// スロット独立管理時の境界ケースとして、PreampDb 手動編集・RESET の反対スロット非波及・
    /// カスタムプリセットの名称変更／上書き保存／削除時の非アクティブスロット参照追従を検証します（#1290）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task AB比較スロット境界ケース_独立管理時のPreamp編集とリセットおよび非アクティブ参照追従が整合すること()
    {
        // Arrange
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                storedValues.TryGetValue(key, out string? value) ? value : defaultValue);
        settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
            {
                storedValues.TryGetValue(key, out string? current);
                string? next = updater(current);
                if (string.Equals(current, next, StringComparison.Ordinal))
                {
                    return false;
                }

                if (next == null)
                {
                    storedValues.Remove(key);
                }
                else
                {
                    storedValues[key] = next;
                }

                return true;
            });
        var eqService = new EqualizerApplicationService(
            _audioEngineMock.Object,
            settingsRepoMock.Object,
            _eventBus,
            _legacyAudioServiceMock.Object);
        var dialogService = new FakeDialogService { ConfirmationResult = true };

        var customPreset = EqualizerPreset.Create10Band(
            "BoundaryCustom",
            [3.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f, 2.0f, 3.0f],
            isCustom: true,
            preampDb: -1.0f);
        await eqService.SaveCustomPresetAsync(customPreset);

        using var sut = new EqualizerViewModel(
            eqService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object,
            dialogService: dialogService);
        await sut.InitializationTask;
        sut.IsAutoGainEnabled = false;

        EqualizerPreset rockPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
        EqualizerPreset loadedCustom = sut.Presets.First(p => p.IsCustom && p.Name == "BoundaryCustom");

        // Act 1: A=Rock(Preamp手動編集でCustom), B=BoundaryCustom -> RESET(B)してもAのRock(Custom)は維持される
        sut.SelectedPreset = rockPreset;
        await Task.Delay(30);
        sut.PreampDb = -2.5f;
        Assert.True(sut.HasUnsavedChanges);

        await sut.SelectSlotAsync("B");
        sut.SelectedPreset = loadedCustom;
        await Task.Delay(30);
        sut.ResetPresetCommand.Execute(null);
        await Task.Delay(30);
        Assert.Equal("Flat", sut.DisplayPresetName);

        await sut.SelectSlotAsync("A");
        Assert.Same(rockPreset, sut.SelectedPreset);
        Assert.True(sut.HasUnsavedChanges);
        Assert.Equal("Custom", sut.DisplayPresetName);

        // 同一プリセット Rock を再選択するとアクティブスロット A のみ未保存解消
        sut.SelectPresetCommand.Execute(rockPreset);
        await Task.Delay(30);
        Assert.False(sut.HasUnsavedChanges);
        Assert.Equal("Rock", sut.DisplayPresetName);

        // Act 2: A=BoundaryCustom, B=BoundaryCustom（コピー）-> Bで名称変更・削除時にAの参照も追従／安全化される
        sut.SelectedPreset = loadedCustom;
        await Task.Delay(30);
        await sut.CopySlotAsync("AtoB");
        await sut.SelectSlotAsync("B");
        await sut.RenameSelectedPresetAsync("BoundaryRenamed");

        await sut.SelectSlotAsync("A");
        Assert.Equal("BoundaryRenamed", sut.SelectedPreset?.Name);
        Assert.Equal("BoundaryRenamed", sut.DisplayPresetName);

        // A で値を少し変更して上書き保存すると、B は旧ゲイン保持のため未保存編集扱いへ更新される
        sut.Bands[1].Gain = 6.0f;
        await sut.OverwriteSelectedPresetAsync();
        await sut.SelectSlotAsync("B");
        Assert.Equal("BoundaryRenamed", sut.SelectedPreset?.Name);
        Assert.True(sut.HasUnsavedChanges);

        // B から削除すると、A に戻っても削除済み参照が残らず Flat（未保存扱い）へ安全化される
        await sut.DeleteSelectedPresetAsync();
        Assert.Equal("Flat", sut.DisplayPresetName);
        await sut.SelectSlotAsync("A");
        Assert.Equal("Flat", sut.SelectedPreset?.Name);
        Assert.True(sut.HasUnsavedChanges);
    }

    /// <summary>
    /// Auto Gain ON 時の独立スロット往復（A=Rock / B=Flat）で基準プリアンプが相互汚染しないこと、
    /// および ApplyPresetAsync 待機中に B スロットへ切り替えても遅延完了が B スロットの状態を破損しないことを検証します（#1290）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task AB比較スロット遅延競合とAutoGainON往復_適用完了前の切替で新スロットが上書きされないこと()
    {
        // Arrange
        var delayedApplyGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool delayNextPresetApply = false;
        _audioEngineMock
            .Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
            .Returns<float[], CancellationToken>(async (_, _) =>
            {
                if (delayNextPresetApply)
                {
                    delayNextPresetApply = false;
                    await delayedApplyGate.Task;
                }
            });

        using var sut = new EqualizerViewModel(
            _equalizerAppService,
            _audioAppService,
            _eventBus,
            _settingsServiceMock.Object,
            _legacyAudioServiceMock.Object);
        await sut.InitializationTask;
        Assert.True(sut.IsAutoGainEnabled);

        EqualizerPreset flatPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Flat");
        EqualizerPreset rockPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Rock");
        float expectedRockPreamp = EqualizerSettings.CalculateAutoGainPreampDb(rockPreset.Bands.Select(b => b.Gain.Value));

        // Act 1: Auto Gain ON で A=Rock -> B=Flat -> A=Rock を往復
        sut.SelectedPreset = rockPreset;
        await Task.Delay(30);
        Assert.Equal(expectedRockPreamp, sut.PreampDb, 3);
        Assert.False(sut.HasUnsavedChanges);

        await sut.SelectSlotAsync("B");
        Assert.Same(flatPreset, sut.SelectedPreset);
        Assert.Equal(0.0f, sut.PreampDb, 3);
        Assert.False(sut.HasUnsavedChanges);

        await sut.SelectSlotAsync("A");
        Assert.Same(rockPreset, sut.SelectedPreset);
        Assert.Equal(expectedRockPreamp, sut.PreampDb, 3);
        Assert.False(sut.HasUnsavedChanges);

        // Act 2: スロット A で Rock 適用を遅延させたままスロット B へ切り替え、その後遅延完了を解放
        EqualizerPreset jazzPreset = sut.Presets.First(p => !p.IsCustom && p.Name == "Jazz");
        delayNextPresetApply = true;
        sut.SelectedPreset = jazzPreset;
        await sut.SelectSlotAsync("B");
        Assert.Equal("B", sut.ActiveSlot);
        Assert.Same(flatPreset, sut.SelectedPreset);

        delayedApplyGate.TrySetResult(true);
        await Task.Delay(50);

        // Assert: スロット B の状態（Flat / 全バンド 0 dB / PREAMP 0 dB）が遅延した Jazz 適用で上書きされないこと
        Assert.Equal("B", sut.ActiveSlot);
        Assert.Same(flatPreset, sut.SelectedPreset);
        Assert.Equal("Flat", sut.DisplayPresetName);
        Assert.False(sut.HasUnsavedChanges);
        Assert.All(sut.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
        Assert.Equal(0.0f, sut.PreampDb, 3);
    }

    private sealed class StaticDataDirectoryProvider(string directoryPath) : IDataDirectoryProvider
    {
        public string DefaultDataDirectory => directoryPath;

        public string DataDirectory => directoryPath;

        public bool IsCustomDirectory => true;

        public event Action<string>? DataDirectoryChanged
        {
            add { }
            remove { }
        }

        public string GetFilePath(string fileName) => Path.Combine(directoryPath, fileName);

        public void UpdateDataDirectory(string? dataDirectory)
        {
        }
    }
}
