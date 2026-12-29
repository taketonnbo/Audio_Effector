using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// スペクトラムアナライザの FFT／ステレオ解析・描画バッファ管理・表示設定・デバウンス永続化を担当する専門 ViewModel。
/// 再生制御／再生キュー責務（<see cref="PlayerControlViewModel"/>）から分離され、再生状態変化およびトラック切替通知のみを疎結合に受け取ります。
/// </summary>
public class SpectrumAnalyzerViewModel : ViewModelBase, IDisposable
{
    private readonly IAudioService _audioService;
    private readonly IAudioEngine _audioEngine;
    private readonly IUiSettingsService _uiSettingsService;
    private readonly ISpectrumCalculator _spectrumCalculator;
    private readonly IAudioAnalysisCalculator _audioAnalysisCalculator;
    private readonly DispatcherTimer _spectrumTimer;

    // スペクトラムアナライザー設定
    private const int SpectrumFftMagnitudeLength = 512;
    private const int SpectrumBarCount = SpectrumCalculator.DEFAULT_BAR_COUNT;
    private const double SpectrumBassScale = 0.55;
    private const double SpectrumMidScale = 0.90;
    private const double SpectrumTrebleScale = 2.90;
    private const double SpectrumTrebleTiltDb = 8.5;
    private const double SpectrumSensitivity = 1.65;
    private readonly TimeSpan _spectrumUpdateInterval = TimeSpan.FromMilliseconds(1000.0 / 30.0);
    private readonly double[] _fftMagnitudeBuffer = new double[SpectrumFftMagnitudeLength];
    private readonly double[] _midFftMagnitudeBuffer = new double[SpectrumFftMagnitudeLength];
    private readonly double[] _sideFftMagnitudeBuffer = new double[SpectrumFftMagnitudeLength];
    private readonly double[] _spectrumBarBuffer = new double[SpectrumBarCount];
    private readonly double[] _midBarBuffer = new double[SpectrumBarCount];
    private readonly double[] _sideBarBuffer = new double[SpectrumBarCount];
    private readonly double[] _currentSpectrumBars = new double[SpectrumBarCount];
    private readonly double[] _peakSpectrumBars = new double[SpectrumBarCount];
    private readonly double[] _smoothedMidBars = new double[SpectrumBarCount];
    private readonly double[] _smoothedSideBars = new double[SpectrumBarCount];
    private readonly float[] _stereoLeftBuffer = new float[SpectrumFftMagnitudeLength * 2];
    private readonly float[] _stereoRightBuffer = new float[SpectrumFftMagnitudeLength * 2];

    // 状態・描画フィールド
    private bool _isPlaying;
    private bool _isSpectrumVisible = true;
    private SpectrumDisplayMode _spectrumDisplayMode = SpectrumDisplayMode.Bars;
    private bool _showPeakHold = true;
    private bool _showDbGrid = true;
    private bool _showPeakFrequency = true;
    private bool _showFftSpec = true;
    private string _peakFrequencyText = "PEAK --";
    private string _fftSpecText = "FFT 1024pt · Hamming";
    private string _topFrequencyLabel = "16kHz";
    private int _lastFftSampleRate;
    private int _spectrumFrameRevision;
    private int _spectrumResetRevision;
    private int _telemetryTextThrottleCounter;
    private float _pendingLimiterGrTextDb;
    private double _phaseCorrelation;
    private double _phasePositiveScale;
    private double _phaseNegativeScale;
    private bool _isPhaseNegative;
    private string _phaseCorrelationText = "+0.00";
    private double _peakLeftScale;
    private double _peakRightScale;
    private double _rmsLeftScale;
    private double _rmsRightScale;
    private double _peakHoldLeftScale;
    private double _peakHoldRightScale;
    private int _peakHoldLeftCount;
    private int _peakHoldRightCount;
    private string _peakDbText = "-∞";
    private string _rmsDbText = "-∞";
    private double _crestFactorDb;
    private string _crestFactorText = "-- dB";
    private string _crestFactorStatus = "--";
    private string _momentaryLufsText = "--.- LUFS";
    private long _audioClipCount;
    private string _clipCountText = "CLIP 0";
    private static readonly TimeSpan SpectrumBackgroundOpacityPersistDebounceDelay = TimeSpan.FromMilliseconds(200);
    private readonly object _spectrumPersistLock = new();
    private CancellationTokenSource? _spectrumPersistDebounceCts;
    private bool _hasPendingSpectrumSettingsPersist;
    private bool _showSpectrumHeaderTelemetry = true;
    private bool _showSpectrumLeftMeters = true;
    private bool _showSpectrumRightTelemetry = true;
    private double _spectrumBackgroundOpacity = UiSettings.DefaultSpectrumBackgroundOpacity;
    private bool _isSpectrumSettingsPopupOpen;
    private bool _isLoadingSpectrumSettings;
    private string _signalSourceLabel = "--";
    private string _signalDspLabel = "--";
    private string _signalOutputLabel = "--";
    private string _signalPathBadgeText = string.Empty;
    private bool _isSignalPathBitExact;
    private bool _isSignalPathResampled;
    private string _signalPathDetailToolTip = string.Empty;
    private double _limiterGrScale;
    private string _limiterGrText = "0.0 dB";
    private bool _isLimiterGrActive;
    private string _spectralCentroidText = "-- Hz";
    private double _lowBandRatio;
    private double _midBandRatio;
    private double _highBandRatio;
    private string _lowBandPercentText = "0%";
    private string _midBandPercentText = "0%";
    private string _highBandPercentText = "0%";
    private GridLength _lowBandGridLength = new(1, GridUnitType.Star);
    private GridLength _midBandGridLength = new(1, GridUnitType.Star);
    private GridLength _highBandGridLength = new(1, GridUnitType.Star);
    private DateTime _lastSpectrumUpdateTime = DateTime.MinValue;
    private int _spectrumGeneration;
    private volatile bool _isWindowMinimized;
    private volatile bool _disposed;

    #region 公開プロパティ・コマンド

    /// <summary>
    /// スペクトラムバーの描画値コレクション（64バンド）
    /// </summary>
    public ObservableCollection<SpectrumBarItem> SpectrumValues { get; } = new();

    /// <summary>
    /// 現在の再生状態（再生中フラグ）
    /// </summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        private set => SetProperty(ref _isPlaying, value);
    }

    /// <summary>
    /// スペクトラムアナライザーが表示されているかどうか
    /// </summary>
    public bool IsSpectrumVisible
    {
        get => _isSpectrumVisible;
        set
        {
            if (SetProperty(ref _isSpectrumVisible, value))
            {
                UpdateSpectrumTimerState();
            }
        }
    }

    /// <summary>
    /// スペクトラムアナライザーを表示するコマンド
    /// </summary>
    public ICommand SwitchToSpectrumCommand { get; }

    /// <summary>
    /// スペクトラムアナライザーの表示状態を切り替えるコマンド
    /// </summary>
    public ICommand ToggleSpectrumCommand { get; }

    /// <summary>
    /// スペクトラム表示モード（Bars / MidSide / Spectrogram）を切り替えるコマンド
    /// </summary>
    public ICommand SetSpectrumDisplayModeCommand { get; }

    /// <summary>
    /// ピークホールド残像キャップの表示を切り替えるコマンド
    /// </summary>
    public ICommand TogglePeakHoldCommand { get; }

    /// <summary>
    /// dB 水平グリッド線の表示を切り替えるコマンド
    /// </summary>
    public ICommand ToggleDbGridCommand { get; }

    /// <summary>
    /// オーディオ出力の 0 dBFS 超過クリップカウンタを 0 にリセットするコマンド
    /// </summary>
    public ICommand ResetAudioClipCountCommand { get; }

    /// <summary>
    /// 中央スペクトラムの表示モード（Bars / MidSide / Spectrogram）
    /// </summary>
    public SpectrumDisplayMode SpectrumDisplayMode
    {
        get => _spectrumDisplayMode;
        set
        {
            if (SetProperty(ref _spectrumDisplayMode, value))
            {
                OnPropertyChanged(nameof(IsBarsMode));
                OnPropertyChanged(nameof(IsMidSideMode));
                OnPropertyChanged(nameof(IsSpectrogramMode));
                SpectrumFrameRevision++;
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// 64-Bar モードが選択されているかどうか
    /// </summary>
    public bool IsBarsMode => _spectrumDisplayMode == SpectrumDisplayMode.Bars;

    /// <summary>
    /// Mid/Side モードが選択されているかどうか
    /// </summary>
    public bool IsMidSideMode => _spectrumDisplayMode == SpectrumDisplayMode.MidSide;

    /// <summary>
    /// スペクトログラム（ウォーターフォール）モードが選択されているかどうか
    /// </summary>
    public bool IsSpectrogramMode => _spectrumDisplayMode == SpectrumDisplayMode.Spectrogram;

    /// <summary>
    /// ピークホールド残像キャップを表示するかどうか
    /// </summary>
    public bool ShowPeakHold
    {
        get => _showPeakHold;
        set
        {
            if (SetProperty(ref _showPeakHold, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// dB 水平グリッド線を表示するかどうか
    /// </summary>
    public bool ShowDbGrid
    {
        get => _showDbGrid;
        set
        {
            if (SetProperty(ref _showDbGrid, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// ヘッダーに支配周波数および音階名を表示するかどうか
    /// </summary>
    public bool ShowPeakFrequency
    {
        get => _showPeakFrequency;
        set => SetProperty(ref _showPeakFrequency, value);
    }

    /// <summary>
    /// ヘッダーに FFT 解析スペックを表示するかどうか
    /// </summary>
    public bool ShowFftSpec
    {
        get => _showFftSpec;
        set => SetProperty(ref _showFftSpec, value);
    }

    /// <summary>
    /// ヘッダー表示用の支配周波数・音階名テキスト（例: "PEAK 440.2 Hz (A4)"）
    /// </summary>
    public string PeakFrequencyText
    {
        get => _peakFrequencyText;
        private set => SetProperty(ref _peakFrequencyText, value);
    }

    /// <summary>
    /// ヘッダー表示用の FFT 解析スペックテキスト（例: "FFT 1024pt · Hamming · 44.1kHz"）
    /// </summary>
    public string FftSpecText
    {
        get => _fftSpecText;
        private set => SetProperty(ref _fftSpecText, value);
    }

    /// <summary>
    /// 周波数軸右端の最大周波数ラベル（通常 "16kHz"、ハイレゾ時 "20kHz"）
    /// </summary>
    public string TopFrequencyLabel
    {
        get => _topFrequencyLabel;
        private set => SetProperty(ref _topFrequencyLabel, value);
    }

    /// <summary>
    /// カスタムスペクトラム描画コントロールの再描画トリガー用フレームリビジョン
    /// </summary>
    public int SpectrumFrameRevision
    {
        get => _spectrumFrameRevision;
        private set => SetProperty(ref _spectrumFrameRevision, value);
    }

    /// <summary>
    /// ウォーターフォール等の履歴バッファクリア用リセットリビジョン
    /// </summary>
    public int SpectrumResetRevision
    {
        get => _spectrumResetRevision;
        private set => SetProperty(ref _spectrumResetRevision, value);
    }

    /// <summary>
    /// スムージング済みの 64 バンド現在値配列（カスタムコントロール描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumCurrentBars => _currentSpectrumBars;

    /// <summary>
    /// 64 バンドのピークホールド値配列（カスタムコントロール描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumPeakBars => _peakSpectrumBars;

    /// <summary>
    /// スムージング済みの 64 バンド Mid 成分配列（Mid/Side モード描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumMidBars => _smoothedMidBars;

    /// <summary>
    /// スムージング済みの 64 バンド Side 成分配列（Mid/Side モード描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumSideBars => _smoothedSideBars;

    /// <summary>
    /// 左チャネル波形配列（ゴニオメーター描画用・事前確保再利用）
    /// </summary>
    public float[] StereoLeftSamples => _stereoLeftBuffer;

    /// <summary>
    /// 右チャネル波形配列（ゴニオメーター描画用・事前確保再利用）
    /// </summary>
    public float[] StereoRightSamples => _stereoRightBuffer;

    /// <summary>
    /// ステレオ位相相関値（-1.0 ～ +1.0）
    /// </summary>
    public double PhaseCorrelation
    {
        get => _phaseCorrelation;
        private set => SetProperty(ref _phaseCorrelation, value);
    }

    /// <summary>
    /// 位相相関バーの正相側スケール値（0.0 ～ 1.0）
    /// </summary>
    public double PhasePositiveScale
    {
        get => _phasePositiveScale;
        private set => SetProperty(ref _phasePositiveScale, value);
    }

    /// <summary>
    /// 位相相関バーの逆相側スケール値（0.0 ～ 1.0）
    /// </summary>
    public double PhaseNegativeScale
    {
        get => _phaseNegativeScale;
        private set => SetProperty(ref _phaseNegativeScale, value);
    }

    /// <summary>
    /// 位相相関が負（逆相傾向）かどうか
    /// </summary>
    public bool IsPhaseNegative
    {
        get => _isPhaseNegative;
        private set => SetProperty(ref _isPhaseNegative, value);
    }

    /// <summary>
    /// 位相相関の表示文字列（例: "+0.78"）
    /// </summary>
    public string PhaseCorrelationText
    {
        get => _phaseCorrelationText;
        private set => SetProperty(ref _phaseCorrelationText, value);
    }

    /// <summary>
    /// 左チャネルピークメーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakLeftScale
    {
        get => _peakLeftScale;
        private set => SetProperty(ref _peakLeftScale, value);
    }

    /// <summary>
    /// 右チャネルピークメーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakRightScale
    {
        get => _peakRightScale;
        private set => SetProperty(ref _peakRightScale, value);
    }

    /// <summary>
    /// 左チャネル RMS メーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double RmsLeftScale
    {
        get => _rmsLeftScale;
        private set => SetProperty(ref _rmsLeftScale, value);
    }

    /// <summary>
    /// 右チャネル RMS メーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double RmsRightScale
    {
        get => _rmsRightScale;
        private set => SetProperty(ref _rmsRightScale, value);
    }

    /// <summary>
    /// 左チャネルピークホールドラインの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakHoldLeftScale
    {
        get => _peakHoldLeftScale;
        private set => SetProperty(ref _peakHoldLeftScale, value);
    }

    /// <summary>
    /// 右チャネルピークホールドラインの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakHoldRightScale
    {
        get => _peakHoldRightScale;
        private set => SetProperty(ref _peakHoldRightScale, value);
    }

    /// <summary>
    /// 左チャネルピークホールド水平ライン（2px）の Y オフセット（96px メータートラック基準）
    /// </summary>
    public double PeakHoldLeftOffsetY => -(_peakHoldLeftScale * 94.0);

    /// <summary>
    /// 右チャネルピークホールド水平ライン（2px）の Y オフセット（96px メータートラック基準）
    /// </summary>
    public double PeakHoldRightOffsetY => -(_peakHoldRightScale * 94.0);

    /// <summary>
    /// 最新ピークレベル表示テキスト（dBFS）
    /// </summary>
    public string PeakDbText
    {
        get => _peakDbText;
        private set => SetProperty(ref _peakDbText, value);
    }

    /// <summary>
    /// 最新 RMS レベル表示テキスト（dBFS）
    /// </summary>
    public string RmsDbText
    {
        get => _rmsDbText;
        private set => SetProperty(ref _rmsDbText, value);
    }

    /// <summary>
    /// クレストファクター（DR: dB）
    /// </summary>
    public double CrestFactorDb
    {
        get => _crestFactorDb;
        private set => SetProperty(ref _crestFactorDb, value);
    }

    /// <summary>
    /// クレストファクター表示テキスト（例: "12.2 dB"）
    /// </summary>
    public string CrestFactorText
    {
        get => _crestFactorText;
        private set => SetProperty(ref _crestFactorText, value);
    }

    /// <summary>
    /// クレストファクター状態バッジ（WIDE / NORM / LOUD / --）
    /// </summary>
    public string CrestFactorStatus
    {
        get => _crestFactorStatus;
        private set => SetProperty(ref _crestFactorStatus, value);
    }

    /// <summary>
    /// ヘッダー表示用の Momentary LUFS テキスト（例: "-14.2 LUFS"）
    /// </summary>
    public string MomentaryLufsText
    {
        get => _momentaryLufsText;
        private set => SetProperty(ref _momentaryLufsText, value);
    }

    /// <summary>
    /// 0 dBFS 超過累計クリップ回数
    /// </summary>
    public long AudioClipCount
    {
        get => _audioClipCount;
        private set
        {
            if (SetProperty(ref _audioClipCount, value))
            {
                OnPropertyChanged(nameof(HasAudioClip));
                ClipCountText = $"CLIP {value}";
            }
        }
    }

    /// <summary>
    /// クリップが発生しているかどうか（1 回以上で警告ハイライト）
    /// </summary>
    public bool HasAudioClip => _audioClipCount > 0;

    /// <summary>
    /// ヘッダー表示用の CLIP カウンタテキスト（例: "CLIP 0"）
    /// </summary>
    public string ClipCountText
    {
        get => _clipCountText;
        private set => SetProperty(ref _clipCountText, value);
    }

    /// <summary>
    /// ヘッダー計測表示（支配周波数・FFTスペック・LUFS/CLIP）を表示するかどうか（永続化対象）
    /// </summary>
    public bool ShowSpectrumHeaderTelemetry
    {
        get => _showSpectrumHeaderTelemetry;
        set
        {
            if (SetProperty(ref _showSpectrumHeaderTelemetry, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// 左ペイン計測パネル（ゴニオメーター・位相相関・Peak/RMS・DR）を表示するかどうか（永続化対象）
    /// </summary>
    public bool ShowSpectrumLeftMeters
    {
        get => _showSpectrumLeftMeters;
        set
        {
            if (SetProperty(ref _showSpectrumLeftMeters, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// 右ペイン（シグナルパス・リミッターGR・スペクトル重心・3帯域比率）を表示するかどうか（永続化対象）
    /// </summary>
    public bool ShowSpectrumRightTelemetry
    {
        get => _showSpectrumRightTelemetry;
        set
        {
            if (SetProperty(ref _showSpectrumRightTelemetry, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// スペクトラムドロワー領域の背景画像不透明度（0.0〜1.0、既定: 0.35、永続化対象）
    /// </summary>
    public double SpectrumBackgroundOpacity
    {
        get => _spectrumBackgroundOpacity;
        set
        {
            double normalized = UiSettings.NormalizeSpectrumBackgroundOpacity(value);
            if (SetProperty(ref _spectrumBackgroundOpacity, normalized))
            {
                OnPropertyChanged(nameof(SpectrumBackgroundOverlayOpacity));
                SchedulePersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// スペクトラムドロワー背景オーバーレイの不透明度（0.0〜1.0、背景不透明度 0% で 1.0、100% で 0.0）
    /// </summary>
    public double SpectrumBackgroundOverlayOpacity => Math.Clamp(1.0 - _spectrumBackgroundOpacity, 0.0, 1.0);

    /// <summary>
    /// ドロワーヘッダーのクイック設定ポップアップが開いているかどうか
    /// </summary>
    public bool IsSpectrumSettingsPopupOpen
    {
        get => _isSpectrumSettingsPopupOpen;
        set => SetProperty(ref _isSpectrumSettingsPopupOpen, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の音源フォーマット表示ラベル（例: "FLAC 96k/24b"）
    /// </summary>
    public string SignalSourceLabel
    {
        get => _signalSourceLabel;
        private set => SetProperty(ref _signalSourceLabel, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の DSP 状態表示ラベル（例: "EQ +1.5dB" / "EQ Bypass"）
    /// </summary>
    public string SignalDspLabel
    {
        get => _signalDspLabel;
        private set => SetProperty(ref _signalDspLabel, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の出力モード表示ラベル（例: "WASAPI Ex" / "WASAPI Shared"）
    /// </summary>
    public string SignalOutputLabel
    {
        get => _signalOutputLabel;
        private set => SetProperty(ref _signalOutputLabel, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の状態バッジ文字列（"BIT-EXACT" / "RESAMPLED" / "DSP" / ""）
    /// </summary>
    public string SignalPathBadgeText
    {
        get => _signalPathBadgeText;
        private set => SetProperty(ref _signalPathBadgeText, value);
    }

    /// <summary>
    /// 現在のシグナルパスがビットパーフェクト（BIT-EXACT）かどうか
    /// </summary>
    public bool IsSignalPathBitExact
    {
        get => _isSignalPathBitExact;
        private set => SetProperty(ref _isSignalPathBitExact, value);
    }

    /// <summary>
    /// 現在のシグナルパスがリサンプリング（RESAMPLED）されているかどうか
    /// </summary>
    public bool IsSignalPathResampled
    {
        get => _isSignalPathResampled;
        private set => SetProperty(ref _isSignalPathResampled, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の詳細ツールチップ文字列
    /// </summary>
    public string SignalPathDetailToolTip
    {
        get => _signalPathDetailToolTip;
        private set => SetProperty(ref _signalPathDetailToolTip, value);
    }

    /// <summary>
    /// リミッターゲインリダクション減衰バーのスケール（0.0 ～ 1.0、-12 dB フルスケール）
    /// </summary>
    public double LimiterGrScale
    {
        get => _limiterGrScale;
        private set => SetProperty(ref _limiterGrScale, value);
    }

    /// <summary>
    /// リミッターゲインリダクション表示テキスト（例: "-1.2 dB"）
    /// </summary>
    public string LimiterGrText
    {
        get => _limiterGrText;
        private set => SetProperty(ref _limiterGrText, value);
    }

    /// <summary>
    /// リミッターが現在作動中（GR &lt; -0.05 dB）かどうか
    /// </summary>
    public bool IsLimiterGrActive
    {
        get => _isLimiterGrActive;
        private set => SetProperty(ref _isLimiterGrActive, value);
    }

    /// <summary>
    /// スペクトル重心表示テキスト（例: "1.84 kHz"）
    /// </summary>
    public string SpectralCentroidText
    {
        get => _spectralCentroidText;
        private set => SetProperty(ref _spectralCentroidText, value);
    }

    /// <summary>
    /// 低域（&lt;250Hz）エネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double LowBandRatio
    {
        get => _lowBandRatio;
        private set => SetProperty(ref _lowBandRatio, value);
    }

    /// <summary>
    /// 中域（250Hz–2.5kHz）エネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double MidBandRatio
    {
        get => _midBandRatio;
        private set => SetProperty(ref _midBandRatio, value);
    }

    /// <summary>
    /// 高域（&gt;=2.5kHz）エネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double HighBandRatio
    {
        get => _highBandRatio;
        private set => SetProperty(ref _highBandRatio, value);
    }

    /// <summary>
    /// 低域エネルギー比率パーセントテキスト（例: "34%"）
    /// </summary>
    public string LowBandPercentText
    {
        get => _lowBandPercentText;
        private set => SetProperty(ref _lowBandPercentText, value);
    }

    /// <summary>
    /// 中域エネルギー比率パーセントテキスト（例: "46%"）
    /// </summary>
    public string MidBandPercentText
    {
        get => _midBandPercentText;
        private set => SetProperty(ref _midBandPercentText, value);
    }

    /// <summary>
    /// 高域エネルギー比率パーセントテキスト（例: "20%"）
    /// </summary>
    public string HighBandPercentText
    {
        get => _highBandPercentText;
        private set => SetProperty(ref _highBandPercentText, value);
    }

    /// <summary>
    /// 3 帯域スタックバー用の低域幅比率
    /// </summary>
    public GridLength LowBandGridLength
    {
        get => _lowBandGridLength;
        private set => SetProperty(ref _lowBandGridLength, value);
    }

    /// <summary>
    /// 3 帯域スタックバー用の中域幅比率
    /// </summary>
    public GridLength MidBandGridLength
    {
        get => _midBandGridLength;
        private set => SetProperty(ref _midBandGridLength, value);
    }

    /// <summary>
    /// 3 帯域スタックバー用の高域幅比率
    /// </summary>
    public GridLength HighBandGridLength
    {
        get => _highBandGridLength;
        private set => SetProperty(ref _highBandGridLength, value);
    }

    /// <summary>
    /// 30fps スペクトラム更新タイマーが稼働中かどうか（単体テスト・診断用）
    /// </summary>
    internal bool IsSpectrumTimerRunning => _spectrumTimer.IsEnabled;

    #endregion

    /// <summary>
    /// <see cref="SpectrumAnalyzerViewModel"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="audioService">オーディオ再生サービス</param>
    /// <param name="audioEngine">オーディオ再生エンジン</param>
    /// <param name="uiSettingsService">UI 設定サービス</param>
    /// <param name="spectrumCalculator">スペクトラム計算機（オプション）</param>
    /// <param name="audioAnalysisCalculator">高度オーディオ解析計算機（オプション）</param>
    public SpectrumAnalyzerViewModel(
        IAudioService audioService,
        IAudioEngine audioEngine,
        IUiSettingsService uiSettingsService,
        ISpectrumCalculator? spectrumCalculator = null,
        IAudioAnalysisCalculator? audioAnalysisCalculator = null)
    {
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _audioEngine = audioEngine ?? throw new ArgumentNullException(nameof(audioEngine));
        _uiSettingsService = uiSettingsService ?? throw new ArgumentNullException(nameof(uiSettingsService));
        _spectrumCalculator = spectrumCalculator ?? new SpectrumCalculator();
        _audioAnalysisCalculator = audioAnalysisCalculator ?? new AudioAnalysisCalculator();

        // 64バンドのスペクトラムバッファ初期化
        for (int i = 0; i < SpectrumCalculator.DEFAULT_BAR_COUNT; i++)
        {
            SpectrumValues.Add(new SpectrumBarItem());
        }

        // コマンド初期化
        SwitchToSpectrumCommand = new RelayCommand(_ => IsSpectrumVisible = true);
        ToggleSpectrumCommand = new RelayCommand(_ => IsSpectrumVisible = !IsSpectrumVisible);
        SetSpectrumDisplayModeCommand = new RelayCommand(ExecuteSetSpectrumDisplayMode);
        TogglePeakHoldCommand = new RelayCommand(_ => ShowPeakHold = !ShowPeakHold);
        ToggleDbGridCommand = new RelayCommand(_ => ShowDbGrid = !ShowDbGrid);
        ResetAudioClipCountCommand = new RelayCommand(_ => ResetAudioClipCount());

        _audioEngine.FftCalculated += OnFftCalculated;

        // 設定の反映
        try
        {
            var settings = _uiSettingsService.LoadSettings();
            ApplyLoadedSpectrumSettings(settings);
        }
        catch
        {
            // 設定読み込み失敗時は既定値で継続
        }

        // スペクトラム更新タイマーの初期化（約30fps：表示中かつ再生中のみ稼働）
        _spectrumTimer = new DispatcherTimer
        {
            Interval = _spectrumUpdateInterval
        };
        _spectrumTimer.Tick += OnSpectrumTimerTick;
        UpdateSpectrumTimerState();
    }

    #region 再生状態連携・公開メソッド

    /// <summary>
    /// 再生状態の変化を受け取り、スペクトラム更新タイマーの制御および停止時のリセットを実行します。
    /// </summary>
    /// <param name="isPlaying">再生中であれば <see langword="true"/></param>
    public void SetPlayingState(bool isPlaying)
    {
        if (IsPlaying == isPlaying)
        {
            return;
        }

        IsPlaying = isPlaying;
        UpdateSpectrumTimerState();
        if (!isPlaying)
        {
            ResetSpectrum();
        }
    }

    /// <summary>
    /// FFT振幅配列からスペクトラムバーの描画値を計算・更新します
    /// </summary>
    /// <param name="fftMagnitudes">FFT振幅配列</param>
    /// <param name="sampleRate">サンプリング周波数</param>
    public void UpdateSpectrum(double[] fftMagnitudes, int sampleRate)
    {
        if (fftMagnitudes == null)
        {
            return;
        }

        int currentGeneration = Volatile.Read(ref _spectrumGeneration);
        var bars = new double[SpectrumBarCount];
        _spectrumCalculator.CalculateBars(
            fftMagnitudes,
            bars,
            sampleRate,
            SpectrumSensitivity,
            SpectrumBassScale,
            SpectrumMidScale,
            SpectrumTrebleScale,
            SpectrumTrebleTiltDb);

        RunOnUiThread(() => ApplySpectrumValues(bars, currentGeneration));
    }

    /// <summary>
    /// 30fpsタイマーから1フレーム分のスペクトラム更新を実行します（表示中かつ再生中かつ非最小化時のみ）
    /// </summary>
    /// <returns>スペクトラム値を更新した場合は <see langword="true"/></returns>
    public bool PollSpectrumOnce()
    {
        if (_disposed || !IsSpectrumVisible || !IsPlaying || IsMainWindowMinimized())
        {
            return false;
        }

        int currentGeneration = Volatile.Read(ref _spectrumGeneration);
        if (!_audioService.TryGetLatestFftMagnitudes(_fftMagnitudeBuffer, out int sampleRate))
        {
            return false;
        }

        _spectrumCalculator.CalculateBars(
            _fftMagnitudeBuffer,
            _spectrumBarBuffer,
            sampleRate,
            SpectrumSensitivity,
            SpectrumBassScale,
            SpectrumMidScale,
            SpectrumTrebleScale,
            SpectrumTrebleTiltDb);

        ApplySpectrumValues(_spectrumBarBuffer, currentGeneration);

        if (_spectrumDisplayMode == SpectrumDisplayMode.MidSide
            && _audioService.TryGetLatestMidSideFftMagnitudes(_midFftMagnitudeBuffer, _sideFftMagnitudeBuffer, out int msSampleRate))
        {
            _spectrumCalculator.CalculateBars(
                _midFftMagnitudeBuffer,
                _midBarBuffer,
                msSampleRate,
                SpectrumSensitivity,
                SpectrumBassScale,
                SpectrumMidScale,
                SpectrumTrebleScale,
                SpectrumTrebleTiltDb);
            _spectrumCalculator.CalculateBars(
                _sideFftMagnitudeBuffer,
                _sideBarBuffer,
                msSampleRate,
                SpectrumSensitivity,
                SpectrumBassScale,
                SpectrumMidScale,
                SpectrumTrebleScale,
                SpectrumTrebleTiltDb);
            SmoothAuxBars(_midBarBuffer, _smoothedMidBars);
            SmoothAuxBars(_sideBarBuffer, _smoothedSideBars);
        }

        UpdateFftHeaderMetadata(sampleRate);
        UpdateStereoMetersAndTelemetry(sampleRate);
        SpectrumFrameRevision++;
        return true;
    }

    /// <summary>
    /// クレストファクター（dB）からダイナミックレンジ状態バッジ（WIDE / NORM / LOUD / --）を判定します
    /// </summary>
    /// <param name="crestFactorDb">クレストファクター（dB）</param>
    /// <param name="isActive">有効な信号が検出されているかどうか</param>
    /// <returns>状態バッジ文字列</returns>
    public static string ClassifyCrestFactorStatus(double crestFactorDb, bool isActive)
    {
        if (!isActive || !double.IsFinite(crestFactorDb) || crestFactorDb <= 0.0)
        {
            return "--";
        }

        if (crestFactorDb >= 11.0)
        {
            return "WIDE";
        }

        if (crestFactorDb >= 8.0)
        {
            return "NORM";
        }

        return "LOUD";
    }

    /// <summary>
    /// 位相相関値（-1.0 ～ +1.0）を等幅表示用の符号付き文字列（例: "+0.78"）へ整形します
    /// </summary>
    /// <param name="correlation">位相相関値</param>
    /// <returns>整形済み文字列</returns>
    public static string FormatPhaseCorrelation(double correlation)
    {
        if (!double.IsFinite(correlation))
        {
            return "+0.00";
        }

        double clamped = Math.Clamp(correlation, -1.0, 1.0);
        return clamped >= 0.0
            ? $"+{clamped:0.00}"
            : $"{clamped:0.00}";
    }

    /// <summary>
    /// dBFS 値をメーター表示用の 0.0 ～ 1.0 スケール（-60 dBFS ～ 0 dBFS）へ正規化します
    /// </summary>
    /// <param name="db">レベル値（dBFS）</param>
    /// <returns>0.0 ～ 1.0 の正規化値</returns>
    public static double NormalizeDbToScale(double db)
    {
        if (!double.IsFinite(db) || db <= -60.0)
        {
            return 0.0;
        }

        return Math.Clamp((db + 60.0) / 60.0, 0.0, 1.0);
    }

    /// <summary>
    /// オーディオ出力の 0 dBFS 超過クリップカウンタを 0 にリセットします
    /// </summary>
    public void ResetAudioClipCount()
    {
        _audioService.ResetAudioClipCount();
        AudioClipCount = 0L;
    }

    /// <summary>
    /// シグナルパス情報から右ペイン表示用のラベル・状態バッジ・ツールチップ詳細を整形します
    /// </summary>
    /// <param name="info">現在のシグナルパス情報</param>
    /// <returns>音源ラベル・DSPラベル・出力ラベル・バッジ・BitExact・Resampled・ツールチップのタプル</returns>
    public static (string SourceLabel, string DspLabel, string OutputLabel, string BadgeText, bool IsBitExact, bool IsResampled, string ToolTip) FormatSignalPathDisplay(AudioSignalPathInfo info)
    {
        if (info is null || (string.IsNullOrEmpty(info.SourceFormatLabel) && string.IsNullOrEmpty(info.OutputModeLabel)))
        {
            return ("--", "--", "--", string.Empty, false, false, string.Empty);
        }

        string sourceLabel = string.IsNullOrEmpty(info.SourceFormatLabel) ? "--" : info.SourceFormatLabel;

        string dspLabel;
        if (string.Equals(info.OutputModeLabel, "WASAPI DoP", StringComparison.Ordinal))
        {
            dspLabel = "DoP Bypass";
        }
        else if (info.IsEqualizerActive || MathF.Abs(info.EqualizerPreampDb) >= 0.05f)
        {
            dspLabel = MathF.Abs(info.EqualizerPreampDb) >= 0.05f
                ? $"EQ {info.EqualizerPreampDb:+0.0;-0.0;0.0}dB"
                : "EQ Active";
        }
        else if (info.IsLimiterEnabled && info.IsPeakNormalizationActive)
        {
            dspLabel = "Lim+Norm";
        }
        else if (info.IsLimiterEnabled)
        {
            dspLabel = "Limiter";
        }
        else if (info.IsPeakNormalizationActive)
        {
            dspLabel = "Norm";
        }
        else
        {
            dspLabel = "EQ Bypass";
        }

        string outputLabel = info.OutputModeLabel switch
        {
            "WASAPI Exclusive" => "WASAPI Ex",
            "WASAPI Shared" => "WASAPI Shared",
            "WASAPI DoP" => "DoP",
            "WaveOut" => "WaveOut",
            _ => string.IsNullOrEmpty(info.OutputModeLabel) ? "--" : info.OutputModeLabel
        };

        string badgeText;
        if (info.IsBitExact)
        {
            badgeText = "BIT-EXACT";
        }
        else if (info.IsResampled)
        {
            badgeText = "RESAMPLED";
        }
        else
        {
            badgeText = "DSP";
        }

        string deviceText = string.IsNullOrWhiteSpace(info.OutputDeviceName) ? "既定デバイス" : info.OutputDeviceName;
        string toolTip =
            $"出力: {info.OutputModeLabel} ({deviceText})\n" +
            $"音源: {sourceLabel} ({info.SourceSampleRate} Hz / {info.SourceChannels}ch)\n" +
            $"DSP/出力: {info.OutputSampleRate} Hz · レイテンシ {info.OutputLatencyMs} ms";

        return (sourceLabel, dspLabel, outputLabel, badgeText, info.IsBitExact, info.IsResampled, toolTip);
    }

    /// <summary>
    /// スペクトル重心周波数（Hz）を等幅表示用の文字列（例: "1.84 kHz" / "640 Hz"）へ整形します
    /// </summary>
    /// <param name="centroidHz">スペクトル重心（Hz）</param>
    /// <returns>整形済み文字列</returns>
    public static string FormatSpectralCentroid(double centroidHz)
    {
        if (!double.IsFinite(centroidHz) || centroidHz <= 0.0)
        {
            return "-- Hz";
        }

        return centroidHz >= 1000.0
            ? $"{centroidHz / 1000.0:0.00} kHz"
            : $"{centroidHz:0} Hz";
    }

    /// <summary>
    /// スペクトラム表示・ステレオメーター・テレメトリをすべて初期状態にリセットします。
    /// </summary>
    public void ResetSpectrum()
    {
        Interlocked.Increment(ref _spectrumGeneration);

        RunOnUiThread(() =>
        {
            foreach (var item in SpectrumValues)
            {
                item.Value = 0.0;
                item.PeakValue = 0.0;
                item.PeakHoldCount = 0;
            }

            Array.Clear(_currentSpectrumBars, 0, _currentSpectrumBars.Length);
            Array.Clear(_peakSpectrumBars, 0, _peakSpectrumBars.Length);
            Array.Clear(_smoothedMidBars, 0, _smoothedMidBars.Length);
            Array.Clear(_smoothedSideBars, 0, _smoothedSideBars.Length);
            Array.Clear(_stereoLeftBuffer, 0, _stereoLeftBuffer.Length);
            Array.Clear(_stereoRightBuffer, 0, _stereoRightBuffer.Length);
            _telemetryTextThrottleCounter = 0;
            _pendingLimiterGrTextDb = 0.0f;
            PhaseCorrelation = 0.0;
            PhasePositiveScale = 0.0;
            PhaseNegativeScale = 0.0;
            IsPhaseNegative = false;
            PhaseCorrelationText = "+0.00";
            PeakLeftScale = 0.0;
            PeakRightScale = 0.0;
            RmsLeftScale = 0.0;
            RmsRightScale = 0.0;
            _peakHoldLeftScale = 0.0;
            _peakHoldRightScale = 0.0;
            _peakHoldLeftCount = 0;
            _peakHoldRightCount = 0;
            OnPropertyChanged(nameof(PeakHoldLeftScale));
            OnPropertyChanged(nameof(PeakHoldRightScale));
            OnPropertyChanged(nameof(PeakHoldLeftOffsetY));
            OnPropertyChanged(nameof(PeakHoldRightOffsetY));
            PeakDbText = "-∞";
            RmsDbText = "-∞";
            CrestFactorDb = 0.0;
            CrestFactorText = "-- dB";
            CrestFactorStatus = "--";
            MomentaryLufsText = "--.- LUFS";
            SignalSourceLabel = "--";
            SignalDspLabel = "--";
            SignalOutputLabel = "--";
            SignalPathBadgeText = string.Empty;
            IsSignalPathBitExact = false;
            IsSignalPathResampled = false;
            SignalPathDetailToolTip = string.Empty;
            LimiterGrScale = 0.0;
            LimiterGrText = "0.0 dB";
            IsLimiterGrActive = false;
            SpectralCentroidText = "-- Hz";
            LowBandRatio = 0.0;
            MidBandRatio = 0.0;
            HighBandRatio = 0.0;
            LowBandPercentText = "0%";
            MidBandPercentText = "0%";
            HighBandPercentText = "0%";
            LowBandGridLength = new GridLength(1, GridUnitType.Star);
            MidBandGridLength = new GridLength(1, GridUnitType.Star);
            HighBandGridLength = new GridLength(1, GridUnitType.Star);
            PeakFrequencyText = "PEAK --";
            SpectrumResetRevision++;
            SpectrumFrameRevision++;
        });
    }

    /// <summary>
    /// 現在のメインウィンドウ最小化状態を UI スレッド上でキャッシュ更新します。
    /// </summary>
    public void RefreshWindowMinimizedState()
    {
        _ = IsMainWindowMinimized();
    }

    /// <summary>
    /// デバウンス待機中のスペクトラム表示設定変更がある場合、即時に永続化します。
    /// </summary>
    public void FlushPendingSpectrumSettingsPersistence()
    {
        bool shouldFlush;
        lock (_spectrumPersistLock)
        {
            _spectrumPersistDebounceCts?.Cancel();
            _spectrumPersistDebounceCts?.Dispose();
            _spectrumPersistDebounceCts = null;
            shouldFlush = _hasPendingSpectrumSettingsPersist;
            _hasPendingSpectrumSettingsPersist = false;
        }

        if (shouldFlush)
        {
            PersistSpectrumSettings();
        }
    }

    #endregion

    #region 内部ロジック

    private void ExecuteSetSpectrumDisplayMode(object? parameter)
    {
        if (parameter is SpectrumDisplayMode mode)
        {
            SpectrumDisplayMode = mode;
            return;
        }

        if (parameter is string text && Enum.TryParse<SpectrumDisplayMode>(text, ignoreCase: true, out var parsed))
        {
            SpectrumDisplayMode = parsed;
        }
    }

    private void ApplyLoadedSpectrumSettings(UiSettings settings)
    {
        if (settings is null)
        {
            return;
        }

        _isLoadingSpectrumSettings = true;
        try
        {
            if (Enum.TryParse<SpectrumDisplayMode>(settings.SpectrumDisplayMode, ignoreCase: true, out var parsedMode))
            {
                _spectrumDisplayMode = parsedMode;
            }
            else
            {
                _spectrumDisplayMode = SpectrumDisplayMode.Bars;
            }

            _showPeakHold = settings.ShowSpectrumPeakHold;
            _showDbGrid = settings.ShowSpectrumDbGrid;
            _showSpectrumHeaderTelemetry = settings.ShowSpectrumHeaderTelemetry;
            _showSpectrumLeftMeters = settings.ShowSpectrumLeftMeters;
            _showSpectrumRightTelemetry = settings.ShowSpectrumRightTelemetry;
            _spectrumBackgroundOpacity = UiSettings.NormalizeSpectrumBackgroundOpacity(settings.SpectrumBackgroundOpacity);
        }
        finally
        {
            _isLoadingSpectrumSettings = false;
        }
    }

    private void SchedulePersistSpectrumSettings()
    {
        if (_isLoadingSpectrumSettings || _disposed)
        {
            return;
        }

        CancellationToken token;
        lock (_spectrumPersistLock)
        {
            _hasPendingSpectrumSettingsPersist = true;
            _spectrumPersistDebounceCts?.Cancel();
            _spectrumPersistDebounceCts?.Dispose();
            _spectrumPersistDebounceCts = new CancellationTokenSource();
            token = _spectrumPersistDebounceCts.Token;
        }

        _ = PersistSpectrumSettingsDebouncedAsync(token);
    }

    private async Task PersistSpectrumSettingsDebouncedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SpectrumBackgroundOpacityPersistDebounceDelay, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || _disposed)
            {
                return;
            }

            await PersistSpectrumSettingsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 後続スライダー入力または Dispose によるキャンセル
        }
        catch
        {
            // 設定保存失敗時は再生・UI 更新を継続
        }
    }

    private async Task PersistSpectrumSettingsAsync(CancellationToken cancellationToken)
    {
        if (_isLoadingSpectrumSettings)
        {
            return;
        }

        lock (_spectrumPersistLock)
        {
            if (!_hasPendingSpectrumSettingsPersist)
            {
                return;
            }

            _hasPendingSpectrumSettingsPersist = false;
        }

        try
        {
            string modeName = _spectrumDisplayMode.ToString();
            bool peakHold = _showPeakHold;
            bool dbGrid = _showDbGrid;
            bool headerTelemetry = _showSpectrumHeaderTelemetry;
            bool leftMeters = _showSpectrumLeftMeters;
            bool rightTelemetry = _showSpectrumRightTelemetry;
            double backgroundOpacity = _spectrumBackgroundOpacity;

            await _uiSettingsService.UpdateSettingsAsync(
                s =>
                {
                    s.SpectrumDisplayMode = modeName;
                    s.ShowSpectrumPeakHold = peakHold;
                    s.ShowSpectrumDbGrid = dbGrid;
                    s.ShowSpectrumHeaderTelemetry = headerTelemetry;
                    s.ShowSpectrumLeftMeters = leftMeters;
                    s.ShowSpectrumRightTelemetry = rightTelemetry;
                    s.SpectrumBackgroundOpacity = backgroundOpacity;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // キャンセル時は安全に終了
        }
        catch
        {
            // 設定保存失敗時は再生・UI 更新を継続
        }
    }

    private void PersistSpectrumSettings()
    {
        if (_isLoadingSpectrumSettings)
        {
            return;
        }

        lock (_spectrumPersistLock)
        {
            _spectrumPersistDebounceCts?.Cancel();
            _spectrumPersistDebounceCts?.Dispose();
            _spectrumPersistDebounceCts = null;
            _hasPendingSpectrumSettingsPersist = false;
        }

        try
        {
            string modeName = _spectrumDisplayMode.ToString();
            bool peakHold = _showPeakHold;
            bool dbGrid = _showDbGrid;
            bool headerTelemetry = _showSpectrumHeaderTelemetry;
            bool leftMeters = _showSpectrumLeftMeters;
            bool rightTelemetry = _showSpectrumRightTelemetry;
            double backgroundOpacity = _spectrumBackgroundOpacity;

            _uiSettingsService.UpdateSettings(s =>
            {
                s.SpectrumDisplayMode = modeName;
                s.ShowSpectrumPeakHold = peakHold;
                s.ShowSpectrumDbGrid = dbGrid;
                s.ShowSpectrumHeaderTelemetry = headerTelemetry;
                s.ShowSpectrumLeftMeters = leftMeters;
                s.ShowSpectrumRightTelemetry = rightTelemetry;
                s.SpectrumBackgroundOpacity = backgroundOpacity;
            });
        }
        catch
        {
            // 設定保存失敗時は再生・UI 更新を継続
        }
    }

    private void UpdateStereoMetersAndTelemetry(int fallbackSampleRate)
    {
        bool hasStereo = _audioService.TryGetLatestStereoSamples(_stereoLeftBuffer, _stereoRightBuffer, out int stereoSampleRate);
        int effectiveSampleRate = stereoSampleRate > 0 ? stereoSampleRate : fallbackSampleRate;

        AudioAnalysisSnapshot snapshot = hasStereo
            ? _audioAnalysisCalculator.Analyze(_stereoLeftBuffer, _stereoRightBuffer, _fftMagnitudeBuffer, effectiveSampleRate)
            : AudioAnalysisSnapshot.Empty;

        // 30fps スムーズメーター更新
        double targetPeakL = NormalizeDbToScale(snapshot.PeakLeftDb);
        double targetPeakR = NormalizeDbToScale(snapshot.PeakRightDb);
        double targetRmsL = NormalizeDbToScale(snapshot.RmsLeftDb);
        double targetRmsR = NormalizeDbToScale(snapshot.RmsRightDb);

        PeakLeftScale = SmoothMeter(PeakLeftScale, targetPeakL);
        PeakRightScale = SmoothMeter(PeakRightScale, targetPeakR);
        RmsLeftScale = SmoothMeter(RmsLeftScale, targetRmsL);
        RmsRightScale = SmoothMeter(RmsRightScale, targetRmsR);
        UpdatePeakHold(PeakLeftScale, ref _peakHoldLeftScale, ref _peakHoldLeftCount, nameof(PeakHoldLeftScale), nameof(PeakHoldLeftOffsetY));
        UpdatePeakHold(PeakRightScale, ref _peakHoldRightScale, ref _peakHoldRightCount, nameof(PeakHoldRightScale), nameof(PeakHoldRightOffsetY));

        double smoothedPhase = _phaseCorrelation + ((snapshot.PhaseCorrelation - _phaseCorrelation) * 0.35);
        PhaseCorrelation = smoothedPhase;
        PhasePositiveScale = smoothedPhase > 0.0 ? Math.Clamp(smoothedPhase, 0.0, 1.0) : 0.0;
        PhaseNegativeScale = smoothedPhase < 0.0 ? Math.Clamp(-smoothedPhase, 0.0, 1.0) : 0.0;
        IsPhaseNegative = smoothedPhase < -0.1;
        CrestFactorDb = snapshot.CrestFactorDb;

        AudioSignalPathInfo signalPath = _audioService.GetCurrentSignalPathInfo();
        AudioClipCount = signalPath.ClipCount;

        // リミッター GR バーは 30fps で滑らかに減衰表示（-12 dB フルスケール）
        // 消費型 API のピーク値を間引きフレーム間で取りこぼさないよう最大減衰量（最小値）を蓄積する
        _pendingLimiterGrTextDb = MathF.Min(_pendingLimiterGrTextDb, signalPath.LimiterGainReductionDb);
        double targetGrScale = Math.Clamp(-signalPath.LimiterGainReductionDb / 12.0, 0.0, 1.0);
        LimiterGrScale = SmoothMeter(LimiterGrScale, targetGrScale);
        IsLimiterGrActive = signalPath.LimiterGainReductionDb < -0.05f || LimiterGrScale > 0.01;

        // 数値テキストは ~10fps（3 フレームに 1 回）へ間引きして視認性を維持
        bool shouldUpdateText = (_telemetryTextThrottleCounter % 3) == 0;
        _telemetryTextThrottleCounter++;
        if (!shouldUpdateText)
        {
            return;
        }

        PhaseCorrelationText = FormatPhaseCorrelation(smoothedPhase);

        double maxPeakDb = Math.Max(snapshot.PeakLeftDb, snapshot.PeakRightDb);
        double maxRmsDb = Math.Max(snapshot.RmsLeftDb, snapshot.RmsRightDb);
        bool hasSignal = hasStereo && maxPeakDb > AudioAnalysisSnapshot.MinLevelDb + 1.0;

        PeakDbText = hasSignal ? $"{maxPeakDb:0.0}" : "-∞";
        RmsDbText = hasSignal ? $"{maxRmsDb:0.0}" : "-∞";
        CrestFactorText = hasSignal && snapshot.CrestFactorDb > 0.0 ? $"{snapshot.CrestFactorDb:0.0} dB" : "-- dB";
        CrestFactorStatus = ClassifyCrestFactorStatus(snapshot.CrestFactorDb, hasSignal);
        MomentaryLufsText = hasSignal && snapshot.MomentaryLufs > AudioAnalysisSnapshot.MinLufs + 0.5
            ? $"{snapshot.MomentaryLufs:0.0} LUFS"
            : "--.- LUFS";

        // 右ペイン：シグナルパス・リミッター GR 数値・スペクトル重心・3 帯域エネルギー比率
        (string srcLbl, string dspLbl, string outLbl, string badge, bool isBitExact, bool isResampled, string tooltip) =
            FormatSignalPathDisplay(signalPath);
        SignalSourceLabel = srcLbl;
        SignalDspLabel = dspLbl;
        SignalOutputLabel = outLbl;
        SignalPathBadgeText = badge;
        IsSignalPathBitExact = isBitExact;
        IsSignalPathResampled = isResampled;
        SignalPathDetailToolTip = tooltip;

        float reportedGrDb = _pendingLimiterGrTextDb;
        _pendingLimiterGrTextDb = 0.0f;
        LimiterGrText = reportedGrDb < -0.05f
            ? $"{reportedGrDb:0.0} dB"
            : "0.0 dB";

        SpectralCentroidText = FormatSpectralCentroid(snapshot.SpectralCentroidHz);

        double totalRatio = snapshot.LowBandRatio + snapshot.MidBandRatio + snapshot.HighBandRatio;
        if (totalRatio > 0.001)
        {
            LowBandRatio = snapshot.LowBandRatio;
            MidBandRatio = snapshot.MidBandRatio;
            HighBandRatio = snapshot.HighBandRatio;
            int lowPct = (int)Math.Round(snapshot.LowBandRatio * 100.0);
            int midPct = (int)Math.Round(snapshot.MidBandRatio * 100.0);
            int highPct = Math.Max(0, 100 - lowPct - midPct);
            LowBandPercentText = $"{lowPct}%";
            MidBandPercentText = $"{midPct}%";
            HighBandPercentText = $"{highPct}%";
            LowBandGridLength = new GridLength(Math.Max(0.01, snapshot.LowBandRatio), GridUnitType.Star);
            MidBandGridLength = new GridLength(Math.Max(0.01, snapshot.MidBandRatio), GridUnitType.Star);
            HighBandGridLength = new GridLength(Math.Max(0.01, snapshot.HighBandRatio), GridUnitType.Star);
        }
        else
        {
            LowBandRatio = 0.0;
            MidBandRatio = 0.0;
            HighBandRatio = 0.0;
            LowBandPercentText = "0%";
            MidBandPercentText = "0%";
            HighBandPercentText = "0%";
            LowBandGridLength = new GridLength(1, GridUnitType.Star);
            MidBandGridLength = new GridLength(1, GridUnitType.Star);
            HighBandGridLength = new GridLength(1, GridUnitType.Star);
        }
    }

    private static double SmoothMeter(double current, double target)
    {
        return target > current
            ? current + ((target - current) * 0.55)
            : current - ((current - target) * 0.14);
    }

    private void UpdatePeakHold(double currentLevel, ref double holdValue, ref int holdFrames, string scalePropertyName, string offsetPropertyName)
    {
        double nextHold = holdValue;
        if (currentLevel >= holdValue)
        {
            nextHold = currentLevel;
            holdFrames = 14;
        }
        else if (holdFrames > 0)
        {
            holdFrames--;
        }
        else
        {
            nextHold = Math.Max(currentLevel, holdValue - 0.025);
        }

        if (Math.Abs(nextHold - holdValue) > 1e-4)
        {
            holdValue = nextHold;
            OnPropertyChanged(scalePropertyName);
            OnPropertyChanged(offsetPropertyName);
        }
    }

    private void UpdateFftHeaderMetadata(int sampleRate)
    {
        if (sampleRate > 0 && sampleRate != _lastFftSampleRate)
        {
            _lastFftSampleRate = sampleRate;
            string srText = (sampleRate % 1000 == 0)
                ? $"{sampleRate / 1000}kHz"
                : $"{sampleRate / 1000.0:0.#}kHz";
            FftSpecText = $"FFT {SpectrumFftMagnitudeLength * 2}pt · Hamming · {srText}";
            TopFrequencyLabel = sampleRate >= 88200 ? "20kHz" : "16kHz";
        }

        if (_showPeakFrequency)
        {
            (double freqHz, string noteName) = _audioAnalysisCalculator.CalculateDominantFrequency(_fftMagnitudeBuffer, sampleRate);
            if (freqHz > 0.0)
            {
                PeakFrequencyText = string.IsNullOrEmpty(noteName)
                    ? $"PEAK {freqHz:0.0} Hz"
                    : $"PEAK {freqHz:0.0} Hz ({noteName})";
            }
            else
            {
                PeakFrequencyText = "PEAK --";
            }
        }
    }

    private static void SmoothAuxBars(ReadOnlySpan<double> source, double[] target)
    {
        int count = Math.Min(source.Length, target.Length);
        for (int i = 0; i < count; i++)
        {
            double current = target[i];
            double next = Math.Min(78.0, source[i]);
            target[i] = next > current
                ? current + ((next - current) * 0.45)
                : current - ((current - next) * 0.075);
        }
    }

    private void OnSpectrumTimerTick(object? sender, EventArgs e)
    {
        PollSpectrumOnce();
    }

    private void UpdateSpectrumTimerState()
    {
        if (_spectrumTimer == null)
        {
            return;
        }

        bool shouldRun = !_disposed && IsSpectrumVisible && IsPlaying;
        if (shouldRun)
        {
            if (!_spectrumTimer.IsEnabled)
            {
                _spectrumTimer.Start();
            }
        }
        else if (_spectrumTimer.IsEnabled)
        {
            _spectrumTimer.Stop();
        }
    }

    private bool IsMainWindowMinimized()
    {
        var app = System.Windows.Application.Current;
        if (app == null)
        {
            return _isWindowMinimized;
        }

        if (!app.Dispatcher.CheckAccess())
        {
            return _isWindowMinimized;
        }

        bool minimized = app.MainWindow?.WindowState == WindowState.Minimized;
        _isWindowMinimized = minimized;
        return minimized;
    }

    private void ApplySpectrumValues(ReadOnlySpan<double> bars, int expectedGeneration)
    {
        if (expectedGeneration != Volatile.Read(ref _spectrumGeneration))
        {
            return;
        }

        int count = Math.Min(bars.Length, SpectrumValues.Count);
        for (int i = 0; i < count; i++)
        {
            var item = SpectrumValues[i];
            double current = item.Value;
            double target = Math.Min(78.0, bars[i]);
            item.Value = target > current
                ? current + ((target - current) * 0.45)
                : current - ((current - target) * 0.075);

            if (item.Value >= item.PeakValue)
            {
                item.PeakValue = item.Value;
                item.PeakHoldCount = 14;
            }
            else if (item.PeakHoldCount > 0)
            {
                item.PeakHoldCount--;
            }
            else
            {
                item.PeakValue = Math.Max(item.Value, item.PeakValue - 1.3);
            }

            if (i < _currentSpectrumBars.Length)
            {
                _currentSpectrumBars[i] = item.Value;
                _peakSpectrumBars[i] = item.PeakValue;
            }
        }
    }

    private void OnFftCalculated(object? sender, FftCalculatedEventArgs e)
    {
        if (_disposed || !IsSpectrumVisible || IsMainWindowMinimized())
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (now - _lastSpectrumUpdateTime < _spectrumUpdateInterval)
        {
            return;
        }

        _lastSpectrumUpdateTime = now;
        UpdateSpectrum(e.Magnitudes, e.SampleRate);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.InvokeAsync(action);
        }
    }

    #endregion

    #region IDisposable

    /// <summary>
    /// リソースを解放し、タイマー停止・イベント購読解除・未保存設定の即時フラッシュを行います。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _spectrumTimer.Stop();
        _spectrumTimer.Tick -= OnSpectrumTimerTick;
        _audioEngine.FftCalculated -= OnFftCalculated;

        FlushPendingSpectrumSettingsPersistence();

        GC.SuppressFinalize(this);
    }

    #endregion
}
