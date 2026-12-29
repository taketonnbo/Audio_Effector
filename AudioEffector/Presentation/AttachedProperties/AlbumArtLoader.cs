using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using AudioEffector.Application.Common;

namespace AudioEffector.Presentation.AttachedProperties;

/// <summary>
/// アルバムアートを非同期で読み込み、3階層キャッシュ（L1 O(1) LRUメモリキャッシュ → L2 サムネイルディスクキャッシュ → L3 TagLib抽出）および並列度上限・キャンセル・インフライト共有を提供するWPF添付プロパティクラス
/// </summary>
public static class AlbumArtLoader
{
    /// <summary>L1 メモリキャッシュの既定上限件数</summary>
    public const int DefaultMaxCacheSize = 400;

    /// <summary>同時画像デコード・ディスク I/O の既定上限数</summary>
    public const int DefaultMaxConcurrency = 4;

    /// <summary>サムネイルの既定デコード幅（ピクセル・下限バケット）</summary>
    public const int ThumbnailDecodePixelWidth = 150;

    /// <summary>中〜大サイズ・高 DPI 表示向けの高解像度バケット幅（ピクセル）</summary>
    public const int HighResolutionBucketWidth = 300;

    /// <summary>特大サイズ・高 DPI 表示向けの最高解像度バケット幅（ピクセル・上限バケット）</summary>
    public const int ExtraHighResolutionBucketWidth = 440;

    /// <summary>L2 ディスクキャッシュ保存時の JPEG 品質（0〜100）</summary>
    public const int ThumbnailJpegQuality = 90;

    private static readonly object CacheLock = new();
    private static readonly object ConcurrencyLock = new();
    private static readonly Dictionary<CacheKey, LinkedListNode<CacheEntry>> CacheMap = new();
    private static readonly LinkedList<CacheEntry> LruList = new();
    private static readonly ConcurrentDictionary<CacheKey, InFlightLoad> InFlightLoads = new();
    private static readonly ConditionalWeakTable<Image, ImageLoadState> ImageStates = new();
    private static IAlbumArtDiskCache? _diskCache;
    private static int _maxCacheSize = DefaultMaxCacheSize;
    private static int _maxConcurrency = DefaultMaxConcurrency;
    private static SemaphoreSlim _decodeSemaphore = new(DefaultMaxConcurrency, DefaultMaxConcurrency);

    private readonly struct CacheKey : IEquatable<CacheKey>
    {
        public string Path { get; }
        public int DecodePixelWidth { get; }

        public CacheKey(string path, int decodePixelWidth)
        {
            Path = path;
            DecodePixelWidth = decodePixelWidth;
        }

        public bool Equals(CacheKey other) =>
            DecodePixelWidth == other.DecodePixelWidth &&
            string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);

        public override bool Equals(object? obj) => obj is CacheKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Path), DecodePixelWidth);
    }

    private readonly record struct CacheEntry(CacheKey Key, BitmapImage Image);

    private sealed class ImageLoadState
    {
        public CancellationTokenSource? CurrentCts { get; set; }
        public bool IsLifecycleSubscribed { get; set; }
        public bool WasCancelledOnUnload { get; set; }
        public int LastRequestedDecodePixelWidth { get; set; }
    }

    private sealed class InFlightLoad : IDisposable
    {
        private readonly object _gate = new();
        private CancellationTokenSource? _internalCts;
        private Task<BitmapImage?>? _task;
        private int _waiterCount;
        private bool _completed;
        private bool _cancelled;

        public bool TryAddWaiterAndGetTask(
            CacheKey cacheKey,
            Func<InFlightLoad, CacheKey, CancellationToken, Task<BitmapImage?>> loadFactory,
            out Task<BitmapImage?> task)
        {
            lock (_gate)
            {
                if (_completed || _cancelled)
                {
                    task = null!;
                    return false;
                }

                _waiterCount++;
                if (_task is null)
                {
                    _internalCts = new CancellationTokenSource();
                    _task = loadFactory(this, cacheKey, _internalCts.Token);
                }

                task = _task;
                return true;
            }
        }

        public void ReleaseWaiter()
        {
            lock (_gate)
            {
                if (_waiterCount > 0)
                {
                    _waiterCount--;
                }

                if (!_completed && !_cancelled && _waiterCount == 0)
                {
                    _cancelled = true;
                    _internalCts?.Cancel();
                }
            }
        }

        public void CompleteAndDispose()
        {
            Dispose();
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_completed)
                {
                    return;
                }

                _completed = true;
                _internalCts?.Dispose();
                _internalCts = null;
            }
        }
    }

    /// <summary>
    /// テスト用フック：音声ファイルからの埋め込み画像バイト列抽出処理を差し替えます（通常時は null で TagLib を使用）
    /// </summary>
    internal static Func<string, byte[]?>? RawPictureExtractorOverride { get; set; }

    /// <summary>
    /// 同時画像デコード数の上限を取得または設定します（主に単体テスト用）
    /// </summary>
    internal static int MaxConcurrency
    {
        get
        {
            lock (ConcurrencyLock)
            {
                return _maxConcurrency;
            }
        }
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            lock (ConcurrencyLock)
            {
                if (_maxConcurrency == value)
                {
                    return;
                }

                _maxConcurrency = value;
                _decodeSemaphore = new SemaphoreSlim(value, value);
            }
        }
    }

    /// <summary>
    /// 現在進行中のインフライト読み込みエントリ数を取得します（テスト検証用）
    /// </summary>
    internal static int InFlightLoadCount => InFlightLoads.Count;

    private static SemaphoreSlim GetCurrentSemaphore()
    {
        lock (ConcurrencyLock)
        {
            return _decodeSemaphore;
        }
    }

    /// <summary>
    /// L1 メモリキャッシュの上限件数を取得または設定します（主に単体テスト用）
    /// </summary>
    internal static int MaxMemoryCacheSize
    {
        get
        {
            lock (CacheLock)
            {
                return _maxCacheSize;
            }
        }
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            lock (CacheLock)
            {
                _maxCacheSize = value;
                EvictOverflowLocked();
            }
        }
    }

    /// <summary>
    /// サムネイルディスクキャッシュ実装を登録します（DI 初期化時に呼び出します）
    /// </summary>
    /// <param name="diskCache">ディスクキャッシュ抽象（無効化する場合は <c>null</c>）</param>
    public static void ConfigureDiskCache(IAlbumArtDiskCache? diskCache)
    {
        lock (CacheLock)
        {
            _diskCache = diskCache;
        }
    }

    /// <summary>
    /// L1 メモリキャッシュをすべてクリアします
    /// </summary>
    public static void ClearMemoryCache()
    {
        lock (CacheLock)
        {
            CacheMap.Clear();
            LruList.Clear();
        }
    }

    /// <summary>
    /// L1 メモリキャッシュ内の現在の登録件数を取得します（テスト検証用）
    /// </summary>
    internal static int MemoryCacheCount
    {
        get
        {
            lock (CacheLock)
            {
                return CacheMap.Count;
            }
        }
    }

    /// <summary>
    /// 指定キー（既定解像度バケット）が L1 メモリキャッシュに存在するかどうかを返します（テスト検証用）
    /// </summary>
    /// <param name="path">確認対象のファイルパス</param>
    /// <returns>キャッシュに存在する場合は <c>true</c>、それ以外は <c>false</c></returns>
    internal static bool ContainsInMemoryCache(string path) =>
        ContainsInMemoryCache(path, ThumbnailDecodePixelWidth);

    /// <summary>
    /// 指定パスおよびデコード幅バケットが L1 メモリキャッシュに存在するかどうかを返します（テスト検証用）
    /// </summary>
    /// <param name="path">確認対象のファイルパス</param>
    /// <param name="decodePixelWidth">確認対象のデコード幅（ピクセル）</param>
    /// <returns>キャッシュに存在する場合は <c>true</c>、それ以外は <c>false</c></returns>
    internal static bool ContainsInMemoryCache(string path, int decodePixelWidth)
    {
        var key = new CacheKey(path, NormalizeDecodePixelWidth(decodePixelWidth));
        lock (CacheLock)
        {
            return CacheMap.ContainsKey(key);
        }
    }

    /// <summary>
    /// 要求デコード幅を既定の解像度バケット（150 / 300 / 440）へ正規化します
    /// </summary>
    /// <param name="requestedWidth">要求デコード幅（0 以下は既定バケット）</param>
    /// <returns>正規化後のデコード幅バケット（ピクセル）</returns>
    public static int NormalizeDecodePixelWidth(int requestedWidth)
    {
        if (requestedWidth <= ThumbnailDecodePixelWidth)
        {
            return ThumbnailDecodePixelWidth;
        }

        if (requestedWidth <= HighResolutionBucketWidth)
        {
            return HighResolutionBucketWidth;
        }

        return ExtraHighResolutionBucketWidth;
    }

    /// <summary>
    /// 論理表示幅（DIP）と DPI スケールから適切なデコード解像度バケット（150 / 300 / 440）を算出します
    /// </summary>
    /// <param name="displayWidthDip">表示領域の論理幅（DIP）</param>
    /// <param name="dpiScale">DPI スケール倍率（1.0 = 100%）</param>
    /// <returns>算出したデコード幅バケット（ピクセル）</returns>
    public static int ResolveDecodePixelWidth(double displayWidthDip, double dpiScale = 1.0)
    {
        if (!double.IsFinite(displayWidthDip) || displayWidthDip <= 0)
        {
            return ThumbnailDecodePixelWidth;
        }

        double effectiveDpi = double.IsFinite(dpiScale) && dpiScale > 0 ? dpiScale : 1.0;
        double physicalPixels = displayWidthDip * effectiveDpi;
        if (!double.IsFinite(physicalPixels) || physicalPixels >= ExtraHighResolutionBucketWidth)
        {
            return ExtraHighResolutionBucketWidth;
        }

        return NormalizeDecodePixelWidth((int)Math.Ceiling(physicalPixels));
    }

    /// <summary>
    /// 画像のソースパスを指定する添付プロパティ。
    /// このプロパティにパスを設定すると、自動的に非同期読み込みが開始されます。
    /// </summary>
    public static readonly DependencyProperty SourcePathProperty =
        DependencyProperty.RegisterAttached(
            "SourcePath",
            typeof(string),
            typeof(AlbumArtLoader),
            new PropertyMetadata(null, OnSourcePathChanged));

    /// <summary>
    /// SourcePath添付プロパティの値を取得します
    /// </summary>
    /// <param name="obj">対象のDependencyObject</param>
    /// <returns>ファイルパス文字列</returns>
    public static string? GetSourcePath(DependencyObject obj)
    {
        return (string?)obj.GetValue(SourcePathProperty);
    }

    /// <summary>
    /// SourcePath添付プロパティの値を設定します
    /// </summary>
    /// <param name="obj">対象のDependencyObject</param>
    /// <param name="value">設定するファイルパス文字列</param>
    public static void SetSourcePath(DependencyObject obj, string? value)
    {
        obj.SetValue(SourcePathProperty, value);
    }

    /// <summary>
    /// サムネイルの要求デコード幅（ピクセル）を指定する添付プロパティ。
    /// 未指定（0以下）の場合は既定の <see cref="ThumbnailDecodePixelWidth"/>（150px）が使用され、指定値は解像度バケット（150 / 300 / 440）へ正規化されます。
    /// </summary>
    public static readonly DependencyProperty DecodePixelWidthProperty =
        DependencyProperty.RegisterAttached(
            "DecodePixelWidth",
            typeof(int),
            typeof(AlbumArtLoader),
            new PropertyMetadata(0, OnDecodePixelWidthChanged));

    /// <summary>
    /// DecodePixelWidth添付プロパティの値を取得します
    /// </summary>
    /// <param name="obj">対象のDependencyObject</param>
    /// <returns>要求デコード幅（ピクセル）</returns>
    public static int GetDecodePixelWidth(DependencyObject obj)
    {
        return (int)obj.GetValue(DecodePixelWidthProperty);
    }

    /// <summary>
    /// DecodePixelWidth添付プロパティの値を設定します
    /// </summary>
    /// <param name="obj">対象のDependencyObject</param>
    /// <param name="value">設定する要求デコード幅（ピクセル）</param>
    public static void SetDecodePixelWidth(DependencyObject obj, int value)
    {
        obj.SetValue(DecodePixelWidthProperty, value);
    }

    private static int ResolveEffectiveDecodePixelWidth(Image image) =>
        NormalizeDecodePixelWidth(GetDecodePixelWidth(image));

    private static BitmapImage? _defaultImage;

    private static BitmapImage? GetDefaultImage()
    {
        if (_defaultImage == null)
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/Images/default_now_playing_bg.png");
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = uri;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                _defaultImage = bitmap;
            }
            catch
            {
                // Silent fail
            }
        }
        return _defaultImage;
    }

    private static void OnSourcePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
        {
            return;
        }

        var state = ImageStates.GetOrCreateValue(image);
        EnsureLifecycleHandlersSubscribed(image, state);
        CancelPendingLoad(state, markCancelledOnUnload: false);

        string? path = e.NewValue as string;

        if (string.IsNullOrEmpty(path))
        {
            state.LastRequestedDecodePixelWidth = 0;
            image.Source = GetDefaultImage();
            return;
        }

        int decodeWidth = ResolveEffectiveDecodePixelWidth(image);
        state.LastRequestedDecodePixelWidth = decodeWidth;
        var cacheKey = new CacheKey(path, decodeWidth);

        // L1: メモリキャッシュ参照（UIスレッド即時ヒット）
        if (TryGetFromMemoryCache(cacheKey, out var cachedImage))
        {
            image.Source = cachedImage;
            return;
        }

        StartImageLoadAsync(image, state, path, decodeWidth, keepExistingSourceWhileLoading: false);
    }

    private static void OnDecodePixelWidthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
        {
            return;
        }

        string? path = GetSourcePath(image);
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var state = ImageStates.GetOrCreateValue(image);
        EnsureLifecycleHandlersSubscribed(image, state);

        int newDecodeWidth = ResolveEffectiveDecodePixelWidth(image);
        if (state.LastRequestedDecodePixelWidth == newDecodeWidth &&
            (state.CurrentCts is not null || image.Source is not null))
        {
            return;
        }

        CancelPendingLoad(state, markCancelledOnUnload: false);
        state.LastRequestedDecodePixelWidth = newDecodeWidth;
        var cacheKey = new CacheKey(path, newDecodeWidth);

        if (TryGetFromMemoryCache(cacheKey, out var cachedImage))
        {
            image.Source = cachedImage;
            return;
        }

        // 同一パスの解像度切替時は既存の表示画像を維持したままバックグラウンドで高解像度版へ差し替える
        StartImageLoadAsync(image, state, path, newDecodeWidth, keepExistingSourceWhileLoading: image.Source is not null);
    }

    private static void EnsureLifecycleHandlersSubscribed(Image image, ImageLoadState state)
    {
        if (state.IsLifecycleSubscribed)
        {
            return;
        }

        state.IsLifecycleSubscribed = true;
        image.Unloaded += OnImageUnloaded;
        image.Loaded += OnImageLoaded;
    }

    private static void OnImageUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image image && ImageStates.TryGetValue(image, out var state))
        {
            CancelPendingLoad(state, markCancelledOnUnload: true);
        }
    }

    private static void OnImageLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Image image || !ImageStates.TryGetValue(image, out var state))
        {
            return;
        }

        if (!state.WasCancelledOnUnload)
        {
            return;
        }

        state.WasCancelledOnUnload = false;
        string? path = GetSourcePath(image);
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        int decodeWidth = ResolveEffectiveDecodePixelWidth(image);
        state.LastRequestedDecodePixelWidth = decodeWidth;
        var cacheKey = new CacheKey(path, decodeWidth);

        if (TryGetFromMemoryCache(cacheKey, out var cachedImage))
        {
            image.Source = cachedImage;
            return;
        }

        CancelPendingLoad(state, markCancelledOnUnload: false);
        StartImageLoadAsync(image, state, path, decodeWidth, keepExistingSourceWhileLoading: false);
    }

    private static void CancelPendingLoad(ImageLoadState state, bool markCancelledOnUnload)
    {
        var pendingCts = state.CurrentCts;
        state.CurrentCts = null;

        if (pendingCts is null)
        {
            if (!markCancelledOnUnload)
            {
                state.WasCancelledOnUnload = false;
            }
            return;
        }

        state.WasCancelledOnUnload = markCancelledOnUnload;
        try
        {
            pendingCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 完了直後の破棄競合を安全に無視
        }
    }

    private static async void StartImageLoadAsync(
        Image image,
        ImageLoadState state,
        string path,
        int decodePixelWidth,
        bool keepExistingSourceWhileLoading)
    {
        if (!keepExistingSourceWhileLoading)
        {
            // Set placeholder while loading
            image.Source = GetDefaultImage();
        }

        var cts = new CancellationTokenSource();
        state.CurrentCts = cts;
        state.WasCancelledOnUnload = false;

        try
        {
            var loadedImage = await LoadImageAsync(path, decodePixelWidth, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (GetSourcePath(image) == path && ResolveEffectiveDecodePixelWidth(image) == decodePixelWidth)
            {
                image.Source = loadedImage ?? GetDefaultImage();
            }
        }
        catch (OperationCanceledException)
        {
            // SourcePath/DecodePixelWidth変更またはUnloadedによる意図的なキャンセル
        }
        catch
        {
            if (!cts.IsCancellationRequested &&
                GetSourcePath(image) == path &&
                ResolveEffectiveDecodePixelWidth(image) == decodePixelWidth)
            {
                image.Source = GetDefaultImage();
            }
        }
        finally
        {
            if (ReferenceEquals(state.CurrentCts, cts))
            {
                state.CurrentCts = null;
            }

            cts.Dispose();
        }
    }

    /// <summary>
    /// 3階層キャッシュ（L1メモリ → L2ディスク → L3音声ファイル抽出）を用いて既定解像度（150px）のサムネイル画像を非同期読み込みします
    /// </summary>
    /// <param name="path">対象の音声ファイルパス</param>
    /// <param name="cancellationToken">読み込みを中断するためのキャンセルトークン</param>
    /// <returns>Freeze済みの <see cref="BitmapImage"/>（取得できない場合は <c>null</c>）</returns>
    internal static Task<BitmapImage?> LoadImageAsync(string path, CancellationToken cancellationToken = default) =>
        LoadImageAsync(path, ThumbnailDecodePixelWidth, cancellationToken);

    /// <summary>
    /// 3階層キャッシュ（L1メモリ → L2ディスク → L3音声ファイル抽出）を用いて指定解像度バケットのサムネイル画像を非同期読み込みします
    /// </summary>
    /// <param name="path">対象の音声ファイルパス</param>
    /// <param name="decodePixelWidth">要求デコード幅（ピクセル。解像度バケット 150 / 300 / 440 へ正規化されます）</param>
    /// <param name="cancellationToken">読み込みを中断するためのキャンセルトークン</param>
    /// <returns>Freeze済みの <see cref="BitmapImage"/>（取得できない場合は <c>null</c>）</returns>
    internal static async Task<BitmapImage?> LoadImageAsync(
        string path,
        int decodePixelWidth,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();

        int effectiveDecodeWidth = NormalizeDecodePixelWidth(decodePixelWidth);
        var cacheKey = new CacheKey(path, effectiveDecodeWidth);

        if (TryGetFromMemoryCache(cacheKey, out var memoryHit))
        {
            return memoryHit;
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (TryGetFromMemoryCache(cacheKey, out var cached))
            {
                return cached;
            }

            var entry = InFlightLoads.GetOrAdd(cacheKey, static _ => new InFlightLoad());
            if (!entry.TryAddWaiterAndGetTask(cacheKey, StartInFlightLoadAsync, out var sharedTask))
            {
                InFlightLoads.TryRemove(new KeyValuePair<CacheKey, InFlightLoad>(cacheKey, entry));
                continue;
            }

            try
            {
                return await sharedTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                entry.ReleaseWaiter();
            }
        }
    }

    private static Task<BitmapImage?> StartInFlightLoadAsync(
        InFlightLoad entry,
        CacheKey cacheKey,
        CancellationToken internalToken)
    {
        return Task.Run(async () =>
        {
            try
            {
                return await LoadImageCoreAsync(cacheKey, internalToken).ConfigureAwait(false);
            }
            finally
            {
                InFlightLoads.TryRemove(new KeyValuePair<CacheKey, InFlightLoad>(cacheKey, entry));
                entry.CompleteAndDispose();
            }
        });
    }

    private static async Task<BitmapImage?> LoadImageCoreAsync(CacheKey cacheKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // バックグラウンドスレッド開始時にもう一度 L1 を確認
        if (TryGetFromMemoryCache(cacheKey, out var hit))
        {
            return hit;
        }

        SemaphoreSlim semaphore = GetCurrentSemaphore();
        await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // セマフォ待機中に別経路で L1 に登録された場合を再確認
            if (TryGetFromMemoryCache(cacheKey, out var hitAfterWait))
            {
                return hitAfterWait;
            }

            IAlbumArtDiskCache? diskCache;
            lock (CacheLock)
            {
                diskCache = _diskCache;
            }

            string path = cacheKey.Path;
            int decodeWidth = cacheKey.DecodePixelWidth;

            // L2: サムネイルディスクキャッシュ参照
            if (diskCache is not null)
            {
                byte[]? cachedBytes = diskCache.TryGetThumbnailBytes(path, decodeWidth);
                cancellationToken.ThrowIfCancellationRequested();
                if (cachedBytes is { Length: > 0 })
                {
                    BitmapImage? decodedFromDisk = DecodeBitmapFromBytes(cachedBytes, decodePixelWidth: null);
                    if (decodedFromDisk is not null)
                    {
                        AddToMemoryCache(cacheKey, decodedFromDisk);
                        return decodedFromDisk;
                    }

                    // 破損キャッシュを安全に削除して L3 へフォールバック
                    diskCache.DeleteThumbnail(path, decodeWidth);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            // L3: 音声ファイルから埋め込み画像を抽出・縮小デコードし、L2 ディスクキャッシュへ保存
            byte[]? rawPictureBytes = ExtractRawPictureBytes(path);
            cancellationToken.ThrowIfCancellationRequested();
            if (rawPictureBytes is null || rawPictureBytes.Length == 0)
            {
                return null;
            }

            BitmapImage? decodedFromAudio = DecodeBitmapFromBytes(rawPictureBytes, decodeWidth);
            if (decodedFromAudio is null)
            {
                return null;
            }

            if (diskCache is not null)
            {
                byte[]? jpegBytes = EncodeJpegThumbnailBytes(decodedFromAudio);
                if (jpegBytes is { Length: > 0 })
                {
                    diskCache.SaveThumbnailBytes(path, decodeWidth, jpegBytes);
                }
            }

            AddToMemoryCache(cacheKey, decodedFromAudio);
            return decodedFromAudio;
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static byte[]? ExtractRawPictureBytes(string path)
    {
        Func<string, byte[]?>? extractorOverride = RawPictureExtractorOverride;
        if (extractorOverride is not null)
        {
            try
            {
                return extractorOverride(path);
            }
            catch
            {
                return null;
            }
        }

        try
        {
            if (AudioEffector.Infrastructure.Audio.DsdFormatParser.IsDsdExtension(path))
            {
                return AudioEffector.Infrastructure.Library.TagLibMetadataExtractor.TryExtractDsdAlbumArtBytes(path);
            }

            using var tfile = TagLib.File.Create(path);
            if (tfile.Tag.Pictures.Length > 0)
            {
                return tfile.Tag.Pictures[0].Data.Data;
            }
        }
        catch
        {
            // Ignore
        }

        return null;
    }

    private static int? TryGetSourcePixelWidth(byte[] bytes)
    {
        try
        {
            using var headerStream = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(
                headerStream,
                BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);
            if (decoder.Frames.Count > 0 && decoder.Frames[0].PixelWidth > 0)
            {
                return decoder.Frames[0].PixelWidth;
            }
        }
        catch
        {
            // ヘッダ解析失敗時は通常のデコード指定へフォールバック
        }

        return null;
    }

    private static BitmapImage? DecodeBitmapFromBytes(byte[] bytes, int? decodePixelWidth)
    {
        try
        {
            int? effectiveDecodeWidth = decodePixelWidth is > 0 ? decodePixelWidth : null;
            if (effectiveDecodeWidth.HasValue)
            {
                int? sourcePixelWidth = TryGetSourcePixelWidth(bytes);
                // 元画像が要求幅以下の場合は不要なアップスケールを行わず原寸デコードする
                if (sourcePixelWidth.HasValue && sourcePixelWidth.Value <= effectiveDecodeWidth.Value)
                {
                    effectiveDecodeWidth = null;
                }
            }

            var image = new BitmapImage();
            using var mem = new MemoryStream(bytes);
            mem.Position = 0;
            image.BeginInit();
            if (effectiveDecodeWidth.HasValue)
            {
                image.DecodePixelWidth = effectiveDecodeWidth.Value;
            }
            image.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = null;
            image.StreamSource = mem;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? EncodeJpegThumbnailBytes(BitmapSource source)
    {
        try
        {
            var encoder = new JpegBitmapEncoder
            {
                QualityLevel = ThumbnailJpegQuality
            };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetFromMemoryCache(CacheKey key, out BitmapImage? image)
    {
        lock (CacheLock)
        {
            if (CacheMap.TryGetValue(key, out var node))
            {
                if (!ReferenceEquals(LruList.First, node))
                {
                    LruList.Remove(node);
                    LruList.AddFirst(node);
                }

                image = node.Value.Image;
                return true;
            }
        }

        image = null;
        return false;
    }

    private static void AddToMemoryCache(CacheKey key, BitmapImage image)
    {
        lock (CacheLock)
        {
            if (CacheMap.TryGetValue(key, out var existingNode))
            {
                existingNode.Value = new CacheEntry(key, image);
                if (!ReferenceEquals(LruList.First, existingNode))
                {
                    LruList.Remove(existingNode);
                    LruList.AddFirst(existingNode);
                }
                return;
            }

            var newNode = new LinkedListNode<CacheEntry>(new CacheEntry(key, image));
            LruList.AddFirst(newNode);
            CacheMap[key] = newNode;
            EvictOverflowLocked();
        }
    }

    private static void EvictOverflowLocked()
    {
        while (CacheMap.Count > _maxCacheSize && LruList.Last is { } oldest)
        {
            LruList.RemoveLast();
            CacheMap.Remove(oldest.Value.Key);
        }
    }
}
