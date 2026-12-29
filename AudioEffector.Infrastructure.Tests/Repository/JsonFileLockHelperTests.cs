using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.Repository;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// JsonFileLockHelperのプロセス間ロック取得、タイムアウト、原子的書き込み、およびメタデータ検知を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class JsonFileLockHelperTests : IDisposable
{
    // CI 並列実行・カバレッジ計装・並列ワークツリー高負荷下の OS ファイルロック競合や I/O 遅延を吸収するための待機上限
    private static readonly TimeSpan HighLoadLockTimeout = TimeSpan.FromSeconds(15);

    private readonly string _tempDirectory;
    private readonly string _targetFilePath;

    public JsonFileLockHelperTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_FileLock", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _targetFilePath = Path.Combine(_tempDirectory, "sample.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // クリーンアップエラーは無視
        }
    }

    /// <summary>
    /// ロックファイルが未保持の状態では、非同期ロック取得と解放が正常に完了することを検証します。
    /// </summary>
    [Fact]
    public async Task AcquireLockAsync_ロック未保持時_正常にロック取得および解放できること()
    {
        // Arrange
        var sut = new JsonFileLockHelper(HighLoadLockTimeout);

        // Act
        using (IDisposable firstLock = await sut.AcquireLockAsync(_targetFilePath))
        {
            Assert.NotNull(firstLock);
            Assert.True(File.Exists(JsonFileLockHelper.GetLockFilePath(_targetFilePath)));
        }

        using IDisposable secondLock = await sut.AcquireLockAsync(_targetFilePath);

        // Assert
        Assert.NotNull(secondLock);
    }

    /// <summary>
    /// 先行ロックが短時間で解放される場合、待機側がリトライによってロックを取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task AcquireLockAsync_別ハンドルがロック保持中に解放された場合_リトライ後に取得できること()
    {
        // Arrange
        var sut = new JsonFileLockHelper(HighLoadLockTimeout);
        IDisposable firstLock = await sut.AcquireLockAsync(_targetFilePath);

        // Act
        Task releaseTask = Task.Run(async () =>
        {
            await Task.Delay(80);
            firstLock.Dispose();
        });

        using IDisposable secondLock = await sut.AcquireLockAsync(_targetFilePath);
        await releaseTask;

        // Assert
        Assert.NotNull(secondLock);
    }

    /// <summary>
    /// ロックファイルが保持され続けた場合、非同期取得がFileLockTimeoutExceptionを送出することを検証します。
    /// </summary>
    [Fact]
    public async Task AcquireLockAsync_ロックが保持され続けた場合_FileLockTimeoutExceptionが送出されること()
    {
        // Arrange
        var sut = new JsonFileLockHelper(TimeSpan.FromMilliseconds(150));
        using IDisposable heldLock = await sut.AcquireLockAsync(_targetFilePath);

        // Act
        var ex = await Assert.ThrowsAsync<FileLockTimeoutException>(() => sut.AcquireLockAsync(_targetFilePath));

        // Assert
        Assert.Equal(_targetFilePath, ex.FilePath);
        Assert.Equal(TimeSpan.FromMilliseconds(150), ex.Timeout);
    }

    /// <summary>
    /// ロックファイルが保持され続けた場合、同期取得がFileLockTimeoutExceptionを送出することを検証します。
    /// </summary>
    [Fact]
    public void AcquireLock_ロックが保持され続けた場合_FileLockTimeoutExceptionが送出されること()
    {
        // Arrange
        var sut = new JsonFileLockHelper(TimeSpan.FromMilliseconds(150));
        using IDisposable heldLock = sut.AcquireLock(_targetFilePath);

        // Act
        var ex = Assert.Throws<FileLockTimeoutException>(() => sut.AcquireLock(_targetFilePath));

        // Assert
        Assert.Equal(_targetFilePath, ex.FilePath);
        Assert.Equal(TimeSpan.FromMilliseconds(150), ex.Timeout);
    }

    /// <summary>
    /// ロック待機中にキャンセレーショントークンがキャンセルされた場合、OperationCanceledExceptionが送出されることを検証します。
    /// </summary>
    [Fact]
    public async Task AcquireLockAsync_待機中にキャンセルされた場合_OperationCanceledExceptionが送出されること()
    {
        // Arrange
        var sut = new JsonFileLockHelper(TimeSpan.FromSeconds(5));
        using IDisposable heldLock = await sut.AcquireLockAsync(_targetFilePath);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.AcquireLockAsync(_targetFilePath, cancellationToken: cts.Token));
    }

    /// <summary>
    /// 複数タスクから原子的書き込みを並行実行しても一時ファイルが残存せず、有効なファイル内容が保たれることを検証します。
    /// </summary>
    [Fact]
    public async Task WriteAllTextAtomicAsync_並行書き込み時_一時ファイルが残存せず有効なファイルが維持されること()
    {
        // Arrange
        var sut = new JsonFileLockHelper(HighLoadLockTimeout);
        const int writerCount = 12;

        // Act
        Task[] tasks = Enumerable.Range(0, writerCount)
            .Select(async i =>
            {
                using IDisposable fileLock = await sut.AcquireLockAsync(_targetFilePath);
                await sut.WriteAllTextAtomicAsync(_targetFilePath, $"{{\"writer\":{i}}}");
            })
            .ToArray();

        await Task.WhenAll(tasks);

        // Assert
        Assert.True(File.Exists(_targetFilePath));
        string finalText = await File.ReadAllTextAsync(_targetFilePath);
        Assert.StartsWith("{\"writer\":", finalText);
        string[] leftoverTemps = Directory.GetFiles(_tempDirectory, "*.tmp");
        Assert.Empty(leftoverTemps);
    }

    /// <summary>
    /// ファイルの作成・内容更新・削除に応じてGetFileMetadataのスナップショットが変化することを検証します。
    /// </summary>
    [Fact]
    public async Task GetFileMetadata_ファイル作成と更新と削除_メタデータ変化が正確に検知されること()
    {
        // Arrange
        var sut = new JsonFileLockHelper();

        // Act
        FileMetadataSnapshot beforeCreate = sut.GetFileMetadata(_targetFilePath);

        await sut.WriteAllTextAtomicAsync(_targetFilePath, "{\"v\":1}");
        FileMetadataSnapshot afterCreate = sut.GetFileMetadata(_targetFilePath);

        await sut.WriteAllTextAtomicAsync(_targetFilePath, "{\"v\":123456}");
        FileMetadataSnapshot afterUpdate = sut.GetFileMetadata(_targetFilePath);

        File.Delete(_targetFilePath);
        FileMetadataSnapshot afterDelete = sut.GetFileMetadata(_targetFilePath);

        // Assert
        Assert.False(beforeCreate.Exists);
        Assert.Equal(FileMetadataSnapshot.Missing, beforeCreate);

        Assert.True(afterCreate.Exists);
        Assert.True(afterCreate.Length > 0);
        Assert.NotEqual(beforeCreate, afterCreate);

        Assert.True(afterUpdate.Exists);
        Assert.NotEqual(afterCreate, afterUpdate);

        Assert.False(afterDelete.Exists);
        Assert.Equal(FileMetadataSnapshot.Missing, afterDelete);
    }

    /// <summary>
    /// 複数のJsonFileLockHelperインスタンスから同一ファイルへ高並行でロック取得しても、プロセス内FIFOゲートによりタイムアウトせず排他直列実行されることを検証します。
    /// </summary>
    [Fact]
    public async Task AcquireLockAsync_複数インスタンスから高並行取得時_FIFO排他によりタイムアウトせず全タスクが直列実行されること()
    {
        // Arrange
        const int workerCount = 32;
        int activeCount = 0;
        int maxObservedConcurrency = 0;
        int completedCount = 0;

        // Act
        Task[] tasks = Enumerable.Range(0, workerCount)
            .Select(async i =>
            {
                var helper = new JsonFileLockHelper(HighLoadLockTimeout);
                string targetPath = i % 2 == 0 ? _targetFilePath : _targetFilePath.ToUpperInvariant();
                using IDisposable fileLock = await helper.AcquireLockAsync(targetPath);

                int current = Interlocked.Increment(ref activeCount);
                int observedMax;
                do
                {
                    observedMax = Volatile.Read(ref maxObservedConcurrency);
                    if (current <= observedMax)
                    {
                        break;
                    }
                }
                while (Interlocked.CompareExchange(ref maxObservedConcurrency, current, observedMax) != observedMax);

                Interlocked.Increment(ref completedCount);
                Interlocked.Decrement(ref activeCount);
            })
            .ToArray();

        await Task.WhenAll(tasks);

        // Assert
        Assert.Equal(workerCount, completedCount);
        Assert.Equal(1, maxObservedConcurrency);
    }

    /// <summary>
    /// JsonFileLockHelperを介さない外部FileStream（別プロセス相当）がロックファイルを保持している場合、
    /// 解放後はリトライで取得でき、保持継続時はFileLockTimeoutExceptionが送出されることを検証します。
    /// </summary>
    [Fact]
    public async Task AcquireLockAsync_外部ハンドルがロックファイルを保持している場合_解放後に取得でき保持継続時はタイムアウトすること()
    {
        // Arrange
        string lockPath = JsonFileLockHelper.GetLockFilePath(_targetFilePath);
        var retryHelper = new JsonFileLockHelper(HighLoadLockTimeout);
        var shortTimeoutHelper = new JsonFileLockHelper(TimeSpan.FromMilliseconds(150));

        // Act 1: 外部ハンドルが短時間で解放されるケース
        using (var externalReleaseLock = new FileStream(
            lockPath,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            FileOptions.None))
        {
            Task releaseTask = Task.Run(async () =>
            {
                await Task.Delay(80);
                externalReleaseLock.Dispose();
            });

            using (IDisposable acquiredAfterRelease = await retryHelper.AcquireLockAsync(_targetFilePath))
            {
                Assert.NotNull(acquiredAfterRelease);
            }

            await releaseTask;
        }

        // Act 2: 外部ハンドルが保持され続けるケース
        using var externalHeldLock = new FileStream(
            lockPath,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            FileOptions.None);

        var ex = await Assert.ThrowsAsync<FileLockTimeoutException>(() => shortTimeoutHelper.AcquireLockAsync(_targetFilePath));

        // Assert
        Assert.Equal(_targetFilePath, ex.FilePath);
        Assert.Equal(TimeSpan.FromMilliseconds(150), ex.Timeout);
        Assert.NotNull(ex.InnerException);
    }

    /// <summary>
    /// 同一ロックハンドルに対して複数スレッドから並行にDisposeを呼び出しても、
    /// 二重解放例外やデッドロックが発生せず後続が正常にロックを再取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task AcquireLockAsync_同一ハンドルを並行で複数回Disposeした場合_二重解放やデッドロックなく後続がロック取得できること()
    {
        // Arrange
        var sut = new JsonFileLockHelper(HighLoadLockTimeout);
        const int iterations = 20;
        const int concurrentDisposers = 8;

        // Act & Assert
        for (int i = 0; i < iterations; i++)
        {
            using (IDisposable handle = await sut.AcquireLockAsync(_targetFilePath))
            {
                using var startGate = new ManualResetEventSlim(false);
                Task[] disposeTasks = Enumerable.Range(0, concurrentDisposers)
                    .Select(_ => Task.Run(() =>
                    {
                        startGate.Wait();
                        handle.Dispose();
                    }))
                    .ToArray();

                startGate.Set();
                await Task.WhenAll(disposeTasks);
            }

            using IDisposable nextHandle = await sut.AcquireLockAsync(_targetFilePath);
            Assert.NotNull(nextHandle);
        }
    }
}
