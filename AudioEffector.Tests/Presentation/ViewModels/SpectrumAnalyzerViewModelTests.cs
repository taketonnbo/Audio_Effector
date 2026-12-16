using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="SpectrumAnalyzerViewModel"/> のスペクトラム計測・表示設定・デバウンス永続化・破棄処理に関する単体テストを提供します。
/// </summary>
[Trait("Category", "Unit")]
public class SpectrumAnalyzerViewModelTests
{
    private readonly Mock<IAudioService> _audioServiceMock;
    private readonly Mock<IAudioEngine> _audioEngineMock;
    private readonly Mock<IUiSettingsService> _settingsServiceMock;

    /// <summary>
    /// テストクラスの初期化を行います。
    /// </summary>
    public SpectrumAnalyzerViewModelTests()
    {
        _audioServiceMock = new Mock<IAudioService>();
        _audioEngineMock = new Mock<IAudioEngine>();
        _settingsServiceMock = new Mock<IUiSettingsService>();
        _settingsServiceMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());
    }

    /// <summary>
    /// スペクトラム非表示時は PollSpectrumOnce が AudioService から FFT 振幅を取得せず計算をスキップすることを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_スペクトラム非表示時_FFT取得とバー更新をスキップする()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = false
        };
        sut.SetPlayingState(true);

        // Act
        bool updated = sut.PollSpectrumOnce();

        // Assert
        Assert.False(updated);
        Assert.Equal(0, stubAudio.PullCallCount);
        Assert.All(sut.SpectrumValues, bar => Assert.Equal(0.0, bar.Value));
    }

    /// <summary>
    /// 再生停止中は PollSpectrumOnce が AudioService から FFT 振幅を取得せず計算をスキップすることを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_停止中_FFT取得とバー更新をスキップする()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = true
        };
        sut.SetPlayingState(false);

        // Act
        bool updated = sut.PollSpectrumOnce();

        // Assert
        Assert.False(updated);
        Assert.Equal(0, stubAudio.PullCallCount);
    }

    /// <summary>
    /// スペクトラム表示中かつ再生中は PollSpectrumOnce が AudioService からプル取得した FFT 振幅でバーを更新することを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_スペクトラム表示かつ再生中_プル取得したFFTからバーが更新される()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = true
        };
        sut.SetPlayingState(true);

        // Act
        bool updated = sut.PollSpectrumOnce();

        // Assert
        Assert.True(updated);
        Assert.Equal(1, stubAudio.PullCallCount);
        Assert.Contains(sut.SpectrumValues, bar => bar.Value > 0.0);
        Assert.Equal("FFT 1024pt · Hamming · 44.1kHz", sut.FftSpecText);
        Assert.StartsWith("PEAK ", sut.PeakFrequencyText);
        Assert.NotEqual("PEAK --", sut.PeakFrequencyText);
        Assert.True(sut.SpectrumFrameRevision > 0);
        Assert.Equal(0, stubAudio.MidSidePullCallCount);
    }

    /// <summary>
    /// SetSpectrumDisplayModeCommand で Bars / MidSide / Spectrogram へ切り替えられ、MidSide モード時のみ Mid/Side FFT が取得されることを検証します。
    /// </summary>
    [Fact]
    public void SetSpectrumDisplayModeCommand_モード切替時_状態フラグとMidSide取得が正しく連動すること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = true
        };
        sut.SetPlayingState(true);

        // Act & Assert: 初期状態は Bars
        Assert.Equal(SpectrumDisplayMode.Bars, sut.SpectrumDisplayMode);
        Assert.True(sut.IsBarsMode);
        Assert.False(sut.IsMidSideMode);
        Assert.False(sut.IsSpectrogramMode);

        // MidSide へ切替
        sut.SetSpectrumDisplayModeCommand.Execute("MidSide");
        Assert.Equal(SpectrumDisplayMode.MidSide, sut.SpectrumDisplayMode);
        Assert.True(sut.IsMidSideMode);
        Assert.True(sut.PollSpectrumOnce());
        Assert.Equal(1, stubAudio.MidSidePullCallCount);
        Assert.Contains(sut.SpectrumMidBars, v => v > 0.0);

        // Spectrogram へ切替
        sut.SetSpectrumDisplayModeCommand.Execute("Spectrogram");
        Assert.Equal(SpectrumDisplayMode.Spectrogram, sut.SpectrumDisplayMode);
        Assert.True(sut.IsSpectrogramMode);
        Assert.True(sut.PollSpectrumOnce());
        Assert.Equal(1, stubAudio.MidSidePullCallCount);
    }

    /// <summary>
    /// 表示オプション（ShowPeakHold / ShowDbGrid / ShowPeakFrequency / ShowFftSpec）およびトグルコマンドが正しく切り替わることを検証します。
    /// </summary>
    [Fact]
    public void スペクトラム表示オプション_トグルコマンドとプロパティ設定でONOFFが切り替わること()
    {
        // Arrange
        using var sut = new SpectrumAnalyzerViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _settingsServiceMock.Object);

        // Act
        sut.TogglePeakHoldCommand.Execute(null);
        sut.ToggleDbGridCommand.Execute(null);
        sut.ToggleSpectrumCommand.Execute(null);
        sut.ShowPeakFrequency = false;
        sut.ShowFftSpec = false;

        // Assert
        Assert.False(sut.ShowPeakHold);
        Assert.False(sut.ShowDbGrid);
        Assert.False(sut.IsSpectrumVisible);
        Assert.False(sut.ShowPeakFrequency);
        Assert.False(sut.ShowFftSpec);

        // Act: SwitchToSpectrumCommand で再表示
        sut.SwitchToSpectrumCommand.Execute(null);

        // Assert
        Assert.True(sut.IsSpectrumVisible);
    }

    /// <summary>
    /// ResetSpectrum 実行時、現在バー・ピーク・Mid/Side 配列および PeakFrequencyText が初期化され SpectrumResetRevision が更新されることを検証します。
    /// </summary>
    [Fact]
    public void ResetSpectrum_呼び出し時_バー配列とピークテキストがリセットされResetRevisionが更新されること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = true,
            SpectrumDisplayMode = SpectrumDisplayMode.MidSide
        };
        sut.SetPlayingState(true);

        Assert.True(sut.PollSpectrumOnce());
        int resetRevisionBefore = sut.SpectrumResetRevision;
        Assert.NotEqual("PEAK --", sut.PeakFrequencyText);
        Assert.Contains(sut.SpectrumCurrentBars, v => v > 0.0);

        // Act
        sut.ResetSpectrum();

        // Assert
        Assert.Equal("PEAK --", sut.PeakFrequencyText);
        Assert.All(sut.SpectrumCurrentBars, v => Assert.Equal(0.0, v));
        Assert.All(sut.SpectrumMidBars, v => Assert.Equal(0.0, v));
        Assert.True(sut.SpectrumResetRevision > resetRevisionBefore);
        Assert.Equal("+0.00", sut.PhaseCorrelationText);
        Assert.Equal("-∞", sut.PeakDbText);
        Assert.Equal("-- dB", sut.CrestFactorText);
        Assert.Equal("--", sut.CrestFactorStatus);
        Assert.Equal("--.- LUFS", sut.MomentaryLufsText);
    }

    /// <summary>
    /// ClassifyCrestFactorStatus が WIDE / NORM / LOUD / -- を仕様境界通りに判定することを検証します。
    /// </summary>
    [Theory]
    [InlineData(12.2, true, "WIDE")]
    [InlineData(11.0, true, "WIDE")]
    [InlineData(10.9, true, "NORM")]
    [InlineData(8.0, true, "NORM")]
    [InlineData(7.9, true, "LOUD")]
    [InlineData(3.0, true, "LOUD")]
    [InlineData(12.0, false, "--")]
    [InlineData(0.0, true, "--")]
    public void ClassifyCrestFactorStatus_境界値入力時_期待する状態バッジを返すこと(double crestDb, bool isActive, string expected)
    {
        // Act
        string actual = SpectrumAnalyzerViewModel.ClassifyCrestFactorStatus(crestDb, isActive);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// FormatPhaseCorrelation が符号付き小数 2 桁の等幅表示文字列へ整形されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0.78, "+0.78")]
    [InlineData(-0.42, "-0.42")]
    [InlineData(0.0, "+0.00")]
    [InlineData(1.5, "+1.00")]
    [InlineData(-1.5, "-1.00")]
    [InlineData(double.NaN, "+0.00")]
    public void FormatPhaseCorrelation_各種相関値入力時_期待する符号付き文字列を返すこと(double correlation, string expected)
    {
        // Act
        string actual = SpectrumAnalyzerViewModel.FormatPhaseCorrelation(correlation);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// PollSpectrumOnce で左ペイン計測値および LUFS/CLIP が更新され、ResetAudioClipCountCommand で CLIP カウンタが 0 にリセットされることを検証します。
    /// </summary>
    [Fact]
    public void LeftPaneMetersAndClipReset_再生ポーリングとリセットコマンド実行時_計測値更新とCLIPリセットが動作すること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService { SimulatedClipCount = 4 };
        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = true
        };
        sut.SetPlayingState(true);

        // Act: 1 フレーム目（_telemetryTextThrottleCounter == 0 でテキスト即時更新）
        Assert.True(sut.PollSpectrumOnce());

        // Assert: 左ペイン計測値およびヘッダー LUFS / CLIP が反映されること
        Assert.True(sut.PeakLeftScale > 0.0);
        Assert.True(sut.PeakRightScale > 0.0);
        Assert.True(sut.RmsLeftScale > 0.0);
        Assert.True(sut.PhasePositiveScale > 0.0);
        Assert.NotEqual("-∞", sut.PeakDbText);
        Assert.NotEqual("--.- LUFS", sut.MomentaryLufsText);
        Assert.Equal(4L, sut.AudioClipCount);
        Assert.True(sut.HasAudioClip);
        Assert.Equal("CLIP 4", sut.ClipCountText);

        // Act: CLIP リセットコマンド実行
        sut.ResetAudioClipCountCommand.Execute(null);

        // Assert
        Assert.Equal(1, stubAudio.ResetClipCallCount);
        Assert.Equal(0L, sut.AudioClipCount);
        Assert.False(sut.HasAudioClip);
        Assert.Equal("CLIP 0", sut.ClipCountText);
    }

    /// <summary>
    /// 再生中から停止・一時停止（SetPlayingState(false)）へ遷移した際、左ペインのメーター・数値・LUFS・ゴニオメーターが即座にリセットされることを検証します。
    /// </summary>
    [Fact]
    public void SetPlayingState_Falseへ遷移時_左ペインメーターとLUFSとResetRevisionがリセットされること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = true
        };
        sut.SetPlayingState(true);

        Assert.True(sut.PollSpectrumOnce());
        int resetRevisionBefore = sut.SpectrumResetRevision;
        Assert.True(sut.PeakLeftScale > 0.0);
        Assert.True(sut.PeakHoldLeftOffsetY < 0.0);

        // Act
        sut.SetPlayingState(false);

        // Assert
        Assert.Equal(0.0, sut.PeakLeftScale);
        Assert.Equal(0.0, sut.PeakRightScale);
        Assert.Equal(0.0, sut.PeakHoldLeftOffsetY);
        Assert.Equal(0.0, sut.PeakHoldRightOffsetY);
        Assert.Equal("+0.00", sut.PhaseCorrelationText);
        Assert.Equal("-∞", sut.PeakDbText);
        Assert.Equal("--.- LUFS", sut.MomentaryLufsText);
        Assert.Equal("--", sut.SignalSourceLabel);
        Assert.Equal("0.0 dB", sut.LimiterGrText);
        Assert.Equal("-- Hz", sut.SpectralCentroidText);
        Assert.Equal("0%", sut.LowBandPercentText);
        Assert.True(sut.SpectrumResetRevision > resetRevisionBefore);
    }

    /// <summary>
    /// FormatSignalPathDisplay が BIT-EXACT / RESAMPLED / DSP / DoP / Empty の各状態を正しく整形することを検証します。
    /// </summary>
    [Fact]
    public void FormatSignalPathDisplay_各パイプライン状態入力時_期待するラベルとバッジを返すこと()
    {
        // Arrange
        var bitExactInfo = new AudioSignalPathInfo(
            sourceFormatLabel: "FLAC 96k/24b",
            sourceSampleRate: 96000,
            sourceBitDepth: 24,
            sourceChannels: 2,
            bitrateKbps: 2800,
            isResampled: false,
            dspSampleRate: 96000,
            isEqualizerActive: false,
            equalizerPreampDb: 0.0f,
            isLimiterEnabled: false,
            isPeakNormalizationActive: false,
            outputModeLabel: "WASAPI Exclusive",
            outputDeviceName: "USB DAC",
            outputSampleRate: 96000,
            outputLatencyMs: 50,
            isBitExact: true,
            limiterGainReductionDb: 0.0f,
            clipCount: 0L);

        var resampledInfo = bitExactInfo with
        {
            IsResampled = true,
            IsBitExact = false,
            IsEqualizerActive = true,
            EqualizerPreampDb = 1.5f,
            OutputModeLabel = "WASAPI Shared"
        };

        var limiterOnlyInfo = bitExactInfo with
        {
            IsBitExact = false,
            IsEqualizerActive = false,
            EqualizerPreampDb = 0.0f,
            IsLimiterEnabled = true,
            IsPeakNormalizationActive = false
        };

        var normOnlyInfo = bitExactInfo with
        {
            IsBitExact = false,
            IsEqualizerActive = false,
            EqualizerPreampDb = 0.0f,
            IsLimiterEnabled = false,
            IsPeakNormalizationActive = true
        };

        var limiterAndNormInfo = bitExactInfo with
        {
            IsBitExact = false,
            IsEqualizerActive = false,
            EqualizerPreampDb = 0.0f,
            IsLimiterEnabled = true,
            IsPeakNormalizationActive = true
        };

        var dopInfo = bitExactInfo with
        {
            OutputModeLabel = "WASAPI DoP"
        };

        // Act
        var resBitExact = SpectrumAnalyzerViewModel.FormatSignalPathDisplay(bitExactInfo);
        var resResampled = SpectrumAnalyzerViewModel.FormatSignalPathDisplay(resampledInfo);
        var resLimiterOnly = SpectrumAnalyzerViewModel.FormatSignalPathDisplay(limiterOnlyInfo);
        var resNormOnly = SpectrumAnalyzerViewModel.FormatSignalPathDisplay(normOnlyInfo);
        var resLimiterAndNorm = SpectrumAnalyzerViewModel.FormatSignalPathDisplay(limiterAndNormInfo);
        var resDop = SpectrumAnalyzerViewModel.FormatSignalPathDisplay(dopInfo);
        var resEmpty = SpectrumAnalyzerViewModel.FormatSignalPathDisplay(AudioSignalPathInfo.Empty);

        // Assert
        Assert.Equal("FLAC 96k/24b", resBitExact.SourceLabel);
        Assert.Equal("EQ Bypass", resBitExact.DspLabel);
        Assert.Equal("WASAPI Ex", resBitExact.OutputLabel);
        Assert.Equal("BIT-EXACT", resBitExact.BadgeText);
        Assert.True(resBitExact.IsBitExact);
        Assert.False(resBitExact.IsResampled);
        Assert.Contains("USB DAC", resBitExact.ToolTip);

        Assert.Equal("EQ +1.5dB", resResampled.DspLabel);
        Assert.Equal("WASAPI Shared", resResampled.OutputLabel);
        Assert.Equal("RESAMPLED", resResampled.BadgeText);
        Assert.False(resResampled.IsBitExact);
        Assert.True(resResampled.IsResampled);

        Assert.Equal("Limiter", resLimiterOnly.DspLabel);
        Assert.Equal("DSP", resLimiterOnly.BadgeText);

        Assert.Equal("Norm", resNormOnly.DspLabel);
        Assert.Equal("DSP", resNormOnly.BadgeText);

        Assert.Equal("Lim+Norm", resLimiterAndNorm.DspLabel);
        Assert.Equal("DSP", resLimiterAndNorm.BadgeText);

        Assert.Equal("DoP Bypass", resDop.DspLabel);
        Assert.Equal("DoP", resDop.OutputLabel);

        Assert.Equal("--", resEmpty.SourceLabel);
        Assert.Equal(string.Empty, resEmpty.BadgeText);
    }

    /// <summary>
    /// リミッター GR の消費型 API が 10fps テキスト間引きフレーム中にピーク値を返した場合でも
    /// 次のテキスト更新フレームへ最大減衰量が取りこぼされず反映され、その後リセットされることを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_間引きフレーム中にGRピークが発生した場合_次回のテキスト更新へ取りこぼさず反映されること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(-4.5f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(-1.2f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);

        using var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _settingsServiceMock.Object)
        {
            IsSpectrumVisible = true
        };
        sut.SetPlayingState(true);

        // Act & Assert
        Assert.True(sut.PollSpectrumOnce()); // Frame 0 (text update)
        Assert.Equal("0.0 dB", sut.LimiterGrText);

        Assert.True(sut.PollSpectrumOnce()); // Frame 1 (throttled: -4.5 dB accumulated)
        Assert.True(sut.PollSpectrumOnce()); // Frame 2 (throttled: -1.2 dB, min stays -4.5 dB)
        Assert.True(sut.PollSpectrumOnce()); // Frame 3 (text update: reports -4.5 dB and clears accumulator)
        Assert.Equal("-4.5 dB", sut.LimiterGrText);

        Assert.True(sut.PollSpectrumOnce()); // Frame 4
        Assert.True(sut.PollSpectrumOnce()); // Frame 5
        Assert.True(sut.PollSpectrumOnce()); // Frame 6 (text update: returns to 0.0 dB)
        Assert.Equal("0.0 dB", sut.LimiterGrText);
    }

    /// <summary>
    /// FormatSpectralCentroid が kHz / Hz / 無効値を仕様通り整形することを検証します。
    /// </summary>
    [Theory]
    [InlineData(1840.0, "1.84 kHz")]
    [InlineData(640.0, "640 Hz")]
    [InlineData(0.0, "-- Hz")]
    [InlineData(double.NaN, "-- Hz")]
    public void FormatSpectralCentroid_周波数入力時_期待する表示文字列を返すこと(double centroidHz, string expected)
    {
        // Act
        string actual = SpectrumAnalyzerViewModel.FormatSpectralCentroid(centroidHz);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// スペクトラム表示カスタマイズ設定が LoadSettings から復元され、変更時に UpdateSettings へ永続化されることを検証します。
    /// </summary>
    [Fact]
    public void スペクトラム表示設定_起動時復元と変更時の永続化が正しく動作すること()
    {
        // Arrange
        var storedSettings = new UiSettings
        {
            SpectrumDisplayMode = "MidSide",
            ShowSpectrumPeakHold = false,
            ShowSpectrumDbGrid = false,
            ShowSpectrumHeaderTelemetry = false,
            ShowSpectrumLeftMeters = false,
            ShowSpectrumRightTelemetry = false
        };
        var settingsMock = new Mock<IUiSettingsService>();
        settingsMock.Setup(s => s.LoadSettings()).Returns(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(action => action(storedSettings));

        using var sut = new SpectrumAnalyzerViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            settingsMock.Object);

        // Assert: 起動時に保存済み設定が復元されること
        Assert.Equal(SpectrumDisplayMode.MidSide, sut.SpectrumDisplayMode);
        Assert.False(sut.ShowPeakHold);
        Assert.False(sut.ShowDbGrid);
        Assert.False(sut.ShowSpectrumHeaderTelemetry);
        Assert.False(sut.ShowSpectrumLeftMeters);
        Assert.False(sut.ShowSpectrumRightTelemetry);

        // Act: 表示設定を変更
        sut.SpectrumDisplayMode = SpectrumDisplayMode.Spectrogram;
        sut.ShowPeakHold = true;
        sut.ShowSpectrumRightTelemetry = true;

        // Assert: UpdateSettings 経由で永続化されること
        Assert.Equal("Spectrogram", storedSettings.SpectrumDisplayMode);
        Assert.True(storedSettings.ShowSpectrumPeakHold);
        Assert.True(storedSettings.ShowSpectrumRightTelemetry);
    }

    /// <summary>
    /// SpectrumBackgroundOpacity が起動時に復元され、変更時に 0.0〜1.0 へクランプ・オーバーレイ不透明度即時連動・
    /// 連続変更の非同期デバウンス集約保存（UpdateSettingsAsync）および Dispose 時フラッシュ（UpdateSettings）が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task SpectrumBackgroundOpacity_起動時復元とクランプおよびオーバーレイ不透明度算出とデバウンス永続化が正しく動作すること()
    {
        // Arrange
        var storedSettings = new UiSettings
        {
            SpectrumBackgroundOpacity = 0.6
        };
        int asyncSaveCount = 0;
        var asyncSaveCompleted = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var settingsMock = new Mock<IUiSettingsService>();
        settingsMock.Setup(s => s.LoadSettings()).Returns(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(action => action(storedSettings));
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Action<UiSettings>>(), It.IsAny<CancellationToken>()))
            .Returns<Action<UiSettings>, CancellationToken>((action, _) =>
            {
                Interlocked.Increment(ref asyncSaveCount);
                action(storedSettings);
                asyncSaveCompleted.TrySetResult(storedSettings.SpectrumBackgroundOpacity);
                return Task.CompletedTask;
            });

        var sut = new SpectrumAnalyzerViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            settingsMock.Object);

        try
        {
            var notifiedProperties = new List<string?>();
            sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

            // Assert 1: 起動時復元とオーバーレイ不透明度
            Assert.Equal(0.6, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(0.4, sut.SpectrumBackgroundOverlayOpacity, precision: 6);

            // Act & Assert 2: 連続ドラッグ相当の更新で UI プロパティは即時反映・クランプされ、同期保存は発火せず非同期保存へ 1 回に集約されること
            sut.SpectrumBackgroundOpacity = -0.25;
            Assert.Equal(0.0, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(1.0, sut.SpectrumBackgroundOverlayOpacity, precision: 6);

            sut.SpectrumBackgroundOpacity = 0.45;
            sut.SpectrumBackgroundOpacity = 0.85;
            sut.SpectrumBackgroundOpacity = 1.5;
            Assert.Equal(1.0, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(0.0, sut.SpectrumBackgroundOverlayOpacity, precision: 6);
            Assert.Contains(nameof(SpectrumAnalyzerViewModel.SpectrumBackgroundOpacity), notifiedProperties);
            Assert.Contains(nameof(SpectrumAnalyzerViewModel.SpectrumBackgroundOverlayOpacity), notifiedProperties);
            settingsMock.Verify(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()), Times.Never);

            double persistedValue = await asyncSaveCompleted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1.0, persistedValue, precision: 6);
            Assert.Equal(1, Volatile.Read(ref asyncSaveCount));

            // Act & Assert 3: NaN 指定時は既定値へフォールバックし、デバウンス完了前に Dispose した場合は同期フラッシュで保存されること
            sut.SpectrumBackgroundOpacity = double.NaN;
            Assert.Equal(UiSettings.DefaultSpectrumBackgroundOpacity, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(1.0 - UiSettings.DefaultSpectrumBackgroundOpacity, sut.SpectrumBackgroundOverlayOpacity, precision: 6);

            sut.Dispose();
            Assert.Equal(UiSettings.DefaultSpectrumBackgroundOpacity, storedSettings.SpectrumBackgroundOpacity, precision: 6);
            settingsMock.Verify(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()), Times.Once);
        }
        finally
        {
            sut.Dispose();
        }
    }

    /// <summary>
    /// Dispose 呼び出し時に 30fps タイマーが停止し、以降の PollSpectrumOnce がスキップされ、未保存のデバウンス設定が即時フラッシュされることを検証します。
    /// </summary>
    [Fact]
    public void Dispose_再生中かつ未保存設定ありの時_タイマー停止とPoll無効化および設定フラッシュが実行されること()
    {
        // Arrange
        var storedSettings = new UiSettings();
        var settingsMock = new Mock<IUiSettingsService>();
        settingsMock.Setup(s => s.LoadSettings()).Returns(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(action => action(storedSettings));

        using var stubAudio = new StubPullSpectrumAudioService();
        var sut = new SpectrumAnalyzerViewModel(
            stubAudio,
            _audioEngineMock.Object,
            settingsMock.Object)
        {
            IsSpectrumVisible = true
        };
        sut.SetPlayingState(true);
        Assert.True(sut.IsSpectrumTimerRunning);

        sut.SpectrumBackgroundOpacity = 0.75;

        // Act
        sut.Dispose();

        // Assert
        Assert.False(sut.IsSpectrumTimerRunning);
        Assert.False(sut.PollSpectrumOnce());
        Assert.Equal(0.75, storedSettings.SpectrumBackgroundOpacity, precision: 6);
        settingsMock.Verify(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()), Times.Once);
    }

    private sealed class StubPullSpectrumAudioService : IAudioService
    {
        public int PullCallCount { get; private set; }
        public int MidSidePullCallCount { get; private set; }
        public int ResetClipCallCount { get; private set; }
        public long SimulatedClipCount { get; set; }

        public event Action<Track?>? TrackChanged { add { } remove { } }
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

        public IReadOnlyList<Track> UserQueue => Array.Empty<Track>();
        public IReadOnlyList<Track> AlbumQueue => Array.Empty<Track>();
        public Track? CurrentTrack => null;
        public bool IsPlaying => true;
        public bool IsPaused => false;
        public bool IsShuffleEnabled { get; set; }
        public bool IsRepeatEnabled { get; set; }
        public TimeSpan CurrentTime => TimeSpan.Zero;
        public TimeSpan TotalTime => TimeSpan.Zero;
        public float Volume { get; set; } = 0.5f;
        public float[] Frequencies => Array.Empty<float>();

        public bool TryGetLatestFftMagnitudes(double[] destination, out int sampleRate)
        {
            PullCallCount++;
            sampleRate = 44100;
            Array.Clear(destination);
            if (destination.Length > 23)
            {
                destination[23] = 5.0; // 約 1kHz ピーク
            }

            return true;
        }

        public bool TryGetLatestMidSideFftMagnitudes(Span<double> midDest, Span<double> sideDest, out int sampleRate)
        {
            MidSidePullCallCount++;
            sampleRate = 44100;
            midDest.Clear();
            sideDest.Clear();
            if (midDest.Length > 23)
            {
                midDest[23] = 4.0;
                sideDest[23] = 1.5;
            }

            return true;
        }

        public bool TryGetLatestStereoSamples(Span<float> leftDest, Span<float> rightDest, out int sampleRate)
        {
            sampleRate = 44100;
            int len = Math.Min(leftDest.Length, rightDest.Length);
            for (int i = 0; i < len; i++)
            {
                float s = 0.8f * MathF.Sin(2.0f * MathF.PI * 1000.0f * i / sampleRate);
                leftDest[i] = s;
                rightDest[i] = s;
            }

            return true;
        }

        public Queue<float> SimulatedLimiterGrQueue { get; } = new();

        public AudioSignalPathInfo GetCurrentSignalPathInfo()
        {
            float grDb = SimulatedLimiterGrQueue.Count > 0 ? SimulatedLimiterGrQueue.Dequeue() : 0.0f;
            return AudioSignalPathInfo.Empty with
            {
                ClipCount = SimulatedClipCount,
                LimiterGainReductionDb = grDb
            };
        }

        public void ResetAudioClipCount()
        {
            ResetClipCallCount++;
            SimulatedClipCount = 0;
        }

        public void ClearQueue() { }
        public void ClearUserQueue() { }
        public void MoveUserQueueItem(int fromIndex, int toIndex) { }
        public void MoveAlbumQueueItem(int fromIndex, int toIndex) { }
        public void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex) { }
        public void SetPlaylist(List<Track> tracks, Track? startTrack = null) { }
        public void EnqueueTracks(IReadOnlyList<Track> tracks, bool playNext) { }
        public void RemoveTrack(Track track) { }
        public void PlayTrack(Track track) { }
        public void PlayTrack(Track track, bool insertAtBeginning) { }
        public Task<bool> PlayTrackAsync(Track track, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<Track?> PlayPlaylistAsync(IReadOnlyList<Track> tracks, Track? startTrack = null, bool? shuffle = null, bool? repeat = null, string? sourceName = null, int? startTrackIndex = null, CancellationToken cancellationToken = default) => Task.FromResult<Track?>(null);
        public void TogglePlayPause() { }
        public bool Pause() => false;
        public Task<bool> ResumeAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public void Next() { }
        public Task<NextTrackResult> NextAsync(CancellationToken cancellationToken = default) => Task.FromResult(NextTrackResult.StoppedAtEnd);
        public void Previous() { }
        public Task<bool> PreviousAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public void Stop(bool internalStop = false) { }
        public void SeekTo(double percentage) { }
        public void PauseForSeek() { }
        public void ResumeAfterSeek() { }
        public void SetGain(int bandIndex, float gain) { }
        public void UpdateAudioProperties(int sampleRate, int bufferSizeMs) { }
        public void Dispose() { }
    }
}
