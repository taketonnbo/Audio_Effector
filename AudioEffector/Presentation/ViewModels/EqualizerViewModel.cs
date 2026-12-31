using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using VolumeValue = AudioEffector.Domain.ValueObjects.Volume;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 10バンドイコライザーの帯域ゲインスライダー、プリセット選択、カスタム保存を担当するViewModel
/// </summary>
public class EqualizerViewModel : ViewModelBase, IDisposable,
    IHandle<EqualizerPresetChangedEvent>,
    IHandle<EqualizerParametersChangedEvent>,
    IHandle<VolumeChangedEvent>
{
    private const float CLIP_WARNING_THRESHOLD = 0.98f;
    private const double PEAK_DECAY_STEP = 0.08;
    private const int CLIP_HOLD_TICKS = 15;
    private const int PEAK_POLL_INTERVAL_MS = 60;
    private const int SPECTRUM_FFT_BIN_COUNT = 512;
    private const double SPECTRUM_NORMALIZE_MAX = 70.0;
    private const double SPECTRUM_DECAY_FACTOR = 0.78;
    private const double SPECTRUM_SMOOTH_UP = 0.65;
    private const float GAIN_COMPARISON_EPSILON = 0.0001f;

    private readonly EqualizerApplicationService _equalizerService;
    private readonly AudioApplicationService _audioService;
    private readonly IEventBus _eventBus;
    private readonly ISettingsService _settingsService;
    private readonly IUiSettingsService _uiSettingsService;
    private readonly IAudioService _legacyAudioService;
    private readonly EqualizerAutoSwitchService? _autoSwitchService;
    private readonly IAudioOutputDeviceMonitor? _deviceMonitor;
    private readonly SmartTagsApplicationService? _smartTagsService;
    private readonly LibraryApplicationService? _libraryService;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly IUndoRedoService? _undoRedoService;
    private readonly float[] _slotAGains = new float[EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length];
    private readonly float[] _slotBGains = new float[EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length];
    private readonly SpectrumCalculator _spectrumCalculator = new();
    private readonly double[] _fftMagnitudesBuffer = new double[SPECTRUM_FFT_BIN_COUNT];
    private readonly double[] _rawSpectrumBars = new double[SpectrumCalculator.DEFAULT_BAR_COUNT];
    private readonly double[] _smoothedSpectrumBars = new double[SpectrumCalculator.DEFAULT_BAR_COUNT];
    private readonly object _spectrumLock = new();
    private readonly object _presetsSyncLock = new();
    private readonly object _slotDspSyncLock = new();
    private readonly ExplicitRelayCommand _savePresetCommand;
    private readonly ExplicitRelayCommand _renamePresetCommand;
    private readonly ExplicitRelayCommand _deletePresetCommand;
    private Timer? _peakMeterTimer;
    private int _timerCallbackActive;

    private EqualizerPreset? _selectedPreset;
    private EqualizerPreset? _slotAPreset;
    private EqualizerPreset? _slotBPreset;
    private bool _isCustom;
    private bool _hasUnsavedChanges;
    private bool _slotAHasUnsavedChanges;
    private bool _slotBHasUnsavedChanges;
    private bool _isApplyingPreset;
    private bool _isReloadingPresets;
    private int _isInitializing;
    private int _isApplyingUndoRedo;
    private int _suppressSelfPresetEventCount;
    private int _suppressSelfParameterEventCount;
    private int _slotApplyVersion;
    private Task _slotDspTaskChain = Task.CompletedTask;
    private double _volume;
    private bool _isEqualizerEnabled = true;
    private string _activeSlot = "A";
    private float _preampDb;
    private float _appliedPresetPreampDb;
    private float _slotAAppliedPresetPreampDb;
    private float _slotBAppliedPresetPreampDb;
    private float _slotAPreampDb;
    private float _slotBPreampDb;
    private bool _isAutoApplyingPreamp;
    private bool _isAutoGainEnabled = true;
    private bool _isLimiterEnabled = true;
    private double _outputPeakLevel;
    private bool _isClipping;
    private int _clipHoldCounter;
    private string _selectedTab = "Sliders";
    private int _isCurveTabSelectedFlag;
    private int _isSpectrumOverlayEnabledFlag = 1;
    private volatile bool _isViewActive;
    private bool _hasActiveSpectrumBars;
    private int _curveRevision;
    private string _hoveredBandInfo = string.Empty;
    private bool _isAutoSwitchEnabled;
    private string _autoSwitchDeviceName = "未検出";
    private string _autoSwitchTrackContext = "-";
    private string _autoSwitchAppliedPreset = "-";
    private string _autoSwitchReasonText = "自動切替 OFF";
    private volatile bool _disposed;

    /// <summary>
    /// 10バンドのゲインスライダーViewModelコレクション
    /// </summary>
    public ObservableCollection<BandViewModel> Bands { get; } = new();

    /// <summary>
    /// 利用可能なプリセットコレクション
    /// </summary>
    public ObservableCollection<EqualizerPreset> Presets { get; } = new();

    /// <summary>
    /// 選択中のプリセット
    /// </summary>
    public EqualizerPreset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (!EqualityComparer<EqualizerPreset?>.Default.Equals(_selectedPreset, value))
            {
                bool applyPreset = value != null && !_isReloadingPresets;
                EqualizerSnapshot? beforeSnapshot = applyPreset && CanRecordUndoRedo() ? CaptureSnapshot() : null;
                _selectedPreset = value;
                bool unsavedChanged = false;
                if (applyPreset)
                {
                    float initialAppliedPreamp = value!.PreampDb.HasValue
                        ? EqualizerSettings.NormalizePreampDb(value.PreampDb.Value)
                        : _appliedPresetPreampDb;
                    SetActiveSlotPresetState(value, initialAppliedPreamp, hasUnsavedChanges: false);
                }

                if (applyPreset && _hasUnsavedChanges)
                {
                    _hasUnsavedChanges = false;
                    unsavedChanged = true;
                }

                OnPropertyChanged();
                if (unsavedChanged)
                {
                    OnPropertyChanged(nameof(HasUnsavedChanges));
                }

                NotifyPresetDisplayStateChanged();
                NotifySelectedPresetActionStatesChanged();
                if (applyPreset)
                {
                    if (beforeSnapshot != null)
                    {
                        EqualizerSnapshot afterSnapshot = BuildPresetSnapshot(beforeSnapshot, value!, explicitPreampDb: null);
                        RecordSnapshotTransition(beforeSnapshot, afterSnapshot, $"プリセット「{value!.Name}」を適用", mergeKey: null);
                    }

                    _ = ApplyPresetAsync(value!);
                    SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithLastUsedEffectPreset(value!.Name)));
                }
            }
        }
    }

    /// <summary>
    /// 選択中のプリセットが上書き保存可能なカスタムプリセットかどうかを取得します
    /// </summary>
    public bool CanOverwriteSelectedPreset => _selectedPreset?.IsCustom == true;

    /// <summary>
    /// プリセット上書き保存ボタンのツールチップ文言を取得します
    /// </summary>
    public string SavePresetToolTip => CanOverwriteSelectedPreset
        ? "現在のゲイン設定を選択中のカスタムプリセットへ上書き保存します"
        : "デフォルトプリセットは上書きできません（NEW SAVE で新規保存してください）";

    /// <summary>
    /// 選択中のプリセットが名称変更可能なカスタムプリセットかどうかを取得します
    /// </summary>
    public bool CanRenameSelectedPreset => _selectedPreset?.IsCustom == true;

    /// <summary>
    /// プリセット名称変更ボタンのツールチップ文言を取得します
    /// </summary>
    public string RenamePresetToolTip => CanRenameSelectedPreset
        ? "選択中のカスタムプリセットの名称を変更します"
        : "デフォルトプリセットの名称は変更できません";

    /// <summary>
    /// 選択中のプリセットが削除可能なカスタムプリセットかどうかを取得します
    /// </summary>
    public bool CanDeleteSelectedPreset => _selectedPreset?.IsCustom == true;

    /// <summary>
    /// プリセット削除ボタンのツールチップ文言を取得します
    /// </summary>
    public string DeletePresetToolTip => CanDeleteSelectedPreset
        ? "選択中のカスタムプリセットを削除します"
        : "デフォルトプリセットは削除できません";

    /// <summary>
    /// カスタム設定かどうか
    /// </summary>
    public bool IsCustom
    {
        get => _isCustom;
        set
        {
            if (SetProperty(ref _isCustom, value))
            {
                NotifyPresetDisplayStateChanged();
            }
        }
    }

    /// <summary>
    /// 選択中プリセットの保存済みゲインから手動変更等で乖離している（未保存編集）かどうかを取得します
    /// </summary>
    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set
        {
            SetActiveSlotHasUnsavedChanges(value);
            if (SetProperty(ref _hasUnsavedChanges, value))
            {
                NotifyPresetDisplayStateChanged();
            }
        }
    }

    /// <summary>
    /// 現在の適用状態に基づく表示用プリセット名（保存済みプリセット名または Custom）を取得します
    /// </summary>
    public string DisplayPresetName => ResolveDisplayPresetName(emptyFallback: "Custom");

    /// <summary>
    /// 下部プリセット ComboBox の選択表示を未保存カスタム表示（Custom）へ切り替えるかどうかを取得します
    /// </summary>
    public bool ShowCustomPresetDisplay => _hasUnsavedChanges || _selectedPreset == null;

    /// <summary>
    /// 音量値（0.0〜1.0）
    /// </summary>
    public double Volume
    {
        get => _volume;
        set
        {
            double clampedValue = Math.Clamp(value, VolumeValue.MIN_VOLUME, VolumeValue.MAX_VOLUME);
            if (SetProperty(ref _volume, clampedValue))
            {
                _ = _audioService.SetVolumeAsync(VolumeValue.FromFloat((float)clampedValue));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithVolume((float)clampedValue)));
            }
        }
    }

    /// <summary>
    /// イコライザーが有効かどうか（false の場合は設定値を保持したままバイパス）
    /// </summary>
    public bool IsEqualizerEnabled
    {
        get => _isEqualizerEnabled;
        set
        {
            EqualizerSnapshot? beforeSnapshot = value != _isEqualizerEnabled && CanRecordUndoRedo() ? CaptureSnapshot() : null;
            if (SetProperty(ref _isEqualizerEnabled, value))
            {
                OnPropertyChanged(nameof(BypassStatusText));
                OnPropertyChanged(nameof(HeaderStatusText));
                OnPropertyChanged(nameof(HeaderStatusToolTip));
                NotifyCurveUpdated();
                _ = ApplyAudioParameterFromUiAsync(() => _equalizerService.SetEnabledAsync(value));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithIsEqualizerEnabled(value)));
                if (beforeSnapshot != null)
                {
                    RecordSnapshotTransition(
                        beforeSnapshot,
                        CaptureSnapshot(),
                        value ? "イコライザーを有効化" : "イコライザーをバイパス",
                        mergeKey: null);
                }
            }
        }
    }

    /// <summary>
    /// バイパストグルボタン表示テキスト
    /// </summary>
    public string BypassStatusText => _isEqualizerEnabled ? "EQ ON" : "BYPASS";

    /// <summary>
    /// タイトルバー状態チップ表示テキスト
    /// </summary>
    public string HeaderStatusText => _isEqualizerEnabled ? "EQ ON" : "EQ OFF";

    /// <summary>
    /// タイトルバー状態チップのツールチップテキスト（現在プリセット名を含む）
    /// </summary>
    public string HeaderStatusToolTip
    {
        get
        {
            string presetName = ResolveDisplayPresetName(emptyFallback: "未選択");
            return _isEqualizerEnabled
                ? $"イコライザー: ON（プリセット: {presetName}）\nクリックでバイパス切替"
                : $"イコライザー: OFF（プリセット: {presetName}）\nクリックで有効化";
        }
    }

    /// <summary>
    /// 現在の適用状態に基づく表示用プリセット名（保存済みプリセット名または Custom）を解決します
    /// </summary>
    /// <param name="emptyFallback">プリセット未選択かつカスタム状態ではない場合のフォールバック文字列</param>
    /// <returns>表示用プリセット名</returns>
    internal string ResolveDisplayPresetName(string emptyFallback = "Custom")
    {
        if (_hasUnsavedChanges)
        {
            return "Custom";
        }

        if (!string.IsNullOrWhiteSpace(_selectedPreset?.Name))
        {
            return _selectedPreset.Name;
        }

        return _isCustom ? "Custom" : emptyFallback;
    }

    /// <summary>
    /// 現在選択中の A/B 比較スロット（"A" または "B"）
    /// </summary>
    public string ActiveSlot
    {
        get => _activeSlot;
        private set
        {
            if (SetProperty(ref _activeSlot, value))
            {
                OnPropertyChanged(nameof(IsSlotAActive));
                OnPropertyChanged(nameof(IsSlotBActive));
            }
        }
    }

    /// <summary>
    /// スロット A が選択中かどうか
    /// </summary>
    public bool IsSlotAActive => string.Equals(_activeSlot, "A", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// スロット B が選択中かどうか
    /// </summary>
    public bool IsSlotBActive => string.Equals(_activeSlot, "B", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// スロット A の 10 バンドゲイン配列（コピー返却）
    /// </summary>
    public float[] SlotAGains => (float[])_slotAGains.Clone();

    /// <summary>
    /// スロット B の 10 バンドゲイン配列（コピー返却）
    /// </summary>
    public float[] SlotBGains => (float[])_slotBGains.Clone();

    /// <summary>
    /// スロット A のプリアンプゲイン（dB）
    /// </summary>
    public float SlotAPreampDb => _slotAPreampDb;

    /// <summary>
    /// スロット B のプリアンプゲイン（dB）
    /// </summary>
    public float SlotBPreampDb => _slotBPreampDb;

    /// <summary>
    /// プリアンプゲイン（-12.0dB〜+12.0dB）
    /// </summary>
    public float PreampDb
    {
        get => _preampDb;
        set
        {
            float normalized = EqualizerSettings.NormalizePreampDb(value);
            bool record = Math.Abs(_preampDb - normalized) > GAIN_COMPARISON_EPSILON && CanRecordUndoRedo();
            EqualizerSnapshot? beforeSnapshot = record ? CaptureSnapshot() : null;
            if (SetProperty(ref _preampDb, normalized))
            {
                Interlocked.Increment(ref _slotApplyVersion);
                UpdateActiveSlotPreamp(normalized);
                OnPropertyChanged(nameof(PreampDbText));
                _ = ApplyAudioParameterFromUiAsync(() => _equalizerService.SetPreampAsync(normalized));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithPreampDb(normalized)));
                if (!_isApplyingPreset && !_isAutoApplyingPreamp)
                {
                    UpdateUnsavedAndCustomState();
                }

                if (beforeSnapshot != null)
                {
                    RecordSnapshotTransition(
                        beforeSnapshot,
                        CaptureSnapshot(),
                        $"プリアンプを {normalized:+0.0;-0.0;0.0} dB に調整",
                        mergeKey: $"eq-preamp-{_activeSlot}");
                }
            }
        }
    }

    /// <summary>
    /// プリアンプゲインの表示文字列（例: +0.0 dB / -4.5 dB）
    /// </summary>
    public string PreampDbText => $"{_preampDb:+0.0;-0.0;0.0} dB";

    /// <summary>
    /// 最大ブースト量に応じてプリアンプを自動減衰するかどうか
    /// </summary>
    public bool IsAutoGainEnabled
    {
        get => _isAutoGainEnabled;
        set
        {
            EqualizerSnapshot? beforeSnapshot = value != _isAutoGainEnabled && CanRecordUndoRedo() ? CaptureSnapshot() : null;
            if (SetProperty(ref _isAutoGainEnabled, value))
            {
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithEnableAutoGain(value)));
                if (value)
                {
                    ApplyAutoGainFromCurrentBands();
                    if (_selectedPreset?.PreampDb.HasValue == true)
                    {
                        UpdateUnsavedAndCustomState();
                    }
                    else if (!_hasUnsavedChanges)
                    {
                        _appliedPresetPreampDb = _preampDb;
                    }
                }

                if (beforeSnapshot != null)
                {
                    RecordSnapshotTransition(
                        beforeSnapshot,
                        CaptureSnapshot(),
                        value ? "Auto Gain を有効化" : "Auto Gain を無効化",
                        mergeKey: null);
                }
            }
        }
    }

    /// <summary>
    /// 出力ソフトリミッターが有効かどうか
    /// </summary>
    public bool IsLimiterEnabled
    {
        get => _isLimiterEnabled;
        set
        {
            EqualizerSnapshot? beforeSnapshot = value != _isLimiterEnabled && CanRecordUndoRedo() ? CaptureSnapshot() : null;
            if (SetProperty(ref _isLimiterEnabled, value))
            {
                _ = ApplyAudioParameterFromUiAsync(() => _equalizerService.SetLimiterEnabledAsync(value));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithEnableLimiter(value)));
                if (beforeSnapshot != null)
                {
                    RecordSnapshotTransition(
                        beforeSnapshot,
                        CaptureSnapshot(),
                        value ? "リミッターを有効化" : "リミッターを無効化",
                        mergeKey: null);
                }
            }
        }
    }

    /// <summary>
    /// 簡易出力ピークメーター表示値（0.0〜1.0）
    /// </summary>
    public double OutputPeakLevel
    {
        get => _outputPeakLevel;
        private set => SetProperty(ref _outputPeakLevel, value);
    }

    /// <summary>
    /// 出力がクリッピング閾値に到達しているかどうか
    /// </summary>
    public bool IsClipping
    {
        get => _isClipping;
        private set => SetProperty(ref _isClipping, value);
    }

    /// <summary>
    /// 現在選択中の表示タブ（"Sliders" または "Curve"）
    /// </summary>
    public string SelectedTab
    {
        get => _selectedTab;
        set
        {
            string normalized = string.Equals(value, "Curve", StringComparison.OrdinalIgnoreCase) ? "Curve" : "Sliders";
            if (SetProperty(ref _selectedTab, normalized))
            {
                Volatile.Write(ref _isCurveTabSelectedFlag, normalized == "Curve" ? 1 : 0);
                OnPropertyChanged(nameof(IsSlidersTabSelected));
                OnPropertyChanged(nameof(IsCurveTabSelected));
                _uiSettingsService.UpdateSettings(settings => settings.EqualizerSelectedTab = normalized);
                if (IsCurveTabSelected)
                {
                    NotifyCurveUpdated();
                }
            }
        }
    }

    /// <summary>
    /// 「スライダー」タブが選択中かどうか
    /// </summary>
    public bool IsSlidersTabSelected => Volatile.Read(ref _isCurveTabSelectedFlag) == 0;

    /// <summary>
    /// 「カーブ」タブが選択中かどうか
    /// </summary>
    public bool IsCurveTabSelected => Volatile.Read(ref _isCurveTabSelectedFlag) != 0;

    /// <summary>
    /// カーブタブ上でリアルタイムスペクトラムを重ね合わせ表示するかどうか
    /// </summary>
    public bool IsSpectrumOverlayEnabled
    {
        get => Volatile.Read(ref _isSpectrumOverlayEnabledFlag) != 0;
        set
        {
            bool current = Volatile.Read(ref _isSpectrumOverlayEnabledFlag) != 0;
            if (current != value)
            {
                Volatile.Write(ref _isSpectrumOverlayEnabledFlag, value ? 1 : 0);
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.ShowEqualizerSpectrumOverlay = value);
                if (!value)
                {
                    double[] emptySnapshot;
                    lock (_spectrumLock)
                    {
                        Array.Clear(_smoothedSpectrumBars);
                        _hasActiveSpectrumBars = false;
                        emptySnapshot = (double[])_smoothedSpectrumBars.Clone();
                    }

                    SpectrumUpdated?.Invoke(emptySnapshot);
                }
            }
        }
    }

    /// <summary>
    /// イコライザー画面が表示・アクティブ状態かどうか（非表示時はスペクトラム更新をスキップ）
    /// </summary>
    public bool IsViewActive
    {
        get => _isViewActive;
        set => _isViewActive = value;
    }

    /// <summary>
    /// A/B 比較の非アクティブ側スロットの 10 バンドゲイン配列（ゴーストカーブ描画用）
    /// </summary>
    public float[] InactiveSlotGains => IsSlotAActive ? (float[])_slotBGains.Clone() : (float[])_slotAGains.Clone();

    /// <summary>
    /// カーブ描画更新トリガー用のリビジョン番号
    /// </summary>
    public int CurveRevision
    {
        get => _curveRevision;
        private set => SetProperty(ref _curveRevision, value);
    }

    /// <summary>
    /// カーブ上でホバー中またはドラッグ中のバンド情報テキスト（例: "1kHz: +3.5 dB"）
    /// </summary>
    public string HoveredBandInfo
    {
        get => _hoveredBandInfo;
        set => SetProperty(ref _hoveredBandInfo, value ?? string.Empty);
    }

    /// <summary>
    /// 最新の正規化済み 64 バンドスペクトラム振幅配列のスナップショット（0.0〜1.0）
    /// </summary>
    public double[] SpectrumBars
    {
        get
        {
            lock (_spectrumLock)
            {
                return (double[])_smoothedSpectrumBars.Clone();
            }
        }
    }

    /// <summary>
    /// スペクトラムデータが更新された際に UI スレッド上で発火するイベント
    /// </summary>
    public event Action<double[]>? SpectrumUpdated;

    /// <summary>
    /// 表示タブ切替コマンド（パラメータ: "Sliders" または "Curve"）
    /// </summary>
    public ICommand SelectTabCommand { get; }

    /// <summary>
    /// イコライザーの ON/OFF バイパス切替コマンド
    /// </summary>
    public ICommand ToggleBypassCommand { get; }

    /// <summary>
    /// 指定されたイコライザープリセットを選択・適用するコマンド
    /// </summary>
    public ICommand SelectPresetCommand { get; }

    /// <summary>
    /// A/B 比較スロット切替コマンド（パラメータ: "A" または "B"）
    /// </summary>
    public ICommand SelectSlotCommand { get; }

    /// <summary>
    /// A/B スロット間コピーコマンド（パラメータ: "AtoB" または "BtoA"、省略時は選択中スロットから反対側へコピー）
    /// </summary>
    public ICommand CopySlotCommand { get; }

    /// <summary>
    /// 選択中のカスタムプリセットへ現在の設定を上書き保存するコマンド
    /// </summary>
    public ICommand SavePresetCommand { get; }

    /// <summary>
    /// 現在の設定を新しいカスタムプリセットとして新規追加保存するコマンド
    /// </summary>
    public ICommand SaveAsNewPresetCommand { get; }

    /// <summary>
    /// 選択中のカスタムプリセットの名称を変更するコマンド
    /// </summary>
    public ICommand RenamePresetCommand { get; }

    /// <summary>
    /// 選択中のカスタムプリセット削除コマンド
    /// </summary>
    public ICommand DeletePresetCommand { get; }

    /// <summary>
    /// フラットリセットコマンド
    /// </summary>
    public ICommand ResetPresetCommand { get; }

    /// <summary>
    /// 音量を5%上げるコマンド
    /// </summary>
    public ICommand IncreaseVolumeCommand { get; }

    /// <summary>
    /// 音量を5%下げるコマンド
    /// </summary>
    public ICommand DecreaseVolumeCommand { get; }

    /// <summary>
    /// 現在のプリセットを JSON ファイルへエクスポートするコマンド
    /// </summary>
    public ICommand ExportPresetCommand { get; }

    /// <summary>
    /// JSON ファイルからプリセットをインポートするコマンド
    /// </summary>
    public ICommand ImportPresetsCommand { get; }

    /// <summary>
    /// AutoEQ（Equalizer APO 形式）プロファイルを取込ダイアログから取り込むコマンド
    /// </summary>
    public ICommand ImportAutoEqCommand { get; }

    /// <summary>
    /// 出力デバイス・スマートタグ・ジャンルに応じたプリセット自動切替が有効かどうか
    /// </summary>
    public bool IsAutoSwitchEnabled
    {
        get => _isAutoSwitchEnabled;
        set
        {
            if (SetProperty(ref _isAutoSwitchEnabled, value))
            {
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithEnableAutoSwitch(value)));
                if (!value)
                {
                    AutoSwitchAppliedPreset = "-";
                    AutoSwitchReasonText = "自動切替 OFF";
                }

                if (_autoSwitchService != null)
                {
                    _ = _autoSwitchService.EvaluateAndApplyAsync();
                }
            }
        }
    }

    /// <summary>
    /// 現在検出されている音声出力デバイス名
    /// </summary>
    public string AutoSwitchDeviceName
    {
        get => _autoSwitchDeviceName;
        private set => SetProperty(ref _autoSwitchDeviceName, value);
    }

    /// <summary>
    /// 再生中トラックのジャンル／タグ要約テキスト
    /// </summary>
    public string AutoSwitchTrackContext
    {
        get => _autoSwitchTrackContext;
        private set => SetProperty(ref _autoSwitchTrackContext, value);
    }

    /// <summary>
    /// 現在自動適用されているプリセット名
    /// </summary>
    public string AutoSwitchAppliedPreset
    {
        get => _autoSwitchAppliedPreset;
        private set => SetProperty(ref _autoSwitchAppliedPreset, value);
    }

    /// <summary>
    /// 自動切替の適用理由テキスト（例: タグ優先 / ジャンル一致 / 出力機器既定）
    /// </summary>
    public string AutoSwitchReasonText
    {
        get => _autoSwitchReasonText;
        private set => SetProperty(ref _autoSwitchReasonText, value);
    }

    /// <summary>
    /// 自動切替ルール設定ダイアログを開くコマンド
    /// </summary>
    public ICommand OpenAutoSwitchSettingsCommand { get; }

    /// <summary>
    /// コンストラクタで開始された初期パラメータ・プリセット読込の完了を表すタスクを取得します
    /// </summary>
    internal Task InitializationTask { get; }

    /// <summary>
    /// EqualizerViewModelを初期化します
    /// </summary>
    /// <param name="equalizerService">イコライザーアプリケーションサービス</param>
    /// <param name="audioService">オーディオアプリケーションサービス</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="legacyAudioService">移行期間中の既存再生サービス</param>
    /// <param name="autoSwitchService">イコライザー自動切替サービス（任意）</param>
    /// <param name="smartTagsService">スマートタグアプリケーションサービス（任意）</param>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス（任意）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="uiSettingsService">UI 設定サービス（任意）</param>
    /// <param name="deviceMonitor">音声出力デバイスモニター（任意）</param>
    /// <param name="undoRedoService">共通 Undo / Redo 履歴サービス（任意）</param>
    public EqualizerViewModel(
        EqualizerApplicationService equalizerService,
        AudioApplicationService audioService,
        IEventBus eventBus,
        ISettingsService settingsService,
        IAudioService legacyAudioService,
        EqualizerAutoSwitchService? autoSwitchService = null,
        SmartTagsApplicationService? smartTagsService = null,
        LibraryApplicationService? libraryService = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IUiSettingsService? uiSettingsService = null,
        IAudioOutputDeviceMonitor? deviceMonitor = null,
        IUndoRedoService? undoRedoService = null)
    {
        _equalizerService = equalizerService ?? throw new ArgumentNullException(nameof(equalizerService));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _uiSettingsService = uiSettingsService
            ?? App.ServiceProvider?.GetService<IUiSettingsService>()
            ?? new InMemoryUiSettingsService();
        _legacyAudioService = legacyAudioService ?? throw new ArgumentNullException(nameof(legacyAudioService));
        _autoSwitchService = autoSwitchService;
        _deviceMonitor = deviceMonitor ?? App.ServiceProvider?.GetService<IAudioOutputDeviceMonitor>();
        _smartTagsService = smartTagsService;
        _libraryService = libraryService;
        _dialogService = dialogService ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _undoRedoService = undoRedoService ?? App.ServiceProvider?.GetService<IUndoRedoService>();

        var initialSettings = SettingsSyncRunner.LoadSettings(settingsService);
        var initialUiSettings = _uiSettingsService.LoadSettings();
        _volume = initialSettings.Playback.Volume.Value;
        _isEqualizerEnabled = initialSettings.Equalizer.IsEqualizerEnabled;
        _preampDb = initialSettings.Equalizer.PreampGain.Value;
        _appliedPresetPreampDb = _preampDb;
        _slotAPreampDb = _preampDb;
        _slotBPreampDb = 0.0f;
        _isAutoGainEnabled = initialSettings.Equalizer.EnableAutoGain;
        _isLimiterEnabled = initialSettings.Equalizer.EnableLimiter;
        _isAutoSwitchEnabled = initialSettings.Equalizer.EnableAutoSwitch;
        _autoSwitchReasonText = _isAutoSwitchEnabled ? "待機中" : "自動切替 OFF";
        _selectedTab = string.Equals(initialUiSettings.EqualizerSelectedTab, "Curve", StringComparison.OrdinalIgnoreCase)
            ? "Curve"
            : "Sliders";
        _isCurveTabSelectedFlag = _selectedTab == "Curve" ? 1 : 0;
        _isSpectrumOverlayEnabledFlag = initialUiSettings.ShowEqualizerSpectrumOverlay ? 1 : 0;

        // 10バンドの初期化
        for (int i = 0; i < EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length; i++)
        {
            int bandIndex = i;
            float freq = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[i];
            var bandVm = new BandViewModel
            {
                Index = bandIndex,
                Frequency = freq,
                Gain = 0.0f
            };
            bandVm.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(BandViewModel.Gain))
                {
                    if (_isApplyingPreset)
                    {
                        return;
                    }

                    EqualizerSnapshot? beforeSnapshot = CanRecordUndoRedo() ? CaptureSnapshot() : null;
                    UpdateActiveSlotGain(bandIndex, bandVm.Gain);
                    NotifyCurveUpdated();
                    _ = ApplyBandGainFromUiAsync(bandIndex, Gain.FromDecibels(bandVm.Gain));
                    if (_isAutoGainEnabled)
                    {
                        ApplyAutoGainFromCurrentBands();
                    }

                    UpdateUnsavedAndCustomState();
                    if (beforeSnapshot != null)
                    {
                        RecordSnapshotTransition(
                            beforeSnapshot,
                            CaptureSnapshot(),
                            $"{bandVm.Label}Hz を {bandVm.Gain:+0.0;-0.0;0.0} dB に調整",
                            mergeKey: $"eq-band-{_activeSlot}-{bandIndex}");
                    }
                }
            };
            Bands.Add(bandVm);
        }

        ToggleBypassCommand = new RelayCommand(_ => IsEqualizerEnabled = !IsEqualizerEnabled);
        SelectPresetCommand = new RelayCommand(param =>
        {
            if (param is EqualizerPreset preset)
            {
                if (EqualityComparer<EqualizerPreset?>.Default.Equals(_selectedPreset, preset))
                {
                    if (_hasUnsavedChanges)
                    {
                        EqualizerSnapshot? beforeSnapshot = CanRecordUndoRedo() ? CaptureSnapshot() : null;
                        float? restorePreampDb = _isAutoGainEnabled ? null : _appliedPresetPreampDb;
                        SetActiveSlotPresetState(preset, restorePreampDb ?? _preampDb, hasUnsavedChanges: false);
                        HasUnsavedChanges = false;
                        if (beforeSnapshot != null)
                        {
                            EqualizerSnapshot afterSnapshot = BuildPresetSnapshot(beforeSnapshot, preset, explicitPreampDb: restorePreampDb);
                            RecordSnapshotTransition(beforeSnapshot, afterSnapshot, $"プリセット「{preset.Name}」を再適用", mergeKey: null);
                        }

                        _ = ApplyPresetAsync(preset, explicitPreampDb: restorePreampDb);
                        SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithLastUsedEffectPreset(preset.Name)));
                    }
                }
                else
                {
                    SelectedPreset = preset;
                }
            }
        });
        SelectSlotCommand = new RelayCommand(async slot => await SelectSlotAsync(slot as string));
        CopySlotCommand = new RelayCommand(async direction => await CopySlotAsync(direction as string));
        SelectTabCommand = new RelayCommand(tab => SelectedTab = tab as string ?? "Sliders");

        ResetPresetCommand = new RelayCommand(async _ => await ResetToFlatAsync());

        _savePresetCommand = new ExplicitRelayCommand(async () => await OverwriteSelectedPresetAsync(), () => CanOverwriteSelectedPreset);
        SavePresetCommand = _savePresetCommand;
        SaveAsNewPresetCommand = new RelayCommand(async name => await SaveAsNewPresetAsync(name as string));
        _renamePresetCommand = new ExplicitRelayCommand(async () => await RenameSelectedPresetAsync(), () => CanRenameSelectedPreset);
        RenamePresetCommand = _renamePresetCommand;
        _deletePresetCommand = new ExplicitRelayCommand(async () => await DeleteSelectedPresetAsync(), () => CanDeleteSelectedPreset);
        DeletePresetCommand = _deletePresetCommand;
        ExportPresetCommand = new RelayCommand(async _ => await ExportPresetWithDialogAsync());
        ImportPresetsCommand = new RelayCommand(async _ => await ImportPresetsWithDialogAsync());
        ImportAutoEqCommand = new RelayCommand(async _ => await ImportAutoEqWithDialogAsync());
        OpenAutoSwitchSettingsCommand = new RelayCommand(async _ => await OpenAutoSwitchSettingsDialogAsync());
        IncreaseVolumeCommand = new RelayCommand(_ => Volume += 0.05);
        DecreaseVolumeCommand = new RelayCommand(_ => Volume -= 0.05);

        _eventBus.Subscribe<EqualizerPresetChangedEvent>(HandleAsync);
        _eventBus.Subscribe<EqualizerParametersChangedEvent>(HandleAsync);
        _eventBus.Subscribe<VolumeChangedEvent>(HandleAsync);
        _legacyAudioService.VolumeChanged += OnLegacyVolumeChanged;
        if (_autoSwitchService != null)
        {
            _autoSwitchService.StatusChanged += OnAutoSwitchStatusChanged;
            ApplyAutoSwitchStatus(_autoSwitchService.CurrentStatus);
        }

        InitializationTask = InitializeAsync();
        StartPeakMeterTimerIfUiAvailable();
    }

    private async Task InitializeAsync()
    {
        Interlocked.Increment(ref _isInitializing);
        try
        {
            await InitializeAudioParametersAsync();
            await LoadPresetsAsync();
            if (_autoSwitchService != null)
            {
                await _autoSwitchService.EvaluateAndApplyAsync();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _isInitializing);
        }
    }

    private async Task InitializeAudioParametersAsync()
    {
        await ApplyAudioParameterFromUiAsync(async () =>
        {
            await _equalizerService.SetEnabledAsync(_isEqualizerEnabled);
            await _equalizerService.SetPreampAsync(_preampDb);
            await _equalizerService.SetLimiterEnabledAsync(_isLimiterEnabled);
        });
    }

    private async Task ApplyBandGainFromUiAsync(int bandIndex, Gain gain)
    {
        Interlocked.Increment(ref _suppressSelfPresetEventCount);
        try
        {
            await _equalizerService.UpdateBandGainAsync(bandIndex, gain);
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSelfPresetEventCount);
        }
    }

    private async Task ApplyAudioParameterFromUiAsync(Func<Task> applyAction)
    {
        Interlocked.Increment(ref _suppressSelfParameterEventCount);
        try
        {
            await applyAction();
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSelfParameterEventCount);
        }
    }

    private void StartPeakMeterTimerIfUiAvailable()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        _peakMeterTimer = new Timer(OnPeakMeterTimerTick, null, PEAK_POLL_INTERVAL_MS, PEAK_POLL_INTERVAL_MS);
    }

    private void OnPeakMeterTimerTick(object? state)
    {
        if (_disposed || Interlocked.CompareExchange(ref _timerCallbackActive, 1, 0) != 0)
        {
            return;
        }

        try
        {
            float rawPeak = _equalizerService.GetOutputPeakLevel();
            if (!float.IsFinite(rawPeak) || rawPeak < 0.0f)
            {
                rawPeak = 0.0f;
            }

            bool needPeakDispatch = !(rawPeak == 0.0f && Volatile.Read(ref _clipHoldCounter) == 0 && _outputPeakLevel == 0.0 && !_isClipping);
            double[]? spectrumSnapshot = TryPrepareSpectrumSnapshot();

            if (!needPeakDispatch && spectrumSnapshot == null)
            {
                return;
            }

            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return;
            }

            dispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                {
                    return;
                }

                if (needPeakDispatch)
                {
                    ApplyOutputPeakLevel(rawPeak);
                }

                if (spectrumSnapshot != null && IsCurveTabSelected && IsSpectrumOverlayEnabled)
                {
                    SpectrumUpdated?.Invoke(spectrumSnapshot);
                }
            });
        }
        finally
        {
            Volatile.Write(ref _timerCallbackActive, 0);
        }
    }

    /// <summary>
    /// カーブタブ表示中かつスペクトラム重ね合わせ有効時に FFT から 64 バンドスペクトラムを更新します
    /// </summary>
    /// <returns>再描画が必要な場合は <see langword="true"/></returns>
    public bool RefreshSpectrumOverlay()
    {
        if (_disposed)
        {
            return false;
        }

        double[]? snapshot = TryPrepareSpectrumSnapshot();
        if (snapshot != null)
        {
            SpectrumUpdated?.Invoke(snapshot);
            return true;
        }

        return false;
    }

    private double[]? TryPrepareSpectrumSnapshot()
    {
        if (!_isViewActive || !IsCurveTabSelected || !IsSpectrumOverlayEnabled)
        {
            return null;
        }

        lock (_spectrumLock)
        {
            if (!_isViewActive || !IsCurveTabSelected || !IsSpectrumOverlayEnabled)
            {
                return null;
            }

            if (_legacyAudioService.TryGetLatestFftMagnitudes(_fftMagnitudesBuffer, out int sampleRate) && sampleRate > 0)
            {
                _spectrumCalculator.CalculateBars(_fftMagnitudesBuffer, _rawSpectrumBars, sampleRate);
                bool anyNonZero = false;
                for (int i = 0; i < _smoothedSpectrumBars.Length; i++)
                {
                    double normalized = Math.Clamp(_rawSpectrumBars[i] / SPECTRUM_NORMALIZE_MAX, 0.0, 1.0);
                    double prev = _smoothedSpectrumBars[i];
                    double next = normalized >= prev
                        ? prev + ((normalized - prev) * SPECTRUM_SMOOTH_UP)
                        : prev * SPECTRUM_DECAY_FACTOR;
                    if (next < 0.005)
                    {
                        next = 0.0;
                    }
                    else
                    {
                        anyNonZero = true;
                    }

                    _smoothedSpectrumBars[i] = next;
                }

                _hasActiveSpectrumBars = anyNonZero;
                return (double[])_smoothedSpectrumBars.Clone();
            }

            if (!_hasActiveSpectrumBars)
            {
                return null;
            }

            bool stillActive = false;
            for (int i = 0; i < _smoothedSpectrumBars.Length; i++)
            {
                double next = _smoothedSpectrumBars[i] * SPECTRUM_DECAY_FACTOR;
                if (next < 0.005)
                {
                    next = 0.0;
                }
                else
                {
                    stillActive = true;
                }

                _smoothedSpectrumBars[i] = next;
            }

            _hasActiveSpectrumBars = stillActive;
            return (double[])_smoothedSpectrumBars.Clone();
        }
    }

    private void NotifyCurveUpdated()
    {
        OnPropertyChanged(nameof(InactiveSlotGains));
        CurveRevision++;
    }

    /// <summary>
    /// DSP から最新の出力ピークレベルを取得し、ピークメーターおよびクリップ警告状態を更新します
    /// </summary>
    public void RefreshOutputPeakLevel()
    {
        if (_disposed)
        {
            return;
        }

        float rawPeak = _equalizerService.GetOutputPeakLevel();
        ApplyOutputPeakLevel(rawPeak);
    }

    private void ApplyOutputPeakLevel(float rawPeak)
    {
        if (_disposed)
        {
            return;
        }

        if (!float.IsFinite(rawPeak) || rawPeak < 0.0f)
        {
            rawPeak = 0.0f;
        }

        double clampedPeak = Math.Clamp(rawPeak, 0.0, 1.0);
        if (clampedPeak >= OutputPeakLevel)
        {
            OutputPeakLevel = clampedPeak;
        }
        else
        {
            OutputPeakLevel = Math.Max(clampedPeak, Math.Max(0.0, OutputPeakLevel - PEAK_DECAY_STEP));
        }

        if (rawPeak >= CLIP_WARNING_THRESHOLD)
        {
            Volatile.Write(ref _clipHoldCounter, CLIP_HOLD_TICKS);
            IsClipping = true;
        }
        else
        {
            int hold = Volatile.Read(ref _clipHoldCounter);
            if (hold > 0)
            {
                hold--;
                Volatile.Write(ref _clipHoldCounter, hold);
                if (hold == 0)
                {
                    IsClipping = false;
                }
            }
            else
            {
                IsClipping = false;
            }
        }
    }

    private void UpdateActiveSlotGain(int bandIndex, float gainDb)
    {
        float[] targetSlot = IsSlotBActive ? _slotBGains : _slotAGains;
        if (bandIndex >= 0 && bandIndex < targetSlot.Length)
        {
            targetSlot[bandIndex] = gainDb;
        }
    }

    private void UpdateActiveSlotPreamp(float preampDb)
    {
        if (IsSlotBActive)
        {
            if (!EqualityComparer<float>.Default.Equals(_slotBPreampDb, preampDb))
            {
                _slotBPreampDb = preampDb;
                OnPropertyChanged(nameof(SlotBPreampDb));
            }
        }
        else if (!EqualityComparer<float>.Default.Equals(_slotAPreampDb, preampDb))
        {
            _slotAPreampDb = preampDb;
            OnPropertyChanged(nameof(SlotAPreampDb));
        }
    }

    private void CaptureCurrentStateToActiveSlot()
    {
        float[] targetSlot = IsSlotBActive ? _slotBGains : _slotAGains;
        int count = Math.Min(Bands.Count, targetSlot.Length);
        for (int i = 0; i < count; i++)
        {
            targetSlot[i] = Bands[i].Gain;
        }

        UpdateActiveSlotPreamp(_preampDb);
        SetActiveSlotPresetState(_selectedPreset, _appliedPresetPreampDb, _hasUnsavedChanges);
    }

    private void ApplyAutoGainFromCurrentBands()
    {
        float recommendedPreamp = EqualizerSettings.CalculateAutoGainPreampDb(Bands.Select(b => b.Gain));
        _isAutoApplyingPreamp = true;
        try
        {
            PreampDb = recommendedPreamp;
        }
        finally
        {
            _isAutoApplyingPreamp = false;
        }
    }

    /// <summary>
    /// 指定された A/B 比較スロット（"A" または "B"）へ切り替え、10 バンドゲインおよびプリアンプ値を DSP へ即時反映します
    /// </summary>
    /// <param name="slotName">切替先スロット名（"A" または "B"）</param>
    /// <returns>非同期タスク</returns>
    public async Task SelectSlotAsync(string? slotName)
    {
        string normalizedSlot = string.Equals(slotName, "B", StringComparison.OrdinalIgnoreCase) ? "B" : "A";
        if (string.Equals(ActiveSlot, normalizedSlot, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        CaptureCurrentStateToActiveSlot();
        ActiveSlot = normalizedSlot;
        float[] targetGains = IsSlotBActive ? _slotBGains : _slotAGains;
        float targetPreampDb = IsSlotBActive ? _slotBPreampDb : _slotAPreampDb;
        EqualizerPreset? targetPreset = IsSlotBActive ? _slotBPreset : _slotAPreset;
        float targetAppliedPreampDb = IsSlotBActive ? _slotBAppliedPresetPreampDb : _slotAAppliedPresetPreampDb;
        bool targetHasUnsaved = IsSlotBActive ? _slotBHasUnsavedChanges : _slotAHasUnsavedChanges;
        await ApplySlotStateToBandsAndDspAsync(
            targetGains,
            targetPreampDb,
            targetPreset,
            targetAppliedPreampDb,
            targetHasUnsaved,
            $"Slot {ActiveSlot}");
    }

    /// <summary>
    /// A/B 比較スロット間で 10 バンドゲインおよびプリアンプ値をコピーします
    /// </summary>
    /// <param name="direction">コピー方向（"AtoB" / "BtoA"、省略時は現在のアクティブスロットから反対スロットへコピー）</param>
    /// <returns>非同期タスク</returns>
    public async Task CopySlotAsync(string? direction = null)
    {
        CaptureCurrentStateToActiveSlot();

        bool copyAToB;
        if (string.Equals(direction, "AtoB", StringComparison.OrdinalIgnoreCase))
        {
            copyAToB = true;
        }
        else if (string.Equals(direction, "BtoA", StringComparison.OrdinalIgnoreCase))
        {
            copyAToB = false;
        }
        else
        {
            copyAToB = IsSlotAActive;
        }

        if (copyAToB)
        {
            Array.Copy(_slotAGains, _slotBGains, _slotAGains.Length);
            _slotBPreset = _slotAPreset;
            _slotBAppliedPresetPreampDb = _slotAAppliedPresetPreampDb;
            _slotBHasUnsavedChanges = _slotAHasUnsavedChanges;
            if (!EqualityComparer<float>.Default.Equals(_slotBPreampDb, _slotAPreampDb))
            {
                _slotBPreampDb = _slotAPreampDb;
                OnPropertyChanged(nameof(SlotBPreampDb));
            }

            if (IsSlotBActive)
            {
                await ApplySlotStateToBandsAndDspAsync(
                    _slotBGains,
                    _slotBPreampDb,
                    _slotBPreset,
                    _slotBAppliedPresetPreampDb,
                    _slotBHasUnsavedChanges,
                    "Slot B");
            }
            else
            {
                NotifyCurveUpdated();
            }
        }
        else
        {
            Array.Copy(_slotBGains, _slotAGains, _slotBGains.Length);
            _slotAPreset = _slotBPreset;
            _slotAAppliedPresetPreampDb = _slotBAppliedPresetPreampDb;
            _slotAHasUnsavedChanges = _slotBHasUnsavedChanges;
            if (!EqualityComparer<float>.Default.Equals(_slotAPreampDb, _slotBPreampDb))
            {
                _slotAPreampDb = _slotBPreampDb;
                OnPropertyChanged(nameof(SlotAPreampDb));
            }

            if (IsSlotAActive)
            {
                await ApplySlotStateToBandsAndDspAsync(
                    _slotAGains,
                    _slotAPreampDb,
                    _slotAPreset,
                    _slotAAppliedPresetPreampDb,
                    _slotAHasUnsavedChanges,
                    "Slot A");
            }
            else
            {
                NotifyCurveUpdated();
            }
        }
    }

    private async Task ApplySlotStateToBandsAndDspAsync(
        float[] gains,
        float preampDb,
        EqualizerPreset? targetPreset,
        float targetAppliedPresetPreampDb,
        bool targetHasUnsavedChanges,
        string presetName)
    {
        if (_disposed)
        {
            return;
        }

        float[] gainsSnapshot = (float[])gains.Clone();
        float normalizedPreamp = EqualizerSettings.NormalizePreampDb(preampDb);
        int applyVersion = Interlocked.Increment(ref _slotApplyVersion);

        // await より前に UI 状態を同期確定させ、A/B 連続切替時の ActiveSlot と Bands/PreampDb/SelectedPreset の不整合ウィンドウをなくす
        RunOnUiThread(() =>
        {
            if (_disposed || Volatile.Read(ref _slotApplyVersion) != applyVersion)
            {
                return;
            }

            _isApplyingPreset = true;
            try
            {
                for (int i = 0; i < Math.Min(Bands.Count, gainsSnapshot.Length); i++)
                {
                    Bands[i].Gain = gainsSnapshot[i];
                }

                bool selectionChanged = !EqualityComparer<EqualizerPreset?>.Default.Equals(_selectedPreset, targetPreset);
                _selectedPreset = targetPreset;
                _appliedPresetPreampDb = targetAppliedPresetPreampDb;

                if (SetProperty(ref _preampDb, normalizedPreamp, nameof(PreampDb)))
                {
                    OnPropertyChanged(nameof(PreampDbText));
                }

                UpdateActiveSlotPreamp(normalizedPreamp);
                IsCustom = targetHasUnsavedChanges || (targetPreset?.IsCustom ?? false);
                HasUnsavedChanges = targetHasUnsavedChanges;
                if (selectionChanged)
                {
                    OnPropertyChanged(nameof(SelectedPreset));
                    NotifySelectedPresetActionStatesChanged();
                }

                NotifyPresetDisplayStateChanged();
            }
            finally
            {
                _isApplyingPreset = false;
            }

            NotifyCurveUpdated();
        });

        var bands = new FrequencyBand[EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length];
        for (int i = 0; i < bands.Length; i++)
        {
            float gain = i < gainsSnapshot.Length ? gainsSnapshot[i] : 0.0f;
            bands[i] = new FrequencyBand(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[i], Gain.FromDecibels(gain));
        }

        var slotPreset = new EqualizerPreset(presetName, bands, isCustom: true);

        Task dspTask;
        lock (_slotDspSyncLock)
        {
            Task previousDsp = _slotDspTaskChain;
            dspTask = ExecuteSlotDspAsync(previousDsp, slotPreset, normalizedPreamp, applyVersion);
            _slotDspTaskChain = dspTask;
        }

        await dspTask;

        if (_disposed || Volatile.Read(ref _slotApplyVersion) != applyVersion)
        {
            return;
        }

        await _settingsService.UpdateSettingsAsync(settings =>
            _disposed || Volatile.Read(ref _slotApplyVersion) != applyVersion
                ? settings
                : settings.WithEqualizer(eq => eq.WithPreampDb(normalizedPreamp)));
    }

    private async Task ExecuteSlotDspAsync(Task previousDsp, EqualizerPreset slotPreset, float normalizedPreamp, int applyVersion)
    {
        try
        {
            await previousDsp.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 先行スロット適用の失敗で後続スロット適用チェーンを中断させない
        }

        if (_disposed || Volatile.Read(ref _slotApplyVersion) != applyVersion)
        {
            return;
        }

        Interlocked.Increment(ref _suppressSelfPresetEventCount);
        try
        {
            await _equalizerService.ApplyPresetAsync(slotPreset).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSelfPresetEventCount);
        }

        if (_disposed || Volatile.Read(ref _slotApplyVersion) != applyVersion)
        {
            return;
        }

        await ApplyAudioParameterFromUiAsync(() => _equalizerService.SetPreampAsync(normalizedPreamp)).ConfigureAwait(false);
    }

    /// <summary>
    /// プリセット一覧を読み込みます
    /// </summary>
    /// <returns>非同期タスク</returns>
    public async Task LoadPresetsAsync()
    {
        var presets = await _equalizerService.GetPresetsAsync();
        string? lastUsedPreset = (await _settingsService.LoadSettingsAsync()).Equalizer.LastUsedEffectPreset;
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            EqualizerPreset? nextSelected;
            bool hadPreviousSelection;
            _isReloadingPresets = true;
            try
            {
                lock (_presetsSyncLock)
                {
                    hadPreviousSelection = _selectedPreset != null;
                    Presets.Clear();
                    foreach (var p in presets)
                    {
                        Presets.Add(p);
                    }

                    nextSelected = Presets.FirstOrDefault(p => string.Equals(p.Name, lastUsedPreset, StringComparison.Ordinal))
                        ?? Presets.FirstOrDefault(p => string.Equals(p.Name, lastUsedPreset, StringComparison.OrdinalIgnoreCase))
                        ?? Presets.FirstOrDefault();
                    _slotAPreset = ResolvePresetInCollectionLocked(_slotAPreset);
                    _slotBPreset = ResolvePresetInCollectionLocked(_slotBPreset)
                        ?? EnsureBuiltInFlatPresetLocked();
                    _selectedPreset = null;
                }
            }
            finally
            {
                _isReloadingPresets = false;
            }

            if (nextSelected != null)
            {
                Interlocked.Increment(ref _isInitializing);
                try
                {
                    SelectedPreset = nextSelected;
                }
                finally
                {
                    Interlocked.Decrement(ref _isInitializing);
                }
            }
            else if (hadPreviousSelection)
            {
                OnPropertyChanged(nameof(SelectedPreset));
                NotifyPresetDisplayStateChanged();
                NotifySelectedPresetActionStatesChanged();
            }
        });
    }

    /// <summary>
    /// 外部更新（MCP サーバからの IPC 通知等）を受けて、現在適用中の DSP ゲイン・プリアンプ・カスタム調整状態を破壊せずに
    /// プリセット一覧を永続化リポジトリから最新化し、自動切替サービスへカタログ同期イベントを通知します。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SyncPresetsFromRepositoryAsync(CancellationToken cancellationToken = default)
    {
        await ReloadPresetsPreservingStateAsync(cancellationToken).ConfigureAwait(false);
        if (_disposed)
        {
            return;
        }

        await _eventBus.PublishAsync(
            new EqualizerPresetsCatalogChangedEvent(EqualizerPresetCatalogChangeKind.Synced),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 現在適用中のバンドゲイン・DSP 状態・カスタム調整値を維持したまま、プリセット一覧のみを永続化リポジトリから最新化します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task ReloadPresetsPreservingStateAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        IReadOnlyList<EqualizerPreset> presets = await _equalizerService
            .GetPresetsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            EqualizerPreset? matched = null;
            _isReloadingPresets = true;
            try
            {
                lock (_presetsSyncLock)
                {
                    EqualizerPreset? previousSelected = _selectedPreset;
                    EqualizerPresetId? previousId = previousSelected?.Id;
                    string? previousName = previousSelected?.Name;

                    Presets.Clear();
                    foreach (var preset in presets)
                    {
                        Presets.Add(preset);
                    }

                    if (previousSelected != null)
                    {
                        matched = Presets.FirstOrDefault(p => previousId.HasValue && p.Id == previousId.Value)
                            ?? Presets.FirstOrDefault(p => string.Equals(p.Name, previousName, StringComparison.Ordinal))
                            ?? Presets.FirstOrDefault(p => string.Equals(p.Name, previousName, StringComparison.OrdinalIgnoreCase));
                    }

                    _slotAPreset = ResolvePresetInCollectionLocked(_slotAPreset) ?? EnsureBuiltInFlatPresetLocked();
                    _slotAHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotAGains, _slotAPreampDb, _slotAPreset, _slotAAppliedPresetPreampDb);
                    _slotBPreset = ResolvePresetInCollectionLocked(_slotBPreset) ?? EnsureBuiltInFlatPresetLocked();
                    _slotBHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotBGains, _slotBPreampDb, _slotBPreset, _slotBAppliedPresetPreampDb);
                }

                _selectedPreset = matched;
                OnPropertyChanged(nameof(SelectedPreset));
                NotifyPresetDisplayStateChanged();
                NotifySelectedPresetActionStatesChanged();
            }
            finally
            {
                _isReloadingPresets = false;
            }
        });
    }

    private async Task ApplyPresetAsync(EqualizerPreset preset, float? explicitPreampDb = null)
    {
        int applyVersion = Interlocked.Increment(ref _slotApplyVersion);
        string targetSlot = ActiveSlot;
        Interlocked.Increment(ref _suppressSelfPresetEventCount);
        try
        {
            await _equalizerService.ApplyPresetAsync(preset);
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSelfPresetEventCount);
        }

        RunOnUiThread(() =>
        {
            if (_disposed
                || Volatile.Read(ref _slotApplyVersion) != applyVersion
                || !string.Equals(_activeSlot, targetSlot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _isApplyingPreset = true;
            try
            {
                for (int i = 0; i < Math.Min(Bands.Count, preset.Bands.Count); i++)
                {
                    float gain = preset.Bands[i].Gain.Value;
                    Bands[i].Gain = gain;
                    UpdateActiveSlotGain(i, gain);
                }

                IsCustom = preset.IsCustom;
                HasUnsavedChanges = false;
            }
            finally
            {
                _isApplyingPreset = false;
            }

            float? targetPreampDb = explicitPreampDb ?? preset.PreampDb;
            if (targetPreampDb.HasValue)
            {
                float normalizedTarget = EqualizerSettings.NormalizePreampDb(targetPreampDb.Value);
                bool alreadyAppliedInService = preset.PreampDb.HasValue
                    && Math.Abs(EqualizerSettings.NormalizePreampDb(preset.PreampDb.Value) - normalizedTarget) <= GAIN_COMPARISON_EPSILON;
                if (alreadyAppliedInService)
                {
                    // サービス層の ApplyPresetAsync で DSP へ適用済みのため、UI 同期と設定永続化のみ行い二重適用を防ぐ
                    if (SetProperty(ref _preampDb, normalizedTarget, nameof(PreampDb)))
                    {
                        OnPropertyChanged(nameof(PreampDbText));
                    }

                    SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithPreampDb(normalizedTarget)));
                }
                else
                {
                    _isAutoApplyingPreamp = true;
                    try
                    {
                        PreampDb = normalizedTarget;
                    }
                    finally
                    {
                        _isAutoApplyingPreamp = false;
                    }
                }
            }
            else if (_isAutoGainEnabled)
            {
                ApplyAutoGainFromCurrentBands();
            }

            _appliedPresetPreampDb = _preampDb;
            UpdateActiveSlotPreamp(_preampDb);
            SetActiveSlotPresetState(preset, _preampDb, hasUnsavedChanges: false);
            HasUnsavedChanges = false;
            NotifyCurveUpdated();
        });
    }

    /// <summary>
    /// プリセット名の最大文字数
    /// </summary>
    internal const int PresetNameMaxLength = InputBox.DefaultMaxLength;

    /// <summary>
    /// プリセット名の空文字・文字数上限・組み込みプリセットおよび既存カスタムプリセットとの重複を検証し、エラーメッセージを返します（正常時は <see langword="null"/>）
    /// </summary>
    /// <param name="input">入力されたプリセット名</param>
    /// <param name="excludePresetName">リネーム元など重複チェックから除外するプリセット名（任意）</param>
    /// <returns>エラーメッセージ。有効な場合は <see langword="null"/></returns>
    internal string? ValidatePresetName(string? input, string? excludePresetName = null)
    {
        string trimmed = (input ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "プリセット名を入力してください。";
        }

        if (trimmed.Length > PresetNameMaxLength)
        {
            return $"プリセット名は {PresetNameMaxLength} 文字以内で入力してください。";
        }

        bool conflictsWithBuiltIn = Presets.Any(p =>
            !p.IsCustom
            && string.Equals(p.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));

        if (conflictsWithBuiltIn)
        {
            return "組み込みプリセットと同じ名前は使用できません。";
        }

        bool conflictsWithCustom = Presets.Any(p =>
            p.IsCustom
            && !string.Equals(p.Name.Trim(), (excludePresetName ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));

        if (conflictsWithCustom)
        {
            return "同じ名前のカスタムプリセットが既に存在します。";
        }

        return null;
    }

    /// <summary>
    /// 選択中のカスタムプリセットへ現在の 10 バンドゲイン設定を上書き保存します。
    /// </summary>
    /// <returns>上書き保存処理の完了を表すタスク。</returns>
    internal async Task OverwriteSelectedPresetAsync()
    {
        var preset = SelectedPreset;
        if (preset == null || !preset.IsCustom)
        {
            return;
        }

        string originSlot = ActiveSlot;
        float originPreampDb = PreampDb;
        var updatedPreset = new EqualizerPreset(
            preset.Id,
            preset.Name,
            Bands.Select((b, idx) => new FrequencyBand(
                EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[idx],
                Gain.FromDecibels(b.Gain))),
            isCustom: true,
            preampDb: originPreampDb);

        await _equalizerService.SaveCustomPresetAsync(updatedPreset);
        RunOnUiThread(() =>
        {
            lock (_presetsSyncLock)
            {
                int index = Presets.IndexOf(preset);
                if (index < 0)
                {
                    var existing = Presets.FirstOrDefault(p => p.IsCustom && (p.Id == updatedPreset.Id || string.Equals(p.Name, updatedPreset.Name, StringComparison.OrdinalIgnoreCase)));
                    index = existing != null ? Presets.IndexOf(existing) : -1;
                }

                if (index >= 0)
                {
                    Presets[index] = updatedPreset;
                }
                else
                {
                    Presets.Add(updatedPreset);
                }
            }

            if (string.Equals(_activeSlot, originSlot, StringComparison.OrdinalIgnoreCase))
            {
                bool unsavedChanged = _hasUnsavedChanges;
                _hasUnsavedChanges = false;
                _appliedPresetPreampDb = originPreampDb;
                _selectedPreset = updatedPreset;
                SetActiveSlotPresetState(updatedPreset, originPreampDb, hasUnsavedChanges: false);
                UpdateInactiveSlotPresetReference(preset, updatedPreset, isOverwrite: true);
                OnPropertyChanged(nameof(SelectedPreset));
                if (unsavedChanged)
                {
                    OnPropertyChanged(nameof(HasUnsavedChanges));
                }
            }
            else
            {
                SetSlotPresetStateByName(originSlot, updatedPreset, originPreampDb, hasUnsavedChanges: false);
                if (MatchesPresetReference(_selectedPreset, preset))
                {
                    _selectedPreset = updatedPreset;
                    _appliedPresetPreampDb = originPreampDb;
                    bool unsaved = ComputeHasUnsavedChanges();
                    IsCustom = unsaved || updatedPreset.IsCustom;
                    HasUnsavedChanges = unsaved;
                    SetActiveSlotPresetState(updatedPreset, originPreampDb, unsaved);
                    OnPropertyChanged(nameof(SelectedPreset));
                }
            }

            NotifyPresetDisplayStateChanged();
            NotifySelectedPresetActionStatesChanged();
        });

        _toastService?.ShowSuccess($"プリセット「{updatedPreset.Name}」を上書き保存しました");
    }

    /// <summary>
    /// 現在の 10 バンドゲイン設定を新しいカスタムプリセットとして追加保存します。
    /// </summary>
    /// <param name="requestedName">指定されたプリセット名（省略時は名称入力ダイアログを表示）</param>
    /// <returns>新規保存処理の完了を表すタスク。</returns>
    internal async Task SaveAsNewPresetAsync(string? requestedName = null)
    {
        string? name = requestedName;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = _dialogService.ShowInput(
                message: "プリセット名を入力してください:",
                title: "新規プリセットの保存",
                defaultText: $"User Preset {DateTime.Now:MM-dd HH:mm}",
                maxLength: PresetNameMaxLength,
                validator: input => ValidatePresetName(input));
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }
        }
        else
        {
            string? validationError = ValidatePresetName(name);
            if (!string.IsNullOrEmpty(validationError))
            {
                _dialogService.ShowMessage(validationError, "新規プリセットの保存", DialogButtons.Ok, DialogIcon.Warning);
                return;
            }
        }

        string trimmedName = name.Trim();
        var customPreset = new EqualizerPreset(
            trimmedName,
            Bands.Select((b, idx) => new FrequencyBand(
                EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[idx],
                Gain.FromDecibels(b.Gain))),
            isCustom: true,
            preampDb: PreampDb);

        await _equalizerService.SaveCustomPresetAsync(customPreset);
        RunOnUiThread(() =>
        {
            lock (_presetsSyncLock)
            {
                AddOrReplacePresetInCollection(customPreset);
            }

            SelectedPreset = customPreset;
        });

        _toastService?.ShowSuccess($"プリセット「{trimmedName}」を保存しました");
    }

    /// <summary>
    /// 選択中のカスタムプリセットの名称を名称入力ダイアログ経由で変更します。
    /// </summary>
    /// <param name="requestedNewName">変更後のプリセット名（省略時は名称入力ダイアログを表示）</param>
    /// <returns>名称変更処理の完了を表すタスク。</returns>
    internal async Task RenameSelectedPresetAsync(string? requestedNewName = null)
    {
        var preset = SelectedPreset;
        if (preset == null || !preset.IsCustom)
        {
            return;
        }

        string? newName = requestedNewName;
        if (string.IsNullOrWhiteSpace(newName))
        {
            newName = _dialogService.ShowInput(
                message: "新しいプリセット名を入力してください:",
                title: "プリセット名の変更",
                defaultText: preset.Name,
                maxLength: PresetNameMaxLength,
                validator: input => ValidatePresetName(input, preset.Name));
            if (string.IsNullOrWhiteSpace(newName))
            {
                return;
            }
        }
        else
        {
            string? validationError = ValidatePresetName(newName, preset.Name);
            if (!string.IsNullOrEmpty(validationError))
            {
                _dialogService.ShowMessage(validationError, "プリセット名の変更", DialogButtons.Ok, DialogIcon.Warning);
                return;
            }
        }

        string originSlot = ActiveSlot;
        Result<EqualizerPreset> renameResult = await _equalizerService.RenameCustomPresetAsync(preset.Name, newName);
        if (!renameResult.IsSuccess || renameResult.Value == null)
        {
            _dialogService.ShowMessage(
                renameResult.ErrorMessage ?? "プリセット名の変更に失敗しました。",
                "プリセット名の変更",
                DialogButtons.Ok,
                DialogIcon.Warning);
            return;
        }

        EqualizerPreset renamedPreset = renameResult.Value;
        RunOnUiThread(() =>
        {
            lock (_presetsSyncLock)
            {
                int index = Presets.IndexOf(preset);
                if (index < 0)
                {
                    var existing = Presets.FirstOrDefault(p => p.IsCustom && (p.Id == renamedPreset.Id || string.Equals(p.Name, preset.Name, StringComparison.OrdinalIgnoreCase)));
                    index = existing != null ? Presets.IndexOf(existing) : -1;
                }

                if (index >= 0)
                {
                    Presets[index] = renamedPreset;
                }
                else
                {
                    Presets.Add(renamedPreset);
                }
            }

            if (string.Equals(_activeSlot, originSlot, StringComparison.OrdinalIgnoreCase))
            {
                _selectedPreset = renamedPreset;
                SetActiveSlotPresetState(renamedPreset, _appliedPresetPreampDb, _hasUnsavedChanges);
                UpdateInactiveSlotPresetReference(preset, renamedPreset, isOverwrite: false);
                OnPropertyChanged(nameof(SelectedPreset));
            }
            else
            {
                UpdateSlotPresetReferenceByName(originSlot, preset, renamedPreset, isOverwrite: false);
                if (MatchesPresetReference(_selectedPreset, preset))
                {
                    _selectedPreset = renamedPreset;
                    SetActiveSlotPresetState(renamedPreset, _appliedPresetPreampDb, _hasUnsavedChanges);
                    OnPropertyChanged(nameof(SelectedPreset));
                }
            }

            NotifyPresetDisplayStateChanged();
            NotifySelectedPresetActionStatesChanged();
        });

        _toastService?.ShowSuccess($"プリセット名を「{renamedPreset.Name}」に変更しました");
    }

    /// <summary>
    /// 選択中のカスタムプリセットを確認ダイアログのうえ削除します。
    /// </summary>
    /// <returns>削除処理の完了を表すタスク。</returns>
    internal async Task DeleteSelectedPresetAsync()
    {
        var preset = SelectedPreset;
        if (preset == null)
        {
            return;
        }

        if (!preset.IsCustom)
        {
            return;
        }

        if (!_dialogService.ShowConfirmation(
                $"プリセット '{preset.Name}' を削除しますか？",
                "プリセットの削除",
                DialogIcon.Warning,
                DialogButtons.YesNo,
                isDestructive: true))
        {
            return;
        }

        if (await _equalizerService.DeleteCustomPresetAsync(preset.Name))
        {
            EqualizerPreset? flatPresetToApply = null;
            RunOnUiThread(() =>
            {
                bool isDeletedPresetSelected = ReferenceEquals(_selectedPreset, preset)
                    || (_selectedPreset != null
                        && _selectedPreset.IsCustom
                        && (_selectedPreset.Id == preset.Id
                            || string.Equals(_selectedPreset.Name, preset.Name, StringComparison.OrdinalIgnoreCase)));

                if (isDeletedPresetSelected)
                {
                    // 自動切替フォールバック等で既に別プリセットへ遷移していない場合は、
                    // ComboBox の一時的な空欄化を防ぐため Remove より先に組み込み Flat へ選択参照を切り替える
                    lock (_presetsSyncLock)
                    {
                        flatPresetToApply = EnsureBuiltInFlatPresetLocked();
                        _selectedPreset = flatPresetToApply;
                    }

                    bool isCustomChanged = _isCustom;
                    bool unsavedChanged = _hasUnsavedChanges;
                    SetActiveSlotPresetState(flatPresetToApply, 0.0f, hasUnsavedChanges: false);
                    _isCustom = false;
                    _hasUnsavedChanges = false;
                    OnPropertyChanged(nameof(SelectedPreset));
                    if (isCustomChanged)
                    {
                        OnPropertyChanged(nameof(IsCustom));
                    }

                    if (unsavedChanged)
                    {
                        OnPropertyChanged(nameof(HasUnsavedChanges));
                    }

                    NotifyPresetDisplayStateChanged();
                    NotifySelectedPresetActionStatesChanged();
                }

                lock (_presetsSyncLock)
                {
                    RemoveMatchingCustomPresetsLocked(preset);
                    ReplaceInactiveSlotIfMatchingDeletedLocked(preset);
                }

                // 万一コレクション変更通知により選択参照が外れた場合でも ComboBox の空欄化を防ぐ
                if (flatPresetToApply != null && !ReferenceEquals(_selectedPreset, flatPresetToApply))
                {
                    _selectedPreset = flatPresetToApply;
                    OnPropertyChanged(nameof(SelectedPreset));
                    NotifyPresetDisplayStateChanged();
                    NotifySelectedPresetActionStatesChanged();
                }
            });

            if (flatPresetToApply != null)
            {
                await ApplyPresetAsync(flatPresetToApply, explicitPreampDb: 0.0f);
                await _settingsService.UpdateSettingsAsync(settings =>
                    settings.WithEqualizer(eq => eq.WithLastUsedEffectPreset(flatPresetToApply.Name)));
            }

            _toastService?.ShowInfo($"プリセット「{preset.Name}」を削除しました");
        }
    }

    private void RemoveMatchingCustomPresetsLocked(EqualizerPreset targetPreset)
    {
        for (int i = Presets.Count - 1; i >= 0; i--)
        {
            EqualizerPreset item = Presets[i];
            if (ReferenceEquals(item, targetPreset)
                || (item.IsCustom
                    && (item.Id == targetPreset.Id
                        || string.Equals(item.Name, targetPreset.Name, StringComparison.OrdinalIgnoreCase))))
            {
                Presets.RemoveAt(i);
            }
        }
    }

    private async Task ResetToFlatAsync()
    {
        EqualizerPreset? flatPreset = null;
        EqualizerSnapshot? beforeSnapshot = null;
        RunOnUiThread(() =>
        {
            if (CanRecordUndoRedo())
            {
                beforeSnapshot = CaptureSnapshot();
            }

            lock (_presetsSyncLock)
            {
                flatPreset = EnsureBuiltInFlatPresetLocked();
            }

            bool selectionChanged = !EqualityComparer<EqualizerPreset?>.Default.Equals(_selectedPreset, flatPreset);
            bool isCustomChanged = _isCustom;
            bool unsavedChanged = _hasUnsavedChanges;
            _selectedPreset = flatPreset;
            SetActiveSlotPresetState(flatPreset, 0.0f, hasUnsavedChanges: false);
            _isCustom = false;
            _hasUnsavedChanges = false;
            if (selectionChanged)
            {
                OnPropertyChanged(nameof(SelectedPreset));
            }

            if (isCustomChanged)
            {
                OnPropertyChanged(nameof(IsCustom));
            }

            if (unsavedChanged)
            {
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }

            NotifyPresetDisplayStateChanged();
            NotifySelectedPresetActionStatesChanged();
        });

        if (flatPreset != null)
        {
            if (beforeSnapshot != null)
            {
                EqualizerSnapshot afterSnapshot = BuildPresetSnapshot(beforeSnapshot, flatPreset, explicitPreampDb: 0.0f);
                RecordSnapshotTransition(beforeSnapshot, afterSnapshot, "イコライザーをフラットにリセット", mergeKey: null);
            }

            await ApplyPresetAsync(flatPreset, explicitPreampDb: 0.0f);
            await _settingsService.UpdateSettingsAsync(settings =>
                settings.WithEqualizer(eq => eq.WithLastUsedEffectPreset(flatPreset.Name)));
        }
    }

    private sealed record EqualizerSnapshot(
        float[] Gains,
        float PreampDb,
        float AppliedPresetPreampDb,
        bool IsEqualizerEnabled,
        bool IsAutoGainEnabled,
        bool IsLimiterEnabled,
        string ActiveSlot,
        EqualizerPreset? SelectedPreset,
        bool IsCustom,
        bool HasUnsavedChanges,
        float[] SlotAGains,
        float[] SlotBGains,
        float SlotAPreampDb,
        float SlotBPreampDb,
        EqualizerPreset? SlotAPreset,
        EqualizerPreset? SlotBPreset,
        float SlotAAppliedPresetPreampDb,
        float SlotBAppliedPresetPreampDb,
        bool SlotAHasUnsavedChanges,
        bool SlotBHasUnsavedChanges);

    private sealed class EqualizerSnapshotOperation : IUndoableOperation
    {
        private readonly EqualizerViewModel _owner;
        private readonly EqualizerSnapshot _before;
        private EqualizerSnapshot _after;

        public EqualizerSnapshotOperation(
            EqualizerViewModel owner,
            string description,
            EqualizerSnapshot before,
            EqualizerSnapshot after,
            string? mergeKey = null)
        {
            _owner = owner;
            Description = description;
            _before = before;
            _after = after;
            MergeKey = mergeKey;
        }

        public string Description { get; private set; }

        public string? MergeKey { get; }

        public bool TryMerge(IUndoableOperation next)
        {
            if (MergeKey is null || next is not EqualizerSnapshotOperation other || other.MergeKey != MergeKey)
            {
                return false;
            }

            _after = other._after;
            Description = other.Description;
            return true;
        }

        public Task UndoAsync(CancellationToken cancellationToken = default)
            => _owner.ApplySnapshotForUndoRedoAsync(_before, cancellationToken);

        public Task RedoAsync(CancellationToken cancellationToken = default)
            => _owner.ApplySnapshotForUndoRedoAsync(_after, cancellationToken);
    }

    private static float NormalizeBandGainDb(float value)
        => float.IsFinite(value) ? Math.Clamp(value, -12.0f, 12.0f) : 0.0f;

    private static bool AreGainArraysEqual(float[] a, float[] b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (int i = 0; i < a.Length; i++)
        {
            if (Math.Abs(a[i] - b[i]) > GAIN_COMPARISON_EPSILON)
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreSnapshotsEqual(EqualizerSnapshot a, EqualizerSnapshot b)
    {
        return AreGainArraysEqual(a.Gains, b.Gains)
            && Math.Abs(a.PreampDb - b.PreampDb) <= GAIN_COMPARISON_EPSILON
            && Math.Abs(a.AppliedPresetPreampDb - b.AppliedPresetPreampDb) <= GAIN_COMPARISON_EPSILON
            && a.IsEqualizerEnabled == b.IsEqualizerEnabled
            && a.IsAutoGainEnabled == b.IsAutoGainEnabled
            && a.IsLimiterEnabled == b.IsLimiterEnabled
            && string.Equals(a.ActiveSlot, b.ActiveSlot, StringComparison.OrdinalIgnoreCase)
            && EqualityComparer<EqualizerPreset?>.Default.Equals(a.SelectedPreset, b.SelectedPreset)
            && a.IsCustom == b.IsCustom
            && a.HasUnsavedChanges == b.HasUnsavedChanges;
    }

    private bool CanRecordUndoRedo()
        => !_disposed
            && _undoRedoService != null
            && Volatile.Read(ref _isInitializing) == 0
            && !_isApplyingPreset
            && !_isAutoApplyingPreamp
            && !_isReloadingPresets
            && Volatile.Read(ref _isApplyingUndoRedo) == 0;

    private EqualizerSnapshot CaptureSnapshot()
    {
        float[] slotACopy = (float[])_slotAGains.Clone();
        float[] slotBCopy = (float[])_slotBGains.Clone();
        float[] activeGains = string.Equals(_activeSlot, "B", StringComparison.OrdinalIgnoreCase)
            ? (float[])slotBCopy.Clone()
            : (float[])slotACopy.Clone();
        return new EqualizerSnapshot(
            activeGains,
            NormalizeBandGainDb(_preampDb),
            NormalizeBandGainDb(_appliedPresetPreampDb),
            _isEqualizerEnabled,
            _isAutoGainEnabled,
            _isLimiterEnabled,
            _activeSlot,
            _selectedPreset,
            _isCustom,
            _hasUnsavedChanges,
            slotACopy,
            slotBCopy,
            NormalizeBandGainDb(_slotAPreampDb),
            NormalizeBandGainDb(_slotBPreampDb),
            _slotAPreset,
            _slotBPreset,
            NormalizeBandGainDb(_slotAAppliedPresetPreampDb),
            NormalizeBandGainDb(_slotBAppliedPresetPreampDb),
            _slotAHasUnsavedChanges,
            _slotBHasUnsavedChanges);
    }

    private static EqualizerSnapshot BuildPresetSnapshot(
        EqualizerSnapshot baseline,
        EqualizerPreset targetPreset,
        float? explicitPreampDb)
    {
        int bandCount = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length;
        var gains = new float[bandCount];
        for (int i = 0; i < Math.Min(bandCount, targetPreset.Bands.Count); i++)
        {
            gains[i] = NormalizeBandGainDb(targetPreset.Bands[i].Gain.Value);
        }

        float targetPreamp;
        if (explicitPreampDb.HasValue)
        {
            targetPreamp = EqualizerSettings.NormalizePreampDb(explicitPreampDb.Value);
        }
        else if (targetPreset.PreampDb.HasValue)
        {
            targetPreamp = EqualizerSettings.NormalizePreampDb(targetPreset.PreampDb.Value);
        }
        else if (baseline.IsAutoGainEnabled)
        {
            targetPreamp = EqualizerSettings.CalculateAutoGainPreampDb(gains);
        }
        else
        {
            targetPreamp = baseline.PreampDb;
        }

        bool isSlotB = string.Equals(baseline.ActiveSlot, "B", StringComparison.OrdinalIgnoreCase);
        return baseline with
        {
            Gains = gains,
            PreampDb = targetPreamp,
            AppliedPresetPreampDb = targetPreamp,
            SelectedPreset = targetPreset,
            IsCustom = targetPreset.IsCustom,
            HasUnsavedChanges = false,
            SlotAGains = isSlotB ? baseline.SlotAGains : (float[])gains.Clone(),
            SlotBGains = isSlotB ? (float[])gains.Clone() : baseline.SlotBGains,
            SlotAPreampDb = isSlotB ? baseline.SlotAPreampDb : targetPreamp,
            SlotBPreampDb = isSlotB ? targetPreamp : baseline.SlotBPreampDb,
            SlotAPreset = isSlotB ? baseline.SlotAPreset : targetPreset,
            SlotBPreset = isSlotB ? targetPreset : baseline.SlotBPreset,
            SlotAAppliedPresetPreampDb = isSlotB ? baseline.SlotAAppliedPresetPreampDb : targetPreamp,
            SlotBAppliedPresetPreampDb = isSlotB ? targetPreamp : baseline.SlotBAppliedPresetPreampDb,
            SlotAHasUnsavedChanges = isSlotB && baseline.SlotAHasUnsavedChanges,
            SlotBHasUnsavedChanges = !isSlotB && baseline.SlotBHasUnsavedChanges,
        };
    }

    private void RecordSnapshotTransition(
        EqualizerSnapshot before,
        EqualizerSnapshot after,
        string description,
        string? mergeKey)
    {
        if (_undoRedoService == null || AreSnapshotsEqual(before, after))
        {
            return;
        }

        _undoRedoService.Record(new EqualizerSnapshotOperation(this, description, before, after, mergeKey));
    }

    /// <summary>
    /// Undo / Redo 実行時に指定スナップショットを DSP・UI・設定へ再入抑止付きで復元します
    /// </summary>
    /// <param name="snapshot">復元対象のスナップショット</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>非同期タスク</returns>
    private async Task ApplySnapshotForUndoRedoAsync(EqualizerSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        int bandCount = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length;
        var normalizedGains = new float[bandCount];
        for (int i = 0; i < Math.Min(bandCount, snapshot.Gains.Length); i++)
        {
            normalizedGains[i] = NormalizeBandGainDb(snapshot.Gains[i]);
        }

        float normalizedPreamp = EqualizerSettings.NormalizePreampDb(snapshot.PreampDb);
        EqualizerPreset? resolvedPresetPreDsp = null;
        if (snapshot.SelectedPreset != null)
        {
            lock (_presetsSyncLock)
            {
                resolvedPresetPreDsp = Presets.FirstOrDefault(p => MatchesPresetReference(p, snapshot.SelectedPreset));
            }
        }

        bool useSavedPresetMetadata = resolvedPresetPreDsp != null && !snapshot.HasUnsavedChanges;
        var dspPreset = new EqualizerPreset(
            useSavedPresetMetadata ? resolvedPresetPreDsp!.Name : "Custom",
            normalizedGains.Select((g, idx) => new FrequencyBand(
                EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[idx],
                Gain.FromDecibels(g))),
            isCustom: !useSavedPresetMetadata || resolvedPresetPreDsp!.IsCustom,
            preampDb: normalizedPreamp);

        Interlocked.Increment(ref _slotApplyVersion);
        Interlocked.Increment(ref _isApplyingUndoRedo);
        Interlocked.Increment(ref _suppressSelfPresetEventCount);
        Interlocked.Increment(ref _suppressSelfParameterEventCount);
        try
        {
            // preampDb を dspPreset へ含めて ApplyPresetAsync に渡すことで、DSP への二重プリアンプ適用・余分なイベント発火を防ぐ
            await _equalizerService.ApplyPresetAsync(dspPreset, cancellationToken).ConfigureAwait(false);
            await _equalizerService.SetEnabledAsync(snapshot.IsEqualizerEnabled, cancellationToken).ConfigureAwait(false);
            await _equalizerService.SetLimiterEnabledAsync(snapshot.IsLimiterEnabled, cancellationToken).ConfigureAwait(false);

            RunOnUiThread(() =>
            {
                if (_disposed)
                {
                    return;
                }

                // 外部削除済みプリセット参照時はアクティブ／非アクティブ双方で現在の有効ゲイン・プリアンプを安全維持する（CN-EQ-INV-005）
                EqualizerPreset? resolvedPreset = null;
                EqualizerPreset? resolvedSlotAPreset = null;
                EqualizerPreset? resolvedSlotBPreset = null;
                lock (_presetsSyncLock)
                {
                    if (snapshot.SelectedPreset != null)
                    {
                        resolvedPreset = Presets.FirstOrDefault(p => MatchesPresetReference(p, snapshot.SelectedPreset));
                    }

                    resolvedSlotAPreset = ResolvePresetInCollectionLocked(snapshot.SlotAPreset);
                    resolvedSlotBPreset = ResolvePresetInCollectionLocked(snapshot.SlotBPreset);
                }

                bool resolvedIsCustom = snapshot.SelectedPreset != null && resolvedPreset == null
                    ? true
                    : snapshot.IsCustom;
                bool resolvedHasUnsaved = snapshot.SelectedPreset != null && resolvedPreset == null
                    ? true
                    : snapshot.HasUnsavedChanges;
                bool resolvedSlotAHasUnsaved = snapshot.SlotAPreset != null && resolvedSlotAPreset == null
                    ? true
                    : snapshot.SlotAHasUnsavedChanges;
                bool resolvedSlotBHasUnsaved = snapshot.SlotBPreset != null && resolvedSlotBPreset == null
                    ? true
                    : snapshot.SlotBHasUnsavedChanges;

                _isApplyingPreset = true;
                _isAutoApplyingPreamp = true;
                try
                {
                    for (int i = 0; i < Math.Min(_slotAGains.Length, snapshot.SlotAGains.Length); i++)
                    {
                        _slotAGains[i] = NormalizeBandGainDb(snapshot.SlotAGains[i]);
                    }

                    for (int i = 0; i < Math.Min(_slotBGains.Length, snapshot.SlotBGains.Length); i++)
                    {
                        _slotBGains[i] = NormalizeBandGainDb(snapshot.SlotBGains[i]);
                    }

                    _slotAPreampDb = EqualizerSettings.NormalizePreampDb(snapshot.SlotAPreampDb);
                    _slotBPreampDb = EqualizerSettings.NormalizePreampDb(snapshot.SlotBPreampDb);
                    _slotAPreset = resolvedSlotAPreset;
                    _slotBPreset = resolvedSlotBPreset;
                    _slotAAppliedPresetPreampDb = EqualizerSettings.NormalizePreampDb(snapshot.SlotAAppliedPresetPreampDb);
                    _slotBAppliedPresetPreampDb = EqualizerSettings.NormalizePreampDb(snapshot.SlotBAppliedPresetPreampDb);
                    _slotAHasUnsavedChanges = resolvedSlotAHasUnsaved;
                    _slotBHasUnsavedChanges = resolvedSlotBHasUnsaved;

                    string targetSlot = string.Equals(snapshot.ActiveSlot, "B", StringComparison.OrdinalIgnoreCase) ? "B" : "A";
                    bool slotChanged = !string.Equals(_activeSlot, targetSlot, StringComparison.OrdinalIgnoreCase);
                    _activeSlot = targetSlot;

                    for (int i = 0; i < Math.Min(Bands.Count, normalizedGains.Length); i++)
                    {
                        Bands[i].Gain = normalizedGains[i];
                    }

                    bool preampChanged = SetProperty(ref _preampDb, normalizedPreamp, nameof(PreampDb));
                    _appliedPresetPreampDb = EqualizerSettings.NormalizePreampDb(snapshot.AppliedPresetPreampDb);
                    bool enabledChanged = SetProperty(ref _isEqualizerEnabled, snapshot.IsEqualizerEnabled, nameof(IsEqualizerEnabled));
                    _ = SetProperty(ref _isAutoGainEnabled, snapshot.IsAutoGainEnabled, nameof(IsAutoGainEnabled));
                    _ = SetProperty(ref _isLimiterEnabled, snapshot.IsLimiterEnabled, nameof(IsLimiterEnabled));
                    bool presetChanged = !EqualityComparer<EqualizerPreset?>.Default.Equals(_selectedPreset, resolvedPreset);
                    _selectedPreset = resolvedPreset;
                    bool customChanged = _isCustom != resolvedIsCustom;
                    _isCustom = resolvedIsCustom;
                    bool unsavedChanged = _hasUnsavedChanges != resolvedHasUnsaved;
                    _hasUnsavedChanges = resolvedHasUnsaved;

                    if (slotChanged)
                    {
                        OnPropertyChanged(nameof(ActiveSlot));
                        OnPropertyChanged(nameof(IsSlotAActive));
                        OnPropertyChanged(nameof(IsSlotBActive));
                    }

                    OnPropertyChanged(nameof(SlotAGains));
                    OnPropertyChanged(nameof(SlotBGains));
                    OnPropertyChanged(nameof(SlotAPreampDb));
                    OnPropertyChanged(nameof(SlotBPreampDb));
                    if (preampChanged)
                    {
                        OnPropertyChanged(nameof(PreampDbText));
                    }

                    if (enabledChanged)
                    {
                        OnPropertyChanged(nameof(BypassStatusText));
                        OnPropertyChanged(nameof(HeaderStatusText));
                        OnPropertyChanged(nameof(HeaderStatusToolTip));
                    }

                    if (presetChanged)
                    {
                        OnPropertyChanged(nameof(SelectedPreset));
                        NotifySelectedPresetActionStatesChanged();
                    }

                    if (customChanged)
                    {
                        OnPropertyChanged(nameof(IsCustom));
                    }

                    if (unsavedChanged)
                    {
                        OnPropertyChanged(nameof(HasUnsavedChanges));
                    }

                    NotifyPresetDisplayStateChanged();
                    NotifyCurveUpdated();
                }
                finally
                {
                    _isApplyingPreset = false;
                    _isAutoApplyingPreamp = false;
                }

                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq =>
                {
                    var updated = eq
                        .WithIsEqualizerEnabled(snapshot.IsEqualizerEnabled)
                        .WithPreampDb(normalizedPreamp)
                        .WithEnableAutoGain(snapshot.IsAutoGainEnabled)
                        .WithEnableLimiter(snapshot.IsLimiterEnabled);
                    return resolvedPreset != null
                        ? updated.WithLastUsedEffectPreset(resolvedPreset.Name)
                        : updated;
                }));
            });
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSelfParameterEventCount);
            Interlocked.Decrement(ref _suppressSelfPresetEventCount);
            Interlocked.Decrement(ref _isApplyingUndoRedo);
        }
    }

    private EqualizerPreset EnsureBuiltInFlatPresetLocked()
    {
        var flatPreset = Presets.FirstOrDefault(p => !p.IsCustom && string.Equals(p.Name, "Flat", StringComparison.OrdinalIgnoreCase))
            ?? Presets.FirstOrDefault(p => !p.IsCustom && p.Name.Contains("Flat", StringComparison.OrdinalIgnoreCase));
        if (flatPreset == null)
        {
            flatPreset = EqualizerPreset.CreateFlat();
            Presets.Insert(0, flatPreset);
        }

        return flatPreset;
    }

    private async Task ExportPresetWithDialogAsync()
    {
        string defaultName = SelectedPreset?.Name ?? "CustomPreset";
        foreach (char invalid in System.IO.Path.GetInvalidFileNameChars())
        {
            defaultName = defaultName.Replace(invalid, '_');
        }

        var dialog = new SaveFileDialog
        {
            Title = "イコライザープリセットを JSON でエクスポート",
            Filter = "JSON ファイル (*.json)|*.json|すべてのファイル (*.*)|*.*",
            FileName = $"{defaultName}.json"
        };

        if (dialog.ShowDialog(System.Windows.Application.Current?.MainWindow) != true)
        {
            return;
        }

        Result result = await ExportCurrentPresetToFileAsync(dialog.FileName);
        if (!result.IsSuccess)
        {
            _dialogService.ShowError(result.ErrorMessage ?? "エクスポートに失敗しました。", "エクスポートエラー");
        }
    }

    /// <summary>
    /// 現在のバンド設定を指定された JSON ファイルへエクスポートします
    /// </summary>
    /// <param name="filePath">保存先ファイルパス</param>
    /// <returns>エクスポート結果</returns>
    public async Task<Result> ExportCurrentPresetToFileAsync(string filePath)
    {
        string presetName = SelectedPreset?.Name ?? "Custom Preset";
        var currentPreset = new EqualizerPreset(
            presetName,
            Bands.Select((b, idx) => new FrequencyBand(
                EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[idx],
                Gain.FromDecibels(b.Gain))),
            isCustom: true);

        Result exportResult = await _equalizerService.ExportPresetToJsonAsync(currentPreset, filePath, PreampDb);
        if (exportResult.IsSuccess)
        {
            _toastService?.ShowSuccess($"プリセット「{presetName}」をエクスポートしました");
        }

        return exportResult;
    }

    private async Task ImportPresetsWithDialogAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "イコライザープリセット JSON をインポート",
            Filter = "JSON ファイル (*.json)|*.json|すべてのファイル (*.*)|*.*"
        };

        if (dialog.ShowDialog(System.Windows.Application.Current?.MainWindow) != true)
        {
            return;
        }

        Result<int> result = await ImportPresetsFromFileAsync(dialog.FileName);
        if (!result.IsSuccess)
        {
            _dialogService.ShowMessage(result.ErrorMessage ?? "インポートに失敗しました。", "インポートエラー", DialogButtons.Ok, DialogIcon.Warning);
        }
    }

    /// <summary>
    /// 指定された JSON ファイルからプリセットをインポートして一覧へ反映し、先頭プリセットを適用します
    /// </summary>
    /// <param name="filePath">読み込み元 JSON ファイルパス</param>
    /// <returns>取り込み件数を含む結果</returns>
    public async Task<Result<int>> ImportPresetsFromFileAsync(string filePath)
    {
        var result = await _equalizerService.ImportPresetsFromJsonAsync(filePath, overwriteExisting: false);
        if (!result.IsSuccess)
        {
            return Result.Failure<int>(result.ErrorMessage ?? "インポートに失敗しました。");
        }

        var importedList = result.Value;
        RunOnUiThread(() =>
        {
            foreach (var (preset, _) in importedList)
            {
                AddOrReplacePresetInCollection(preset);
            }
        });

        var first = importedList[0];
        RunOnUiThread(() =>
        {
            bool unsavedChanged = _hasUnsavedChanges;
            _hasUnsavedChanges = false;
            _selectedPreset = first.Preset;
            SetActiveSlotPresetState(first.Preset, first.PreampDb ?? _appliedPresetPreampDb, hasUnsavedChanges: false);
            OnPropertyChanged(nameof(SelectedPreset));
            if (unsavedChanged)
            {
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }

            NotifyPresetDisplayStateChanged();
            NotifySelectedPresetActionStatesChanged();
        });
        await _settingsService.UpdateSettingsAsync(settings => settings.WithEqualizer(eq => eq.WithLastUsedEffectPreset(first.Preset.Name)));
        await ApplyPresetAsync(first.Preset, first.PreampDb);
        _toastService?.ShowSuccess($"{importedList.Count} 件のプリセットをインポートしました");

        return Result.Success(importedList.Count);
    }

    private async Task ImportAutoEqWithDialogAsync()
    {
        var dialog = new AutoEqImportDialog();
        if (System.Windows.Application.Current?.MainWindow != null)
        {
            dialog.Owner = System.Windows.Application.Current.MainWindow;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        Result<AutoEqParseResult> result = await ImportAutoEqProfileTextAsync(dialog.ProfileText, dialog.PresetName);
        if (!result.IsSuccess)
        {
            _dialogService.ShowMessage(result.ErrorMessage ?? "AutoEQ プロファイルの取り込みに失敗しました。", "AutoEQ 取込エラー", DialogButtons.Ok, DialogIcon.Warning);
        }
    }

    /// <summary>
    /// AutoEQ プロファイルテキストを取り込み、カスタムプリセット保存および即時適用を行います
    /// </summary>
    /// <param name="profileText">AutoEQ テキスト</param>
    /// <param name="presetName">プリセット名</param>
    /// <returns>解析・適用結果</returns>
    public async Task<Result<AutoEqParseResult>> ImportAutoEqProfileTextAsync(string profileText, string presetName)
    {
        Interlocked.Increment(ref _slotApplyVersion);
        Result<AutoEqParseResult> result;
        Interlocked.Increment(ref _suppressSelfPresetEventCount);
        Interlocked.Increment(ref _suppressSelfParameterEventCount);
        try
        {
            result = await _equalizerService.ImportAutoEqProfileAsync(profileText, presetName, overwriteExisting: false);
        }
        finally
        {
            Interlocked.Decrement(ref _suppressSelfParameterEventCount);
            Interlocked.Decrement(ref _suppressSelfPresetEventCount);
        }

        if (!result.IsSuccess || result.Value == null)
        {
            return result;
        }

        AutoEqParseResult parsed = result.Value;
        await _settingsService.UpdateSettingsAsync(settings => settings.WithEqualizer(eq => eq.WithLastUsedEffectPreset(parsed.Preset.Name)));
        if (parsed.PreampDb.HasValue)
        {
            float normalizedPreamp = EqualizerSettings.NormalizePreampDb(parsed.PreampDb.Value);
            await _settingsService.UpdateSettingsAsync(settings => settings.WithEqualizer(eq => eq.WithPreampDb(normalizedPreamp)));
        }

        RunOnUiThread(() =>
        {
            AddOrReplacePresetInCollection(parsed.Preset);
            bool unsavedChanged = _hasUnsavedChanges;
            _hasUnsavedChanges = false;
            _selectedPreset = parsed.Preset;
            SetActiveSlotPresetState(parsed.Preset, parsed.PreampDb ?? _appliedPresetPreampDb, hasUnsavedChanges: false);
            OnPropertyChanged(nameof(SelectedPreset));
            if (unsavedChanged)
            {
                OnPropertyChanged(nameof(HasUnsavedChanges));
            }

            NotifyPresetDisplayStateChanged();
            NotifySelectedPresetActionStatesChanged();

            _isApplyingPreset = true;
            try
            {
                for (int i = 0; i < Math.Min(Bands.Count, parsed.Preset.Bands.Count); i++)
                {
                    float gain = parsed.Preset.Bands[i].Gain.Value;
                    Bands[i].Gain = gain;
                    UpdateActiveSlotGain(i, gain);
                }

                IsCustom = true;
                HasUnsavedChanges = false;
            }
            finally
            {
                _isApplyingPreset = false;
            }

            if (parsed.PreampDb.HasValue)
            {
                // サービス層で DSP へ適用済みのため、UI プロパティ同期のみ行い二重適用を防ぐ
                float normalized = EqualizerSettings.NormalizePreampDb(parsed.PreampDb.Value);
                if (SetProperty(ref _preampDb, normalized, nameof(PreampDb)))
                {
                    OnPropertyChanged(nameof(PreampDbText));
                }
            }
            else if (_isAutoGainEnabled)
            {
                ApplyAutoGainFromCurrentBands();
            }

            _appliedPresetPreampDb = _preampDb;
            UpdateActiveSlotPreamp(_preampDb);
            SetActiveSlotPresetState(parsed.Preset, _preampDb, hasUnsavedChanges: false);
            HasUnsavedChanges = false;
            NotifyCurveUpdated();
        });

        _toastService?.ShowSuccess($"AutoEQ プリセット「{parsed.Preset.Name}」を取り込みました");
        return result;
    }

    private void AddOrReplacePresetInCollection(EqualizerPreset preset)
    {
        lock (_presetsSyncLock)
        {
            int firstMatchIndex = -1;
            for (int i = Presets.Count - 1; i >= 0; i--)
            {
                EqualizerPreset item = Presets[i];
                if (item.IsCustom
                    && (item.Id == preset.Id
                        || string.Equals(item.Name, preset.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    if (firstMatchIndex < 0)
                    {
                        firstMatchIndex = i;
                    }
                    else
                    {
                        Presets.RemoveAt(firstMatchIndex);
                        firstMatchIndex = i;
                    }
                }
            }

            if (firstMatchIndex >= 0)
            {
                Presets[firstMatchIndex] = preset;
            }
            else
            {
                Presets.Add(preset);
            }
        }
    }

    private async Task OpenAutoSwitchSettingsDialogAsync()
    {
        AppSettings settings = await _settingsService.LoadSettingsAsync();

        var knownTags = new HashSet<string>(StringComparer.Ordinal);
        if (_smartTagsService != null)
        {
            try
            {
                IReadOnlyList<string> tagNames = await _smartTagsService.GetAllTagNamesAsync();
                foreach (string tag in tagNames)
                {
                    if (!string.IsNullOrWhiteSpace(tag))
                    {
                        knownTags.Add(tag.Trim());
                    }
                }
            }
            catch (Exception)
            {
                // タグ一覧取得失敗時も既存ルール編集を継続する
            }
        }

        var knownGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_libraryService != null)
        {
            try
            {
                IReadOnlyList<Track> tracks = await _libraryService.GetPersistedTracksAsync();
                foreach (var track in tracks)
                {
                    if (!string.IsNullOrWhiteSpace(track.Genre))
                    {
                        knownGenres.Add(track.Genre.Trim());
                    }
                }
            }
            catch (Exception)
            {
                // ジャンル一覧取得失敗時も既存ルール編集を継続する
            }
        }

        var knownDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_deviceMonitor != null)
        {
            foreach (var dev in _deviceMonitor.GetActiveOutputDevices())
            {
                if (!string.IsNullOrWhiteSpace(dev.FriendlyName))
                {
                    knownDevices.Add(dev.FriendlyName.Trim());
                }
            }
        }

        var presetNames = Presets.Select(p => p.Name).ToList();
        var dialog = new EqualizerAutoSwitchSettingsDialog(
            presetNames,
            knownTags,
            knownGenres,
            knownDevices,
            settings.Equalizer.TagPresetMappings,
            settings.Equalizer.GenrePresetMappings,
            settings.Equalizer.DevicePresetMappings);

        if (System.Windows.Application.Current?.MainWindow != null)
        {
            dialog.Owner = System.Windows.Application.Current.MainWindow;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        await _settingsService.UpdateSettingsAsync(s => s.WithEqualizer(eq => eq
            .WithTagPresetMappings(dialog.TagMappings)
            .WithGenrePresetMappings(dialog.GenreMappings)
            .WithDevicePresetMappings(dialog.DeviceMappings)));

        if (_autoSwitchService != null)
        {
            await _autoSwitchService.EvaluateAndApplyAsync();
        }
    }

    private void OnAutoSwitchStatusChanged(object? sender, EqualizerAutoSwitchStatus status)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() => ApplyAutoSwitchStatus(status));
    }

    private void ApplyAutoSwitchStatus(EqualizerAutoSwitchStatus status)
    {
        if (_disposed)
        {
            return;
        }

        AutoSwitchDeviceName = status.CurrentDeviceName;
        var contextParts = new System.Collections.Generic.List<string>();
        if (!string.IsNullOrWhiteSpace(status.CurrentTrackGenre))
        {
            contextParts.Add($"ジャンル: {status.CurrentTrackGenre}");
        }

        if (!string.IsNullOrWhiteSpace(status.CurrentTrackTagsSummary))
        {
            contextParts.Add($"タグ: {status.CurrentTrackTagsSummary}");
        }

        AutoSwitchTrackContext = contextParts.Count > 0 ? string.Join(" / ", contextParts) : "再生情報なし";
        AutoSwitchAppliedPreset = string.IsNullOrWhiteSpace(status.AppliedPresetName) ? "-" : status.AppliedPresetName;
        AutoSwitchReasonText = status.ReasonLabel;
    }

    /// <summary>
    /// イコライザープリセット変更イベントを受信して画面表示を更新します
    /// </summary>
    /// <param name="domainEvent">イコライザー変更イベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task HandleAsync(EqualizerPresetChangedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        RunOnUiThread(() =>
        {
            if (_disposed || _isApplyingPreset || Volatile.Read(ref _suppressSelfPresetEventCount) > 0)
            {
                return;
            }

            bool isSavedPresetEvent = false;
            _isApplyingPreset = true;
            try
            {
                for (int i = 0; i < Math.Min(Bands.Count, domainEvent.Preset.Bands.Count); i++)
                {
                    float gain = domainEvent.Preset.Bands[i].Gain.Value;
                    Bands[i].Gain = gain;
                    UpdateActiveSlotGain(i, gain);
                }

                if (domainEvent.Preset.IsCustom && !IsTemporaryPresetName(domainEvent.Preset.Name))
                {
                    AddOrReplacePresetInCollection(domainEvent.Preset);
                }

                var matchingPreset = Presets.FirstOrDefault(p => string.Equals(p.Name, domainEvent.Preset.Name, StringComparison.OrdinalIgnoreCase));
                isSavedPresetEvent = matchingPreset != null && !IsTemporaryPresetName(domainEvent.Preset.Name);
                if (isSavedPresetEvent)
                {
                    bool selectionChanged = !ReferenceEquals(_selectedPreset, matchingPreset);
                    bool unsavedChanged = _hasUnsavedChanges;
                    SetActiveSlotPresetState(matchingPreset, _appliedPresetPreampDb, hasUnsavedChanges: false);
                    _hasUnsavedChanges = false;
                    if (selectionChanged)
                    {
                        _selectedPreset = matchingPreset;
                        OnPropertyChanged(nameof(SelectedPreset));
                        NotifySelectedPresetActionStatesChanged();
                    }

                    if (unsavedChanged)
                    {
                        OnPropertyChanged(nameof(HasUnsavedChanges));
                    }

                    if (selectionChanged || unsavedChanged)
                    {
                        NotifyPresetDisplayStateChanged();
                    }
                }
                else
                {
                    HasUnsavedChanges = ComputeHasUnsavedChanges();
                }

                IsCustom = domainEvent.Preset.IsCustom;
            }
            finally
            {
                _isApplyingPreset = false;
            }

            if (domainEvent.Preset.PreampDb.HasValue)
            {
                // サービス層で DSP へ適用済みの保存済みプリアンプを Auto Gain で上書きせず UI・設定へ同期する
                float normalizedPresetPreamp = EqualizerSettings.NormalizePreampDb(domainEvent.Preset.PreampDb.Value);
                if (SetProperty(ref _preampDb, normalizedPresetPreamp, nameof(PreampDb)))
                {
                    OnPropertyChanged(nameof(PreampDbText));
                }

                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithEqualizer(eq => eq.WithPreampDb(normalizedPresetPreamp)));
            }
            else if (_isAutoGainEnabled)
            {
                ApplyAutoGainFromCurrentBands();
            }

            UpdateActiveSlotPreamp(_preampDb);
            if (isSavedPresetEvent)
            {
                _appliedPresetPreampDb = _preampDb;
                SetActiveSlotPresetState(_selectedPreset, _preampDb, hasUnsavedChanges: false);
                HasUnsavedChanges = false;
            }
            else
            {
                HasUnsavedChanges = ComputeHasUnsavedChanges();
            }

            NotifyCurveUpdated();
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// イコライザーの有効／バイパス・プリアンプ・ソフトリミッター変更イベントを受信して画面表示をリアルタイム同期します
    /// </summary>
    /// <param name="domainEvent">イコライザーパラメータ変更イベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task HandleAsync(EqualizerParametersChangedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        RunOnUiThread(() =>
        {
            if (_disposed || Volatile.Read(ref _suppressSelfParameterEventCount) > 0)
            {
                return;
            }

            bool enabledChanged = _isEqualizerEnabled != domainEvent.IsEnabled;
            if (enabledChanged)
            {
                _isEqualizerEnabled = domainEvent.IsEnabled;
                OnPropertyChanged(nameof(IsEqualizerEnabled));
                OnPropertyChanged(nameof(BypassStatusText));
                OnPropertyChanged(nameof(HeaderStatusText));
                OnPropertyChanged(nameof(HeaderStatusToolTip));
            }

            float normalizedPreamp = EqualizerSettings.NormalizePreampDb(domainEvent.PreampDb);
            if (!EqualityComparer<float>.Default.Equals(_preampDb, normalizedPreamp))
            {
                _preampDb = normalizedPreamp;
                UpdateActiveSlotPreamp(normalizedPreamp);
                OnPropertyChanged(nameof(PreampDb));
                OnPropertyChanged(nameof(PreampDbText));
                UpdateUnsavedAndCustomState();
            }

            if (_isLimiterEnabled != domainEvent.IsLimiterEnabled)
            {
                _isLimiterEnabled = domainEvent.IsLimiterEnabled;
                OnPropertyChanged(nameof(IsLimiterEnabled));
            }

            if (enabledChanged)
            {
                NotifyCurveUpdated();
            }
        });
        return Task.CompletedTask;
    }

    private bool ComputeHasUnsavedChanges()
    {
        if (_selectedPreset == null || Bands.Count != _selectedPreset.Bands.Count)
        {
            return true;
        }

        for (int i = 0; i < Bands.Count; i++)
        {
            if (Math.Abs(Bands[i].Gain - _selectedPreset.Bands[i].Gain.Value) > GAIN_COMPARISON_EPSILON)
            {
                return true;
            }
        }

        float expectedPreampDb = _selectedPreset.PreampDb.HasValue
            ? EqualizerSettings.NormalizePreampDb(_selectedPreset.PreampDb.Value)
            : _appliedPresetPreampDb;
        if (Math.Abs(_preampDb - expectedPreampDb) > GAIN_COMPARISON_EPSILON)
        {
            return true;
        }

        return false;
    }

    private EqualizerPreset? ResolvePresetInCollectionLocked(EqualizerPreset? target)
    {
        if (target == null)
        {
            return null;
        }

        return Presets.FirstOrDefault(p => p.Id == target.Id)
            ?? Presets.FirstOrDefault(p => string.Equals(p.Name, target.Name, StringComparison.Ordinal))
            ?? Presets.FirstOrDefault(p => string.Equals(p.Name, target.Name, StringComparison.OrdinalIgnoreCase));
    }

    private void ReplaceInactiveSlotIfMatchingDeletedLocked(EqualizerPreset deletedPreset)
    {
        EqualizerPreset? inactivePreset = IsSlotBActive ? _slotAPreset : _slotBPreset;
        if (inactivePreset == null)
        {
            return;
        }

        bool matchesDeleted = ReferenceEquals(inactivePreset, deletedPreset)
            || (inactivePreset.IsCustom
                && (inactivePreset.Id == deletedPreset.Id
                    || string.Equals(inactivePreset.Name, deletedPreset.Name, StringComparison.OrdinalIgnoreCase)));
        if (!matchesDeleted)
        {
            return;
        }

        EqualizerPreset flatPreset = EnsureBuiltInFlatPresetLocked();
        if (IsSlotBActive)
        {
            _slotAPreset = flatPreset;
            _slotAAppliedPresetPreampDb = 0.0f;
            _slotAHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotAGains, _slotAPreampDb, flatPreset, 0.0f);
        }
        else
        {
            _slotBPreset = flatPreset;
            _slotBAppliedPresetPreampDb = 0.0f;
            _slotBHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotBGains, _slotBPreampDb, flatPreset, 0.0f);
        }
    }

    private static bool MatchesPresetReference(EqualizerPreset? candidate, EqualizerPreset target)
    {
        if (candidate == null)
        {
            return false;
        }

        return ReferenceEquals(candidate, target)
            || (candidate.IsCustom
                && (candidate.Id == target.Id
                    || string.Equals(candidate.Name, target.Name, StringComparison.OrdinalIgnoreCase)));
    }

    private void SetSlotPresetStateByName(string slotName, EqualizerPreset? preset, float appliedPreampDb, bool hasUnsavedChanges)
    {
        if (string.Equals(slotName, "B", StringComparison.OrdinalIgnoreCase))
        {
            _slotBPreset = preset;
            _slotBAppliedPresetPreampDb = appliedPreampDb;
            _slotBHasUnsavedChanges = hasUnsavedChanges;
        }
        else
        {
            _slotAPreset = preset;
            _slotAAppliedPresetPreampDb = appliedPreampDb;
            _slotAHasUnsavedChanges = hasUnsavedChanges;
        }
    }

    private void UpdateSlotPresetReferenceByName(string slotName, EqualizerPreset previousPreset, EqualizerPreset updatedPreset, bool isOverwrite)
    {
        bool isSlotB = string.Equals(slotName, "B", StringComparison.OrdinalIgnoreCase);
        EqualizerPreset? slotPreset = isSlotB ? _slotBPreset : _slotAPreset;
        if (!MatchesPresetReference(slotPreset, previousPreset))
        {
            return;
        }

        if (isSlotB)
        {
            _slotBPreset = updatedPreset;
            if (isOverwrite)
            {
                _slotBHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotBGains, _slotBPreampDb, updatedPreset, _slotBAppliedPresetPreampDb);
            }
        }
        else
        {
            _slotAPreset = updatedPreset;
            if (isOverwrite)
            {
                _slotAHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotAGains, _slotAPreampDb, updatedPreset, _slotAAppliedPresetPreampDb);
            }
        }
    }

    private void UpdateInactiveSlotPresetReference(EqualizerPreset previousPreset, EqualizerPreset updatedPreset, bool isOverwrite)
    {
        EqualizerPreset? inactivePreset = IsSlotBActive ? _slotAPreset : _slotBPreset;
        if (inactivePreset == null)
        {
            return;
        }

        bool matches = ReferenceEquals(inactivePreset, previousPreset)
            || (inactivePreset.IsCustom
                && (inactivePreset.Id == previousPreset.Id
                    || string.Equals(inactivePreset.Name, previousPreset.Name, StringComparison.OrdinalIgnoreCase)));
        if (!matches)
        {
            return;
        }

        if (IsSlotBActive)
        {
            _slotAPreset = updatedPreset;
            if (isOverwrite)
            {
                _slotAHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotAGains, _slotAPreampDb, updatedPreset, _slotAAppliedPresetPreampDb);
            }
        }
        else
        {
            _slotBPreset = updatedPreset;
            if (isOverwrite)
            {
                _slotBHasUnsavedChanges = ComputeHasUnsavedChangesForSlot(_slotBGains, _slotBPreampDb, updatedPreset, _slotBAppliedPresetPreampDb);
            }
        }
    }

    private static bool ComputeHasUnsavedChangesForSlot(float[] gains, float preampDb, EqualizerPreset? preset, float appliedPreampDb)
    {
        if (preset == null || gains.Length != preset.Bands.Count)
        {
            return true;
        }

        for (int i = 0; i < gains.Length; i++)
        {
            if (Math.Abs(gains[i] - preset.Bands[i].Gain.Value) > GAIN_COMPARISON_EPSILON)
            {
                return true;
            }
        }

        float expectedPreampDb = preset.PreampDb.HasValue
            ? EqualizerSettings.NormalizePreampDb(preset.PreampDb.Value)
            : appliedPreampDb;
        return Math.Abs(preampDb - expectedPreampDb) > GAIN_COMPARISON_EPSILON;
    }

    private void SetActiveSlotPresetState(EqualizerPreset? preset, float appliedPreampDb, bool hasUnsavedChanges)
    {
        if (IsSlotBActive)
        {
            _slotBPreset = preset;
            _slotBAppliedPresetPreampDb = appliedPreampDb;
            _slotBHasUnsavedChanges = hasUnsavedChanges;
        }
        else
        {
            _slotAPreset = preset;
            _slotAAppliedPresetPreampDb = appliedPreampDb;
            _slotAHasUnsavedChanges = hasUnsavedChanges;
        }
    }

    private void SetActiveSlotHasUnsavedChanges(bool value)
    {
        if (IsSlotBActive)
        {
            _slotBHasUnsavedChanges = value;
        }
        else
        {
            _slotAHasUnsavedChanges = value;
        }
    }

    private void UpdateUnsavedAndCustomState()
    {
        bool unsaved = ComputeHasUnsavedChanges();
        IsCustom = unsaved || (_selectedPreset?.IsCustom ?? false);
        HasUnsavedChanges = unsaved;
    }

    private void NotifyPresetDisplayStateChanged()
    {
        OnPropertyChanged(nameof(DisplayPresetName));
        OnPropertyChanged(nameof(ShowCustomPresetDisplay));
        OnPropertyChanged(nameof(HeaderStatusToolTip));
    }

    private static bool IsTemporaryPresetName(string? name)
    {
        return string.IsNullOrWhiteSpace(name)
            || string.Equals(name, "Custom", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Slot A", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Slot B", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 音量変更イベントを受信してスライダー表示を更新します。
    /// </summary>
    /// <param name="domainEvent">音量変更イベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task HandleAsync(VolumeChangedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        UpdateVolumeFromService(domainEvent.Volume);
        return Task.CompletedTask;
    }

    private void OnLegacyVolumeChanged(float volume)
    {
        UpdateVolumeFromService(volume);
    }

    private void UpdateVolumeFromService(double volume)
    {
        void UpdateVolume()
        {
            _volume = volume;
            OnPropertyChanged(nameof(Volume));
        }

        RunOnUiThread(UpdateVolume);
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
            try
            {
                dispatcher.Invoke(action);
            }
            catch (TaskCanceledException)
            {
                action();
            }
        }
    }

    private void NotifySelectedPresetActionStatesChanged()
    {
        RunOnUiThread(() =>
        {
            OnPropertyChanged(nameof(CanOverwriteSelectedPreset));
            OnPropertyChanged(nameof(SavePresetToolTip));
            _savePresetCommand?.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(CanRenameSelectedPreset));
            OnPropertyChanged(nameof(RenamePresetToolTip));
            _renamePresetCommand?.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(CanDeleteSelectedPreset));
            OnPropertyChanged(nameof(DeletePresetToolTip));
            _deletePresetCommand?.RaiseCanExecuteChanged();
        });
    }

    private sealed class ExplicitRelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public ExplicitRelayCommand(Action execute, Func<bool> canExecute)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute ?? throw new ArgumentNullException(nameof(canExecute));
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute();

        public void Execute(object? parameter) => _execute();

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// イベント購読を解除します。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _slotApplyVersion);
        _peakMeterTimer?.Dispose();
        _peakMeterTimer = null;
        if (_autoSwitchService != null)
        {
            _autoSwitchService.StatusChanged -= OnAutoSwitchStatusChanged;
        }

        _legacyAudioService.VolumeChanged -= OnLegacyVolumeChanged;
        _eventBus.Unsubscribe<EqualizerPresetChangedEvent>(HandleAsync);
        _eventBus.Unsubscribe<EqualizerParametersChangedEvent>(HandleAsync);
        _eventBus.Unsubscribe<VolumeChangedEvent>(HandleAsync);
        GC.SuppressFinalize(this);
    }
}
