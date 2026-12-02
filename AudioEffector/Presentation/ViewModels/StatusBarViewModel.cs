using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// メインウィンドウ最下端の IDE 風ステータスバー（フッター）に表示する状態と操作を管理する ViewModel
/// 高頻度イベント（再生位置更新等）には購読せず、低頻度の状態変化のみを限定更新して軽量描画を維持します
/// </summary>
public sealed class StatusBarViewModel : ViewModelBase, IDisposable
{
    private readonly MainViewModel _mainViewModel;
    private readonly LibraryViewModel? _library;
    private readonly EqualizerViewModel? _equalizer;
    private readonly NotifyingCommand _navigateToDeviceSyncCommand;
    private Track? _subscribedTrack;
    private bool _disposed;

    private bool _isVisible;
    private string _playbackStatusText = "Stopped";
    private bool _isPlaybackPlaying;
    private bool _isPlaybackPaused;
    private string _playbackStatusToolTip = "再生ステータス: Stopped";
    private int _totalTracksCount;
    private int _totalAlbumsCount;
    private string _librarySummaryText = "0 曲 · 0 アルバム";
    private bool _isEqualizerEnabled;
    private string _equalizerStatusText = "EQ: OFF";
    private string _equalizerStatusToolTip = "イコライザー: OFF（クリックで有効化）";
    private string _audioFormatText = string.Empty;
    private string _audioQualityBadgeText = string.Empty;
    private string _audioFormatToolTip = string.Empty;
    private bool _isDeviceConnected;
    private string _connectedDeviceText = "機器接続中";
    private string _connectedDeviceToolTip = "クリックして機器転送画面へ移動";
    private bool _isMcpServerRunning;
    private string _mcpStatusText = "MCP: OFF";
    private string _mcpStatusToolTip = "MCP サーバー: 停止中（クリックして詳細を表示）";

    /// <summary>
    /// <see cref="StatusBarViewModel"/> の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="mainViewModel">親となるメイン ViewModel</param>
    public StatusBarViewModel(MainViewModel mainViewModel)
    {
        _mainViewModel = mainViewModel ?? throw new ArgumentNullException(nameof(mainViewModel));
        _library = mainViewModel.Library;
        _equalizer = mainViewModel.Equalizer;

        ToggleEqualizerCommand = new RelayCommand(
            _ => ExecuteToggleEqualizer(),
            _ => _equalizer != null);
        NavigateToEqualizerCommand = new RelayCommand(_ => _mainViewModel.CurrentViewType = ViewType.Equalizer);
        NavigateToLibraryCommand = new RelayCommand(_ => _mainViewModel.CurrentViewType = ViewType.AllSongs);
        _navigateToDeviceSyncCommand = new NotifyingCommand(
            ExecuteNavigateToDeviceSync,
            () => _mainViewModel.IsDeviceConnected);
        NavigateToDeviceSyncCommand = _navigateToDeviceSyncCommand;
        ShowMcpServerStatusCommand = new RelayCommand(_ => ExecuteShowMcpServerStatus());

        _mainViewModel.PropertyChanged += OnMainViewModelPropertyChanged;

        if (_library != null)
        {
            _library.Tracks.CollectionChanged += OnLibraryCollectionChanged;
            _library.Albums.CollectionChanged += OnLibraryCollectionChanged;
        }

        if (_equalizer != null)
        {
            _equalizer.PropertyChanged += OnEqualizerPropertyChanged;
        }

        RefreshAll();
    }

    /// <summary>
    /// ステータスバーを表示するかどうかを取得します
    /// </summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>
    /// 再生ステータス表示文字列（Playing / Paused / Stopped）を取得します
    /// </summary>
    public string PlaybackStatusText
    {
        get => _playbackStatusText;
        private set => SetProperty(ref _playbackStatusText, value);
    }

    /// <summary>
    /// 現在再生中かどうかを取得します
    /// </summary>
    public bool IsPlaybackPlaying
    {
        get => _isPlaybackPlaying;
        private set => SetProperty(ref _isPlaybackPlaying, value);
    }

    /// <summary>
    /// 現在一時停止中かどうかを取得します
    /// </summary>
    public bool IsPlaybackPaused
    {
        get => _isPlaybackPaused;
        private set => SetProperty(ref _isPlaybackPaused, value);
    }

    /// <summary>
    /// 再生ステータスのツールチップテキストを取得します
    /// </summary>
    public string PlaybackStatusToolTip
    {
        get => _playbackStatusToolTip;
        private set => SetProperty(ref _playbackStatusToolTip, value);
    }

    /// <summary>
    /// ライブラリの総曲数を取得します
    /// </summary>
    public int TotalTracksCount
    {
        get => _totalTracksCount;
        private set => SetProperty(ref _totalTracksCount, value);
    }

    /// <summary>
    /// ライブラリの総アルバム数を取得します
    /// </summary>
    public int TotalAlbumsCount
    {
        get => _totalAlbumsCount;
        private set => SetProperty(ref _totalAlbumsCount, value);
    }

    /// <summary>
    /// ライブラリ規模サマリの表示テキストを取得します
    /// </summary>
    public string LibrarySummaryText
    {
        get => _librarySummaryText;
        private set => SetProperty(ref _librarySummaryText, value);
    }

    /// <summary>
    /// イコライザーが有効かどうかを取得します
    /// </summary>
    public bool IsEqualizerEnabled
    {
        get => _isEqualizerEnabled;
        private set => SetProperty(ref _isEqualizerEnabled, value);
    }

    /// <summary>
    /// イコライザー状態および適用プリセット名の表示テキストを取得します
    /// </summary>
    public string EqualizerStatusText
    {
        get => _equalizerStatusText;
        private set => SetProperty(ref _equalizerStatusText, value);
    }

    /// <summary>
    /// イコライザー項目のツールチップテキストを取得します
    /// </summary>
    public string EqualizerStatusToolTip
    {
        get => _equalizerStatusToolTip;
        private set => SetProperty(ref _equalizerStatusToolTip, value);
    }

    /// <summary>
    /// 再生中音源のフォーマット／サンプリングレート表示テキストを取得します
    /// </summary>
    public string AudioFormatText
    {
        get => _audioFormatText;
        private set
        {
            if (SetProperty(ref _audioFormatText, value))
            {
                OnPropertyChanged(nameof(HasAudioFormat));
            }
        }
    }

    /// <summary>
    /// 音源フォーマット情報が表示可能かどうかを取得します
    /// </summary>
    public bool HasAudioFormat => !string.IsNullOrEmpty(_audioFormatText);

    /// <summary>
    /// 音質バッジテキスト（Hi-Res / Lossless / 空文字）を取得します
    /// </summary>
    public string AudioQualityBadgeText
    {
        get => _audioQualityBadgeText;
        private set
        {
            if (SetProperty(ref _audioQualityBadgeText, value))
            {
                OnPropertyChanged(nameof(HasAudioQualityBadge));
            }
        }
    }

    /// <summary>
    /// 音質バッジを表示するかどうかを取得します
    /// </summary>
    public bool HasAudioQualityBadge => !string.IsNullOrEmpty(_audioQualityBadgeText);

    /// <summary>
    /// 音源フォーマット項目のツールチップテキストを取得します
    /// </summary>
    public string AudioFormatToolTip
    {
        get => _audioFormatToolTip;
        private set => SetProperty(ref _audioFormatToolTip, value);
    }

    /// <summary>
    /// 外部オーディオ機器が接続されているかどうかを取得します
    /// </summary>
    public bool IsDeviceConnected
    {
        get => _isDeviceConnected;
        private set => SetProperty(ref _isDeviceConnected, value);
    }

    /// <summary>
    /// 接続中デバイスの表示テキストを取得します
    /// </summary>
    public string ConnectedDeviceText
    {
        get => _connectedDeviceText;
        private set => SetProperty(ref _connectedDeviceText, value);
    }

    /// <summary>
    /// 接続中デバイス項目のツールチップテキストを取得します
    /// </summary>
    public string ConnectedDeviceToolTip
    {
        get => _connectedDeviceToolTip;
        private set => SetProperty(ref _connectedDeviceToolTip, value);
    }

    /// <summary>
    /// MCP サーバー連携（Named Pipe IPC）が稼働中かどうかを取得します
    /// </summary>
    public bool IsMcpServerRunning
    {
        get => _isMcpServerRunning;
        private set => SetProperty(ref _isMcpServerRunning, value);
    }

    /// <summary>
    /// MCP サーバー稼働状態の表示テキストを取得します
    /// </summary>
    public string McpStatusText
    {
        get => _mcpStatusText;
        private set => SetProperty(ref _mcpStatusText, value);
    }

    /// <summary>
    /// MCP サーバー稼働状態項目のツールチップテキストを取得します
    /// </summary>
    public string McpStatusToolTip
    {
        get => _mcpStatusToolTip;
        private set => SetProperty(ref _mcpStatusToolTip, value);
    }

    /// <summary>
    /// EQ の有効／バイパスを切り替えるコマンドを取得します
    /// </summary>
    public ICommand ToggleEqualizerCommand { get; }

    /// <summary>
    /// イコライザー画面へ遷移するコマンドを取得します
    /// </summary>
    public ICommand NavigateToEqualizerCommand { get; }

    /// <summary>
    /// 全曲一覧（ライブラリ）画面へ遷移するコマンドを取得します
    /// </summary>
    public ICommand NavigateToLibraryCommand { get; }

    /// <summary>
    /// 機器転送画面へ遷移するコマンドを取得します
    /// </summary>
    public ICommand NavigateToDeviceSyncCommand { get; }

    /// <summary>
    /// MCP サーバー稼働状態の詳細ダイアログを表示するコマンドを取得します
    /// </summary>
    public ICommand ShowMcpServerStatusCommand { get; }

    /// <summary>
    /// ステータスバーの全表示項目を現在の状態へ同期します
    /// </summary>
    public void RefreshAll()
    {
        if (_disposed)
        {
            return;
        }

        IsVisible = _mainViewModel.IsStatusBarVisible;
        AttachCurrentTrack(_mainViewModel.CurrentTrack);
        UpdatePlaybackStatus();
        UpdateLibrarySummary();
        UpdateEqualizerStatus();
        UpdateAudioFormat();
        UpdateDeviceStatus();
        RefreshMcpStatus();
    }

    /// <summary>
    /// MCP サーバーの稼働状態表示を最新情報へ更新します
    /// </summary>
    public void RefreshMcpStatus()
    {
        if (_disposed)
        {
            return;
        }

        var (isRunning, pipeName) = _mainViewModel.GetMcpServerStatusSnapshot();
        IsMcpServerRunning = isRunning;
        McpStatusText = isRunning ? "MCP: ON" : "MCP: OFF";
        string pipeDisplay = string.IsNullOrWhiteSpace(pipeName) ? "未接続" : pipeName;
        McpStatusToolTip = isRunning
            ? $"MCP サーバー: 稼働中（IPC: {pipeDisplay}）\nクリックで詳細を表示"
            : "MCP サーバー: 停止中\nクリックで詳細を表示";
    }

    /// <summary>
    /// トラックの音源フォーマットおよびサンプリングレート／量子化ビット数のステータスバー表示文字列を生成します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <returns>フォーマット済み文字列（例: "FLAC 96kHz / 24bit", "DSD64", "MP3 44.1kHz / 320kbps"）</returns>
    internal static string FormatAudioFormatSummary(Track? track)
    {
        if (track == null)
        {
            return string.Empty;
        }

        string formatName = ResolveDisplayFormatName(track);
        if (IsDsdTrack(track, formatName))
        {
            string dsdLabel = ResolveDsdRateLabel(track.SampleRate);
            return string.IsNullOrEmpty(dsdLabel) ? formatName : dsdLabel;
        }

        if (track.SampleRate <= 0)
        {
            return formatName;
        }

        string sampleRateText = FormatSampleRateKilohertz(track.SampleRate);
        bool isLossless = AudioQualityClassifier.IsLossless(track.FilePath, null, formatName);

        if (track.BitsPerSample > 0 && (isLossless || track.Bitrate <= 0))
        {
            return $"{formatName} {sampleRateText} / {track.BitsPerSample}bit";
        }

        if (track.Bitrate > 0)
        {
            return $"{formatName} {sampleRateText} / {track.Bitrate}kbps";
        }

        return $"{formatName} {sampleRateText}";
    }

    /// <summary>
    /// トラックの音質バッジ文字列（"Hi-Res" / "Lossless" / 空文字）を <see cref="AudioQualityClassifier"/> で判定します
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <returns>音質バッジ文字列</returns>
    internal static string ResolveQualityBadge(Track? track)
    {
        if (track == null)
        {
            return string.Empty;
        }

        string formatName = ResolveDisplayFormatName(track);
        if (AudioQualityClassifier.IsHiRes(track.SampleRate, track.BitsPerSample, formatName))
        {
            return "Hi-Res";
        }

        if (AudioQualityClassifier.IsLossless(track.FilePath, null, formatName))
        {
            return "Lossless";
        }

        return string.Empty;
    }

    private static string ResolveDisplayFormatName(Track track)
    {
        if (!string.IsNullOrWhiteSpace(track.Format))
        {
            string trimmed = track.Format.Trim();
            if (trimmed.Equals("WMA Lossless", StringComparison.OrdinalIgnoreCase))
            {
                return "WMA Lossless";
            }

            if (trimmed.Equals("AIF", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("AIFF", StringComparison.OrdinalIgnoreCase))
            {
                return "AIFF";
            }

            return trimmed.ToUpperInvariant();
        }

        return AudioQualityClassifier.ResolveFormatName(track.FilePath);
    }

    private static bool IsDsdTrack(Track track, string formatName)
    {
        if (AudioQualityClassifier.IsDsdFormatName(formatName))
        {
            return true;
        }

        return track.SampleRate >= 1_000_000 && track.BitsPerSample == 1;
    }

    private static string ResolveDsdRateLabel(int sampleRateHz)
    {
        return sampleRateHz switch
        {
            >= 36_000_000 => "DSD1024",
            >= 18_000_000 => "DSD512",
            >= 9_000_000 => "DSD256",
            >= 4_500_000 => "DSD128",
            >= 2_000_000 => "DSD64",
            _ => string.Empty
        };
    }

    private static string FormatSampleRateKilohertz(int sampleRateHz)
    {
        if (sampleRateHz % 1000 == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{sampleRateHz / 1000}kHz");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{sampleRateHz / 1000.0:0.#}kHz");
    }

    private void OnMainViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsStatusBarVisible):
                IsVisible = _mainViewModel.IsStatusBarVisible;
                break;
            case nameof(MainViewModel.CurrentTrack):
                AttachCurrentTrack(_mainViewModel.CurrentTrack);
                UpdatePlaybackStatus();
                UpdateAudioFormat();
                break;
            case nameof(MainViewModel.IsPlaying):
                UpdatePlaybackStatus();
                break;
            case nameof(MainViewModel.IsDeviceConnected):
            case nameof(MainViewModel.ConnectedDeviceDisplayText):
                UpdateDeviceStatus();
                break;
        }
    }

    private void OnCurrentTrackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(Track.Format):
            case nameof(Track.SampleRate):
            case nameof(Track.BitsPerSample):
            case nameof(Track.Bitrate):
            case nameof(Track.FilePath):
                UpdateAudioFormat();
                break;
            case nameof(Track.Title):
            case nameof(Track.Artist):
                UpdatePlaybackStatus();
                break;
        }
    }

    private void OnLibraryCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        UpdateLibrarySummary();
    }

    private void OnEqualizerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.PropertyName is nameof(EqualizerViewModel.IsEqualizerEnabled)
            or nameof(EqualizerViewModel.SelectedPreset)
            or nameof(EqualizerViewModel.IsCustom))
        {
            UpdateEqualizerStatus();
        }
    }

    private void AttachCurrentTrack(Track? nextTrack)
    {
        if (ReferenceEquals(_subscribedTrack, nextTrack))
        {
            return;
        }

        if (_subscribedTrack != null)
        {
            _subscribedTrack.PropertyChanged -= OnCurrentTrackPropertyChanged;
        }

        _subscribedTrack = nextTrack;

        if (_subscribedTrack != null)
        {
            _subscribedTrack.PropertyChanged += OnCurrentTrackPropertyChanged;
        }
    }

    private void UpdatePlaybackStatus()
    {
        Track? currentTrack = _mainViewModel.CurrentTrack;
        bool isPlaying = _mainViewModel.IsPlaying;

        if (currentTrack == null)
        {
            PlaybackStatusText = "Stopped";
            IsPlaybackPlaying = false;
            IsPlaybackPaused = false;
            PlaybackStatusToolTip = "再生ステータス: Stopped";
            return;
        }

        string trackLabel = string.IsNullOrWhiteSpace(currentTrack.Artist)
            ? currentTrack.Title
            : $"{currentTrack.Title} - {currentTrack.Artist}";

        if (isPlaying)
        {
            PlaybackStatusText = "Playing";
            IsPlaybackPlaying = true;
            IsPlaybackPaused = false;
            PlaybackStatusToolTip = $"再生中: {trackLabel}";
        }
        else
        {
            PlaybackStatusText = "Paused";
            IsPlaybackPlaying = false;
            IsPlaybackPaused = true;
            PlaybackStatusToolTip = $"一時停止中: {trackLabel}";
        }
    }

    private void UpdateLibrarySummary()
    {
        int trackCount = _library?.Tracks.Count ?? 0;
        int albumCount = _library?.Albums.Count ?? 0;
        TotalTracksCount = trackCount;
        TotalAlbumsCount = albumCount;
        LibrarySummaryText = string.Create(CultureInfo.InvariantCulture, $"{trackCount:N0} 曲 · {albumCount:N0} アルバム");
    }

    private void UpdateEqualizerStatus()
    {
        if (_equalizer == null)
        {
            IsEqualizerEnabled = false;
            EqualizerStatusText = "EQ: OFF";
            EqualizerStatusToolTip = "イコライザー: 利用不可";
            return;
        }

        bool enabled = _equalizer.IsEqualizerEnabled;
        string? presetName = _equalizer.SelectedPreset?.Name;
        string displayPreset = _equalizer.IsCustom
            ? "Custom"
            : (!string.IsNullOrWhiteSpace(presetName) ? presetName : "ON");

        IsEqualizerEnabled = enabled;
        EqualizerStatusText = enabled ? $"EQ: {displayPreset}" : "EQ: OFF";

        string tooltipPreset = _equalizer.IsCustom
            ? "Custom"
            : (!string.IsNullOrWhiteSpace(presetName) ? presetName : "未選択");
        EqualizerStatusToolTip = enabled
            ? $"イコライザー: ON（プリセット: {tooltipPreset}）\nクリックでバイパス切替 / 右クリックでイコライザー画面へ移動"
            : $"イコライザー: OFF（プリセット: {tooltipPreset}）\nクリックで有効化 / 右クリックでイコライザー画面へ移動";
    }

    private void UpdateAudioFormat()
    {
        Track? currentTrack = _mainViewModel.CurrentTrack;
        string summary = FormatAudioFormatSummary(currentTrack);
        string badge = ResolveQualityBadge(currentTrack);

        AudioFormatText = summary;
        AudioQualityBadgeText = badge;

        if (currentTrack == null || string.IsNullOrEmpty(summary))
        {
            AudioFormatToolTip = string.Empty;
        }
        else
        {
            string qualitySuffix = string.IsNullOrEmpty(badge) ? string.Empty : $" [{badge}]";
            AudioFormatToolTip = $"再生中音源: {currentTrack.QualityInfo}{qualitySuffix}";
        }
    }

    private void UpdateDeviceStatus()
    {
        bool connected = _mainViewModel.IsDeviceConnected;
        bool wasConnected = _isDeviceConnected;
        IsDeviceConnected = connected;

        if (wasConnected != connected)
        {
            _navigateToDeviceSyncCommand.RaiseCanExecuteChanged();
        }

        if (!connected)
        {
            ConnectedDeviceText = string.Empty;
            ConnectedDeviceToolTip = string.Empty;
            return;
        }

        string display = _mainViewModel.ConnectedDeviceDisplayText;
        ConnectedDeviceText = string.IsNullOrWhiteSpace(display) ? "機器接続中" : display;
        ConnectedDeviceToolTip = $"接続中デバイス: {ConnectedDeviceText}\nクリックで機器転送画面へ移動";
    }

    private void ExecuteToggleEqualizer()
    {
        if (_equalizer?.ToggleBypassCommand.CanExecute(null) == true)
        {
            _equalizer.ToggleBypassCommand.Execute(null);
        }
    }

    private void ExecuteNavigateToDeviceSync()
    {
        if (_mainViewModel.IsDeviceConnected
            && _mainViewModel.SwitchToDeviceSyncCommand.CanExecute(null))
        {
            _mainViewModel.SwitchToDeviceSyncCommand.Execute(null);
        }
    }

    private void ExecuteShowMcpServerStatus()
    {
        RefreshMcpStatus();
        if (_mainViewModel.ShowMcpServerStatusCommand.CanExecute(null))
        {
            _mainViewModel.ShowMcpServerStatusCommand.Execute(null);
        }
    }

    /// <summary>
    /// 購読中のすべてのイベントハンドラを解除しリソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _mainViewModel.PropertyChanged -= OnMainViewModelPropertyChanged;
        AttachCurrentTrack(null);

        if (_library != null)
        {
            _library.Tracks.CollectionChanged -= OnLibraryCollectionChanged;
            _library.Albums.CollectionChanged -= OnLibraryCollectionChanged;
        }

        if (_equalizer != null)
        {
            _equalizer.PropertyChanged -= OnEqualizerPropertyChanged;
        }
    }

    /// <summary>
    /// 実行可否変更を明示的に通知できる軽量 <see cref="ICommand"/> 実装（WPF の CommandManager 非依存）
    /// </summary>
    private sealed class NotifyingCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public NotifyingCommand(Action execute, Func<bool> canExecute)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute();

        public void Execute(object? parameter)
        {
            if (CanExecute(parameter))
            {
                _execute();
            }
        }

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
