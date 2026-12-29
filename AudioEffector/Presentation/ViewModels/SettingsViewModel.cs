using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Themes;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using NLog;


namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// データ保存先ディレクトリ変更時のユーザー選択アクションを表します
/// </summary>
public enum DataMigrationChoice
{
    /// <summary>既存データをコピーして保存先を切り替える</summary>
    Copy,

    /// <summary>既存データを移動して保存先を切り替える</summary>
    Move,

    /// <summary>既存データを移行せず保存先のみ切り替える</summary>
    SwitchWithoutMigration,

    /// <summary>保存先の変更をキャンセルする</summary>
    Cancel
}

/// <summary>
/// アプリケーション設定画面のViewModel
/// </summary>
public class SettingsViewModel : ViewModelBase
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly ISettingsService _settingsService;
    private readonly IUiSettingsService _uiSettingsService;
    private readonly IAudioService _audioService;
    private readonly IAudioOutputDeviceMonitor? _outputDeviceMonitor;
    private readonly IDataDirectoryProvider? _dataDirectoryProvider;
    private readonly IDataDirectoryMigrationService? _dataDirectoryMigrationService;
    private readonly ILogConfigurationManager? _logConfigurationManager;
    private readonly ListeningStatsApplicationService? _listeningStatsService;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly IStartupManager? _startupManager;
    private readonly IGlobalHotkeyManager? _globalHotkeyManager;
    private readonly IFileSystemService _fileSystemService;
    private readonly Func<string?, string, string?> _folderPicker;
    private readonly Func<string, string, bool, DataMigrationChoice> _migrationPrompt;
    private readonly Func<string, string, bool> _resetConfirmationPrompt;
    private readonly Action<string, string, bool> _messageNotifier;
    private readonly bool _hasCustomMessageNotifier;
    private readonly Action<string> _folderOpener;
    private readonly Func<string?, string?> _imageFilePicker;
    private readonly Func<ImageSource?>? _currentAlbumArtProvider;
    private readonly TabBackgroundImageLoader _tabBackgroundImageLoader = new();
    private readonly string _defaultDataDirectoryFallback;
    private readonly string _defaultLogDirectoryFallback;
    private AppSettings _appSettings;
    private SystemAppSettings _systemSettings;
    private UiSettings _uiSettings;
    private TabBackgroundTargetItem _selectedTabBackgroundTarget;
    private ImageSource? _tabBackgroundPreviewImageSource;
    private DispatcherTimer? _tabBackgroundSaveTimer;
    private DispatcherTimer? _tabBackgroundPreviewTimer;
    private bool _hasPendingTabBackgroundSave;
    private DispatcherTimer? _shuffleSettingsSaveTimer;
    private bool _hasPendingShuffleSettingsSave;
    private bool _isApplyingDataDirectoryChange;
    private AudioOutputDeviceOption? _selectedOutputDevice;
    private bool _isRefreshingOutputDevices;
    private string _globalShortcutStatusMessage = string.Empty;
    private string _resetListeningStatsStatusMessage = string.Empty;
    private bool _isResetListeningStatsStatusError;

    /// <summary>
    /// データ保存先ディレクトリが正常に変更された際に発火するイベント
    /// </summary>
    public event Action? DataDirectoryChanged;

    /// <summary>
    /// 再生履歴およびリスニング統計データが全件リセットされた際に発火するイベント
    /// </summary>
    public event Action? ListeningStatsReset;

    /// <summary>
    /// アルバム一覧表示時のアルバムアートサイズが変更された際に発火するイベント
    /// </summary>
    public event Action<AlbumArtGridSize>? AlbumArtSizeChanged;

    /// <summary>
    /// アルバム再生終了時の次アルバム自動移行設定が変更された際に発火するイベント
    /// </summary>
    public event Action<bool>? AutoPlayNextAlbumChanged;

    /// <summary>
    /// サイドパネル各タブの背景設定が変更された際にリアルタイム通知するイベント
    /// </summary>
    public event Action<TabBackgroundConfig, IReadOnlyDictionary<string, TabBackgroundConfig>>? TabBackgroundSettingsChanged;

    /// <summary>
    /// 設定カテゴリーの一覧を取得します
    /// </summary>
    public ObservableCollection<string> Categories { get; }

    private string _selectedCategory = string.Empty;

    /// <summary>
    /// 選択されている設定カテゴリーを取得または設定します
    /// </summary>
    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (_selectedCategory != value)
            {
                _selectedCategory = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// 選択可能なテーマ一覧を取得します
    /// </summary>
    public IReadOnlyList<ThemeType> AvailableThemes { get; } = new[]
    {
        ThemeType.Light,
        ThemeType.Dark,
        ThemeType.System
    };

    /// <summary>
    /// 選択されているテーマを取得または設定します
    /// </summary>
    public ThemeType SelectedTheme
    {
        get => _uiSettings.Theme;
        set
        {
            if (_uiSettings.Theme != value)
            {
                _uiSettings.Theme = value;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.Theme = value);
                ThemeManager.ApplyTheme(value);
            }
        }
    }

    /// <summary>
    /// 選択可能なアルバム一覧のアートサイズ一覧を取得します
    /// </summary>
    public IReadOnlyList<string> AvailableAlbumArtSizes { get; } = new[]
    {
        "小 (100px)",
        "中 (標準 130px)",
        "大 (170px)",
        "特大 (210px)"
    };

    /// <summary>
    /// 選択されているアルバム一覧のアートサイズを取得または設定します
    /// </summary>
    public string SelectedAlbumArtSize
    {
        get => _uiSettings.AlbumArtSize switch
        {
            AlbumArtGridSize.Small => AvailableAlbumArtSizes[0],
            AlbumArtGridSize.Medium => AvailableAlbumArtSizes[1],
            AlbumArtGridSize.Large => AvailableAlbumArtSizes[2],
            AlbumArtGridSize.ExtraLarge => AvailableAlbumArtSizes[3],
            _ => AvailableAlbumArtSizes[1]
        };
        set
        {
            AlbumArtGridSize newValue = value == AvailableAlbumArtSizes[0] ? AlbumArtGridSize.Small
                : value == AvailableAlbumArtSizes[2] ? AlbumArtGridSize.Large
                : value == AvailableAlbumArtSizes[3] ? AlbumArtGridSize.ExtraLarge
                : AlbumArtGridSize.Medium;

            if (_uiSettings.AlbumArtSize != newValue)
            {
                _uiSettings.AlbumArtSize = newValue;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.AlbumArtSize = newValue);
                AlbumArtSizeChanged?.Invoke(newValue);
            }
        }
    }

    /// <summary>
    /// OS起動時の自動起動が有効かどうかを取得または設定します
    /// </summary>
    public bool AutoStart
    {
        get => _systemSettings.AutoStart;
        set
        {
            if (_systemSettings.AutoStart != value)
            {
                _systemSettings = _systemSettings.WithAutoStart(value);
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSystemSettings(_settingsService, settings => settings.WithAutoStart(value));
                (_startupManager ?? App.ServiceProvider?.GetService<IStartupManager>())?.SetAutoStart(value);
            }
        }
    }

    /// <summary>
    /// 起動時に最小化状態で開始するかどうかを取得または設定します
    /// </summary>
    public bool StartMinimized
    {
        get => _systemSettings.StartMinimized;
        set
        {
            if (_systemSettings.StartMinimized != value)
            {
                _systemSettings = _systemSettings.WithStartMinimized(value);
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSystemSettings(_settingsService, settings => settings.WithStartMinimized(value));
            }
        }
    }

    /// <summary>
    /// 選択可能な MCP 起動時の既定起動モード一覧を取得します
    /// </summary>
    public IReadOnlyList<string> AvailableMcpLaunchModes { get; } = new[]
    {
        "ミニプレイヤーで起動",
        "通常画面で起動"
    };

    /// <summary>
    /// 選択されている MCP 起動時の既定起動モードを取得または設定します
    /// </summary>
    public string SelectedMcpLaunchMode
    {
        get => _systemSettings.McpDefaultLaunchMode == McpLaunchMode.Normal
            ? AvailableMcpLaunchModes[1]
            : AvailableMcpLaunchModes[0];
        set
        {
            McpLaunchMode newValue = value == AvailableMcpLaunchModes[1]
                ? McpLaunchMode.Normal
                : McpLaunchMode.MiniPlayer;

            if (_systemSettings.McpDefaultLaunchMode != newValue)
            {
                _systemSettings = _systemSettings.WithMcpDefaultLaunchMode(newValue);
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSystemSettings(_settingsService, settings => settings.WithMcpDefaultLaunchMode(newValue));
            }
        }
    }

    /// <summary>
    /// 選択可能な最前面表示動作一覧を取得します
    /// </summary>
    public IReadOnlyList<string> AvailableTopmostBehaviors { get; } = new[]
    {
        "常に最前面に表示",
        "表示時のみ最前面に表示",
        "最前面に表示しない"
    };

    /// <summary>
    /// 選択されているミニプレイヤーの最前面表示動作を取得または設定します
    /// </summary>
    public string SelectedTopmostBehavior
    {
        get
        {
            switch (_uiSettings.MiniPlayerTopmostBehavior)
            {
                case MiniPlayerTopmostBehavior.AlwaysOnTop: return AvailableTopmostBehaviors[0];
                case MiniPlayerTopmostBehavior.OnDisplayOnly: return AvailableTopmostBehaviors[1];
                case MiniPlayerTopmostBehavior.None: return AvailableTopmostBehaviors[2];
                default: return AvailableTopmostBehaviors[2];
            }
        }
        set
        {
            MiniPlayerTopmostBehavior newValue = MiniPlayerTopmostBehavior.None;
            if (value == AvailableTopmostBehaviors[0]) newValue = MiniPlayerTopmostBehavior.AlwaysOnTop;
            else if (value == AvailableTopmostBehaviors[1]) newValue = MiniPlayerTopmostBehavior.OnDisplayOnly;

            if (_uiSettings.MiniPlayerTopmostBehavior != newValue)
            {
                _uiSettings.MiniPlayerTopmostBehavior = newValue;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.MiniPlayerTopmostBehavior = newValue);

                // Update current mini player if it is open
                var miniPlayer = System.Windows.Application.Current.Windows.OfType<AudioEffector.Presentation.Views.MiniPlayerWindow>().FirstOrDefault();
                if (miniPlayer != null)
                {
                    miniPlayer.UpdateTopmostBehavior(newValue);
                }
            }
        }
    }

    /// <summary>
    /// メイン画面最小化時にコンパクトプレイヤーを表示しないかどうかを取得または設定します
    /// </summary>
    public bool DisableMiniPlayerOnMinimize
    {
        get => _uiSettings.DisableMiniPlayerOnMinimize;
        set
        {
            if (_uiSettings.DisableMiniPlayerOnMinimize != value)
            {
                _uiSettings.DisableMiniPlayerOnMinimize = value;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.DisableMiniPlayerOnMinimize = value);
            }
        }
    }

    /// <summary>
    /// 選択可能なミニプレイヤーデザイン一覧を取得します
    /// </summary>
    public IReadOnlyList<string> AvailableMiniPlayerDesignStyles { get; } = new[]
    {
        "横長（標準）",
        "正方形（アルバムアート）"
    };

    /// <summary>
    /// 選択されているミニプレイヤーデザインを取得または設定します
    /// </summary>
    public string SelectedMiniPlayerDesignStyle
    {
        get => _uiSettings.MiniPlayerDesignStyle == MiniPlayerDesignStyle.SquareAlbumArt
            ? AvailableMiniPlayerDesignStyles[1]
            : AvailableMiniPlayerDesignStyles[0];
        set
        {
            MiniPlayerDesignStyle newValue = value == AvailableMiniPlayerDesignStyles[1]
                ? MiniPlayerDesignStyle.SquareAlbumArt
                : MiniPlayerDesignStyle.Standard;

            if (_uiSettings.MiniPlayerDesignStyle != newValue)
            {
                _uiSettings.MiniPlayerDesignStyle = newValue;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSquareMiniPlayerDesignSelected));
                _uiSettingsService.UpdateSettings(settings => settings.MiniPlayerDesignStyle = newValue);
                NotifyMiniPlayerDesignChanged();
            }
        }
    }

    /// <summary>
    /// 正方形（アルバムアート）デザインが選択されているかどうかを取得します
    /// </summary>
    public bool IsSquareMiniPlayerDesignSelected => _uiSettings.MiniPlayerDesignStyle == MiniPlayerDesignStyle.SquareAlbumArt;

    /// <summary>
    /// 正方形ミニプレイヤーで楽曲再生中にアルバムアートを回転させるかどうかを取得または設定します
    /// </summary>
    public bool MiniPlayerRotateAlbumArt
    {
        get => _uiSettings.MiniPlayerRotateAlbumArt;
        set
        {
            if (_uiSettings.MiniPlayerRotateAlbumArt != value)
            {
                _uiSettings.MiniPlayerRotateAlbumArt = value;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.MiniPlayerRotateAlbumArt = value);
                NotifyMiniPlayerDesignChanged();
            }
        }
    }

    private void NotifyMiniPlayerDesignChanged()
    {
        var app = System.Windows.Application.Current;
        if (app == null || !app.CheckAccess())
        {
            return;
        }

        var miniPlayer = app.Windows.OfType<AudioEffector.Presentation.Views.MiniPlayerWindow>().FirstOrDefault();
        miniPlayer?.UpdateDesignSettings(_uiSettings.MiniPlayerDesignStyle, _uiSettings.MiniPlayerRotateAlbumArt);
    }

    /// <summary>
    /// マスター音量を取得または設定します
    /// </summary>
    public float MasterVolume
    {
        get => _appSettings.Playback.Volume.Value;
        set
        {
            if (Math.Abs(_appSettings.Playback.Volume.Value - value) > 0.001f)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithVolume(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithVolume(value)));
                if (_audioService != null)
                {
                    _audioService.Volume = _appSettings.Playback.Volume.Value;
                }
            }
        }
    }

    /// <summary>
    /// 音量ノーマライズが有効かどうかを取得または設定します
    /// </summary>
    public bool EnableNormalize
    {
        get => _appSettings.Playback.EnableNormalize;
        set
        {
            if (_appSettings.Playback.EnableNormalize != value)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithEnableNormalize(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithEnableNormalize(value)));
            }
        }
    }

    /// <summary>
    /// アルバム再生終了後に次のアルバムへ自動移行するかどうかを取得または設定します
    /// </summary>
    public bool AutoPlayNextAlbum
    {
        get => _appSettings.Playback.AutoPlayNextAlbum;
        set
        {
            if (_appSettings.Playback.AutoPlayNextAlbum != value)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithAutoPlayNextAlbum(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithAutoPlayNextAlbum(value)));
                AutoPlayNextAlbumChanged?.Invoke(value);
            }
        }
    }

    /// <summary>
    /// LRC 自動生成（歌詞作成）完了時に初期適用する全体オフセットのデフォルト値（秒）を取得または設定します
    /// </summary>
    public double LrcDefaultOffsetSeconds
    {
        get => _appSettings.LrcGeneration.DefaultOffsetSeconds;
        set
        {
            double normalized = LrcGenerationSettings.NormalizeDefaultOffsetSeconds(value);
            if (Math.Abs(_appSettings.LrcGeneration.DefaultOffsetSeconds - normalized) > 0.0001)
            {
                _appSettings = _appSettings.WithLrcGeneration(lrc => lrc.WithDefaultOffsetSeconds(normalized));
                OnPropertyChanged();
                OnPropertyChanged(nameof(LrcDefaultOffsetDisplayText));
                OnPropertyChanged(nameof(CanResetLrcDefaultOffset));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithLrcGeneration(lrc => lrc.WithDefaultOffsetSeconds(normalized)));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>
    /// LRC 自動生成デフォルトオフセットの表示用テキスト（例: <c>+0.0s</c>, <c>-0.3s</c>, <c>+0.5s</c>）を取得します
    /// </summary>
    public string LrcDefaultOffsetDisplayText => FormatLrcDefaultOffsetDisplay(LrcDefaultOffsetSeconds);

    /// <summary>
    /// LRC 自動生成デフォルトオフセットを 0.0s へリセット可能かどうかを取得します
    /// </summary>
    public bool CanResetLrcDefaultOffset => Math.Abs(_appSettings.LrcGeneration.DefaultOffsetSeconds) > 0.0001;

    /// <summary>
    /// LRC 自動生成デフォルトオフセットを指定秒数だけ増減するコマンドを取得します
    /// </summary>
    public ICommand AdjustLrcDefaultOffsetCommand { get; }

    /// <summary>
    /// LRC 自動生成デフォルトオフセットを 0.0s へリセットするコマンドを取得します
    /// </summary>
    public ICommand ResetLrcDefaultOffsetCommand { get; }

    /// <summary>
    /// 再スキャン時に更新された既存ファイルのメタデータを再解析するかどうかを取得または設定します
    /// </summary>
    public bool DetectMetadataChangesOnRescan
    {
        get => _appSettings.Library.DetectMetadataChangesOnRescan;
        set
        {
            if (_appSettings.Library.DetectMetadataChangesOnRescan != value)
            {
                _appSettings = _appSettings.WithLibrary(library => library.WithDetectMetadataChangesOnRescan(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithLibrary(library => library.WithDetectMetadataChangesOnRescan(value)));
            }
        }
    }

    /// <summary>
    /// 選択可能なサンプリングレート一覧を取得します
    /// </summary>
    public IReadOnlyList<int> AvailableSampleRates { get; } = new[] { 44100, 48000, 88200, 96000, 176400, 192000, 352800 };

    /// <summary>
    /// 選択可能なバッファーサイズ一覧（ミリ秒）を取得します
    /// </summary>
    public IReadOnlyList<int> AvailableBufferSizes { get; } = new[] { 50, 100, 200, 300, 500 };

    /// <summary>
    /// 音声出力デバイスの表示用選択肢アイテム
    /// </summary>
    /// <param name="DeviceId">WASAPI デバイス識別子（システム既定時は <see langword="null"/>）</param>
    /// <param name="DisplayName">画面表示名</param>
    /// <param name="IsSystemDefault">システム既定デバイス選択肢の場合は <see langword="true"/></param>
    /// <param name="IsDisconnected">保存済みデバイスが現在未接続の場合は <see langword="true"/></param>
    /// <param name="RawDeviceName">永続化用の元デバイス名（未接続時の再選択で別デバイス名へ上書きされるのを防止）</param>
    public sealed record AudioOutputDeviceOption(
        string? DeviceId,
        string DisplayName,
        bool IsSystemDefault = false,
        bool IsDisconnected = false,
        string? RawDeviceName = null);

    /// <summary>
    /// オーディオ出力モードの表示用選択肢アイテム
    /// </summary>
    /// <param name="Mode">設定値</param>
    /// <param name="DisplayName">画面表示名</param>
    public sealed record AudioOutputModeOption(AudioOutputMode Mode, string DisplayName);

    /// <summary>
    /// DSD 出力方式の表示用選択肢アイテム
    /// </summary>
    /// <param name="Mode">設定値</param>
    /// <param name="DisplayName">画面表示名</param>
    public sealed record DsdOutputModeOption(DsdOutputMode Mode, string DisplayName);

    /// <summary>
    /// シャッフル再生モードの表示用選択肢アイテム
    /// </summary>
    /// <param name="Mode">設定値</param>
    /// <param name="DisplayName">画面表示名</param>
    public sealed record ShuffleModeOption(ShuffleMode Mode, string DisplayName);

    /// <summary>
    /// 選択可能なシャッフル再生モード一覧を取得します
    /// </summary>
    public IReadOnlyList<ShuffleModeOption> AvailableShuffleModes { get; } =
    [
        new(ShuffleMode.FullCycle, "一巡保証モード（全曲を一巡してから再シャッフル）"),
        new(ShuffleMode.Probabilistic, "確率抽選モード（重みに応じて毎曲抽選・ラジオ風）")
    ];

    /// <summary>
    /// 選択されているシャッフル再生モードを取得または設定します
    /// </summary>
    public ShuffleMode SelectedShuffleMode
    {
        get => _appSettings.Playback.ShuffleSettings.Mode;
        set
        {
            ShuffleMode normalized = Enum.IsDefined(value) ? value : ShuffleMode.FullCycle;
            if (_appSettings.Playback.ShuffleSettings.Mode != normalized)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithShuffleSettings(p.ShuffleSettings.WithMode(normalized)));
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShuffleModeDescription));
                OnPropertyChanged(nameof(CanResetShuffleSettings));
                CommandManager.InvalidateRequerySuggested();
                ApplyAndPersistShuffleSettings(debounce: false);
            }
        }
    }

    /// <summary>
    /// 現在選択中のシャッフル方式に関する補足説明テキストを取得します
    /// </summary>
    public string ShuffleModeDescription => _appSettings.Playback.ShuffleSettings.Mode switch
    {
        ShuffleMode.Probabilistic => "重み・連続性スコアに応じて毎曲確率抽選します（2曲以上では同一曲の即連続を回避）。シャッフル ON 時は全曲リピートが自動的に有効になり、先読みキューを逐次補充しながら途切れず連続再生します。",
        _ => "すべての未再生曲を重複なく 1 回ずつ再生してから次サイクルへ進みます。スライダー設定に応じて並び順の傾向を調整します。"
    };

    /// <summary>
    /// アーティストの連続性・分散パラメータ（-1.0〜+1.0）を取得または設定します
    /// </summary>
    public double ShuffleArtistAffinity
    {
        get => _appSettings.Playback.ShuffleSettings.ArtistAffinity;
        set
        {
            double normalized = NormalizeShuffleSliderValue(value);
            if (!normalized.Equals(_appSettings.Playback.ShuffleSettings.ArtistAffinity))
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithShuffleSettings(p.ShuffleSettings.WithArtistAffinity(normalized)));
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShuffleArtistAffinityDisplayText));
                OnPropertyChanged(nameof(CanResetShuffleSettings));
                CommandManager.InvalidateRequerySuggested();
                ApplyAndPersistShuffleSettings(debounce: true);
            }
        }
    }

    /// <summary>
    /// アーティスト連続性・分散パラメータの表示テキストを取得します
    /// </summary>
    public string ShuffleArtistAffinityDisplayText => FormatAffinityDisplayText(
        _appSettings.Playback.ShuffleSettings.ArtistAffinity,
        strongNegative: "強く分散",
        mildNegative: "やや分散",
        neutral: "標準",
        mildPositive: "やや連続",
        strongPositive: "連続しやすい");

    /// <summary>
    /// アルバムの連続性・分散パラメータ（-1.0〜+1.0）を取得または設定します
    /// </summary>
    public double ShuffleAlbumAffinity
    {
        get => _appSettings.Playback.ShuffleSettings.AlbumAffinity;
        set
        {
            double normalized = NormalizeShuffleSliderValue(value);
            if (!normalized.Equals(_appSettings.Playback.ShuffleSettings.AlbumAffinity))
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithShuffleSettings(p.ShuffleSettings.WithAlbumAffinity(normalized)));
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShuffleAlbumAffinityDisplayText));
                OnPropertyChanged(nameof(CanResetShuffleSettings));
                CommandManager.InvalidateRequerySuggested();
                ApplyAndPersistShuffleSettings(debounce: true);
            }
        }
    }

    /// <summary>
    /// アルバム連続性・分散パラメータの表示テキストを取得します
    /// </summary>
    public string ShuffleAlbumAffinityDisplayText => FormatAffinityDisplayText(
        _appSettings.Playback.ShuffleSettings.AlbumAffinity,
        strongNegative: "強く分散",
        mildNegative: "やや分散",
        neutral: "標準",
        mildPositive: "やや連続",
        strongPositive: "連続しやすい");

    /// <summary>
    /// 年代の連続性・分散パラメータ（-1.0〜+1.0）を取得または設定します
    /// </summary>
    public double ShuffleYearAffinity
    {
        get => _appSettings.Playback.ShuffleSettings.YearAffinity;
        set
        {
            double normalized = NormalizeShuffleSliderValue(value);
            if (!normalized.Equals(_appSettings.Playback.ShuffleSettings.YearAffinity))
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithShuffleSettings(p.ShuffleSettings.WithYearAffinity(normalized)));
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShuffleYearAffinityDisplayText));
                OnPropertyChanged(nameof(CanResetShuffleSettings));
                CommandManager.InvalidateRequerySuggested();
                ApplyAndPersistShuffleSettings(debounce: true);
            }
        }
    }

    /// <summary>
    /// 年代連続性・分散パラメータの表示テキストを取得します
    /// </summary>
    public string ShuffleYearAffinityDisplayText => FormatAffinityDisplayText(
        _appSettings.Playback.ShuffleSettings.YearAffinity,
        strongNegative: "年代を強く分散",
        mildNegative: "年代をやや分散",
        neutral: "標準",
        mildPositive: "近い年代をやや繋ぐ",
        strongPositive: "近い年代を繋ぐ");

    /// <summary>
    /// 再生回数バランスパラメータ（-1.0〜+1.0）を取得または設定します
    /// </summary>
    public double ShufflePlayCountBalance
    {
        get => _appSettings.Playback.ShuffleSettings.PlayCountBalance;
        set
        {
            double normalized = NormalizeShuffleSliderValue(value);
            if (!normalized.Equals(_appSettings.Playback.ShuffleSettings.PlayCountBalance))
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithShuffleSettings(p.ShuffleSettings.WithPlayCountBalance(normalized)));
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShufflePlayCountBalanceDisplayText));
                OnPropertyChanged(nameof(CanResetShuffleSettings));
                CommandManager.InvalidateRequerySuggested();
                ApplyAndPersistShuffleSettings(debounce: true);
            }
        }
    }

    /// <summary>
    /// 再生回数バランスパラメータの表示テキストを取得します
    /// </summary>
    public string ShufflePlayCountBalanceDisplayText => FormatAffinityDisplayText(
        _appSettings.Playback.ShuffleSettings.PlayCountBalance,
        strongNegative: "未再生・少なめ優先",
        mildNegative: "やや少なめ優先",
        neutral: "均等",
        mildPositive: "ややよく聴く曲優先",
        strongPositive: "よく聴く曲優先");

    /// <summary>
    /// シャッフル再生設定が既定値から変更されておりリセット可能かどうかを取得します
    /// </summary>
    public bool CanResetShuffleSettings => !_appSettings.Playback.ShuffleSettings.IsDefault;

    /// <summary>
    /// シャッフル再生設定を既定値（一巡保証・全スライダー 0.0）へ戻すコマンドを取得します
    /// </summary>
    public ICommand ResetShuffleSettingsCommand { get; }

    /// <summary>
    /// スライダー操作でデバウンス中のシャッフル再生設定保存およびエンジン反映を即座に確定します
    /// </summary>
    public void FlushPendingShuffleSettingsSave()
    {
        _shuffleSettingsSaveTimer?.Stop();
        if (_hasPendingShuffleSettingsSave)
        {
            PersistAndApplyShuffleSettingsCore();
        }
    }

    /// <summary>
    /// 選択可能な音声出力デバイス一覧を取得します（先頭は常にシステム既定デバイス）
    /// </summary>
    public ObservableCollection<AudioOutputDeviceOption> AvailableOutputDevices { get; } = new();

    /// <summary>
    /// 選択されている音声出力デバイスを取得または設定します
    /// </summary>
    public AudioOutputDeviceOption? SelectedOutputDevice
    {
        get => _selectedOutputDevice;
        set
        {
            if (_isRefreshingOutputDevices || value is null)
            {
                return;
            }

            if (Equals(_selectedOutputDevice, value))
            {
                return;
            }

            _selectedOutputDevice = value;
            OnPropertyChanged();

            string? nextDeviceId = value.IsSystemDefault ? null : value.DeviceId;
            string? nextDeviceName = value.IsSystemDefault
                ? null
                : (value.IsDisconnected ? value.RawDeviceName : value.DisplayName);

            bool settingsChanged = !string.Equals(_appSettings.Playback.OutputDeviceId, nextDeviceId, StringComparison.Ordinal)
                || !string.Equals(_appSettings.Playback.OutputDeviceName, nextDeviceName, StringComparison.Ordinal);

            if (settingsChanged)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithOutputDevice(nextDeviceId, nextDeviceName));
                SettingsSyncRunner.UpdateSettings(
                    _settingsService,
                    settings => settings.WithPlayback(p => p.WithOutputDevice(nextDeviceId, nextDeviceName)));
                _audioService?.UpdateOutputDevice(nextDeviceId);
            }
        }
    }

    /// <summary>
    /// 利用可能な音声出力デバイス一覧を再検出するコマンドを取得します
    /// </summary>
    public ICommand RefreshOutputDevicesCommand { get; }

    /// <summary>
    /// 利用可能な音声出力デバイス一覧を再取得し、現在の選択状態（または未接続状態）を反映します
    /// </summary>
    public void RefreshOutputDevices()
    {
        _isRefreshingOutputDevices = true;
        try
        {
            var systemDefault = new AudioOutputDeviceOption(
                DeviceId: null,
                DisplayName: "システム既定（Windows の設定に従う）",
                IsSystemDefault: true,
                IsDisconnected: false);

            var options = new List<AudioOutputDeviceOption> { systemDefault };
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<AudioOutputDeviceInfo> activeDevices = _outputDeviceMonitor?.GetActiveOutputDevices() ?? [];
            foreach (AudioOutputDeviceInfo device in activeDevices)
            {
                if (string.IsNullOrWhiteSpace(device.DeviceId) || !seenIds.Add(device.DeviceId))
                {
                    continue;
                }

                string displayName = string.IsNullOrWhiteSpace(device.FriendlyName)
                    ? device.DeviceId
                    : device.FriendlyName;
                options.Add(new AudioOutputDeviceOption(
                    DeviceId: device.DeviceId,
                    DisplayName: displayName,
                    IsSystemDefault: false,
                    IsDisconnected: false,
                    RawDeviceName: displayName));
            }

            string? savedDeviceId = _appSettings.Playback.OutputDeviceId;
            AudioOutputDeviceOption selectedOption = systemDefault;

            if (!string.IsNullOrWhiteSpace(savedDeviceId))
            {
                AudioOutputDeviceOption? matched = options.FirstOrDefault(
                    o => !o.IsSystemDefault && string.Equals(o.DeviceId, savedDeviceId, StringComparison.OrdinalIgnoreCase));
                if (matched != null)
                {
                    selectedOption = matched;
                }
                else
                {
                    string savedName = !string.IsNullOrWhiteSpace(_appSettings.Playback.OutputDeviceName)
                        ? _appSettings.Playback.OutputDeviceName
                        : "保存済みデバイス";
                    var disconnectedOption = new AudioOutputDeviceOption(
                        DeviceId: savedDeviceId,
                        DisplayName: $"{savedName}（未接続）",
                        IsSystemDefault: false,
                        IsDisconnected: true,
                        RawDeviceName: _appSettings.Playback.OutputDeviceName);
                    options.Add(disconnectedOption);
                    selectedOption = disconnectedOption;
                }
            }

            AvailableOutputDevices.Clear();
            foreach (AudioOutputDeviceOption option in options)
            {
                AvailableOutputDevices.Add(option);
            }

            _selectedOutputDevice = selectedOption;
            OnPropertyChanged(nameof(SelectedOutputDevice));
        }
        finally
        {
            _isRefreshingOutputDevices = false;
        }
    }

    /// <summary>
    /// 選択可能なオーディオ出力モード一覧を取得します
    /// </summary>
    public IReadOnlyList<AudioOutputModeOption> AvailableAudioOutputModes { get; } =
    [
        new(AudioOutputMode.WasapiShared, "WASAPI 共有（標準・推奨）"),
        new(AudioOutputMode.WasapiExclusive, "WASAPI 排他（ビットパーフェクト）"),
        new(AudioOutputMode.WaveOut, "WaveOut（互換モード）")
    ];

    /// <summary>
    /// 選択可能な DSD 出力方式一覧を取得します
    /// </summary>
    public IReadOnlyList<DsdOutputModeOption> AvailableDsdOutputModes { get; } =
    [
        new(DsdOutputMode.PcmConversion, "リアルタイム PCM 変換（標準・EQ/FFT 利用可）"),
        new(DsdOutputMode.DoP, "DoP（DSD over PCM・WASAPI 排他時のみ）")
    ];

    /// <summary>
    /// 選択されているオーディオ出力モードを取得または設定します
    /// </summary>
    public AudioOutputMode SelectedAudioOutputMode
    {
        get => _appSettings.Playback.AudioOutputMode;
        set
        {
            if (_appSettings.Playback.AudioOutputMode != value)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithAudioOutputMode(value));
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsWasapiExclusiveSelected));
                OnPropertyChanged(nameof(IsDoPModeAvailable));
                OnPropertyChanged(nameof(OutputModeNoticeText));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithAudioOutputMode(value)));
                _audioService?.UpdateAudioOutputSettings(
                    _appSettings.Playback.AudioOutputMode,
                    _appSettings.Playback.FollowSourceSampleRate,
                    _appSettings.Playback.DsdOutputMode);
            }
        }
    }

    /// <summary>
    /// WASAPI 排他モードが選択されているかどうかを取得します
    /// </summary>
    public bool IsWasapiExclusiveSelected => _appSettings.Playback.AudioOutputMode == AudioOutputMode.WasapiExclusive;

    /// <summary>
    /// 楽曲本来のサンプリングレートへ自動追従し不要なリサンプリングをバイパスするかどうかを取得または設定します
    /// </summary>
    public bool FollowSourceSampleRate
    {
        get => _appSettings.Playback.FollowSourceSampleRate;
        set
        {
            if (_appSettings.Playback.FollowSourceSampleRate != value)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithFollowSourceSampleRate(value));
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsManualSampleRateEnabled));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithFollowSourceSampleRate(value)));
                _audioService?.UpdateAudioOutputSettings(
                    _appSettings.Playback.AudioOutputMode,
                    _appSettings.Playback.FollowSourceSampleRate,
                    _appSettings.Playback.DsdOutputMode);
            }
        }
    }

    /// <summary>
    /// 手動サンプリングレート選択コンボボックスが操作可能かどうかを取得します（自動追従 OFF 時のみ有効）
    /// </summary>
    public bool IsManualSampleRateEnabled => !_appSettings.Playback.FollowSourceSampleRate;

    /// <summary>
    /// 選択されている DSD 出力方式を取得または設定します
    /// </summary>
    public DsdOutputMode SelectedDsdOutputMode
    {
        get => _appSettings.Playback.DsdOutputMode;
        set
        {
            if (_appSettings.Playback.DsdOutputMode != value)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithDsdOutputMode(value));
                OnPropertyChanged();
                OnPropertyChanged(nameof(OutputModeNoticeText));
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithDsdOutputMode(value)));
                _audioService?.UpdateAudioOutputSettings(
                    _appSettings.Playback.AudioOutputMode,
                    _appSettings.Playback.FollowSourceSampleRate,
                    _appSettings.Playback.DsdOutputMode);
            }
        }
    }

    /// <summary>
    /// DoP 出力が有効化可能な状態（WASAPI 排他モード選択中）かどうかを取得します
    /// </summary>
    public bool IsDoPModeAvailable => _appSettings.Playback.AudioOutputMode == AudioOutputMode.WasapiExclusive;

    /// <summary>
    /// 現在の出力モード・DSD 出力方式に応じた注意事項およびフォールバック案内テキストを取得します
    /// </summary>
    public string OutputModeNoticeText
    {
        get
        {
            if (_appSettings.Playback.AudioOutputMode == AudioOutputMode.WasapiExclusive)
            {
                return _appSettings.Playback.DsdOutputMode == DsdOutputMode.DoP
                    ? "※ WASAPI 排他モード再生中は他アプリの音声が停止します。DoP（DSD ネイティブ）出力時はビットパーフェクト維持のため、アプリ側の音量調整・ミュート、スペクトラムアナライザー（OFF）、EQ・ノーマライズがバイパスされます。音量は DAC・出力機器側で調整してください（非対応デバイスでは自動的に PCM 変換へフォールバックします）。"
                    : "※ WASAPI 排他モード再生中は他アプリの音声が停止します。デバイスが非対応・占有中の場合は自動的に共有モードへフォールバックします。";
            }

            if (_appSettings.Playback.DsdOutputMode == DsdOutputMode.DoP)
            {
                return "※ DoP 出力は WASAPI 排他モード選択時のみ有効です。現在の出力モードでは自動的にリアルタイム PCM 変換で再生されます（DoP 出力時はアプリ側の音量調整・ミュート、スペクトラムアナライザー（OFF）、EQ・ノーマライズがバイパスされ、音量は DAC・出力機器側での調整が必要です）。";
            }

            if (_appSettings.Playback.AudioOutputMode == AudioOutputMode.WaveOut)
            {
                return "※ WaveOut 互換モードで出力します。他アプリと音声を共存しつつ、10 バンド EQ・スペクトラムアナライザを利用できます。";
            }

            return "※ 標準の WASAPI 共有モードでは他アプリと音声を共存しつつ、10 バンド EQ・スペクトラムアナライザを利用できます。";
        }
    }

    /// <summary>
    /// 選択されているサンプリングレートを取得または設定します
    /// </summary>
    public int SelectedSampleRate
    {
        get => _appSettings.Playback.SampleRate;
        set
        {
            if (_appSettings.Playback.SampleRate != value)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithSampleRate(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithSampleRate(value)));
                _audioService?.UpdateAudioProperties(_appSettings.Playback.SampleRate, _appSettings.Playback.AudioBufferSizeMs);
            }
        }
    }

    /// <summary>
    /// 選択されているバッファーサイズ（ミリ秒）を取得または設定します
    /// </summary>
    public int SelectedBufferSize
    {
        get => _appSettings.Playback.AudioBufferSizeMs;
        set
        {
            if (_appSettings.Playback.AudioBufferSizeMs != value)
            {
                _appSettings = _appSettings.WithPlayback(p => p.WithAudioBufferSizeMs(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithAudioBufferSizeMs(value)));
                _audioService?.UpdateAudioProperties(_appSettings.Playback.SampleRate, _appSettings.Playback.AudioBufferSizeMs);
            }
        }
    }

    /// <summary>
    /// 機器転送時にMP4ファイルをM4A形式へ自動変換するかどうかを取得または設定します
    /// </summary>
    public bool ConvertMp4ToM4a
    {
        get => _appSettings.DeviceTransfer.ConvertMp4ToM4a;
        set
        {
            if (_appSettings.DeviceTransfer.ConvertMp4ToM4a != value)
            {
                _appSettings = _appSettings.WithDeviceTransfer(t => t.WithConvertMp4ToM4a(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithDeviceTransfer(t => t.WithConvertMp4ToM4a(value)));
            }
        }
    }

    /// <summary>
    /// 機器転送時にFLACファイルをMP3形式へ自動変換してデータ量を削減するかどうかを取得または設定します
    /// </summary>
    public bool ConvertFlacToMp3
    {
        get => _appSettings.DeviceTransfer.ConvertFlacToMp3;
        set
        {
            if (_appSettings.DeviceTransfer.ConvertFlacToMp3 != value)
            {
                _appSettings = _appSettings.WithDeviceTransfer(t => t.WithConvertFlacToMp3(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithDeviceTransfer(t => t.WithConvertFlacToMp3(value)));
            }
        }
    }

    /// <summary>
    /// 機器転送時に自動生成以外（手動作成・外部取得等）の .lrc 歌詞ファイルを同梱転送するかどうかを取得または設定します
    /// </summary>
    public bool TransferManualLrcFiles
    {
        get => _appSettings.DeviceTransfer.TransferManualLrcFiles;
        set
        {
            if (_appSettings.DeviceTransfer.TransferManualLrcFiles != value)
            {
                _appSettings = _appSettings.WithDeviceTransfer(t => t.WithTransferManualLrcFiles(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithDeviceTransfer(t => t.WithTransferManualLrcFiles(value)));
            }
        }
    }

    /// <summary>
    /// 機器転送時にテキストファイルから自動生成した .lrc 歌詞ファイルを同梱転送するかどうかを取得または設定します
    /// </summary>
    public bool TransferTextAlignedLrcFiles
    {
        get => _appSettings.DeviceTransfer.TransferTextAlignedLrcFiles;
        set
        {
            if (_appSettings.DeviceTransfer.TransferTextAlignedLrcFiles != value)
            {
                _appSettings = _appSettings.WithDeviceTransfer(t => t.WithTransferTextAlignedLrcFiles(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithDeviceTransfer(t => t.WithTransferTextAlignedLrcFiles(value)));
            }
        }
    }

    /// <summary>
    /// 機器転送時に音声から自動文字起こし生成した .lrc 歌詞ファイルを同梱転送するかどうかを取得または設定します
    /// </summary>
    public bool TransferTranscribedLrcFiles
    {
        get => _appSettings.DeviceTransfer.TransferTranscribedLrcFiles;
        set
        {
            if (_appSettings.DeviceTransfer.TransferTranscribedLrcFiles != value)
            {
                _appSettings = _appSettings.WithDeviceTransfer(t => t.WithTransferTranscribedLrcFiles(value));
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithDeviceTransfer(t => t.WithTransferTranscribedLrcFiles(value)));
            }
        }
    }

    // --- Shortcuts ---

    /// <summary>
    /// アプリが非アクティブまたは最小化状態でもショートカットキーを有効にするかどうか（グローバルショートカット）を取得または設定します
    /// </summary>
    public bool EnableGlobalShortcuts
    {
        get => _uiSettings.EnableGlobalShortcuts;
        set
        {
            if (_uiSettings.EnableGlobalShortcuts != value)
            {
                _uiSettings.EnableGlobalShortcuts = value;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.EnableGlobalShortcuts = value);
                ApplyGlobalHotkeysFromSettings(notifyToast: value);
            }
        }
    }

    /// <summary>
    /// グローバルショートカット登録時の競合・単一キー除外に関する案内メッセージを取得します
    /// </summary>
    public string GlobalShortcutStatusMessage
    {
        get => _globalShortcutStatusMessage;
        private set
        {
            if (_globalShortcutStatusMessage != value)
            {
                _globalShortcutStatusMessage = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasGlobalShortcutStatusMessage));
            }
        }
    }

    /// <summary>
    /// グローバルショートカットの警告・案内メッセージが表示対象かどうかを取得します
    /// </summary>
    public bool HasGlobalShortcutStatusMessage => !string.IsNullOrWhiteSpace(_globalShortcutStatusMessage);

    /// <summary>
    /// 再生/一時停止のショートカットキー設定を取得または設定します
    /// </summary>
    public ShortcutKeyConfig PlayPauseShortcut
    {
        get => _uiSettings.PlayPauseShortcut;
        set
        {
            _uiSettings.PlayPauseShortcut = value;
            OnPropertyChanged();
            _uiSettingsService.UpdateSettings(settings => settings.PlayPauseShortcut = value);
            RefreshGlobalHotkeysIfEnabled();
        }
    }

    /// <summary>
    /// 停止のショートカットキー設定を取得または設定します
    /// </summary>
    public ShortcutKeyConfig StopShortcut
    {
        get => _uiSettings.StopShortcut;
        set
        {
            _uiSettings.StopShortcut = value;
            OnPropertyChanged();
            _uiSettingsService.UpdateSettings(settings => settings.StopShortcut = value);
            RefreshGlobalHotkeysIfEnabled();
        }
    }

    /// <summary>
    /// 次の曲へ移動するショートカットキー設定を取得または設定します
    /// </summary>
    public ShortcutKeyConfig NextShortcut
    {
        get => _uiSettings.NextShortcut;
        set
        {
            _uiSettings.NextShortcut = value;
            OnPropertyChanged();
            _uiSettingsService.UpdateSettings(settings => settings.NextShortcut = value);
            RefreshGlobalHotkeysIfEnabled();
        }
    }

    /// <summary>
    /// 前の曲へ移動するショートカットキー設定を取得または設定します
    /// </summary>
    public ShortcutKeyConfig PreviousShortcut
    {
        get => _uiSettings.PreviousShortcut;
        set
        {
            _uiSettings.PreviousShortcut = value;
            OnPropertyChanged();
            _uiSettingsService.UpdateSettings(settings => settings.PreviousShortcut = value);
            RefreshGlobalHotkeysIfEnabled();
        }
    }

    /// <summary>
    /// ミュート切り替えのショートカットキー設定を取得または設定します
    /// </summary>
    public ShortcutKeyConfig MuteShortcut
    {
        get => _uiSettings.MuteShortcut;
        set
        {
            _uiSettings.MuteShortcut = value;
            OnPropertyChanged();
            _uiSettingsService.UpdateSettings(settings => settings.MuteShortcut = value);
            RefreshGlobalHotkeysIfEnabled();
        }
    }

    /// <summary>
    /// 音量アップのショートカットキー設定を取得または設定します
    /// </summary>
    public ShortcutKeyConfig VolumeUpShortcut
    {
        get => _uiSettings.VolumeUpShortcut;
        set
        {
            _uiSettings.VolumeUpShortcut = value;
            OnPropertyChanged();
            _uiSettingsService.UpdateSettings(settings => settings.VolumeUpShortcut = value);
            RefreshGlobalHotkeysIfEnabled();
        }
    }

    /// <summary>
    /// 音量ダウンのショートカットキー設定を取得または設定します
    /// </summary>
    public ShortcutKeyConfig VolumeDownShortcut
    {
        get => _uiSettings.VolumeDownShortcut;
        set
        {
            _uiSettings.VolumeDownShortcut = value;
            OnPropertyChanged();
            _uiSettingsService.UpdateSettings(settings => settings.VolumeDownShortcut = value);
            RefreshGlobalHotkeysIfEnabled();
        }
    }

    private void RefreshGlobalHotkeysIfEnabled()
    {
        if (_uiSettings.EnableGlobalShortcuts)
        {
            ApplyGlobalHotkeysFromSettings(notifyToast: false);
        }
    }

    private void ApplyGlobalHotkeysFromSettings(bool notifyToast)
    {
        if (!_uiSettings.EnableGlobalShortcuts)
        {
            _globalHotkeyManager?.UnregisterAll();
            GlobalShortcutStatusMessage = string.Empty;
            return;
        }

        if (_globalHotkeyManager is not { IsAttached: true })
        {
            GlobalShortcutStatusMessage = string.Empty;
            return;
        }

        GlobalHotkeyRegistrationSummary summary = _globalHotkeyManager.RegisterHotkeys(
            ShortcutKeyHelper.BuildGlobalHotkeyRequests(_uiSettings));

        if (_globalHotkeyManager.IsSuspended)
        {
            // ShortcutInputBox フォーカス中のサスペンド状態では Resume() 後の RegistrationSummaryChanged で最新化されるため、既存警告を誤消去しない
            return;
        }

        UpdateGlobalShortcutStatusFromSummary(summary, notifyToast);
    }

    private void OnGlobalHotkeyRegistrationSummaryChanged(GlobalHotkeyRegistrationSummary summary)
    {
        if (!_uiSettings.EnableGlobalShortcuts)
        {
            GlobalShortcutStatusMessage = string.Empty;
            return;
        }

        UpdateGlobalShortcutStatusFromSummary(summary, notifyToast: false);
    }

    private void UpdateGlobalShortcutStatusFromSummary(GlobalHotkeyRegistrationSummary? summary, bool notifyToast)
    {
        if (summary is { HasWarnings: true })
        {
            GlobalShortcutStatusMessage = summary.BuildWarningMessage();
            if (notifyToast)
            {
                _toastService?.ShowWarning("一部のグローバルショートカットを登録できませんでした。詳細は設定画面を確認してください。");
            }
        }
        else
        {
            GlobalShortcutStatusMessage = string.Empty;
        }
    }

    /// <summary>
    /// ダイアログ終了時に外部 Singleton サービス（<see cref="IGlobalHotkeyManager"/>）のイベント購読を解除します
    /// </summary>
    public void DetachExternalSubscriptions()
    {
        if (_globalHotkeyManager != null)
        {
            _globalHotkeyManager.RegistrationSummaryChanged -= OnGlobalHotkeyRegistrationSummaryChanged;
        }
    }

    // --- Data Directory ---

    /// <summary>
    /// 現在有効なデータ保存先ディレクトリのパスを取得します
    /// </summary>
    public string DataDirectoryPath
    {
        get
        {
            if (_dataDirectoryProvider != null)
            {
                return _dataDirectoryProvider.DataDirectory;
            }

            return !string.IsNullOrWhiteSpace(_systemSettings.DataDirectoryPath)
                ? _systemSettings.DataDirectoryPath
                : _defaultDataDirectoryFallback;
        }
    }

    /// <summary>
    /// 既定ディレクトリ以外のカスタムデータ保存先ディレクトリが設定されているかどうかを取得します
    /// </summary>
    public bool IsCustomDataDirectory =>
        _dataDirectoryProvider != null
            ? _dataDirectoryProvider.IsCustomDirectory
            : !string.IsNullOrWhiteSpace(_systemSettings.DataDirectoryPath);

    /// <summary>
    /// データ保存先フォルダを参照・選択するコマンドを取得します
    /// </summary>
    public ICommand BrowseDataDirectoryCommand { get; }

    /// <summary>
    /// データ保存先フォルダを既定のフォルダへリセットするコマンドを取得します
    /// </summary>
    public ICommand ResetDataDirectoryCommand { get; }

    // --- Logging ---

    private static readonly IReadOnlyList<string> DefaultAvailableLogLevels =
    [
        "Trace",
        "Debug",
        "Info",
        "Warn",
        "Error",
        "Off",
    ];

    /// <summary>
    /// 選択可能なログ出力レベル一覧を取得します
    /// </summary>
    public IReadOnlyList<string> AvailableLogLevels => _logConfigurationManager?.AvailableLogLevels ?? DefaultAvailableLogLevels;

    /// <summary>
    /// 選択されているログ出力レベルを取得または設定します
    /// </summary>
    public string SelectedLogLevel
    {
        get => NormalizeLogLevel(_systemSettings.LogLevel);
        set
        {
            string normalized = NormalizeLogLevel(value);
            if (!string.Equals(NormalizeLogLevel(_systemSettings.LogLevel), normalized, StringComparison.OrdinalIgnoreCase))
            {
                _systemSettings = _systemSettings.WithLogLevel(normalized);
                OnPropertyChanged();
                SettingsSyncRunner.UpdateSystemSettings(_settingsService, settings => settings.WithLogLevel(normalized));
                if (_logConfigurationManager != null)
                {
                    string? activeLogDirectory = _logConfigurationManager.IsCustomLogDirectory
                        ? _logConfigurationManager.CurrentLogDirectory
                        : null;
                    LogConfigurationApplyResult applyResult = _logConfigurationManager.ApplyConfiguration(
                        normalized,
                        activeLogDirectory,
                        fallbackToDefaultOnError: true);
                    if (applyResult.UsedFallbackDirectory)
                    {
                        OnPropertyChanged(nameof(LogDirectoryPath));
                        OnPropertyChanged(nameof(IsCustomLogDirectory));
                        CommandManager.InvalidateRequerySuggested();
                    }
                }
            }
        }
    }

    /// <summary>
    /// 現在有効なログ保存先ディレクトリのパスを取得します
    /// </summary>
    public string LogDirectoryPath
    {
        get
        {
            if (_logConfigurationManager != null)
            {
                return _logConfigurationManager.CurrentLogDirectory;
            }

            return !string.IsNullOrWhiteSpace(_systemSettings.LogDirectoryPath)
                ? _systemSettings.LogDirectoryPath
                : _defaultLogDirectoryFallback;
        }
    }

    /// <summary>
    /// 既定ディレクトリ以外のカスタムログ保存先ディレクトリが設定されているかどうかを取得します
    /// </summary>
    public bool IsCustomLogDirectory =>
        _logConfigurationManager != null
            ? _logConfigurationManager.IsCustomLogDirectory
            : !string.IsNullOrWhiteSpace(_systemSettings.LogDirectoryPath);

    /// <summary>
    /// ログ保存先フォルダを参照・選択するコマンドを取得します
    /// </summary>
    public ICommand BrowseLogDirectoryCommand { get; }

    /// <summary>
    /// ログ保存先フォルダを既定のフォルダへリセットするコマンドを取得します
    /// </summary>
    public ICommand ResetLogDirectoryCommand { get; }

    /// <summary>
    /// 現在のログ保存先フォルダをエクスプローラーで開くコマンドを取得します
    /// </summary>
    public ICommand OpenLogFolderCommand { get; }

    /// <summary>
    /// 再生履歴およびリスニング統計データをすべてリセットするコマンドを取得します
    /// </summary>
    public ICommand ResetListeningStatsCommand { get; }

    /// <summary>
    /// 再生履歴・リスニング統計データの全リセット機能が利用可能かどうかを取得します
    /// </summary>
    public bool CanResetListeningStats => _listeningStatsService != null;

    /// <summary>
    /// 再生履歴・リスニング統計リセット実行結果のダイアログ内フィードバックメッセージを取得します
    /// </summary>
    public string ResetListeningStatsStatusMessage => _resetListeningStatsStatusMessage;

    /// <summary>
    /// 再生履歴・リスニング統計リセット実行結果のフィードバックが表示対象かどうかを取得します
    /// </summary>
    public bool HasResetListeningStatsStatusMessage => !string.IsNullOrWhiteSpace(_resetListeningStatsStatusMessage);

    /// <summary>
    /// 再生履歴・リスニング統計リセット実行結果のフィードバックがエラー状態かどうかを取得します
    /// </summary>
    public bool IsResetListeningStatsStatusError => _isResetListeningStatsStatusError;

    // --- Tab Background Settings (Issue #130) ---

    /// <summary>
    /// 背景設定の対象として選択可能なタブ一覧（「すべてのタブ共通」＋サイドパネル各タブ）を取得します
    /// </summary>
    public IReadOnlyList<TabBackgroundTargetItem> AvailableTabBackgroundTargets { get; } =
        TabBackgroundTargetItem.CreateAllTargets();

    /// <summary>
    /// 現在編集中の背景対象タブを取得または設定します
    /// </summary>
    public TabBackgroundTargetItem SelectedTabBackgroundTarget
    {
        get => _selectedTabBackgroundTarget;
        set
        {
            if (value == null || ReferenceEquals(_selectedTabBackgroundTarget, value))
            {
                return;
            }

            FlushPendingTabBackgroundSave();
            _selectedTabBackgroundTarget = value;
            OnPropertyChanged();
            RefreshSelectedTabBackgroundProperties();
        }
    }

    /// <summary>
    /// 選択可能な背景タイプ一覧を取得します
    /// </summary>
    public IReadOnlyList<string> AvailableTabBackgroundTypes { get; } =
    [
        "デフォルト（なし）",
        "カスタム画像",
        "再生中のアルバムアート"
    ];

    /// <summary>
    /// 選択中タブに適用されている背景タイプ表示名を取得または設定します
    /// </summary>
    public string SelectedTabBackgroundType
    {
        get => GetCurrentEditableOrEffectiveTabBackground().BackgroundType switch
        {
            TabBackgroundType.CustomImage => AvailableTabBackgroundTypes[1],
            TabBackgroundType.AlbumArt => AvailableTabBackgroundTypes[2],
            _ => AvailableTabBackgroundTypes[0]
        };
        set
        {
            TabBackgroundType newType = value == AvailableTabBackgroundTypes[1]
                ? TabBackgroundType.CustomImage
                : value == AvailableTabBackgroundTypes[2]
                    ? TabBackgroundType.AlbumArt
                    : TabBackgroundType.Default;

            var current = GetCurrentEditableOrEffectiveTabBackground();
            bool shouldForceOverride = !_selectedTabBackgroundTarget.IsDefaultTarget && !IsSelectedTabUsingCustomOverride;
            if (current.BackgroundType == newType && !shouldForceOverride)
            {
                return;
            }

            var targetConfig = GetOrCreateMutableTabBackgroundConfig();
            targetConfig.BackgroundType = newType;
            NotifyAndPersistTabBackground(debounce: false);
            RefreshSelectedTabBackgroundProperties();
        }
    }

    /// <summary>
    /// 選択中タブで「カスタム画像」が選択されているかどうかを取得します
    /// </summary>
    public bool IsCustomImageBackgroundSelected =>
        GetCurrentEditableOrEffectiveTabBackground().BackgroundType == TabBackgroundType.CustomImage;

    /// <summary>
    /// 選択中タブで不透明度・ぼかし調整が有効かどうかを取得します
    /// </summary>
    public bool IsTabBackgroundEffectEnabled =>
        GetCurrentEditableOrEffectiveTabBackground().BackgroundType != TabBackgroundType.Default;

    /// <summary>
    /// 選択中タブのカスタム画像ファイルパスを取得します
    /// </summary>
    public string SelectedTabBackgroundImagePath =>
        GetCurrentEditableOrEffectiveTabBackground().ImagePath ?? string.Empty;

    /// <summary>
    /// 選択中タブの背景不透明度（0.0〜1.0）を取得または設定します
    /// </summary>
    public double SelectedTabBackgroundOpacity
    {
        get => GetCurrentEditableOrEffectiveTabBackground().Opacity;
        set
        {
            double clamped = double.IsFinite(value)
                ? Math.Clamp(value, TabBackgroundConfig.MinOpacity, TabBackgroundConfig.MaxOpacity)
                : TabBackgroundConfig.DefaultOpacity;

            var current = GetCurrentEditableOrEffectiveTabBackground();
            if (Math.Abs(current.Opacity - clamped) < 0.0005 && (_selectedTabBackgroundTarget.IsDefaultTarget || IsSelectedTabUsingCustomOverride))
            {
                return;
            }

            var targetConfig = GetOrCreateMutableTabBackgroundConfig();
            targetConfig.Opacity = clamped;
            OnPropertyChanged();
            NotifyTabBackgroundOverrideStateChanged();
            NotifyAndPersistTabBackground(debounce: true);
        }
    }

    /// <summary>
    /// 選択中タブの背景ぼかし半径（0.0〜50.0）を取得または設定します
    /// </summary>
    public double SelectedTabBackgroundBlurRadius
    {
        get => GetCurrentEditableOrEffectiveTabBackground().BlurRadius;
        set
        {
            double clamped = double.IsFinite(value)
                ? Math.Clamp(value, TabBackgroundConfig.MinBlurRadius, TabBackgroundConfig.MaxBlurRadius)
                : TabBackgroundConfig.DefaultBlurRadius;

            var current = GetCurrentEditableOrEffectiveTabBackground();
            if (Math.Abs(current.BlurRadius - clamped) < 0.05 && (_selectedTabBackgroundTarget.IsDefaultTarget || IsSelectedTabUsingCustomOverride))
            {
                return;
            }

            var targetConfig = GetOrCreateMutableTabBackgroundConfig();
            targetConfig.BlurRadius = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasTabBackgroundPreviewBlur));
            NotifyTabBackgroundOverrideStateChanged();
            ScheduleTabBackgroundPreviewUpdate();
            NotifyAndPersistTabBackground(debounce: true);
        }
    }

    /// <summary>
    /// 選択中の個別タブに独自設定が登録されているかどうかを取得します
    /// </summary>
    public bool IsSelectedTabUsingCustomOverride =>
        !_selectedTabBackgroundTarget.IsDefaultTarget
        && _selectedTabBackgroundTarget.TabKey != null
        && _uiSettings.TabBackgrounds.ContainsKey(_selectedTabBackgroundTarget.TabKey);

    /// <summary>
    /// 選択中タブの個別設定を共通設定へリセット可能かどうかを取得します
    /// </summary>
    public bool CanResetSelectedTabBackground => IsSelectedTabUsingCustomOverride;

    /// <summary>
    /// 選択中タブの編集状態を示す案内テキストを取得します
    /// </summary>
    public string SelectedTabBackgroundStatusText
    {
        get
        {
            if (_selectedTabBackgroundTarget.IsDefaultTarget)
            {
                return "すべてのタブに共通で適用されるデフォルト背景設定を編集中です。";
            }

            return IsSelectedTabUsingCustomOverride
                ? $"「{_selectedTabBackgroundTarget.DisplayName}」タブ個別の背景設定が適用されています。"
                : $"「{_selectedTabBackgroundTarget.DisplayName}」タブは共通設定を引き継いでいます（値を変更すると個別設定として保存されます）。";
        }
    }

    /// <summary>
    /// 簡易プレビュー枠に表示する背景画像ソースを取得します
    /// </summary>
    public ImageSource? TabBackgroundPreviewImageSource
    {
        get => _tabBackgroundPreviewImageSource;
        private set
        {
            if (!ReferenceEquals(_tabBackgroundPreviewImageSource, value))
            {
                _tabBackgroundPreviewImageSource = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasTabBackgroundPreviewImage));
                OnPropertyChanged(nameof(HasTabBackgroundPreviewBlur));
                OnPropertyChanged(nameof(TabBackgroundPreviewPlaceholderText));
            }
        }
    }

    /// <summary>
    /// プレビュー枠に有効な背景画像が存在するかどうかを取得します
    /// </summary>
    public bool HasTabBackgroundPreviewImage => _tabBackgroundPreviewImageSource != null;

    /// <summary>
    /// プレビュー枠の画像にぼかし効果を適用すべきかどうかを取得します
    /// </summary>
    public bool HasTabBackgroundPreviewBlur =>
        HasTabBackgroundPreviewImage && SelectedTabBackgroundBlurRadius > 0.01;

    /// <summary>
    /// プレビュー画像がない場合に表示する案内テキストを取得します（有効な画像表示中は空文字）
    /// </summary>
    public string TabBackgroundPreviewPlaceholderText
    {
        get
        {
            if (_tabBackgroundPreviewImageSource != null)
            {
                return string.Empty;
            }

            var config = GetCurrentEditableOrEffectiveTabBackground();
            return config.BackgroundType switch
            {
                TabBackgroundType.CustomImage => string.IsNullOrWhiteSpace(config.ImagePath)
                    ? "画像ファイルを選択するとここにプレビューが表示されます"
                    : "画像ファイルを読み込めませんでした（パスまたは形式を確認してください）",
                TabBackgroundType.AlbumArt => "楽曲を再生するとアルバムアートのプレビューが表示されます",
                _ => "背景なし（テーマの標準背景を使用）"
            };
        }
    }

    /// <summary>
    /// カスタム背景画像ファイルを選択するコマンドを取得します
    /// </summary>
    public ICommand BrowseTabBackgroundImageCommand { get; }

    /// <summary>
    /// 選択中タブのカスタム背景画像パスをクリアするコマンドを取得します
    /// </summary>
    public ICommand ClearTabBackgroundImageCommand { get; }

    /// <summary>
    /// 選択中タブの個別設定を削除し共通設定へ戻すコマンドを取得します
    /// </summary>
    public ICommand ResetSelectedTabBackgroundCommand { get; }

    /// <summary>
    /// スライダー操作でデバウンス中のタブ背景設定保存を即座に永続化します
    /// </summary>
    public void FlushPendingTabBackgroundSave()
    {
        _tabBackgroundPreviewTimer?.Stop();
        if (_tabBackgroundSaveTimer != null)
        {
            _tabBackgroundSaveTimer.Stop();
        }

        if (_hasPendingTabBackgroundSave)
        {
            PersistTabBackgroundSettingsCore();
        }
    }

    /// <summary>
    /// 設定サービスとオーディオサービスを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="audioService">オーディオサービス</param>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（任意）</param>
    /// <param name="dataDirectoryMigrationService">データディレクトリ変更・移行サービス（任意）</param>
    /// <param name="logConfigurationManager">ログ出力構成マネージャ（任意）</param>
    /// <param name="listeningStatsService">リスニング統計アプリケーションサービス（任意）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="startupManager">OS 自動起動マネージャ（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="uiSettingsService">UI 設定サービス（任意）</param>
    /// <param name="outputDeviceMonitor">音声出力デバイスモニター（任意）</param>
    /// <param name="globalHotkeyManager">グローバルホットキー管理サービス（任意）</param>
    [ActivatorUtilitiesConstructor]
    public SettingsViewModel(
        ISettingsService settingsService,
        IAudioService audioService,
        IDataDirectoryProvider? dataDirectoryProvider = null,
        IDataDirectoryMigrationService? dataDirectoryMigrationService = null,
        ILogConfigurationManager? logConfigurationManager = null,
        ListeningStatsApplicationService? listeningStatsService = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IStartupManager? startupManager = null,
        IFileSystemService? fileSystemService = null,
        IUiSettingsService? uiSettingsService = null,
        IAudioOutputDeviceMonitor? outputDeviceMonitor = null,
        IGlobalHotkeyManager? globalHotkeyManager = null)
        : this(
            settingsService,
            audioService,
            dataDirectoryProvider,
            dataDirectoryMigrationService,
            folderPicker: null,
            migrationPrompt: null,
            messageNotifier: null,
            logConfigurationManager: logConfigurationManager,
            folderOpener: null,
            listeningStatsService: listeningStatsService,
            resetConfirmationPrompt: null,
            imageFilePicker: null,
            currentAlbumArtProvider: null,
            dialogService: dialogService,
            toastService: toastService,
            startupManager: startupManager,
            fileSystemService: fileSystemService,
            uiSettingsService: uiSettingsService,
            outputDeviceMonitor: outputDeviceMonitor,
            globalHotkeyManager: globalHotkeyManager)
    {
    }

    /// <summary>
    /// テストおよびダイアログ差し替え用に依存デリゲートを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="audioService">オーディオサービス</param>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ</param>
    /// <param name="dataDirectoryMigrationService">データディレクトリ変更・移行サービス</param>
    /// <param name="folderPicker">フォルダ選択ダイアログデリゲート</param>
    /// <param name="migrationPrompt">既存データ移行確認ダイアログデリゲート</param>
    /// <param name="messageNotifier">結果・エラー通知デリゲート</param>
    /// <param name="logConfigurationManager">ログ出力構成マネージャ</param>
    /// <param name="folderOpener">フォルダを開く操作デリゲート</param>
    /// <param name="listeningStatsService">リスニング統計アプリケーションサービス（任意）</param>
    /// <param name="resetConfirmationPrompt">統計全リセット確認ダイアログデリゲート（任意）</param>
    /// <param name="imageFilePicker">背景画像ファイル選択ダイアログデリゲート（任意）</param>
    /// <param name="currentAlbumArtProvider">再生中アルバムアート取得デリゲート（任意）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="startupManager">OS 自動起動マネージャ（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="uiSettingsService">UI 設定サービス（任意）</param>
    /// <param name="outputDeviceMonitor">音声出力デバイスモニター（任意）</param>
    /// <param name="globalHotkeyManager">グローバルホットキー管理サービス（任意）</param>
    internal SettingsViewModel(
        ISettingsService settingsService,
        IAudioService audioService,
        IDataDirectoryProvider? dataDirectoryProvider,
        IDataDirectoryMigrationService? dataDirectoryMigrationService,
        Func<string?, string?>? folderPicker,
        Func<string, string, bool, DataMigrationChoice>? migrationPrompt,
        Action<string, string, bool>? messageNotifier,
        ILogConfigurationManager? logConfigurationManager = null,
        Action<string>? folderOpener = null,
        ListeningStatsApplicationService? listeningStatsService = null,
        Func<string, string, bool>? resetConfirmationPrompt = null,
        Func<string?, string?>? imageFilePicker = null,
        Func<ImageSource?>? currentAlbumArtProvider = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IStartupManager? startupManager = null,
        IFileSystemService? fileSystemService = null,
        IUiSettingsService? uiSettingsService = null,
        IAudioOutputDeviceMonitor? outputDeviceMonitor = null,
        IGlobalHotkeyManager? globalHotkeyManager = null)
    {
        _settingsService = settingsService;
        _uiSettingsService = uiSettingsService
            ?? App.ServiceProvider?.GetService<IUiSettingsService>()
            ?? new InMemoryUiSettingsService();
        _audioService = audioService;
        _outputDeviceMonitor = outputDeviceMonitor ?? App.ServiceProvider?.GetService<IAudioOutputDeviceMonitor>();
        _dataDirectoryProvider = dataDirectoryProvider;
        _dataDirectoryMigrationService = dataDirectoryMigrationService;
        _logConfigurationManager = logConfigurationManager;
        _listeningStatsService = listeningStatsService;
        _dialogService = dialogService ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _startupManager = startupManager ?? App.ServiceProvider?.GetService<IStartupManager>();
        _globalHotkeyManager = globalHotkeyManager ?? App.ServiceProvider?.GetService<IGlobalHotkeyManager>();
        _fileSystemService = fileSystemService
            ?? App.ServiceProvider?.GetService<IFileSystemService>()
            ?? DefaultFileSystemService.Instance;
        _folderPicker = folderPicker != null
            ? (initialDir, _) => folderPicker(initialDir)
            : ShowDefaultFolderPicker;
        _migrationPrompt = migrationPrompt ?? ShowDefaultMigrationPrompt;
        _resetConfirmationPrompt = resetConfirmationPrompt ?? ShowDefaultResetConfirmationPrompt;
        _hasCustomMessageNotifier = messageNotifier != null;
        _messageNotifier = messageNotifier ?? ShowDefaultMessage;
        _folderOpener = folderOpener ?? OpenFolderInExplorer;
        _imageFilePicker = imageFilePicker ?? ShowDefaultImageFilePicker;
        _currentAlbumArtProvider = currentAlbumArtProvider;
        _defaultDataDirectoryFallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AudioEffector");
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string defaultLogsRoot = !string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(localAppData, "AudioEffector", "logs")
            : Path.Combine(AppContext.BaseDirectory, "logs");
        _defaultLogDirectoryFallback = Path.GetFullPath(defaultLogsRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _appSettings = SettingsSyncRunner.LoadSettings(_settingsService) ?? AppSettings.Default;
        _systemSettings = SettingsSyncRunner.LoadSystemSettings(_settingsService) ?? SystemAppSettings.Default;
        _uiSettings = _uiSettingsService.LoadSettings();
        _selectedTabBackgroundTarget = AvailableTabBackgroundTargets[0];

        BrowseDataDirectoryCommand = new RelayCommand(async _ => await BrowseDataDirectoryAsync());
        ResetDataDirectoryCommand = new RelayCommand(async _ => await ResetDataDirectoryAsync(), _ => IsCustomDataDirectory);
        BrowseLogDirectoryCommand = new RelayCommand(_ => BrowseLogDirectory());
        ResetLogDirectoryCommand = new RelayCommand(_ => ResetLogDirectory(), _ => IsCustomLogDirectory);
        OpenLogFolderCommand = new RelayCommand(_ => OpenLogFolder());
        ResetListeningStatsCommand = new RelayCommand(_ => ResetListeningStats(), _ => CanResetListeningStats);
        BrowseTabBackgroundImageCommand = new RelayCommand(_ => BrowseTabBackgroundImage(), _ => IsCustomImageBackgroundSelected);
        ClearTabBackgroundImageCommand = new RelayCommand(_ => ClearTabBackgroundImage(), _ => IsCustomImageBackgroundSelected && !string.IsNullOrWhiteSpace(SelectedTabBackgroundImagePath));
        ResetSelectedTabBackgroundCommand = new RelayCommand(_ => ResetSelectedTabBackground(), _ => CanResetSelectedTabBackground);
        AdjustLrcDefaultOffsetCommand = new RelayCommand(AdjustLrcDefaultOffset);
        ResetLrcDefaultOffsetCommand = new RelayCommand(_ => ResetLrcDefaultOffset(), _ => CanResetLrcDefaultOffset);
        ResetShuffleSettingsCommand = new RelayCommand(_ => ResetShuffleSettings(), _ => CanResetShuffleSettings);
        RefreshOutputDevicesCommand = new RelayCommand(_ => RefreshOutputDevices());

        Categories = new ObservableCollection<string>
        {
            "一般",
            "外観・背景",
            "オーディオデバイス",
            "エフェクト・再生",
            "ショートカット",
            "データ管理・その他"
        };

        SelectedCategory = Categories[0];
        RefreshOutputDevices();
        UpdateTabBackgroundPreview();

        if (_globalHotkeyManager != null)
        {
            _globalHotkeyManager.RegistrationSummaryChanged += OnGlobalHotkeyRegistrationSummaryChanged;
            if (_uiSettings.EnableGlobalShortcuts)
            {
                UpdateGlobalShortcutStatusFromSummary(_globalHotkeyManager.LastSummary, notifyToast: false);
            }
        }
    }

    private void AdjustLrcDefaultOffset(object? parameter)
    {
        if (parameter is null)
        {
            return;
        }

        double deltaSeconds;
        if (parameter is double d)
        {
            deltaSeconds = d;
        }
        else if (!double.TryParse(parameter.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out deltaSeconds))
        {
            return;
        }

        if (double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds))
        {
            return;
        }

        LrcDefaultOffsetSeconds = LrcDefaultOffsetSeconds + deltaSeconds;
    }

    private void ResetLrcDefaultOffset()
    {
        if (!CanResetLrcDefaultOffset)
        {
            return;
        }

        LrcDefaultOffsetSeconds = 0.0;
    }

    private static string FormatLrcDefaultOffsetDisplay(double offsetSeconds)
    {
        double normalized = LrcGenerationSettings.NormalizeDefaultOffsetSeconds(offsetSeconds);
        string sign = normalized >= 0 ? "+" : string.Empty;
        bool isTenthStep = Math.Abs((normalized * 10.0) - Math.Round(normalized * 10.0)) < 0.001;
        return isTenthStep
            ? string.Create(CultureInfo.InvariantCulture, $"{sign}{normalized:0.0}s")
            : string.Create(CultureInfo.InvariantCulture, $"{sign}{normalized:0.00}s");
    }

    /// <summary>
    /// データ保存先フォルダを選択して移行・変更します。
    /// </summary>
    /// <returns>非同期処理タスク</returns>
    internal Task BrowseDataDirectoryAsync()
    {
        string? selectedPath = _folderPicker(DataDirectoryPath, "データ保存先フォルダを選択してください");
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return Task.CompletedTask;
        }

        return ApplyDataDirectoryChangeAsync(selectedPath);
    }

    /// <summary>
    /// データ保存先フォルダを既定のフォルダへリセットします。
    /// </summary>
    /// <returns>非同期処理タスク</returns>
    internal Task ResetDataDirectoryAsync()
    {
        if (!IsCustomDataDirectory)
        {
            return Task.CompletedTask;
        }

        return ApplyDataDirectoryChangeAsync(null);
    }

    private async Task ApplyDataDirectoryChangeAsync(string? targetDirectory)
    {
        if (_isApplyingDataDirectoryChange)
        {
            return;
        }

        _isApplyingDataDirectoryChange = true;
        try
        {
            string currentDirectory = DataDirectoryPath;
            string defaultDirectory = _dataDirectoryProvider?.DefaultDataDirectory ?? _defaultDataDirectoryFallback;
            string displayTarget = string.IsNullOrWhiteSpace(targetDirectory)
                ? defaultDirectory
                : targetDirectory.Trim();

            if (_dataDirectoryMigrationService != null)
            {
                if (DataDirectoryMigrationHelper.IsSameDirectory(currentDirectory, displayTarget))
                {
                    return;
                }

                DataMigrationMode migrationMode = DataMigrationMode.None;
                if (DataDirectoryMigrationHelper.HasExistingDataFiles(currentDirectory, _fileSystemService))
                {
                    bool destinationHasExisting = DataDirectoryMigrationHelper.HasExistingDataFiles(displayTarget, _fileSystemService);
                    DataMigrationChoice choice = _migrationPrompt(currentDirectory, displayTarget, destinationHasExisting);
                    if (choice == DataMigrationChoice.Cancel)
                    {
                        return;
                    }

                    migrationMode = choice switch
                    {
                        DataMigrationChoice.Copy => DataMigrationMode.Copy,
                        DataMigrationChoice.Move => DataMigrationMode.Move,
                        _ => DataMigrationMode.None,
                    };
                }

                DataDirectoryChangeResult result = await _dataDirectoryMigrationService.ChangeDataDirectoryAsync(targetDirectory, migrationMode);
                if (!result.Succeeded)
                {
                    Logger.Warn("データ保存先の変更に失敗しました。target={TargetDirectory}, error={ErrorMessage}", targetDirectory, result.ErrorMessage);
                    string safeMessage = UserFacingErrorMessageResolver.EnsureSafeUserMessage(
                        result.ErrorMessage,
                        "データ保存先の変更に失敗しました。");
                    _messageNotifier(
                        safeMessage,
                        "データ保存先の変更エラー",
                        true);
                    return;
                }

                if (result.Changed)
                {
                    _systemSettings = _systemSettings.WithDataDirectoryPath(IsCustomDataDirectory ? result.EffectivePath : null);
                    OnPropertyChanged(nameof(DataDirectoryPath));
                    OnPropertyChanged(nameof(IsCustomDataDirectory));
                    CommandManager.InvalidateRequerySuggested();
                    DataDirectoryChanged?.Invoke();

                    if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
                    {
                        _messageNotifier(result.ErrorMessage, "データ保存先の変更", false);
                    }
                    else
                    {
                        _toastService?.ShowSuccess($"データ保存先を変更しました（{result.EffectivePath}）");
                    }
                }

                return;
            }

            string? nextPersistedPath = string.IsNullOrWhiteSpace(targetDirectory)
                ? null
                : string.Equals(
                    targetDirectory.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    defaultDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase)
                    ? null
                    : targetDirectory.Trim();

            if (string.Equals(_systemSettings.DataDirectoryPath, nextPersistedPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _systemSettings = _systemSettings.WithDataDirectoryPath(nextPersistedPath);
            await _settingsService.UpdateSystemSettingsAsync(settings => settings.WithDataDirectoryPath(nextPersistedPath));
            _dataDirectoryProvider?.UpdateDataDirectory(nextPersistedPath);
            OnPropertyChanged(nameof(DataDirectoryPath));
            OnPropertyChanged(nameof(IsCustomDataDirectory));
            CommandManager.InvalidateRequerySuggested();
            DataDirectoryChanged?.Invoke();
            _toastService?.ShowSuccess($"データ保存先を変更しました（{DataDirectoryPath}）");
        }
        catch (OperationCanceledException)
        {
            // キャンセル時はエラー通知を行わず終了
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "データ保存先の変更中に例外が発生しました。target={TargetDirectory}", targetDirectory);
            string message = UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "データ保存先の変更に失敗しました");
            NotifyErrorWithDetails(message, "データ保存先の変更エラー", ex);
        }
        finally
        {
            _isApplyingDataDirectoryChange = false;
        }
    }

    private string? ShowDefaultFolderPicker(string? initialDirectory, string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && _fileSystemService.DirectoryExists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private static DataMigrationChoice ShowDefaultMigrationPrompt(string sourceDirectory, string targetDirectory, bool destinationHasExistingData)
    {
        var dialog = new DataMigrationDialog(sourceDirectory, targetDirectory, destinationHasExistingData);
        var owner = System.Windows.Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(w => w.IsActive)
            ?? System.Windows.Application.Current?.MainWindow;
        if (owner != null && owner != dialog)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
        return dialog.SelectedChoice;
    }

    private void ShowDefaultMessage(string message, string title, bool isError)
    {
        _dialogService.ShowMessage(
            message,
            title,
            DialogButtons.Ok,
            isError ? DialogIcon.Error : DialogIcon.Warning);
    }

    private string NormalizeLogLevel(string? logLevel)
    {
        if (_logConfigurationManager != null)
        {
            return _logConfigurationManager.NormalizeLogLevel(logLevel);
        }

        if (string.IsNullOrWhiteSpace(logLevel))
        {
            return "Info";
        }

        string trimmed = logLevel.Trim();
        foreach (string supported in DefaultAvailableLogLevels)
        {
            if (string.Equals(supported, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return supported;
            }
        }

        return "Info";
    }

    private void BrowseLogDirectory()
    {
        string? selectedPath = _folderPicker(LogDirectoryPath, "ログ保存先フォルダを選択してください");
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        ApplyLogDirectoryChange(selectedPath);
    }

    private void ResetLogDirectory()
    {
        if (!IsCustomLogDirectory)
        {
            return;
        }

        ApplyLogDirectoryChange(null);
    }

    private void ApplyLogDirectoryChange(string? targetDirectory)
    {
        string currentDirectory = LogDirectoryPath;
        string defaultDirectory = _logConfigurationManager?.DefaultLogDirectory ?? _defaultLogDirectoryFallback;
        string rawTarget = string.IsNullOrWhiteSpace(targetDirectory)
            ? defaultDirectory
            : targetDirectory.Trim();

        if (AreSameDirectoryPaths(currentDirectory, rawTarget))
        {
            return;
        }

        if (_logConfigurationManager != null)
        {
            LogConfigurationApplyResult result = _logConfigurationManager.ApplyConfiguration(
                SelectedLogLevel,
                targetDirectory,
                fallbackToDefaultOnError: false);
            if (!result.Succeeded || result.UsedFallbackDirectory)
            {
                OnPropertyChanged(nameof(LogDirectoryPath));
                OnPropertyChanged(nameof(IsCustomLogDirectory));
                CommandManager.InvalidateRequerySuggested();
                _messageNotifier(
                    result.WarningMessage ?? "指定されたログ保存先フォルダへ書き込めませんでした。",
                    "ログ保存先の変更エラー",
                    true);
                return;
            }

            string? persistedPath = _logConfigurationManager.IsCustomLogDirectory ? result.EffectiveLogDirectory : null;
            _systemSettings = _systemSettings.WithLogDirectoryPath(persistedPath);
            SettingsSyncRunner.UpdateSystemSettings(_settingsService, settings => settings.WithLogDirectoryPath(persistedPath));
            OnPropertyChanged(nameof(LogDirectoryPath));
            OnPropertyChanged(nameof(IsCustomLogDirectory));
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        string? nextPersistedPath = string.IsNullOrWhiteSpace(targetDirectory) || AreSameDirectoryPaths(rawTarget, defaultDirectory)
            ? null
            : rawTarget;

        _systemSettings = _systemSettings.WithLogDirectoryPath(nextPersistedPath);
        SettingsSyncRunner.UpdateSystemSettings(_settingsService, settings => settings.WithLogDirectoryPath(nextPersistedPath));
        OnPropertyChanged(nameof(LogDirectoryPath));
        OnPropertyChanged(nameof(IsCustomLogDirectory));
        CommandManager.InvalidateRequerySuggested();
    }

    private static bool AreSameDirectoryPaths(string pathA, string pathB)
    {
        try
        {
            string normalizedA = NormalizeComparisonPath(pathA);
            string normalizedB = NormalizeComparisonPath(pathB);
            return string.Equals(normalizedA, normalizedB, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(
                pathA.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                pathB.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string NormalizeComparisonPath(string path)
    {
        string full = Path.GetFullPath(path.Trim());
        string? root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            return full;
        }

        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private void OpenLogFolder()
    {
        string targetDirectory = LogDirectoryPath;
        try
        {
            _fileSystemService.CreateDirectory(targetDirectory);
            _folderOpener(targetDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Logger.Warn(ex, "ログ保存先フォルダを開けませんでした。directory={TargetDirectory}", targetDirectory);
            string message = UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "ログ保存先フォルダを開けませんでした");
            NotifyErrorWithDetails(message, "ログフォルダを開くエラー", ex);
        }
    }

    private void NotifyErrorWithDetails(string message, string title, Exception exception)
    {
        if (_hasCustomMessageNotifier)
        {
            _messageNotifier(message, title, true);
            return;
        }

        _dialogService.ShowError(message, title, exception.ToString());
    }

    private static void OpenFolderInExplorer(string directoryPath)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "explorer.exe",
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(directoryPath);
        using var process = System.Diagnostics.Process.Start(startInfo);
    }

    private void ResetListeningStats()
    {
        if (_listeningStatsService == null)
        {
            return;
        }

        bool confirmed = _resetConfirmationPrompt(
            "すべての再生履歴・リスニング統計・推移データが削除され、元に戻せません。\n（音楽ファイル本体・プレイリスト・お気に入りには影響しません）\n本当にリセットしますか？",
            "再生履歴・リスニング統計のリセット確認");
        if (!confirmed)
        {
            return;
        }

        bool succeeded = _listeningStatsService.ResetAllStats();
        if (!succeeded)
        {
            const string errorMessage = "再生履歴・リスニング統計データのリセットに失敗しました。ファイルが他のプロセスで使用中でないか確認してください。";
            const string errorTitle = "リセットエラー";
            SetResetListeningStatsStatus(errorMessage, isError: true);
            if (!_hasCustomMessageNotifier)
            {
                _toastService?.ShowError(errorMessage);
            }

            _messageNotifier(errorMessage, errorTitle, true);
            return;
        }

        ListeningStatsReset?.Invoke();

        const string completionMessage = "すべての再生履歴およびリスニング統計データをリセットしました。";
        const string completionTitle = "リセット完了";
        SetResetListeningStatsStatus(completionMessage, isError: false);
        if (_hasCustomMessageNotifier)
        {
            _messageNotifier(completionMessage, completionTitle, false);
        }
        else
        {
            _toastService?.ShowSuccess(completionMessage);
        }
    }

    private void SetResetListeningStatsStatus(string message, bool isError)
    {
        bool messageChanged = _resetListeningStatsStatusMessage != message;
        bool errorChanged = _isResetListeningStatsStatusError != isError;
        _resetListeningStatsStatusMessage = message;
        _isResetListeningStatsStatusError = isError;

        if (messageChanged)
        {
            OnPropertyChanged(nameof(ResetListeningStatsStatusMessage));
            OnPropertyChanged(nameof(HasResetListeningStatsStatusMessage));
        }

        if (errorChanged)
        {
            OnPropertyChanged(nameof(IsResetListeningStatsStatusError));
        }
    }

    private bool ShowDefaultResetConfirmationPrompt(string message, string title)
    {
        return _dialogService.ShowConfirmation(
            message,
            title,
            DialogIcon.Warning,
            DialogButtons.YesNo,
            isDestructive: true);
    }

    private TabBackgroundConfig GetCurrentEditableOrEffectiveTabBackground()
    {
        if (!_selectedTabBackgroundTarget.IsDefaultTarget
            && _selectedTabBackgroundTarget.TabKey != null
            && _uiSettings.TabBackgrounds.TryGetValue(_selectedTabBackgroundTarget.TabKey, out var tabConfig)
            && tabConfig != null)
        {
            return tabConfig;
        }

        return _uiSettings.DefaultTabBackground;
    }

    private TabBackgroundConfig GetOrCreateMutableTabBackgroundConfig()
    {
        if (_selectedTabBackgroundTarget.IsDefaultTarget || _selectedTabBackgroundTarget.TabKey == null)
        {
            return _uiSettings.DefaultTabBackground;
        }

        if (!_uiSettings.TabBackgrounds.TryGetValue(_selectedTabBackgroundTarget.TabKey, out var tabConfig) || tabConfig == null)
        {
            tabConfig = _uiSettings.DefaultTabBackground.Clone();
            _uiSettings.TabBackgrounds[_selectedTabBackgroundTarget.TabKey] = tabConfig;
        }

        return tabConfig;
    }

    private void BrowseTabBackgroundImage()
    {
        string? currentPath = GetCurrentEditableOrEffectiveTabBackground().ImagePath;
        string? initialDirectory = null;
        if (!string.IsNullOrWhiteSpace(currentPath))
        {
            try
            {
                string? dir = Path.GetDirectoryName(currentPath);
                if (!string.IsNullOrWhiteSpace(dir) && _fileSystemService.DirectoryExists(dir))
                {
                    initialDirectory = dir;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
            {
                initialDirectory = null;
            }
        }

        string? selectedPath = _imageFilePicker(initialDirectory);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        var targetConfig = GetOrCreateMutableTabBackgroundConfig();
        targetConfig.BackgroundType = TabBackgroundType.CustomImage;
        targetConfig.ImagePath = selectedPath;
        NotifyAndPersistTabBackground(debounce: false);
        RefreshSelectedTabBackgroundProperties();
    }

    private void ClearTabBackgroundImage()
    {
        var current = GetCurrentEditableOrEffectiveTabBackground();
        if (string.IsNullOrWhiteSpace(current.ImagePath))
        {
            return;
        }

        var targetConfig = GetOrCreateMutableTabBackgroundConfig();
        targetConfig.ImagePath = null;
        NotifyAndPersistTabBackground(debounce: false);
        RefreshSelectedTabBackgroundProperties();
    }

    private void ResetSelectedTabBackground()
    {
        if (_selectedTabBackgroundTarget.IsDefaultTarget || _selectedTabBackgroundTarget.TabKey == null)
        {
            return;
        }

        if (!_uiSettings.TabBackgrounds.Remove(_selectedTabBackgroundTarget.TabKey))
        {
            return;
        }

        NotifyAndPersistTabBackground(debounce: false);
        RefreshSelectedTabBackgroundProperties();
    }

    private void RefreshSelectedTabBackgroundProperties()
    {
        OnPropertyChanged(nameof(SelectedTabBackgroundType));
        OnPropertyChanged(nameof(IsCustomImageBackgroundSelected));
        OnPropertyChanged(nameof(IsTabBackgroundEffectEnabled));
        OnPropertyChanged(nameof(SelectedTabBackgroundImagePath));
        OnPropertyChanged(nameof(SelectedTabBackgroundOpacity));
        OnPropertyChanged(nameof(SelectedTabBackgroundBlurRadius));
        NotifyTabBackgroundOverrideStateChanged();
        UpdateTabBackgroundPreview();
        OnPropertyChanged(nameof(TabBackgroundPreviewPlaceholderText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void NotifyTabBackgroundOverrideStateChanged()
    {
        OnPropertyChanged(nameof(IsSelectedTabUsingCustomOverride));
        OnPropertyChanged(nameof(CanResetSelectedTabBackground));
        OnPropertyChanged(nameof(SelectedTabBackgroundStatusText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void ScheduleTabBackgroundPreviewUpdate()
    {
        var config = GetCurrentEditableOrEffectiveTabBackground();
        if (TryApplyCachedTabBackgroundPreview(config))
        {
            _tabBackgroundPreviewTimer?.Stop();
            return;
        }

        if (!CanUseUiDebounceTimer())
        {
            _tabBackgroundPreviewTimer?.Stop();
            UpdateTabBackgroundPreview();
            return;
        }

        EnsureTabBackgroundPreviewTimer();
        _tabBackgroundPreviewTimer!.Stop();
        _tabBackgroundPreviewTimer.Start();
    }

    private bool TryApplyCachedTabBackgroundPreview(TabBackgroundConfig config)
    {
        if (config.BackgroundType == TabBackgroundType.Default)
        {
            TabBackgroundPreviewImageSource = null;
            return true;
        }

        if (config.BackgroundType == TabBackgroundType.CustomImage)
        {
            if (string.IsNullOrWhiteSpace(config.ImagePath))
            {
                TabBackgroundPreviewImageSource = null;
                return true;
            }

            if (_tabBackgroundImageLoader.TryGetCachedImage(
                config.ImagePath,
                TabBackgroundImageLoader.DefaultPreviewDecodePixelWidth,
                config.BlurRadius,
                out var cached))
            {
                TabBackgroundPreviewImageSource = cached;
                return true;
            }

            return false;
        }

        if (config.BackgroundType == TabBackgroundType.AlbumArt)
        {
            var albumArt = _currentAlbumArtProvider?.Invoke();
            if (albumArt == null)
            {
                TabBackgroundPreviewImageSource = null;
                return true;
            }

            if (_tabBackgroundImageLoader.TryGetCachedBlurredSource(
                albumArt,
                config.BlurRadius,
                out var cachedBlurred,
                TabBackgroundImageLoader.DefaultBlurDecodePixelWidth))
            {
                TabBackgroundPreviewImageSource = cachedBlurred;
                return true;
            }

            return false;
        }

        return false;
    }

    private void EnsureTabBackgroundPreviewTimer()
    {
        if (_tabBackgroundPreviewTimer != null)
        {
            return;
        }

        _tabBackgroundPreviewTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _tabBackgroundPreviewTimer.Tick += (_, _) =>
        {
            _tabBackgroundPreviewTimer?.Stop();
            UpdateTabBackgroundPreview();
        };
    }

    private void UpdateTabBackgroundPreview()
    {
        _tabBackgroundPreviewTimer?.Stop();
        var config = GetCurrentEditableOrEffectiveTabBackground();
        TabBackgroundPreviewImageSource = config.BackgroundType switch
        {
            TabBackgroundType.CustomImage => _tabBackgroundImageLoader.LoadImage(
                config.ImagePath,
                TabBackgroundImageLoader.DefaultPreviewDecodePixelWidth,
                config.BlurRadius),
            TabBackgroundType.AlbumArt => _tabBackgroundImageLoader.CreateBlurredSource(
                _currentAlbumArtProvider?.Invoke(),
                config.BlurRadius,
                TabBackgroundImageLoader.DefaultBlurDecodePixelWidth),
            _ => null
        };
    }

    private void NotifyAndPersistTabBackground(bool debounce)
    {
        var defaultSnapshot = _uiSettings.DefaultTabBackground.Clone();
        var tabsSnapshot = CloneTabBackgroundDictionary(_uiSettings.TabBackgrounds);
        TabBackgroundSettingsChanged?.Invoke(defaultSnapshot, tabsSnapshot);

        if (debounce && CanUseUiDebounceTimer())
        {
            _hasPendingTabBackgroundSave = true;
            EnsureTabBackgroundSaveTimer();
            _tabBackgroundSaveTimer!.Stop();
            _tabBackgroundSaveTimer.Start();
            return;
        }

        _tabBackgroundSaveTimer?.Stop();
        PersistTabBackgroundSettingsCore();
    }

    private static bool CanUseUiDebounceTimer()
    {
        var app = System.Windows.Application.Current;
        return app != null
            && !app.Dispatcher.HasShutdownStarted
            && !app.Dispatcher.HasShutdownFinished
            && app.Dispatcher.CheckAccess();
    }

    private void EnsureTabBackgroundSaveTimer()
    {
        if (_tabBackgroundSaveTimer != null)
        {
            return;
        }

        _tabBackgroundSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _tabBackgroundSaveTimer.Tick += (_, _) =>
        {
            _tabBackgroundSaveTimer?.Stop();
            if (_hasPendingTabBackgroundSave)
            {
                PersistTabBackgroundSettingsCore();
            }
        };
    }

    private void PersistTabBackgroundSettingsCore()
    {
        _hasPendingTabBackgroundSave = false;
        var defaultSnapshot = _uiSettings.DefaultTabBackground.Clone();
        var tabsSnapshot = CloneTabBackgroundDictionary(_uiSettings.TabBackgrounds);
        _uiSettingsService.UpdateSettings(settings =>
        {
            settings.DefaultTabBackground = defaultSnapshot.Clone();
            settings.TabBackgrounds = CloneTabBackgroundDictionary(tabsSnapshot);
        });
    }

    private static double NormalizeShuffleSliderValue(double value)
    {
        double normalized = ShuffleSettings.NormalizeParameter(value);
        double rounded = Math.Round(normalized, 1, MidpointRounding.AwayFromZero);
        return rounded == 0.0 ? 0.0 : rounded;
    }

    private static string FormatAffinityDisplayText(
        double value,
        string strongNegative,
        string mildNegative,
        string neutral,
        string mildPositive,
        string strongPositive)
    {
        string numericText = value > 0.0
            ? $"+{value:0.0}"
            : value.ToString("0.0", CultureInfo.InvariantCulture);

        string label = value switch
        {
            <= -0.6 => strongNegative,
            < 0.0 => mildNegative,
            >= 0.6 => strongPositive,
            > 0.0 => mildPositive,
            _ => neutral
        };

        return $"{label} ({numericText})";
    }

    private void ResetShuffleSettings()
    {
        if (_appSettings.Playback.ShuffleSettings.IsDefault)
        {
            return;
        }

        _appSettings = _appSettings.WithPlayback(p => p.WithShuffleSettings(ShuffleSettings.Default));
        OnPropertyChanged(nameof(SelectedShuffleMode));
        OnPropertyChanged(nameof(ShuffleModeDescription));
        OnPropertyChanged(nameof(ShuffleArtistAffinity));
        OnPropertyChanged(nameof(ShuffleArtistAffinityDisplayText));
        OnPropertyChanged(nameof(ShuffleAlbumAffinity));
        OnPropertyChanged(nameof(ShuffleAlbumAffinityDisplayText));
        OnPropertyChanged(nameof(ShuffleYearAffinity));
        OnPropertyChanged(nameof(ShuffleYearAffinityDisplayText));
        OnPropertyChanged(nameof(ShufflePlayCountBalance));
        OnPropertyChanged(nameof(ShufflePlayCountBalanceDisplayText));
        OnPropertyChanged(nameof(CanResetShuffleSettings));
        CommandManager.InvalidateRequerySuggested();
        ApplyAndPersistShuffleSettings(debounce: false);
    }

    private void ApplyAndPersistShuffleSettings(bool debounce)
    {
        if (debounce && CanUseUiDebounceTimer())
        {
            _hasPendingShuffleSettingsSave = true;
            EnsureShuffleSettingsSaveTimer();
            _shuffleSettingsSaveTimer!.Stop();
            _shuffleSettingsSaveTimer.Start();
            return;
        }

        _shuffleSettingsSaveTimer?.Stop();
        PersistAndApplyShuffleSettingsCore();
    }

    private void EnsureShuffleSettingsSaveTimer()
    {
        if (_shuffleSettingsSaveTimer != null)
        {
            return;
        }

        _shuffleSettingsSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _shuffleSettingsSaveTimer.Tick += (_, _) =>
        {
            _shuffleSettingsSaveTimer?.Stop();
            if (_hasPendingShuffleSettingsSave)
            {
                PersistAndApplyShuffleSettingsCore();
            }
        };
    }

    private void PersistAndApplyShuffleSettingsCore()
    {
        _hasPendingShuffleSettingsSave = false;
        ShuffleSettings snapshot = _appSettings.Playback.ShuffleSettings;
        SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithShuffleSettings(snapshot)));
        _audioService?.ApplyShuffleSettings(snapshot);
    }

    private static Dictionary<string, TabBackgroundConfig> CloneTabBackgroundDictionary(
        IReadOnlyDictionary<string, TabBackgroundConfig> source)
    {
        var clone = new Dictionary<string, TabBackgroundConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in source)
        {
            if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value != null)
            {
                clone[kvp.Key] = kvp.Value.Clone();
            }
        }

        return clone;
    }

    private string? ShowDefaultImageFilePicker(string? initialDirectory)
    {
        var dialog = new OpenFileDialog
        {
            Title = "背景画像ファイルを選択してください",
            Filter = "画像ファイル (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|すべてのファイル (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && _fileSystemService.DirectoryExists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
