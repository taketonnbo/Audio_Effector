using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 10バンドイコライザーのプリセット適用、バンドゲイン調整、カスタムプリセット永続化を統括するアプリケーションサービス
/// </summary>
public class EqualizerApplicationService
{
    private const string CUSTOM_PRESETS_SETTINGS_KEY = "Equalizer_CustomPresets";
    private const string PRESETS_FILE_NAME = "presets.json";
    private static readonly EqualizerPresetId FlatPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000001");
    private static readonly EqualizerPresetId RockPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000002");
    private static readonly EqualizerPresetId PopPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000003");
    private static readonly EqualizerPresetId JazzPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000004");
    private static readonly EqualizerPresetId ClassicPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000005");
    private static readonly EqualizerPresetId ClubPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000006");
    private static readonly EqualizerPresetId VocalPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000007");
    private static readonly EqualizerPresetId TrebleBoostPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000008");
    private static readonly EqualizerPresetId BassBoostPresetId = EqualizerPresetId.From("a1000001-0000-4000-8000-000000000009");
    private static readonly HashSet<string> BuiltInPresetNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Flat",
        "Rock",
        "Pop",
        "Jazz",
        "Classic",
        "Club",
        "Vocal",
        "Treble Boost",
        "Bass Boost"
    };

    private static readonly HashSet<EqualizerPresetId> BuiltInPresetIds =
    [
        FlatPresetId,
        RockPresetId,
        PopPresetId,
        JazzPresetId,
        ClassicPresetId,
        ClubPresetId,
        VocalPresetId,
        TrebleBoostPresetId,
        BassBoostPresetId
    ];

    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private readonly IAudioEngine _audioEngine;
    private readonly IAudioService? _legacyAudioService;
    private readonly ISettingsRepository _settingsRepository;
    private readonly IEventBus _eventBus;
    private readonly IDataDirectoryProvider? _dataDirectoryProvider;
    private readonly IJsonFileLockHelper? _fileLockHelper;
    private readonly ISettingsService? _settingsService;
    private readonly object _lock = new();

    private EqualizerPreset _currentPreset;
    private bool _isEnabled = true;
    private float _preampDb;
    private bool _isLimiterEnabled = true;

    /// <summary>
    /// 本サービスがイベント発行に使用するイベントバス（同一アセンブリ内の連携サービス向け）
    /// </summary>
    internal IEventBus EventBus => _eventBus;

    /// <summary>
    /// 現在適用されているイコライザープリセット
    /// </summary>
    public EqualizerPreset CurrentPreset
    {
        get
        {
            lock (_lock) return _currentPreset;
        }
    }

    /// <summary>
    /// イコライザーが有効かどうか（false の場合はバイパス）
    /// </summary>
    public bool IsEnabled
    {
        get
        {
            lock (_lock) return _isEnabled;
        }
    }

    /// <summary>
    /// 現在のプリアンプゲイン（dB）
    /// </summary>
    public float PreampDb
    {
        get
        {
            lock (_lock) return _preampDb;
        }
    }

    /// <summary>
    /// ソフトリミッターが有効かどうか
    /// </summary>
    public bool IsLimiterEnabled
    {
        get
        {
            lock (_lock) return _isLimiterEnabled;
        }
    }

    /// <summary>
    /// EqualizerApplicationServiceを初期化します
    /// </summary>
    /// <param name="audioEngine">オーディオ再生エンジン</param>
    /// <param name="settingsRepository">設定リポジトリ</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="legacyAudioService">移行期間中の既存再生サービス</param>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（指定時はデータディレクトリ内の presets.json を使用）</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー</param>
    /// <param name="settingsService">アプリケーション設定サービス（カスタムプリセット名称変更時の自動切替ルール・前回使用プリセット名追従用、任意）</param>
    public EqualizerApplicationService(
        IAudioEngine audioEngine,
        ISettingsRepository settingsRepository,
        IEventBus eventBus,
        IAudioService? legacyAudioService = null,
        IDataDirectoryProvider? dataDirectoryProvider = null,
        IJsonFileLockHelper? fileLockHelper = null,
        ISettingsService? settingsService = null)
    {
        _audioEngine = audioEngine ?? throw new ArgumentNullException(nameof(audioEngine));
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _legacyAudioService = legacyAudioService;
        _dataDirectoryProvider = dataDirectoryProvider;
        _fileLockHelper = fileLockHelper;
        _settingsService = settingsService;
        _currentPreset = EqualizerPreset.CreateFlat("Flat", FlatPresetId);
    }

    /// <summary>
    /// 指定されたイコライザープリセットを適用します
    /// </summary>
    /// <param name="preset">適用対象のプリセット</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task ApplyPresetAsync(EqualizerPreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);

        float? presetPreampDb = preset.PreampDb.HasValue
            ? EqualizerSettings.NormalizePreampDb(preset.PreampDb.Value)
            : null;

        lock (_lock)
        {
            _currentPreset = preset;
            if (presetPreampDb.HasValue)
            {
                _preampDb = presetPreampDb.Value;
            }
        }

        var gains = preset.Bands.Select(b => b.Gain.Value).ToArray();
        await _audioEngine.SetEqualizerAllGainsAsync(gains, cancellationToken);
        if (_legacyAudioService != null)
        {
            for (int i = 0; i < gains.Length; i++)
            {
                _legacyAudioService.SetGain(i, gains[i]);
            }
        }

        if (presetPreampDb.HasValue)
        {
            await _audioEngine.SetEqualizerPreampAsync(presetPreampDb.Value, cancellationToken);
            _legacyAudioService?.SetEqualizerPreamp(presetPreampDb.Value);
        }

        await _eventBus.PublishAsync(new EqualizerPresetChangedEvent(preset), cancellationToken);
    }

    /// <summary>
    /// 特定周波数バンドのゲインを更新します
    /// </summary>
    /// <param name="bandIndex">バンドインデックス（0〜9）</param>
    /// <param name="gain">設定するゲイン値</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task UpdateBandGainAsync(int bandIndex, Gain gain, CancellationToken cancellationToken = default)
    {
        EqualizerPreset updatedPreset;
        lock (_lock)
        {
            // 適用元の保存済み・組み込みプリセットインスタンスのバンドゲインを破壊しないよう、更新時は複製する
            var updatedBands = _currentPreset.Bands.ToArray();
            if (bandIndex < 0 || bandIndex >= updatedBands.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(bandIndex), $"バンドインデックスは 0 から {updatedBands.Length - 1} の範囲である必要があります");
            }

            updatedBands[bandIndex] = updatedBands[bandIndex].WithGain(gain);
            updatedPreset = new EqualizerPreset(
                _currentPreset.Id,
                _currentPreset.Name,
                updatedBands,
                _currentPreset.IsCustom,
                _currentPreset.PreampDb);
            _currentPreset = updatedPreset;
        }

        await _audioEngine.SetEqualizerBandGainAsync(bandIndex, gain.Value, cancellationToken);
        _legacyAudioService?.SetGain(bandIndex, gain.Value);
        await _eventBus.PublishAsync(new EqualizerPresetChangedEvent(updatedPreset), cancellationToken);
    }

    /// <summary>
    /// イコライザーの有効／バイパス状態を切り替えます
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/>、バイパスする場合は <see langword="false"/></param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        float preampDb;
        bool isLimiterEnabled;
        lock (_lock)
        {
            _isEnabled = enabled;
            preampDb = _preampDb;
            isLimiterEnabled = _isLimiterEnabled;
        }

        await _audioEngine.SetEqualizerEnabledAsync(enabled, cancellationToken).ConfigureAwait(false);
        _legacyAudioService?.SetEqualizerEnabled(enabled);
        await _eventBus.PublishAsync(
            new EqualizerParametersChangedEvent(enabled, preampDb, isLimiterEnabled),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// イコライザーのプリアンプゲイン（-12.0dB〜+12.0dB）を更新します
    /// </summary>
    /// <param name="preampDb">プリアンプゲイン（dB）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>正規化・適用されたプリアンプゲイン（dB）</returns>
    public async Task<float> SetPreampAsync(float preampDb, CancellationToken cancellationToken = default)
    {
        float normalized = EqualizerSettings.NormalizePreampDb(preampDb);
        bool isEnabled;
        bool isLimiterEnabled;
        lock (_lock)
        {
            _preampDb = normalized;
            isEnabled = _isEnabled;
            isLimiterEnabled = _isLimiterEnabled;
        }

        await _audioEngine.SetEqualizerPreampAsync(normalized, cancellationToken).ConfigureAwait(false);
        _legacyAudioService?.SetEqualizerPreamp(normalized);
        await _eventBus.PublishAsync(
            new EqualizerParametersChangedEvent(isEnabled, normalized, isLimiterEnabled),
            cancellationToken).ConfigureAwait(false);
        return normalized;
    }

    /// <summary>
    /// イコライザー出力のソフトリミッター有効／無効を切り替えます
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/></param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SetLimiterEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        bool isEnabled;
        float preampDb;
        lock (_lock)
        {
            _isLimiterEnabled = enabled;
            isEnabled = _isEnabled;
            preampDb = _preampDb;
        }

        await _audioEngine.SetEqualizerLimiterEnabledAsync(enabled, cancellationToken).ConfigureAwait(false);
        _legacyAudioService?.SetEqualizerLimiterEnabled(enabled);
        await _eventBus.PublishAsync(
            new EqualizerParametersChangedEvent(isEnabled, preampDb, enabled),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 現在のイコライザー出力ピークレベル（リニア最大絶対振幅）を取得します
    /// </summary>
    /// <returns>ピークレベル（0.0 以上）</returns>
    public float GetOutputPeakLevel()
    {
        float enginePeak = _audioEngine.GetEqualizerPeakLevel();
        float legacyPeak = _legacyAudioService?.GetEqualizerPeakLevel() ?? 0.0f;
        return MathF.Max(enginePeak, legacyPeak);
    }

    /// <summary>
    /// 利用可能なすべてのプリセット一覧（標準プリセット + カスタムプリセット）を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>プリセット一覧</returns>
    public async Task<IReadOnlyList<EqualizerPreset>> GetPresetsAsync(CancellationToken cancellationToken = default)
    {
        var presets = new List<EqualizerPreset>
        {
            EqualizerPreset.CreateFlat("Flat", FlatPresetId),
            CreatePreset(RockPresetId, "Rock", 4.0f, 3.0f, 2.0f, 0.0f, -1.0f, -1.0f, 0.0f, 2.0f, 3.5f, 4.5f),
            CreatePreset(PopPresetId, "Pop", -1.0f, 1.0f, 3.0f, 4.0f, 3.0f, 1.0f, -1.0f, -1.5f, -1.0f, -1.0f),
            CreatePreset(JazzPresetId, "Jazz", 3.0f, 2.0f, 1.0f, 2.0f, -1.0f, -1.0f, 0.0f, 1.5f, 2.5f, 3.5f),
            CreatePreset(ClassicPresetId, "Classic", 4.5f, 3.5f, 2.5f, 1.5f, -1.0f, -1.0f, 0.0f, 2.0f, 3.0f, 4.0f),
            CreatePreset(ClubPresetId, "Club", 0.0f, 0.0f, 2.0f, 3.5f, 3.5f, 3.5f, 2.0f, 0.0f, 0.0f, 0.0f),
            CreatePreset(VocalPresetId, "Vocal", -2.0f, -3.0f, -2.0f, 1.0f, 3.5f, 4.0f, 3.5f, 2.0f, 0.0f, -2.0f),
            CreatePreset(TrebleBoostPresetId, "Treble Boost", 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 1.0f, 2.5f, 4.0f, 5.5f, 7.0f),
            CreatePreset(BassBoostPresetId, "Bass Boost", 6.0f, 5.0f, 4.0f, 2.5f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f)
        };

        // カスタムプリセットの読み込み
        List<PresetDto> customDtos = await ReadCustomPresetsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var dto in customDtos)
        {
            presets.Add(dto.ToEntity());
        }

        return presets;
    }

    /// <summary>
    /// カスタムプリセットを保存します（組み込みプリセットおよび組み込み同名での保存は拒否します）
    /// </summary>
    /// <param name="preset">保存対象のプリセット</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    /// <exception cref="InvalidOperationException">組み込みプリセットまたは組み込みプリセットと同名での保存を試みた場合</exception>
    public async Task SaveCustomPresetAsync(EqualizerPreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (!preset.IsCustom || BuiltInPresetIds.Contains(preset.Id) || IsBuiltInPresetName(preset.Name))
        {
            throw new InvalidOperationException($"組み込みプリセット「{preset.Name}」は保存・上書きできません。");
        }

        if (_dataDirectoryProvider != null)
        {
            await UpdatePresetsFileAsync(presets =>
            {
                int index = FindMatchingPresetIndex(presets, preset);
                var dto = PresetDto.FromEntity(preset);
                if (index >= 0)
                {
                    presets[index] = dto;
                }
                else
                {
                    presets.Add(dto);
                }

                return true;
            }, cancellationToken).ConfigureAwait(false);
            await _eventBus.PublishAsync(
                new EqualizerPresetsCatalogChangedEvent(EqualizerPresetCatalogChangeKind.Saved, preset.Name),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await _settingsRepository.UpdateValueAsync(CUSTOM_PRESETS_SETTINGS_KEY, json =>
        {
            var presets = ReadCustomPresets(json);
            int index = FindMatchingPresetIndex(presets, preset);
            var dto = PresetDto.FromEntity(preset);
            if (index >= 0)
            {
                presets[index] = dto;
            }
            else
            {
                presets.Add(dto);
            }

            return JsonSerializer.Serialize(presets);
        }, cancellationToken).ConfigureAwait(false);
        await _eventBus.PublishAsync(
            new EqualizerPresetsCatalogChangedEvent(EqualizerPresetCatalogChangeKind.Saved, preset.Name),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// カスタムプリセットの名称を変更し、自動切替ルールおよび前回使用プリセットの参照名を追従更新します
    /// </summary>
    /// <param name="currentName">変更前のカスタムプリセット名</param>
    /// <param name="newName">変更後の新しいプリセット名</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>名称変更後のプリセットを含む結果</returns>
    public async Task<Result<EqualizerPreset>> RenameCustomPresetAsync(
        string currentName,
        string newName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(currentName))
        {
            return Result.Failure<EqualizerPreset>("変更対象のプリセット名が指定されていません。");
        }

        if (string.IsNullOrWhiteSpace(newName))
        {
            return Result.Failure<EqualizerPreset>("プリセット名を入力してください。");
        }

        string trimmedCurrent = currentName.Trim();
        string trimmedNew = newName.Trim();

        if (IsBuiltInPresetName(trimmedCurrent))
        {
            return Result.Failure<EqualizerPreset>("組み込みプリセットの名称は変更できません。");
        }

        if (IsBuiltInPresetName(trimmedNew))
        {
            return Result.Failure<EqualizerPreset>("組み込みプリセットと同じ名前は使用できません。");
        }

        EqualizerPreset? renamedPreset = null;
        string? originalName = null;
        string? errorMessage = null;

        if (_dataDirectoryProvider != null)
        {
            bool updated = await UpdatePresetsFileAsync(
                presets => TryRenameInList(presets, trimmedCurrent, trimmedNew, out renamedPreset, out originalName, out errorMessage),
                cancellationToken).ConfigureAwait(false);

            if (!updated || renamedPreset == null)
            {
                return Result.Failure<EqualizerPreset>(errorMessage ?? "カスタムプリセットの名称変更に失敗しました。");
            }
        }
        else
        {
            bool updated = await _settingsRepository.UpdateValueAsync(CUSTOM_PRESETS_SETTINGS_KEY, json =>
            {
                var presets = ReadCustomPresets(json);
                if (!TryRenameInList(presets, trimmedCurrent, trimmedNew, out renamedPreset, out originalName, out errorMessage))
                {
                    return json;
                }

                return JsonSerializer.Serialize(presets);
            }, cancellationToken).ConfigureAwait(false);

            if (!updated && renamedPreset == null)
            {
                return Result.Failure<EqualizerPreset>(errorMessage ?? "カスタムプリセットの名称変更に失敗しました。");
            }
        }

        string effectiveOriginalName = originalName ?? trimmedCurrent;
        lock (_lock)
        {
            if (_currentPreset.IsCustom
                && (_currentPreset.Id == renamedPreset!.Id
                    || string.Equals(_currentPreset.Name, effectiveOriginalName, StringComparison.OrdinalIgnoreCase)))
            {
                _currentPreset.Rename(renamedPreset.Name);
            }
        }

        if (_settingsService != null
            && !string.Equals(effectiveOriginalName, renamedPreset!.Name, StringComparison.Ordinal))
        {
            await UpdatePresetNameReferencesInSettingsAsync(
                effectiveOriginalName,
                renamedPreset.Name,
                cancellationToken).ConfigureAwait(false);
        }

        await _eventBus.PublishAsync(
            new EqualizerPresetsCatalogChangedEvent(
                EqualizerPresetCatalogChangeKind.Renamed,
                renamedPreset!.Name,
                effectiveOriginalName),
            cancellationToken).ConfigureAwait(false);

        return Result.Success(renamedPreset!);
    }

    /// <summary>
    /// カスタムプリセットを削除します。
    /// </summary>
    /// <param name="presetName">削除対象のプリセット名</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>削除対象が存在した場合はtrue</returns>
    public async Task<bool> DeleteCustomPresetAsync(string presetName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(presetName))
        {
            return false;
        }

        bool deleted;
        if (_dataDirectoryProvider != null)
        {
            deleted = await UpdatePresetsFileAsync(presets =>
            {
                int removed = presets.RemoveAll(p => string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase));
                return removed > 0;
            }, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            deleted = await _settingsRepository.UpdateValueAsync(CUSTOM_PRESETS_SETTINGS_KEY, json =>
            {
                var presets = ReadCustomPresets(json);
                int removed = presets.RemoveAll(p => string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase));
                return removed > 0 ? JsonSerializer.Serialize(presets) : json;
            }, cancellationToken).ConfigureAwait(false);
        }

        if (deleted)
        {
            await _eventBus.PublishAsync(
                new EqualizerPresetsCatalogChangedEvent(EqualizerPresetCatalogChangeKind.Deleted, presetName.Trim()),
                cancellationToken).ConfigureAwait(false);
        }

        return deleted;
    }

    /// <summary>
    /// 指定されたプリセットを JSON ファイルへエクスポートします
    /// </summary>
    /// <param name="preset">書き出し対象プリセット</param>
    /// <param name="filePath">出力先 JSON ファイルパス</param>
    /// <param name="preampDb">任意のプリアンプゲイン（dB）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>結果（成功または日本語エラーメッセージ）</returns>
    public async Task<Result> ExportPresetToJsonAsync(
        EqualizerPreset preset,
        string filePath,
        float? preampDb = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Result.Failure("出力先ファイルパスが指定されていません。");
        }

        try
        {
            string? directory = System.IO.Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                System.IO.Directory.CreateDirectory(directory);
            }

            string json = EqualizerPresetTransferService.SerializeToJson([preset], preampDb);
            if (_fileLockHelper != null)
            {
                await _fileLockHelper.WriteAllTextAtomicAsync(filePath, json, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await System.IO.File.WriteAllTextAsync(filePath, json, cancellationToken).ConfigureAwait(false);
            }

            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return Result.Failure("プリセットの JSON エクスポートに失敗しました。保存先フォルダのアクセス権限や空き容量を確認してください。");
        }
    }

    /// <summary>
    /// JSON ファイルからイコライザープリセットを読み込み、カスタムプリセットとして保存します
    /// </summary>
    /// <param name="filePath">読み込み元 JSON ファイルパス</param>
    /// <param name="overwriteExisting">同名カスタムプリセットが存在する場合に上書きするかどうか（false の場合は連番リネーム）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>取り込まれたプリセットと任意のプリアンプ値一覧</returns>
    public async Task<Result<IReadOnlyList<(EqualizerPreset Preset, float? PreampDb)>>> ImportPresetsFromJsonAsync(
        string filePath,
        bool overwriteExisting = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
        {
            return Result.Failure<IReadOnlyList<(EqualizerPreset Preset, float? PreampDb)>>("指定された JSON ファイルが見つかりません。");
        }

        const long maxFileBytes = 5 * 1024 * 1024;
        var fileInfo = new System.IO.FileInfo(filePath);
        if (fileInfo.Length > maxFileBytes)
        {
            return Result.Failure<IReadOnlyList<(EqualizerPreset Preset, float? PreampDb)>>("ファイルサイズが大きすぎます（上限 5MB）。");
        }

        string json;
        try
        {
            json = await System.IO.File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return Result.Failure<IReadOnlyList<(EqualizerPreset Preset, float? PreampDb)>>("JSON ファイルの読み込みに失敗しました。");
        }

        Result<IReadOnlyList<EqualizerPresetTransferEntry>> parsed = EqualizerPresetTransferService.DeserializeFromJson(json);
        if (!parsed.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<(EqualizerPreset Preset, float? PreampDb)>>(
                parsed.ErrorMessage ?? "JSON ファイルの解析に失敗しました。");
        }

        IReadOnlyList<EqualizerPreset> existingPresets = await GetPresetsAsync(cancellationToken).ConfigureAwait(false);
        var existingNames = new HashSet<string>(existingPresets.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var builtInNames = new HashSet<string>(existingPresets.Where(p => !p.IsCustom).Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var builtInIds = new HashSet<EqualizerPresetId>(existingPresets.Where(p => !p.IsCustom).Select(p => p.Id));
        var usedIds = new HashSet<EqualizerPresetId>(existingPresets.Select(p => p.Id));
        var existingCustomIdByName = new Dictionary<string, EqualizerPresetId>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in existingPresets.Where(p => p.IsCustom))
        {
            existingCustomIdByName[existing.Name] = existing.Id;
        }

        var imported = new List<(EqualizerPreset Preset, float? PreampDb)>();

        foreach (var entry in parsed.Value)
        {
            string targetName = ResolveUniquePresetName(entry.Name, existingNames, builtInNames, overwriteExisting);
            bool wasRenamed = !string.Equals(targetName, entry.Name, StringComparison.OrdinalIgnoreCase);
            EqualizerPresetId? overwriteTargetId = overwriteExisting && existingCustomIdByName.TryGetValue(targetName, out var matchedId)
                ? matchedId
                : null;

            bool preserveId = false;
            if (!wasRenamed && entry.Id.HasValue && entry.Id.Value != Guid.Empty)
            {
                var candidateId = EqualizerPresetId.From(entry.Id.Value);
                bool isBuiltInId = builtInIds.Contains(candidateId);
                bool isSameOverwriteTarget = overwriteTargetId.HasValue && overwriteTargetId.Value == candidateId;
                if (!isBuiltInId && (!usedIds.Contains(candidateId) || isSameOverwriteTarget))
                {
                    preserveId = true;
                }
            }

            EqualizerPreset preset = entry.ToEntity(targetName, preserveId);
            existingNames.Add(targetName);
            usedIds.Add(preset.Id);
            existingCustomIdByName[targetName] = preset.Id;
            await SaveCustomPresetAsync(preset, cancellationToken).ConfigureAwait(false);
            imported.Add((preset, entry.PreampDb));
        }

        return Result.Success<IReadOnlyList<(EqualizerPreset Preset, float? PreampDb)>>(imported);
    }

    /// <summary>
    /// AutoEQ（Equalizer APO 形式）テキストを解析してカスタムプリセットとして保存し、即時適用します
    /// </summary>
    /// <param name="profileText">AutoEQ プロファイルテキスト</param>
    /// <param name="presetName">保存するプリセット名</param>
    /// <param name="overwriteExisting">同名プリセットが存在する場合に上書きするかどうか（false の場合は連番リネーム）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>解析・適用結果</returns>
    public async Task<Result<AutoEqParseResult>> ImportAutoEqProfileAsync(
        string profileText,
        string presetName,
        bool overwriteExisting = false,
        CancellationToken cancellationToken = default)
    {
        Result<AutoEqParseResult> parsed = AutoEqProfileParser.Parse(profileText, presetName);
        if (!parsed.IsSuccess)
        {
            return parsed;
        }

        IReadOnlyList<EqualizerPreset> existingPresets = await GetPresetsAsync(cancellationToken).ConfigureAwait(false);
        var existingNames = new HashSet<string>(existingPresets.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var builtInNames = new HashSet<string>(existingPresets.Where(p => !p.IsCustom).Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        string resolvedName = ResolveUniquePresetName(parsed.Value.Preset.Name, existingNames, builtInNames, overwriteExisting);

        EqualizerPreset finalPreset = string.Equals(resolvedName, parsed.Value.Preset.Name, StringComparison.Ordinal)
            ? parsed.Value.Preset
            : new EqualizerPreset(resolvedName, parsed.Value.Preset.Bands, isCustom: true, preampDb: parsed.Value.PreampDb);

        await SaveCustomPresetAsync(finalPreset, cancellationToken).ConfigureAwait(false);
        await ApplyPresetAsync(finalPreset, cancellationToken).ConfigureAwait(false);
        if (parsed.Value.PreampDb.HasValue && !finalPreset.PreampDb.HasValue)
        {
            await SetPreampAsync(parsed.Value.PreampDb.Value, cancellationToken).ConfigureAwait(false);
        }

        var finalResult = parsed.Value with { Preset = finalPreset };
        return Result.Success(finalResult);
    }

    private static bool IsBuiltInPresetName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && BuiltInPresetNames.Contains(name.Trim());

    private static bool TryRenameInList(
        List<PresetDto> presets,
        string currentName,
        string newName,
        out EqualizerPreset? renamedPreset,
        out string? originalName,
        out string? errorMessage)
    {
        renamedPreset = null;
        originalName = null;
        errorMessage = null;

        int targetIndex = presets.FindIndex(p => string.Equals(p.Name, currentName, StringComparison.OrdinalIgnoreCase));
        if (targetIndex < 0)
        {
            errorMessage = "指定されたカスタムプリセットが見つかりません。";
            return false;
        }

        bool hasDuplicate = presets
            .Where((_, idx) => idx != targetIndex)
            .Any(p => string.Equals(p.Name, newName, StringComparison.OrdinalIgnoreCase));

        if (hasDuplicate)
        {
            errorMessage = $"プリセット名「{newName}」は既に存在します。";
            return false;
        }

        PresetDto targetDto = presets[targetIndex];
        originalName = targetDto.Name;
        EqualizerPreset entity = targetDto.ToEntity();
        entity.Rename(newName);
        presets[targetIndex] = PresetDto.FromEntity(entity);
        renamedPreset = entity;
        return true;
    }

    private async Task UpdatePresetNameReferencesInSettingsAsync(
        string oldName,
        string newName,
        CancellationToken cancellationToken)
    {
        AppSettings currentSettings = await _settingsService!.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (!HasPresetNameReference(currentSettings.Equalizer, oldName))
        {
            return;
        }

        await _settingsService.UpdateSettingsAsync(
            settings => settings.WithEqualizer(eq => RenamePresetReferences(eq, oldName, newName)),
            cancellationToken).ConfigureAwait(false);
    }

    private static bool HasPresetNameReference(EqualizerSettings eq, string targetName)
    {
        if (string.Equals(eq.LastUsedEffectPreset, targetName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return eq.TagPresetMappings.Values.Any(v => string.Equals(v, targetName, StringComparison.OrdinalIgnoreCase))
            || eq.GenrePresetMappings.Values.Any(v => string.Equals(v, targetName, StringComparison.OrdinalIgnoreCase))
            || eq.DevicePresetMappings.Values.Any(v => string.Equals(v, targetName, StringComparison.OrdinalIgnoreCase));
    }

    private static EqualizerSettings RenamePresetReferences(EqualizerSettings eq, string oldName, string newName)
    {
        EqualizerSettings updated = eq;
        if (string.Equals(updated.LastUsedEffectPreset, oldName, StringComparison.OrdinalIgnoreCase))
        {
            updated = updated.WithLastUsedEffectPreset(newName);
        }

        if (updated.TagPresetMappings.Values.Any(v => string.Equals(v, oldName, StringComparison.OrdinalIgnoreCase)))
        {
            updated = updated.WithTagPresetMappings(ReplaceMappingValues(updated.TagPresetMappings, oldName, newName));
        }

        if (updated.GenrePresetMappings.Values.Any(v => string.Equals(v, oldName, StringComparison.OrdinalIgnoreCase)))
        {
            updated = updated.WithGenrePresetMappings(ReplaceMappingValues(updated.GenrePresetMappings, oldName, newName));
        }

        if (updated.DevicePresetMappings.Values.Any(v => string.Equals(v, oldName, StringComparison.OrdinalIgnoreCase)))
        {
            updated = updated.WithDevicePresetMappings(ReplaceMappingValues(updated.DevicePresetMappings, oldName, newName));
        }

        return updated;
    }

    private static IEnumerable<KeyValuePair<string, string>> ReplaceMappingValues(
        IReadOnlyDictionary<string, string> mappings,
        string oldName,
        string newName)
    {
        foreach (var kvp in mappings)
        {
            string value = string.Equals(kvp.Value, oldName, StringComparison.OrdinalIgnoreCase)
                ? newName
                : kvp.Value;
            yield return new KeyValuePair<string, string>(kvp.Key, value);
        }
    }

    private static string ResolveUniquePresetName(
        string requestedName,
        HashSet<string> existingNames,
        HashSet<string> builtInNames,
        bool overwriteExisting)
    {
        string baseName = string.IsNullOrWhiteSpace(requestedName) ? "Imported Preset" : requestedName.Trim();
        bool isBuiltInConflict = builtInNames.Contains(baseName);
        if (!isBuiltInConflict && (overwriteExisting || !existingNames.Contains(baseName)))
        {
            return baseName;
        }

        int suffix = 2;
        while (existingNames.Contains($"{baseName} ({suffix})"))
        {
            suffix++;
        }

        return $"{baseName} ({suffix})";
    }

    private async Task<List<PresetDto>> ReadCustomPresetsAsync(CancellationToken cancellationToken)
    {
        if (_dataDirectoryProvider != null)
        {
            string filePath = _dataDirectoryProvider.GetFilePath(PRESETS_FILE_NAME);
            if (System.IO.File.Exists(filePath))
            {
                try
                {
                    if (_fileLockHelper != null)
                    {
                        using IDisposable fileLock = await _fileLockHelper.AcquireLockAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
                        if (!System.IO.File.Exists(filePath))
                        {
                            return [];
                        }

                        string fileJson = await System.IO.File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
                        return ReadCustomPresetsSafe(fileJson);
                    }

                    string rawJson = await System.IO.File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
                    return ReadCustomPresetsSafe(rawJson);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    return [];
                }
            }

            // カスタムディレクトリ選択時は既定の settings.json 旧キーへフォールバックしない（移行なし切替時の混入・復活を防止）
            if (_dataDirectoryProvider.IsCustomDirectory)
            {
                return [];
            }

            // 既定ディレクトリで presets.json 未作成時のみ、旧 settings.json 保存のカスタムプリセットを読み込んで presets.json へ初回移行する
            string? legacyJson = await _settingsRepository.GetValueAsync(CUSTOM_PRESETS_SETTINGS_KEY, null, cancellationToken).ConfigureAwait(false);
            List<PresetDto> legacyPresets = ReadCustomPresetsSafe(legacyJson);
            if (legacyPresets.Count > 0)
            {
                await TryMigrateLegacyPresetsToFileAsync(filePath, legacyPresets, cancellationToken).ConfigureAwait(false);
            }

            return legacyPresets;
        }

        string? json = await _settingsRepository.GetValueAsync(CUSTOM_PRESETS_SETTINGS_KEY, null, cancellationToken).ConfigureAwait(false);
        return ReadCustomPresetsSafe(json);
    }

    private async Task TryMigrateLegacyPresetsToFileAsync(string filePath, List<PresetDto> legacyPresets, CancellationToken cancellationToken)
    {
        try
        {
            string? directory = System.IO.Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                System.IO.Directory.CreateDirectory(directory);
            }

            string serialized = JsonSerializer.Serialize(legacyPresets, _jsonOptions);
            if (_fileLockHelper != null)
            {
                using IDisposable fileLock = await _fileLockHelper.AcquireLockAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!System.IO.File.Exists(filePath))
                {
                    await _fileLockHelper.WriteAllTextAtomicAsync(filePath, serialized, cancellationToken).ConfigureAwait(false);
                }
            }
            else if (!System.IO.File.Exists(filePath))
            {
                await System.IO.File.WriteAllTextAsync(filePath, serialized, cancellationToken).ConfigureAwait(false);
            }

            await _settingsRepository.RemoveAsync(CUSTOM_PRESETS_SETTINGS_KEY, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 初回マイグレーションの書き込み失敗時もメモリ上の読込結果は維持する
        }
    }

    private async Task<bool> UpdatePresetsFileAsync(Func<List<PresetDto>, bool> mutate, CancellationToken cancellationToken)
    {
        string filePath = _dataDirectoryProvider!.GetFilePath(PRESETS_FILE_NAME);
        bool isCustomDirectory = _dataDirectoryProvider.IsCustomDirectory;
        string? directory = System.IO.Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            System.IO.Directory.CreateDirectory(directory);
        }

        bool loadedFromLegacy;
        if (_fileLockHelper != null)
        {
            using IDisposable fileLock = await _fileLockHelper.AcquireLockAsync(filePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            (List<PresetDto> presets, loadedFromLegacy) = await LoadForMutationAsync(filePath, isCustomDirectory, cancellationToken).ConfigureAwait(false);
            if (!mutate(presets))
            {
                return false;
            }

            string serialized = JsonSerializer.Serialize(presets, _jsonOptions);
            await _fileLockHelper.WriteAllTextAtomicAsync(filePath, serialized, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            (List<PresetDto> presets, loadedFromLegacy) = await LoadForMutationAsync(filePath, isCustomDirectory, cancellationToken).ConfigureAwait(false);
            if (!mutate(presets))
            {
                return false;
            }

            string serialized = JsonSerializer.Serialize(presets, _jsonOptions);
            await System.IO.File.WriteAllTextAsync(filePath, serialized, cancellationToken).ConfigureAwait(false);
        }

        if (loadedFromLegacy)
        {
            try
            {
                await _settingsRepository.RemoveAsync(CUSTOM_PRESETS_SETTINGS_KEY, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 旧キー削除失敗時は presets.json 保存成功を優先する
            }
        }

        return true;
    }

    private async Task<(List<PresetDto> Presets, bool LoadedFromLegacy)> LoadForMutationAsync(
        string filePath,
        bool isCustomDirectory,
        CancellationToken cancellationToken)
    {
        if (System.IO.File.Exists(filePath))
        {
            string fileJson = await System.IO.File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            return (ReadCustomPresetsSafe(fileJson), false);
        }

        if (isCustomDirectory)
        {
            return ([], false);
        }

        string? legacyJson = await _settingsRepository.GetValueAsync(CUSTOM_PRESETS_SETTINGS_KEY, null, cancellationToken).ConfigureAwait(false);
        List<PresetDto> legacyPresets = ReadCustomPresetsSafe(legacyJson);
        return (legacyPresets, legacyPresets.Count > 0);
    }

    private static List<PresetDto> ReadCustomPresetsSafe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<PresetDto>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static List<PresetDto> ReadCustomPresets(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<PresetDto>>(json) ?? [];

    private static int FindMatchingPresetIndex(List<PresetDto> presets, EqualizerPreset target)
    {
        int idIndex = presets.FindIndex(p => p.Id.HasValue && p.Id.Value == target.Id.Value);
        if (idIndex >= 0)
        {
            return idIndex;
        }

        return presets.FindIndex(p => string.Equals(p.Name, target.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static EqualizerPreset CreatePreset(EqualizerPresetId id, string name, params float[] gainsDb)
    {
        var bands = new List<FrequencyBand>();
        for (int i = 0; i < EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length; i++)
        {
            float gain = i < gainsDb.Length ? gainsDb[i] : 0.0f;
            bands.Add(new FrequencyBand(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[i], Gain.FromDecibels(gain)));
        }

        return new EqualizerPreset(id, name, bands, isCustom: false);
    }

    private sealed class PresetDto
    {
        public Guid? Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public List<float> GainsDb { get; set; } = [];

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<float>? Gains { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? PreampDb { get; set; }

        public static PresetDto FromEntity(EqualizerPreset preset) => new()
        {
            Id = preset.Id.Value,
            Name = preset.Name,
            GainsDb = preset.Bands.Select(b => b.Gain.Value).ToList(),
            PreampDb = preset.PreampDb.HasValue ? EqualizerSettings.NormalizePreampDb(preset.PreampDb.Value) : null
        };

        public EqualizerPreset ToEntity()
        {
            List<float> sourceGains = GainsDb is { Count: > 0 } ? GainsDb : (Gains ?? []);
            var bands = new List<FrequencyBand>();
            for (int i = 0; i < EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length; i++)
            {
                float gain = i < sourceGains.Count ? sourceGains[i] : 0.0f;
                bands.Add(new FrequencyBand(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES[i], Gain.FromDecibels(gain)));
            }

            EqualizerPresetId presetId = Id.HasValue && Id.Value != Guid.Empty
                ? EqualizerPresetId.From(Id.Value)
                : EqualizerPresetId.New();

            return new EqualizerPreset(presetId, Name, bands, isCustom: true, preampDb: PreampDb);
        }
    }
}
