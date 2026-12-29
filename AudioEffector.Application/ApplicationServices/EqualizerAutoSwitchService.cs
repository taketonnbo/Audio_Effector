using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 出力デバイス・楽曲のスマートタグ・ジャンルに応じ、シンプル優先順位ルール（スマートタグ ＞ ジャンル ＞ 出力デバイス）に従って
/// イコライザープリセットを自動切替するアプリケーションサービス
/// </summary>
public sealed class EqualizerAutoSwitchService : IDisposable
{
    private readonly EqualizerApplicationService _equalizerService;
    private readonly ISettingsService _settingsService;
    private readonly ITagRepository _tagRepository;
    private readonly IAudioOutputDeviceMonitor? _deviceMonitor;
    private readonly IAudioService? _audioService;
    private readonly IEventBus _eventBus;
    private readonly SemaphoreSlim _evaluateSemaphore = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();

    private Track? _lastTrack;
    private AudioOutputDeviceInfo? _lastDevice;
    private EqualizerAutoSwitchStatus _currentStatus = EqualizerAutoSwitchStatus.Initial;
    private volatile bool _disposed;

    /// <summary>
    /// 自動切替の評価状態または適用結果が更新された際に発生するイベント
    /// </summary>
    public event EventHandler<EqualizerAutoSwitchStatus>? StatusChanged;

    /// <summary>
    /// 最新の自動切替ステータス
    /// </summary>
    public EqualizerAutoSwitchStatus CurrentStatus => _currentStatus;

    /// <summary>
    /// <see cref="EqualizerAutoSwitchService"/> の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="equalizerService">イコライザーアプリケーションサービス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="tagRepository">カスタムタグリポジトリ</param>
    /// <param name="deviceMonitor">音声出力デバイスモニター（任意）</param>
    /// <param name="audioService">オーディオ再生サービス（任意）</param>
    /// <param name="eventBus">イベントバス（省略時は <paramref name="equalizerService"/> のイベントバスを使用）</param>
    public EqualizerAutoSwitchService(
        EqualizerApplicationService equalizerService,
        ISettingsService settingsService,
        ITagRepository tagRepository,
        IAudioOutputDeviceMonitor? deviceMonitor = null,
        IAudioService? audioService = null,
        IEventBus? eventBus = null)
    {
        _equalizerService = equalizerService ?? throw new ArgumentNullException(nameof(equalizerService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _tagRepository = tagRepository ?? throw new ArgumentNullException(nameof(tagRepository));
        _deviceMonitor = deviceMonitor;
        _audioService = audioService;
        _eventBus = eventBus ?? _equalizerService.EventBus;

        _lastTrack = _audioService?.CurrentTrack;
        _lastDevice = _deviceMonitor?.GetDefaultOutputDevice();

        if (_audioService != null)
        {
            _audioService.TrackChanged += OnTrackChanged;
            _audioService.OutputDeviceChanged += OnOutputDeviceChanged;
        }

        if (_deviceMonitor != null)
        {
            _deviceMonitor.DefaultOutputDeviceChanged += OnDefaultOutputDeviceChanged;
        }

        _eventBus.Subscribe<EqualizerPresetsCatalogChangedEvent>(OnPresetsCatalogChangedAsync);
    }

    /// <summary>
    /// 検出済みのアクティブ出力デバイス一覧を取得します
    /// </summary>
    /// <returns>アクティブ出力デバイス一覧</returns>
    internal IReadOnlyList<AudioOutputDeviceInfo> GetActiveOutputDevices()
    {
        if (_disposed || _deviceMonitor == null)
        {
            return [];
        }

        return _deviceMonitor.GetActiveOutputDevices();
    }

    /// <summary>
    /// 現在の出力デバイスおよび再生中トラックに対して優先順位ルールを評価し、自動切替有効時のみ一致プリセットを適用します
    /// </summary>
    /// <param name="trackOverride">評価対象トラック（省略時は現在の再生中トラックを使用）</param>
    /// <param name="deviceOverride">評価対象出力デバイス（省略時は現在の既定出力デバイスを取得）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>評価・適用後のステータス</returns>
    public async Task<EqualizerAutoSwitchStatus> EvaluateAndApplyAsync(
        Track? trackOverride = null,
        AudioOutputDeviceInfo? deviceOverride = null,
        CancellationToken cancellationToken = default)
    {
        return await EvaluateAndApplyCoreAsync(
            hasTrackOverride: trackOverride != null,
            trackOverride: trackOverride,
            hasDeviceOverride: deviceOverride != null,
            deviceOverride: deviceOverride,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task<EqualizerAutoSwitchStatus> EvaluateAndApplyCoreAsync(
        bool hasTrackOverride,
        Track? trackOverride,
        bool hasDeviceOverride,
        AudioOutputDeviceInfo? deviceOverride,
        AudioOutputDeviceInfo? defaultDeviceHint = null,
        EqualizerPresetsCatalogChangedEvent? catalogChangeEvent = null,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return _currentStatus;
        }

        CancellationTokenSource? linkedCts = null;
        bool lockAcquired = false;
        try
        {
            CancellationToken linkedToken;
            if (cancellationToken.CanBeCanceled)
            {
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, cancellationToken);
                linkedToken = linkedCts.Token;
            }
            else
            {
                linkedToken = _disposeCts.Token;
            }

            await _evaluateSemaphore.WaitAsync(linkedToken).ConfigureAwait(false);
            lockAcquired = true;

            if (_disposed)
            {
                return _currentStatus;
            }

            Track? track = hasTrackOverride ? trackOverride : (_audioService?.CurrentTrack ?? _lastTrack);
            AppSettings settings = await _settingsService.LoadSettingsAsync(linkedToken).ConfigureAwait(false);
            if (catalogChangeEvent != null
                && !IsRelevantCatalogChange(catalogChangeEvent, settings.Equalizer, _currentStatus.AppliedPresetName))
            {
                return _currentStatus;
            }

            AudioOutputDeviceInfo? device = hasDeviceOverride
                ? deviceOverride
                : ResolveEffectiveOutputDevice(settings.Playback.OutputDeviceId, defaultDeviceHint);
            _lastTrack = track;
            _lastDevice = device;

            string deviceName = !string.IsNullOrWhiteSpace(device?.FriendlyName) ? device.FriendlyName : "未検出";
            string trackGenre = !string.IsNullOrWhiteSpace(track?.Genre) ? track.Genre.Trim() : string.Empty;
            List<string> trackTags = await GetTrackTagsSafeAsync(track, linkedToken).ConfigureAwait(false);
            string tagsSummary = trackTags.Count > 0 ? string.Join(", ", trackTags.Select(t => $"#{t}")) : string.Empty;

            EqualizerSettings eqSettings = settings.Equalizer;
            if (!eqSettings.EnableAutoSwitch)
            {
                var offStatus = new EqualizerAutoSwitchStatus(
                    IsEnabled: false,
                    CurrentDeviceName: deviceName,
                    CurrentTrackGenre: trackGenre,
                    CurrentTrackTagsSummary: tagsSummary,
                    AppliedPresetName: null,
                    Reason: EqualizerAutoSwitchReason.None,
                    ReasonLabel: "自動切替 OFF");
                UpdateAndNotifyStatus(offStatus);
                return offStatus;
            }

            IReadOnlyList<EqualizerPreset> availablePresets = await _equalizerService.GetPresetsAsync(linkedToken).ConfigureAwait(false);
            var presetLookup = new Dictionary<string, EqualizerPreset>(StringComparer.OrdinalIgnoreCase);
            foreach (var preset in availablePresets)
            {
                presetLookup.TryAdd(preset.Name, preset);
            }

            EqualizerPreset? matchedPreset = null;
            EqualizerAutoSwitchReason reason = EqualizerAutoSwitchReason.None;
            string reasonLabel = "一致ルールなし（手動維持）";

            // 優先順位 1: 再生中トラックのスマートタグ
            if (trackTags.Count > 0 && eqSettings.TagPresetMappings.Count > 0)
            {
                foreach (string tag in trackTags)
                {
                    if (eqSettings.TagPresetMappings.TryGetValue(tag, out string? mappedPresetName) &&
                        !string.IsNullOrWhiteSpace(mappedPresetName) &&
                        presetLookup.TryGetValue(mappedPresetName, out EqualizerPreset? foundPreset))
                    {
                        matchedPreset = foundPreset;
                        reason = EqualizerAutoSwitchReason.SmartTag;
                        reasonLabel = $"タグ優先 (#{tag})";
                        break;
                    }
                }
            }

            // 優先順位 2: 再生中トラックのジャンル
            if (matchedPreset == null &&
                !string.IsNullOrWhiteSpace(trackGenre) &&
                eqSettings.GenrePresetMappings.TryGetValue(trackGenre, out string? genrePresetName) &&
                !string.IsNullOrWhiteSpace(genrePresetName) &&
                presetLookup.TryGetValue(genrePresetName, out EqualizerPreset? genrePreset))
            {
                matchedPreset = genrePreset;
                reason = EqualizerAutoSwitchReason.Genre;
                reasonLabel = $"ジャンル一致 ({trackGenre})";
            }

            // 優先順位 3: 現在の音声出力デバイス（フレンドリ名またはデバイス ID）
            if (matchedPreset == null && device != null && eqSettings.DevicePresetMappings.Count > 0)
            {
                string? devicePresetName = null;
                if (!string.IsNullOrWhiteSpace(device.FriendlyName) &&
                    eqSettings.DevicePresetMappings.TryGetValue(device.FriendlyName, out string? byName))
                {
                    devicePresetName = byName;
                }
                else if (!string.IsNullOrWhiteSpace(device.DeviceId) &&
                    eqSettings.DevicePresetMappings.TryGetValue(device.DeviceId, out string? byId))
                {
                    devicePresetName = byId;
                }

                if (!string.IsNullOrWhiteSpace(devicePresetName) &&
                    presetLookup.TryGetValue(devicePresetName, out EqualizerPreset? devicePreset))
                {
                    matchedPreset = devicePreset;
                    reason = EqualizerAutoSwitchReason.OutputDevice;
                    reasonLabel = "出力機器既定";
                }
            }

            if (matchedPreset != null)
            {
                await _equalizerService.ApplyPresetAsync(matchedPreset, linkedToken).ConfigureAwait(false);
            }

            var status = new EqualizerAutoSwitchStatus(
                IsEnabled: true,
                CurrentDeviceName: deviceName,
                CurrentTrackGenre: trackGenre,
                CurrentTrackTagsSummary: tagsSummary,
                AppliedPresetName: matchedPreset?.Name,
                Reason: reason,
                ReasonLabel: reasonLabel);
            UpdateAndNotifyStatus(status);
            return status;
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return _currentStatus;
        }
        catch (ObjectDisposedException) when (_disposed)
        {
            return _currentStatus;
        }
        finally
        {
            linkedCts?.Dispose();
            if (lockAcquired)
            {
                try
                {
                    _evaluateSemaphore.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Dispose 競合時は安全に無視する
                }
            }
        }
    }

    private async Task<List<string>> GetTrackTagsSafeAsync(Track? track, CancellationToken cancellationToken)
    {
        if (track == null || track.Id.Value == Guid.Empty)
        {
            return [];
        }

        try
        {
            IReadOnlyList<TagName> tags = await _tagRepository
                .GetTagsByTrackIdAsync(track.Id, cancellationToken)
                .ConfigureAwait(false);
            if (tags != null && tags.Count > 0)
            {
                track.ReplaceTags(tags);
                return tags.Select(t => t.Value).ToList();
            }

            track.ReplaceTags(Array.Empty<TagName>());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // タグ読込失敗時も他ルール評価を安全に継続する
        }

        return [];
    }

    private void UpdateAndNotifyStatus(EqualizerAutoSwitchStatus status)
    {
        _currentStatus = status;
        if (!_disposed)
        {
            StatusChanged?.Invoke(this, status);
        }
    }

    private void OnTrackChanged(Track? track)
    {
        if (_disposed)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await EvaluateAndApplyCoreAsync(
                    hasTrackOverride: true,
                    trackOverride: track,
                    hasDeviceOverride: false,
                    deviceOverride: null).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // バックグラウンドイベント処理での未処理例外を防止
            }
        });
    }

    private AudioOutputDeviceInfo? ResolveEffectiveOutputDevice(
        string? configuredOutputDeviceId,
        AudioOutputDeviceInfo? defaultDeviceHint)
    {
        if (!string.IsNullOrWhiteSpace(configuredOutputDeviceId) && _deviceMonitor != null)
        {
            IReadOnlyList<AudioOutputDeviceInfo> activeDevices = _deviceMonitor.GetActiveOutputDevices();
            foreach (AudioOutputDeviceInfo activeDevice in activeDevices)
            {
                if (string.Equals(activeDevice.DeviceId, configuredOutputDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    return activeDevice;
                }
            }
        }

        return defaultDeviceHint ?? _deviceMonitor?.GetDefaultOutputDevice() ?? _lastDevice;
    }

    private void OnDefaultOutputDeviceChanged(object? sender, AudioOutputDeviceInfo? device)
    {
        if (_disposed)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await EvaluateAndApplyCoreAsync(
                    hasTrackOverride: false,
                    trackOverride: null,
                    hasDeviceOverride: false,
                    deviceOverride: null,
                    defaultDeviceHint: device).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // バックグラウンドイベント処理での未処理例外を防止
            }
        });
    }

    private void OnOutputDeviceChanged(string? outputDeviceId)
    {
        if (_disposed)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await EvaluateAndApplyCoreAsync(
                    hasTrackOverride: false,
                    trackOverride: null,
                    hasDeviceOverride: false,
                    deviceOverride: null).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // バックグラウンドイベント処理での未処理例外を防止
            }
        });
    }

    private async Task OnPresetsCatalogChangedAsync(
        EqualizerPresetsCatalogChangedEvent domainEvent,
        CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await EvaluateAndApplyCoreAsync(
                hasTrackOverride: false,
                trackOverride: null,
                hasDeviceOverride: false,
                deviceOverride: null,
                catalogChangeEvent: domainEvent,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // カタログ変更通知からの再評価失敗で呼び出し元の保存・削除・画面操作を中断させない
        }
    }

    private static bool IsRelevantCatalogChange(
        EqualizerPresetsCatalogChangedEvent changeEvent,
        EqualizerSettings eqSettings,
        string? currentAppliedPresetName)
    {
        if (changeEvent.ChangeKind == EqualizerPresetCatalogChangeKind.Synced)
        {
            return true;
        }

        string? targetName = string.IsNullOrWhiteSpace(changeEvent.PresetName) ? null : changeEvent.PresetName.Trim();
        string? previousName = string.IsNullOrWhiteSpace(changeEvent.PreviousPresetName) ? null : changeEvent.PreviousPresetName.Trim();
        if (targetName == null && previousName == null)
        {
            return true;
        }

        return MatchesPresetName(currentAppliedPresetName, targetName, previousName)
            || eqSettings.TagPresetMappings.Values.Any(v => MatchesPresetName(v, targetName, previousName))
            || eqSettings.GenrePresetMappings.Values.Any(v => MatchesPresetName(v, targetName, previousName))
            || eqSettings.DevicePresetMappings.Values.Any(v => MatchesPresetName(v, targetName, previousName));
    }

    private static bool MatchesPresetName(string? candidate, string? targetName, string? previousName)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        string trimmed = candidate.Trim();
        return (targetName != null && string.Equals(trimmed, targetName, StringComparison.OrdinalIgnoreCase))
            || (previousName != null && string.Equals(trimmed, previousName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// イベント購読とキャンセルリソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _eventBus.Unsubscribe<EqualizerPresetsCatalogChangedEvent>(OnPresetsCatalogChangedAsync);
        if (_audioService != null)
        {
            _audioService.TrackChanged -= OnTrackChanged;
            _audioService.OutputDeviceChanged -= OnOutputDeviceChanged;
        }

        if (_deviceMonitor != null)
        {
            _deviceMonitor.DefaultOutputDeviceChanged -= OnDefaultOutputDeviceChanged;
        }

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _disposeCts.Dispose();
    }
}

/// <summary>
/// イコライザー自動切替で採用された優先順位ルールの種別
/// </summary>
public enum EqualizerAutoSwitchReason
{
    /// <summary>自動切替なし（OFF または一致ルールなし）</summary>
    None,

    /// <summary>再生中トラックのスマートタグ一致</summary>
    SmartTag,

    /// <summary>再生中トラックのジャンル一致</summary>
    Genre,

    /// <summary>現在の音声出力デバイス一致</summary>
    OutputDevice
}

/// <summary>
/// イコライザー自動切替の現在ステータス情報
/// </summary>
/// <param name="IsEnabled">自動切替が有効かどうか</param>
/// <param name="CurrentDeviceName">現在の音声出力デバイス名</param>
/// <param name="CurrentTrackGenre">再生中トラックのジャンル</param>
/// <param name="CurrentTrackTagsSummary">再生中トラックのスマートタグ一覧文字列</param>
/// <param name="AppliedPresetName">自動適用されたプリセット名（未適用時は null）</param>
/// <param name="Reason">適用されたルール種別</param>
/// <param name="ReasonLabel">UI 表示用の適用理由テキスト</param>
public sealed record EqualizerAutoSwitchStatus(
    bool IsEnabled,
    string CurrentDeviceName,
    string CurrentTrackGenre,
    string CurrentTrackTagsSummary,
    string? AppliedPresetName,
    EqualizerAutoSwitchReason Reason,
    string ReasonLabel)
{
    /// <summary>
    /// 初期状態のステータス
    /// </summary>
    public static EqualizerAutoSwitchStatus Initial { get; } = new(
        IsEnabled: false,
        CurrentDeviceName: "未検出",
        CurrentTrackGenre: string.Empty,
        CurrentTrackTagsSummary: string.Empty,
        AppliedPresetName: null,
        Reason: EqualizerAutoSwitchReason.None,
        ReasonLabel: "自動切替 OFF");
}
