using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;

namespace AudioEffector.Presentation.Settings;

/// <summary>
/// プレゼンテーション層 UI 設定（<c>ui_settings.json</c>）の読み込み・保存・キャッシュ管理および
/// 既存 <c>settings.json</c> からの初回自動移行を担うサービス
/// </summary>
public sealed class UiSettingsService : IUiSettingsService
{
    /// <summary>
    /// UI 設定ファイルのファイル名
    /// </summary>
    public const string FileName = "ui_settings.json";

    private const string LegacySettingsFileName = "settings.json";

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
    };

    private readonly IJsonFileLockHelper _fileLockHelper;
    private readonly string _settingsFilePath;
    private readonly string _legacySettingsFilePath;
    private readonly object _cacheLock = new();
    private UiSettings? _cachedSettings;
    private FileMetadataSnapshot _cachedMetadata = FileMetadataSnapshot.Missing;
    private bool _hasCache;

    /// <summary>
    /// <see cref="UiSettingsService"/> を初期化します
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（未指定または既定時は既存互換パスを使用）</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー</param>
    public UiSettingsService(
        IDataDirectoryProvider? dataDirectoryProvider,
        IJsonFileLockHelper fileLockHelper)
    {
        _fileLockHelper = fileLockHelper ?? throw new ArgumentNullException(nameof(fileLockHelper));

        string directoryPath;
        if (dataDirectoryProvider is { IsCustomDirectory: true })
        {
            directoryPath = dataDirectoryProvider.DataDirectory;
            Directory.CreateDirectory(directoryPath);
            _settingsFilePath = dataDirectoryProvider.GetFilePath(FileName);
            _legacySettingsFilePath = dataDirectoryProvider.GetFilePath(LegacySettingsFileName);
        }
        else
        {
#if DEBUG
            const string folderName = "AudioEffector_Debug";
#else
            const string folderName = "AudioEffector";
#endif
            directoryPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                folderName);
            Directory.CreateDirectory(directoryPath);
            _settingsFilePath = Path.Combine(directoryPath, FileName);
            _legacySettingsFilePath = Path.Combine(directoryPath, LegacySettingsFileName);
        }
    }

    /// <inheritdoc />
    public UiSettings LoadSettings()
    {
        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);
        lock (_cacheLock)
        {
            if (_hasCache && _cachedSettings is not null && currentMetadata == _cachedMetadata)
            {
                return _cachedSettings.Clone();
            }
        }

        try
        {
            using IDisposable fileLock = _fileLockHelper.AcquireLock(_settingsFilePath);

            FileMetadataSnapshot lockedMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);
            lock (_cacheLock)
            {
                if (_hasCache && _cachedSettings is not null && lockedMetadata == _cachedMetadata)
                {
                    return _cachedSettings.Clone();
                }
            }

            UiSettings loaded;
            FileMetadataSnapshot metadataToCache = lockedMetadata;
            if (!lockedMetadata.Exists)
            {
                if (TryMigrateFromLegacySettings(out UiSettings migrated))
                {
                    loaded = migrated;
                    PersistMigratedSettings(migrated);
                    metadataToCache = _fileLockHelper.GetFileMetadata(_settingsFilePath);
                }
                else
                {
                    loaded = new UiSettings();
                }
            }
            else
            {
                string json = File.ReadAllText(_settingsFilePath);
                loaded = ParseUiSettings(json);
            }

            lock (_cacheLock)
            {
                _cachedSettings = loaded.Clone();
                _cachedMetadata = metadataToCache;
                _hasCache = true;
            }

            return loaded.Clone();
        }
        catch (Exception ex) when (ex is not FileLockTimeoutException)
        {
            return new UiSettings();
        }
    }

    /// <inheritdoc />
    public void SaveSettings(UiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        WriteSettingsDirect(settings.Clone());
    }

    /// <inheritdoc />
    public void UpdateSettings(Action<UiSettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        WriteSettings(current =>
        {
            update(current);
            return current;
        });
    }

    /// <inheritdoc />
    public async Task<UiSettings> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);
        lock (_cacheLock)
        {
            if (_hasCache && _cachedSettings is not null && currentMetadata == _cachedMetadata)
            {
                return _cachedSettings.Clone();
            }
        }

        try
        {
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(_settingsFilePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            FileMetadataSnapshot lockedMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);
            lock (_cacheLock)
            {
                if (_hasCache && _cachedSettings is not null && lockedMetadata == _cachedMetadata)
                {
                    return _cachedSettings.Clone();
                }
            }

            UiSettings loaded;
            FileMetadataSnapshot metadataToCache = lockedMetadata;
            if (!lockedMetadata.Exists)
            {
                UiSettings? migrated = await TryMigrateFromLegacySettingsAsync(cancellationToken).ConfigureAwait(false);
                if (migrated is not null)
                {
                    loaded = migrated;
                    await PersistMigratedSettingsAsync(migrated, cancellationToken).ConfigureAwait(false);
                    metadataToCache = _fileLockHelper.GetFileMetadata(_settingsFilePath);
                }
                else
                {
                    loaded = new UiSettings();
                }
            }
            else
            {
                string json = await File.ReadAllTextAsync(_settingsFilePath, cancellationToken).ConfigureAwait(false);
                loaded = ParseUiSettings(json);
            }

            lock (_cacheLock)
            {
                _cachedSettings = loaded.Clone();
                _cachedMetadata = metadataToCache;
                _hasCache = true;
            }

            return loaded.Clone();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not FileLockTimeoutException)
        {
            return new UiSettings();
        }
    }

    /// <inheritdoc />
    public Task SaveSettingsAsync(UiSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return WriteSettingsDirectAsync(settings.Clone(), cancellationToken);
    }

    /// <inheritdoc />
    public Task UpdateSettingsAsync(Action<UiSettings> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return WriteSettingsAsync(
            current =>
            {
                update(current);
                return current;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public void InvalidateCache()
    {
        lock (_cacheLock)
        {
            _cachedSettings = null;
            _cachedMetadata = FileMetadataSnapshot.Missing;
            _hasCache = false;
        }
    }

    private void WriteSettingsDirect(UiSettings settingsToSave)
    {
        try
        {
            using IDisposable fileLock = _fileLockHelper.AcquireLock(_settingsFilePath);
            string json = JsonSerializer.Serialize(settingsToSave, _jsonOptions);
            _fileLockHelper.WriteAllTextAtomic(_settingsFilePath, json);
            FileMetadataSnapshot writtenMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);

            lock (_cacheLock)
            {
                _cachedSettings = settingsToSave.Clone();
                _cachedMetadata = writtenMetadata;
                _hasCache = true;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }

    private async Task WriteSettingsDirectAsync(UiSettings settingsToSave, CancellationToken cancellationToken)
    {
        try
        {
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(_settingsFilePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            string json = JsonSerializer.Serialize(settingsToSave, _jsonOptions);
            await _fileLockHelper.WriteAllTextAtomicAsync(_settingsFilePath, json, cancellationToken).ConfigureAwait(false);
            FileMetadataSnapshot writtenMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);

            lock (_cacheLock)
            {
                _cachedSettings = settingsToSave.Clone();
                _cachedMetadata = writtenMetadata;
                _hasCache = true;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }

    private void WriteSettings(Func<UiSettings, UiSettings> transform)
    {
        try
        {
            using IDisposable fileLock = _fileLockHelper.AcquireLock(_settingsFilePath);
            UiSettings current = ReadCurrentOrMigrateUnderLock();
            UiSettings updated = transform(current);
            string json = JsonSerializer.Serialize(updated, _jsonOptions);
            _fileLockHelper.WriteAllTextAtomic(_settingsFilePath, json);
            FileMetadataSnapshot writtenMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);

            lock (_cacheLock)
            {
                _cachedSettings = updated.Clone();
                _cachedMetadata = writtenMetadata;
                _hasCache = true;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }

    private async Task WriteSettingsAsync(Func<UiSettings, UiSettings> transform, CancellationToken cancellationToken)
    {
        try
        {
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(_settingsFilePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            UiSettings current = await ReadCurrentOrMigrateUnderLockAsync(cancellationToken).ConfigureAwait(false);
            UiSettings updated = transform(current);
            string json = JsonSerializer.Serialize(updated, _jsonOptions);
            await _fileLockHelper.WriteAllTextAtomicAsync(_settingsFilePath, json, cancellationToken).ConfigureAwait(false);
            FileMetadataSnapshot writtenMetadata = _fileLockHelper.GetFileMetadata(_settingsFilePath);

            lock (_cacheLock)
            {
                _cachedSettings = updated.Clone();
                _cachedMetadata = writtenMetadata;
                _hasCache = true;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }

    private UiSettings ReadCurrentOrMigrateUnderLock()
    {
        if (File.Exists(_settingsFilePath))
        {
            try
            {
                return ParseUiSettings(File.ReadAllText(_settingsFilePath));
            }
            catch (JsonException ex)
            {
                System.Diagnostics.Trace.TraceWarning($"破損した UI 設定ファイルを既定値へフォールバックします: {ex.Message}");
                return new UiSettings();
            }
        }

        return TryMigrateFromLegacySettings(out UiSettings migrated)
            ? migrated
            : new UiSettings();
    }

    private async Task<UiSettings> ReadCurrentOrMigrateUnderLockAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(_settingsFilePath))
        {
            try
            {
                string json = await File.ReadAllTextAsync(_settingsFilePath, cancellationToken).ConfigureAwait(false);
                return ParseUiSettings(json);
            }
            catch (JsonException ex)
            {
                System.Diagnostics.Trace.TraceWarning($"破損した UI 設定ファイルを既定値へフォールバックします: {ex.Message}");
                return new UiSettings();
            }
        }

        UiSettings? migrated = await TryMigrateFromLegacySettingsAsync(cancellationToken).ConfigureAwait(false);
        return migrated ?? new UiSettings();
    }

    private bool TryMigrateFromLegacySettings(out UiSettings migrated)
    {
        migrated = new UiSettings();
        if (!File.Exists(_legacySettingsFilePath))
        {
            return false;
        }

        try
        {
            using IDisposable legacyLock = _fileLockHelper.AcquireLock(_legacySettingsFilePath);
            if (!File.Exists(_legacySettingsFilePath))
            {
                return false;
            }

            string legacyJson = File.ReadAllText(_legacySettingsFilePath);
            return TryParseLegacySettingsJson(legacyJson, out migrated);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FileLockTimeoutException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            return false;
        }
    }

    private async Task<UiSettings?> TryMigrateFromLegacySettingsAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_legacySettingsFilePath))
        {
            return null;
        }

        try
        {
            using IDisposable legacyLock = await _fileLockHelper
                .AcquireLockAsync(_legacySettingsFilePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (!File.Exists(_legacySettingsFilePath))
            {
                return null;
            }

            string legacyJson = await File.ReadAllTextAsync(_legacySettingsFilePath, cancellationToken).ConfigureAwait(false);
            return TryParseLegacySettingsJson(legacyJson, out UiSettings migrated) ? migrated : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FileLockTimeoutException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            return null;
        }
    }

    private void PersistMigratedSettings(UiSettings migrated)
    {
        try
        {
            string json = JsonSerializer.Serialize(migrated, _jsonOptions);
            _fileLockHelper.WriteAllTextAtomic(_settingsFilePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }

    private async Task PersistMigratedSettingsAsync(UiSettings migrated, CancellationToken cancellationToken)
    {
        try
        {
            string json = JsonSerializer.Serialize(migrated, _jsonOptions);
            await _fileLockHelper.WriteAllTextAtomicAsync(_settingsFilePath, json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }

    private static UiSettings ParseUiSettings(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("UI 設定には JSON オブジェクトが必要です。");
        }

        return document.RootElement.Deserialize<UiSettings>() ?? new UiSettings();
    }

    /// <summary>
    /// 旧 <c>settings.json</c>（<c>SettingsFileDocument</c> 形式またはルート直下形式）から UI 設定項目のみを安全に抽出します
    /// </summary>
    /// <param name="legacyJson">旧 <c>settings.json</c> の JSON 文字列</param>
    /// <param name="migrated">抽出された UI 設定</param>
    /// <returns>抽出に成功した場合は <see langword="true"/></returns>
    internal static bool TryParseLegacySettingsJson(string legacyJson, out UiSettings migrated)
    {
        migrated = new UiSettings();
        if (string.IsNullOrWhiteSpace(legacyJson))
        {
            return false;
        }

        using var document = JsonDocument.Parse(legacyJson);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        JsonElement targetElement;
        if (root.TryGetProperty("Settings", out JsonElement settingsElement)
            && settingsElement.ValueKind == JsonValueKind.Object)
        {
            targetElement = settingsElement;
        }
        else if (root.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.String))
        {
            // 旧キー・バリュー文字列辞書のみのファイルは UI 設定を含まない
            return false;
        }
        else
        {
            targetElement = root;
        }

        migrated = targetElement.Deserialize<UiSettings>() ?? new UiSettings();
        return true;
    }
}

/// <summary>
/// 非 DI 環境・単体テスト向けのインメモリ <see cref="IUiSettingsService"/> 実装
/// </summary>
internal sealed class InMemoryUiSettingsService : IUiSettingsService
{
    private readonly object _lock = new();
    private UiSettings _current;

    /// <summary>
    /// 初期設定を指定してインスタンスを初期化します
    /// </summary>
    /// <param name="initial">初期 UI 設定（未指定時は既定値）</param>
    public InMemoryUiSettingsService(UiSettings? initial = null)
    {
        _current = initial?.Clone() ?? new UiSettings();
    }

    /// <inheritdoc />
    public UiSettings LoadSettings()
    {
        lock (_lock)
        {
            return _current.Clone();
        }
    }

    /// <inheritdoc />
    public void SaveSettings(UiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_lock)
        {
            _current = settings.Clone();
        }
    }

    /// <inheritdoc />
    public Task<UiSettings> LoadSettingsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(LoadSettings());

    /// <inheritdoc />
    public Task SaveSettingsAsync(UiSettings settings, CancellationToken cancellationToken = default)
    {
        SaveSettings(settings);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void UpdateSettings(Action<UiSettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_lock)
        {
            UiSettings next = _current.Clone();
            update(next);
            _current = next.Clone();
        }
    }

    /// <inheritdoc />
    public Task UpdateSettingsAsync(Action<UiSettings> update, CancellationToken cancellationToken = default)
    {
        UpdateSettings(update);
        return Task.CompletedTask;
    }
}
