using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;

namespace AudioEffector.Infrastructure.Repository;

/// <summary>
/// OS ファイルロック（.lock）、一意一時ファイルによる原子的書き込み、および更新メタデータ比較を提供する共通ヘルパー
/// </summary>
public sealed class JsonFileLockHelper : IJsonFileLockHelper
{
    /// <summary>
    /// ロック取得待機の既定タイムアウト時間（5000ms）
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(5000);

    private const int MinRetryDelayMs = 10;
    private const int MaxRetryDelayMs = 35;
    private const int MaxMoveRetryCount = 10;
    private const int MaxMoveRetryDelayMs = 100;

    private static readonly object _inProcessLocksGate = new();
    private static readonly Dictionary<string, InProcessLockEntry> _inProcessLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly TimeSpan _defaultTimeout;

    /// <summary>
    /// 既定タイムアウト（5000ms）を使用する共有インスタンスを取得します
    /// </summary>
    public static JsonFileLockHelper Default { get; } = new();

    /// <summary>
    /// 指定された既定タイムアウトで <see cref="JsonFileLockHelper"/> を初期化します
    /// </summary>
    /// <param name="defaultTimeout">ロック取得の既定タイムアウト時間（未指定時は 5000ms）</param>
    public JsonFileLockHelper(TimeSpan? defaultTimeout = null)
    {
        TimeSpan resolved = defaultTimeout ?? DefaultTimeout;
        if (resolved <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(defaultTimeout), "タイムアウト時間は正の値を指定してください。");
        }

        _defaultTimeout = resolved;
    }

    /// <summary>
    /// 指定ファイルパスに対応するロックファイルパス（{filePath}.lock）を返します
    /// </summary>
    /// <param name="filePath">保護対象のデータファイルパス</param>
    /// <returns>ロックファイルパス</returns>
    public static string GetLockFilePath(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return $"{filePath}.lock";
    }

    /// <inheritdoc />
    public async Task<IDisposable> AcquireLockAsync(
        string filePath,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        TimeSpan effectiveTimeout = ResolveTimeout(timeout);
        string lockPath = GetLockFilePath(filePath);
        EnsureParentDirectoryExists(lockPath);
        string normalizedLockPath = NormalizeLockKey(lockPath);

        var stopwatch = Stopwatch.StartNew();
        InProcessLockEntry inProcessEntry = AcquireInProcessEntry(normalizedLockPath);
        bool enteredInProcess = false;

        try
        {
            enteredInProcess = await inProcessEntry.Semaphore
                .WaitAsync(effectiveTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (!enteredInProcess)
            {
                throw new FileLockTimeoutException(filePath, effectiveTimeout);
            }

            Exception? lastException = null;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (TryOpenLockHandle(lockPath, normalizedLockPath, inProcessEntry, out var handle, out var ioEx))
                {
                    return handle!;
                }

                lastException = ioEx;
                TimeSpan remaining = effectiveTimeout - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new FileLockTimeoutException(filePath, effectiveTimeout, lastException);
                }

                int jitterMs = Random.Shared.Next(MinRetryDelayMs, MaxRetryDelayMs);
                TimeSpan delay = remaining < TimeSpan.FromMilliseconds(jitterMs)
                    ? remaining
                    : TimeSpan.FromMilliseconds(jitterMs);

                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            ReleaseInProcessEntry(normalizedLockPath, inProcessEntry, releaseSemaphore: enteredInProcess);
            throw;
        }
    }

    /// <inheritdoc />
    public IDisposable AcquireLock(string filePath, TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        TimeSpan effectiveTimeout = ResolveTimeout(timeout);
        string lockPath = GetLockFilePath(filePath);
        EnsureParentDirectoryExists(lockPath);
        string normalizedLockPath = NormalizeLockKey(lockPath);

        var stopwatch = Stopwatch.StartNew();
        InProcessLockEntry inProcessEntry = AcquireInProcessEntry(normalizedLockPath);
        bool enteredInProcess = false;

        try
        {
            enteredInProcess = inProcessEntry.Semaphore.Wait(effectiveTimeout);
            if (!enteredInProcess)
            {
                throw new FileLockTimeoutException(filePath, effectiveTimeout);
            }

            Exception? lastException = null;

            while (true)
            {
                if (TryOpenLockHandle(lockPath, normalizedLockPath, inProcessEntry, out var handle, out var ioEx))
                {
                    return handle!;
                }

                lastException = ioEx;
                TimeSpan remaining = effectiveTimeout - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new FileLockTimeoutException(filePath, effectiveTimeout, lastException);
                }

                int jitterMs = Random.Shared.Next(MinRetryDelayMs, MaxRetryDelayMs);
                int sleepMs = (int)Math.Min(remaining.TotalMilliseconds, jitterMs);
                Thread.Sleep(Math.Max(1, sleepMs));
            }
        }
        catch
        {
            ReleaseInProcessEntry(normalizedLockPath, inProcessEntry, releaseSemaphore: enteredInProcess);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task WriteAllTextAtomicAsync(
        string filePath,
        string content,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(content);

        EnsureParentDirectoryExists(filePath);
        string tempPath = CreateUniqueTempFilePath(filePath);

        try
        {
            await File.WriteAllTextAsync(tempPath, content, cancellationToken).ConfigureAwait(false);
            await MoveFileWithRetryAsync(tempPath, filePath, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    /// <inheritdoc />
    public void WriteAllTextAtomic(string filePath, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(content);

        EnsureParentDirectoryExists(filePath);
        string tempPath = CreateUniqueTempFilePath(filePath);

        try
        {
            File.WriteAllText(tempPath, content);
            MoveFileWithRetry(tempPath, filePath);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    /// <inheritdoc />
    public FileMetadataSnapshot GetFileMetadata(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var info = new FileInfo(filePath);
        if (!info.Exists)
        {
            return FileMetadataSnapshot.Missing;
        }

        return new FileMetadataSnapshot(true, info.LastWriteTimeUtc, info.Length);
    }

    private TimeSpan ResolveTimeout(TimeSpan? timeout)
    {
        TimeSpan effectiveTimeout = timeout ?? _defaultTimeout;
        if (effectiveTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "タイムアウト時間は正の値を指定してください。");
        }

        return effectiveTimeout;
    }

    private static string CreateUniqueTempFilePath(string filePath)
    {
        return $"{filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
    }

    private static void EnsureParentDirectoryExists(string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static bool TryOpenLockHandle(
        string lockPath,
        string normalizedLockPath,
        InProcessLockEntry inProcessEntry,
        out FileLockHandle? handle,
        out IOException? ioException)
    {
        try
        {
            handle = new FileLockHandle(lockPath, normalizedLockPath, inProcessEntry);
            ioException = null;
            return true;
        }
        catch (IOException ex) when (ex is not DirectoryNotFoundException and not PathTooLongException and not FileNotFoundException)
        {
            handle = null;
            ioException = ex;
            return false;
        }
    }

    private static string NormalizeLockKey(string lockPath)
    {
        return Path.GetFullPath(lockPath);
    }

    private static InProcessLockEntry AcquireInProcessEntry(string normalizedLockPath)
    {
        lock (_inProcessLocksGate)
        {
            if (!_inProcessLocks.TryGetValue(normalizedLockPath, out var entry))
            {
                entry = new InProcessLockEntry();
                _inProcessLocks[normalizedLockPath] = entry;
            }

            entry.RefCount++;
            return entry;
        }
    }

    private static void ReleaseInProcessEntry(string normalizedLockPath, InProcessLockEntry entry, bool releaseSemaphore)
    {
        if (releaseSemaphore)
        {
            entry.Semaphore.Release();
        }

        bool shouldDispose = false;
        lock (_inProcessLocksGate)
        {
            entry.RefCount--;
            if (entry.RefCount == 0)
            {
                _inProcessLocks.Remove(normalizedLockPath);
                shouldDispose = true;
            }
        }

        if (shouldDispose)
        {
            entry.Semaphore.Dispose();
        }
    }

    private static async Task MoveFileWithRetryAsync(string tempPath, string targetPath, CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(tempPath, targetPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < MaxMoveRetryCount && IsTransientMoveException(ex))
            {
                await Task.Delay(GetMoveRetryDelayMs(attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void MoveFileWithRetry(string tempPath, string targetPath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(tempPath, targetPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < MaxMoveRetryCount && IsTransientMoveException(ex))
            {
                Thread.Sleep(GetMoveRetryDelayMs(attempt));
            }
        }
    }

    private static int GetMoveRetryDelayMs(int attempt)
    {
        int baseDelayMs = Math.Min(MaxMoveRetryDelayMs, MinRetryDelayMs * (attempt + 1));
        int jitterMs = Random.Shared.Next(0, MinRetryDelayMs);
        return Math.Min(MaxMoveRetryDelayMs, baseDelayMs + jitterMs);
    }

    private static bool IsTransientMoveException(Exception ex)
    {
        return ex is IOException and not DirectoryNotFoundException and not PathTooLongException
            || ex is UnauthorizedAccessException;
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch
        {
            // 一時ファイル削除失敗時は元の例外を優先する
        }
    }

    private sealed class InProcessLockEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int RefCount { get; set; }
    }

    private sealed class FileLockHandle : IDisposable
    {
        private FileStream? _stream;
        private string? _normalizedLockPath;
        private InProcessLockEntry? _inProcessEntry;

        public FileLockHandle(string lockPath, string normalizedLockPath, InProcessLockEntry inProcessEntry)
        {
            _stream = new FileStream(
                lockPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 1,
                FileOptions.None);
            _normalizedLockPath = normalizedLockPath;
            _inProcessEntry = inProcessEntry;
        }

        public void Dispose()
        {
            FileStream? stream = Interlocked.Exchange(ref _stream, null);
            InProcessLockEntry? entry = Interlocked.Exchange(ref _inProcessEntry, null);
            string? lockPath = Interlocked.Exchange(ref _normalizedLockPath, null);
            if (stream is null && entry is null)
            {
                return;
            }

            try
            {
                stream?.Dispose();
            }
            finally
            {
                if (entry is not null && lockPath is not null)
                {
                    ReleaseInProcessEntry(lockPath, entry, releaseSemaphore: true);
                }
            }
        }
    }
}
