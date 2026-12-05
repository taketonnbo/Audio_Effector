using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioEffector.Presentation.Settings;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// タブ背景用のカスタム画像・アルバムアートをファイルロックなし・縮小オフスクリーン事前ブラー・Freeze 済み・キャッシュ付きで安全に読み込むローダー
/// </summary>
internal sealed class TabBackgroundImageLoader
{
    /// <summary>メイン背景表示時の既定デコード幅（px）</summary>
    public const int DefaultMainDecodePixelWidth = 960;

    /// <summary>設定画面プレビュー表示時の既定デコード幅（px）</summary>
    public const int DefaultPreviewDecodePixelWidth = 480;

    /// <summary>事前ブラー生成時の縮小デコード／リサイズ上限（px）</summary>
    public const int DefaultBlurDecodePixelWidth = 360;

    /// <summary>縮小解像度上で実効ぼかし半径をスケーリングするための基準解像度（px）</summary>
    private const double ReferenceBlurResolution = 960.0;

    private const int MaxFileCacheEntries = 24;
    private const int MaxSourceBlurCacheEntries = 16;
    private const int BoxBlurPassCount = 3;

    private readonly object _cacheLock = new();
    private readonly Dictionary<FileCacheKey, FileCacheEntry> _fileCache = new();
    private readonly List<SourceBlurCacheEntry> _sourceBlurCache = new();

    private readonly record struct FileCacheKey(string FullPath, int EffectiveDecodePixelWidth, int QuantizedBlurRadius);
    private readonly record struct FileCacheEntry(ImageSource Image, long LastWriteTicks, long FileLength);
    private sealed class SourceBlurCacheEntry
    {
        public required WeakReference<ImageSource> SourceRef { get; init; }
        public required int QuantizedBlurRadius { get; init; }
        public required int MaxBlurDimension { get; init; }
        public required ImageSource BlurredImage { get; init; }
    }

    /// <summary>
    /// ぼかし半径をキャッシュキー用の整数値（0〜50）へ量子化します。
    /// </summary>
    /// <param name="blurRadius">指定されたぼかし半径</param>
    /// <returns>0（ぼかし無効）または 1〜50 の整数値</returns>
    internal static int QuantizeBlurRadius(double blurRadius)
    {
        if (!double.IsFinite(blurRadius) || blurRadius <= 0.01)
        {
            return 0;
        }

        double clamped = Math.Clamp(blurRadius, TabBackgroundConfig.MinBlurRadius, TabBackgroundConfig.MaxBlurRadius);
        return Math.Max(1, (int)Math.Round(clamped, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// ぼかし有無に応じた実効デコード幅（px）を算出します。
    /// </summary>
    /// <param name="requestedDecodePixelWidth">要求デコード幅（0 以下で原寸）</param>
    /// <param name="quantizedBlurRadius">量子化済みぼかし半径</param>
    /// <returns>実効デコード幅（px）</returns>
    internal static int ResolveDecodePixelWidth(int requestedDecodePixelWidth, int quantizedBlurRadius)
    {
        if (quantizedBlurRadius > 0)
        {
            return requestedDecodePixelWidth > 0
                ? Math.Min(requestedDecodePixelWidth, DefaultBlurDecodePixelWidth)
                : DefaultBlurDecodePixelWidth;
        }

        return Math.Max(0, requestedDecodePixelWidth);
    }

    /// <summary>
    /// ファイル I/O を一切行わずに、指定条件の画像がメモリキャッシュに存在するかを即時照会します。
    /// </summary>
    /// <param name="imagePath">画像ファイルのパス</param>
    /// <param name="decodePixelWidth">デコード幅の上限（px、0 以下で原寸）</param>
    /// <param name="blurRadius">事前ブラー半径（0 以下でブラーなし）</param>
    /// <param name="cachedImage">ヒットした Freeze 済み画像</param>
    /// <returns>キャッシュヒットした場合は true</returns>
    public bool TryGetCachedImage(
        string? imagePath,
        int decodePixelWidth,
        double blurRadius,
        out ImageSource? cachedImage)
    {
        cachedImage = null;
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(imagePath.Trim());
            int quantizedBlur = QuantizeBlurRadius(blurRadius);
            int effectiveWidth = ResolveDecodePixelWidth(decodePixelWidth, quantizedBlur);
            var key = new FileCacheKey(fullPath.ToUpperInvariant(), effectiveWidth, quantizedBlur);

            lock (_cacheLock)
            {
                if (_fileCache.TryGetValue(key, out var entry))
                {
                    cachedImage = entry.Image;
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (IsHandledLoadException(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// 指定された画像ファイルパスから Freeze 済みの <see cref="ImageSource"/> を読み込みます。
    /// ぼかし半径が 0 より大きい場合は縮小オフスクリーン事前ブラーを適用した Freeze 済み画像を返します。
    /// ファイル不存在・破損・非対応形式・アクセスエラー時は例外を投げず null を返します。
    /// </summary>
    /// <param name="imagePath">画像ファイルのパス</param>
    /// <param name="decodePixelWidth">デコード幅の上限（px、0 以下で原寸）</param>
    /// <param name="blurRadius">事前ブラー半径（0 以下でブラーなし）</param>
    /// <returns>読み込まれた Freeze 済み画像、または失敗時は null</returns>
    public ImageSource? LoadImage(
        string? imagePath,
        int decodePixelWidth = DefaultMainDecodePixelWidth,
        double blurRadius = 0.0)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return null;
        }

        try
        {
            string fullPath = Path.GetFullPath(imagePath.Trim());
            if (!File.Exists(fullPath))
            {
                return null;
            }

            var fileInfo = new FileInfo(fullPath);
            if (fileInfo.Length <= 0)
            {
                return null;
            }

            int quantizedBlur = QuantizeBlurRadius(blurRadius);
            int effectiveWidth = ResolveDecodePixelWidth(decodePixelWidth, quantizedBlur);
            long lastWriteTicks = fileInfo.LastWriteTimeUtc.Ticks;
            long fileLength = fileInfo.Length;

            var key = new FileCacheKey(
                fullPath.ToUpperInvariant(),
                effectiveWidth,
                quantizedBlur);

            lock (_cacheLock)
            {
                if (_fileCache.TryGetValue(key, out var cached)
                    && cached.LastWriteTicks == lastWriteTicks
                    && cached.FileLength == fileLength)
                {
                    return cached.Image;
                }
            }

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (effectiveWidth > 0)
            {
                bitmap.DecodePixelWidth = effectiveWidth;
            }
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();

            ImageSource result = quantizedBlur > 0
                ? ApplyBoxBlur(DownscaleForBlurIfNeeded(bitmap, effectiveWidth), quantizedBlur)
                : bitmap;

            lock (_cacheLock)
            {
                if (_fileCache.Count >= MaxFileCacheEntries && !_fileCache.ContainsKey(key))
                {
                    _fileCache.Clear();
                }

                _fileCache[key] = new FileCacheEntry(result, lastWriteTicks, fileLength);
            }

            return result;
        }
        catch (Exception ex) when (IsHandledLoadException(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// 指定された画像ファイルパスからバックグラウンドスレッドで非同期に画像を読み込み、必要に応じて事前ブラー済み画像を生成します。
    /// </summary>
    /// <param name="imagePath">画像ファイルのパス</param>
    /// <param name="decodePixelWidth">デコード幅の上限（px、0 以下で原寸）</param>
    /// <param name="blurRadius">事前ブラー半径（0 以下でブラーなし）</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>読み込まれた Freeze 済み画像、または失敗時は null</returns>
    public Task<ImageSource?> LoadImageAsync(
        string? imagePath,
        int decodePixelWidth = DefaultMainDecodePixelWidth,
        double blurRadius = 0.0,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        if (TryGetCachedImage(imagePath, decodePixelWidth, blurRadius, out var cached))
        {
            return Task.FromResult(cached);
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return LoadImage(imagePath, decodePixelWidth, blurRadius);
        }, cancellationToken);
    }

    /// <summary>
    /// 既存の <see cref="ImageSource"/>（アルバムアート等）に対する事前ブラー済み画像がメモリキャッシュに存在するかを即時照会します。
    /// </summary>
    /// <param name="source">元画像ソース</param>
    /// <param name="blurRadius">事前ブラー半径</param>
    /// <param name="cachedImage">ヒットした画像</param>
    /// <param name="maxBlurDimension">事前ブラー処理時の長辺上限（px）</param>
    /// <returns>キャッシュヒットした場合は true</returns>
    public bool TryGetCachedBlurredSource(
        ImageSource? source,
        double blurRadius,
        out ImageSource? cachedImage,
        int maxBlurDimension = DefaultBlurDecodePixelWidth)
    {
        cachedImage = null;
        if (source == null)
        {
            return false;
        }

        int quantizedBlur = QuantizeBlurRadius(blurRadius);
        if (quantizedBlur == 0)
        {
            cachedImage = source;
            return true;
        }

        int effectiveMaxDim = maxBlurDimension > 0 ? maxBlurDimension : DefaultBlurDecodePixelWidth;

        lock (_cacheLock)
        {
            for (int i = _sourceBlurCache.Count - 1; i >= 0; i--)
            {
                var entry = _sourceBlurCache[i];
                if (!entry.SourceRef.TryGetTarget(out var target))
                {
                    _sourceBlurCache.RemoveAt(i);
                    continue;
                }

                if (ReferenceEquals(target, source)
                    && entry.QuantizedBlurRadius == quantizedBlur
                    && entry.MaxBlurDimension == effectiveMaxDim)
                {
                    cachedImage = entry.BlurredImage;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 既存の <see cref="ImageSource"/>（アルバムアート等）から縮小オフスクリーン事前ブラー済みの Freeze 済み画像を生成・キャッシュします。
    /// ぼかし半径が 0 の場合は元画像をそのまま返します。
    /// </summary>
    /// <param name="source">元画像ソース</param>
    /// <param name="blurRadius">事前ブラー半径</param>
    /// <param name="maxBlurDimension">事前ブラー処理時の長辺上限（px）</param>
    /// <returns>Freeze 済み画像、または失敗時は null</returns>
    public ImageSource? CreateBlurredSource(
        ImageSource? source,
        double blurRadius,
        int maxBlurDimension = DefaultBlurDecodePixelWidth)
    {
        if (source == null)
        {
            return null;
        }

        int quantizedBlur = QuantizeBlurRadius(blurRadius);
        if (quantizedBlur == 0)
        {
            return source;
        }

        int effectiveMaxDim = maxBlurDimension > 0 ? maxBlurDimension : DefaultBlurDecodePixelWidth;
        if (TryGetCachedBlurredSource(source, quantizedBlur, out var cached, effectiveMaxDim))
        {
            return cached;
        }

        if (source is not BitmapSource bitmapSource)
        {
            return source;
        }

        try
        {
            BitmapSource prepared = DownscaleForBlurIfNeeded(bitmapSource, effectiveMaxDim);
            ImageSource blurred = ApplyBoxBlur(prepared, quantizedBlur);

            lock (_cacheLock)
            {
                PruneDeadSourceBlurEntriesLocked();
                if (_sourceBlurCache.Count >= MaxSourceBlurCacheEntries)
                {
                    _sourceBlurCache.RemoveAt(0);
                }

                _sourceBlurCache.Add(new SourceBlurCacheEntry
                {
                    SourceRef = new WeakReference<ImageSource>(source),
                    QuantizedBlurRadius = quantizedBlur,
                    MaxBlurDimension = effectiveMaxDim,
                    BlurredImage = blurred
                });
            }

            return blurred;
        }
        catch (Exception ex) when (IsHandledLoadException(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// 既存の <see cref="ImageSource"/> からバックグラウンドスレッドで非同期に事前ブラー済み画像を生成・キャッシュします。
    /// </summary>
    /// <param name="source">元画像ソース</param>
    /// <param name="blurRadius">事前ブラー半径</param>
    /// <param name="maxBlurDimension">事前ブラー処理時の長辺上限（px）</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>Freeze 済み画像、または失敗時は null</returns>
    public Task<ImageSource?> CreateBlurredSourceAsync(
        ImageSource? source,
        double blurRadius,
        int maxBlurDimension = DefaultBlurDecodePixelWidth,
        CancellationToken cancellationToken = default)
    {
        if (source == null)
        {
            return Task.FromResult<ImageSource?>(null);
        }

        if (TryGetCachedBlurredSource(source, blurRadius, out var cached, maxBlurDimension))
        {
            return Task.FromResult(cached);
        }

        if (!source.IsFrozen)
        {
            return Task.FromResult(CreateBlurredSource(source, blurRadius, maxBlurDimension));
        }

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return CreateBlurredSource(source, blurRadius, maxBlurDimension);
        }, cancellationToken);
    }

    private void PruneDeadSourceBlurEntriesLocked()
    {
        for (int i = _sourceBlurCache.Count - 1; i >= 0; i--)
        {
            if (!_sourceBlurCache[i].SourceRef.TryGetTarget(out _))
            {
                _sourceBlurCache.RemoveAt(i);
            }
        }
    }

    private static BitmapSource DownscaleForBlurIfNeeded(BitmapSource source, int maxDimension)
    {
        int width = source.PixelWidth;
        int height = source.PixelHeight;
        int maxCurrent = Math.Max(width, height);
        if (maxCurrent <= maxDimension || maxCurrent <= 1)
        {
            return source;
        }

        double scale = (double)maxDimension / maxCurrent;
        var transform = new ScaleTransform(scale, scale);
        transform.Freeze();

        var scaled = new TransformedBitmap(source, transform);
        scaled.Freeze();
        return scaled;
    }

    /// <summary>
    /// 縮小済み <see cref="BitmapSource"/> に対してオフスクリーン 3 パス分離型 Box Blur（ガウシアン近似）を適用し、Freeze 済み画像を返します。
    /// </summary>
    private static BitmapSource ApplyBoxBlur(BitmapSource source, int quantizedBlurRadius)
    {
        BitmapSource bgraSource = source.Format == PixelFormats.Bgra32
            ? source
            : ConvertToBgra32(source);

        int width = bgraSource.PixelWidth;
        int height = bgraSource.PixelHeight;
        if (width <= 0 || height <= 0)
        {
            return bgraSource;
        }

        int stride = width * 4;
        byte[] bufferA = new byte[stride * height];
        bgraSource.CopyPixels(bufferA, stride, 0);

        if (width == 1 && height == 1)
        {
            var singlePixel = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bufferA, stride);
            singlePixel.Freeze();
            return singlePixel;
        }

        int maxDim = Math.Max(width, height);
        double scaledRadius = quantizedBlurRadius * (maxDim / ReferenceBlurResolution);
        int boxRadius = Math.Max(1, (int)Math.Round(scaledRadius * 0.6, MidpointRounding.AwayFromZero));

        byte[] bufferB = new byte[bufferA.Length];
        for (int pass = 0; pass < BoxBlurPassCount; pass++)
        {
            BoxBlurHorizontal(bufferA, bufferB, width, height, boxRadius);
            BoxBlurVertical(bufferB, bufferA, width, height, boxRadius);
        }

        var blurred = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bufferA, stride);
        blurred.Freeze();
        return blurred;
    }

    private static FormatConvertedBitmap ConvertToBgra32(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        converted.Freeze();
        return converted;
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int width, int height, int radius)
    {
        int windowSize = (radius * 2) + 1;
        int stride = width * 4;
        int lastX = width - 1;

        for (int y = 0; y < height; y++)
        {
            int rowOffset = y * stride;
            int sumB = 0;
            int sumG = 0;
            int sumR = 0;
            int sumA = 0;

            for (int kx = -radius; kx <= radius; kx++)
            {
                int sx = Math.Clamp(kx, 0, lastX);
                int idx = rowOffset + (sx * 4);
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
                sumA += src[idx + 3];
            }

            for (int x = 0; x < width; x++)
            {
                int dstIdx = rowOffset + (x * 4);
                dst[dstIdx] = (byte)(sumB / windowSize);
                dst[dstIdx + 1] = (byte)(sumG / windowSize);
                dst[dstIdx + 2] = (byte)(sumR / windowSize);
                dst[dstIdx + 3] = (byte)(sumA / windowSize);

                int removeX = Math.Clamp(x - radius, 0, lastX);
                int addX = Math.Clamp(x + radius + 1, 0, lastX);
                int removeIdx = rowOffset + (removeX * 4);
                int addIdx = rowOffset + (addX * 4);

                sumB += src[addIdx] - src[removeIdx];
                sumG += src[addIdx + 1] - src[removeIdx + 1];
                sumR += src[addIdx + 2] - src[removeIdx + 2];
                sumA += src[addIdx + 3] - src[removeIdx + 3];
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int width, int height, int radius)
    {
        int windowSize = (radius * 2) + 1;
        int stride = width * 4;
        int lastY = height - 1;

        for (int x = 0; x < width; x++)
        {
            int colOffset = x * 4;
            int sumB = 0;
            int sumG = 0;
            int sumR = 0;
            int sumA = 0;

            for (int ky = -radius; ky <= radius; ky++)
            {
                int sy = Math.Clamp(ky, 0, lastY);
                int idx = (sy * stride) + colOffset;
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
                sumA += src[idx + 3];
            }

            for (int y = 0; y < height; y++)
            {
                int dstIdx = (y * stride) + colOffset;
                dst[dstIdx] = (byte)(sumB / windowSize);
                dst[dstIdx + 1] = (byte)(sumG / windowSize);
                dst[dstIdx + 2] = (byte)(sumR / windowSize);
                dst[dstIdx + 3] = (byte)(sumA / windowSize);

                int removeY = Math.Clamp(y - radius, 0, lastY);
                int addY = Math.Clamp(y + radius + 1, 0, lastY);
                int removeIdx = (removeY * stride) + colOffset;
                int addIdx = (addY * stride) + colOffset;

                sumB += src[addIdx] - src[removeIdx];
                sumG += src[addIdx + 1] - src[removeIdx + 1];
                sumR += src[addIdx + 2] - src[removeIdx + 2];
                sumA += src[addIdx + 3] - src[removeIdx + 3];
            }
        }
    }

    /// <summary>
    /// 画像読み込み・WIC デコード時に安全な null フォールバック対象とすべき例外かどうかを判定します
    /// </summary>
    /// <param name="ex">発生した例外</param>
    /// <returns>捕捉して null へフォールバックすべき例外の場合は true</returns>
    internal static bool IsHandledLoadException(Exception ex)
    {
        return ex is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or PathTooLongException
            or UriFormatException
            or FileFormatException
            or COMException
            or InvalidOperationException;
    }

    /// <summary>
    /// 保持している画像キャッシュをクリアします
    /// </summary>
    public void ClearCache()
    {
        lock (_cacheLock)
        {
            _fileCache.Clear();
            _sourceBlurCache.Clear();
        }
    }
}

/// <summary>
/// 設定画面の背景対象タブ選択項目を表すイミュータブルモデル
/// </summary>
public sealed class TabBackgroundTargetItem
{
    /// <summary>
    /// 対象タブキー（null の場合は「すべてのタブ共通」）
    /// </summary>
    public string? TabKey { get; }

    /// <summary>
    /// UI に表示する日本語名称
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// すべてのタブ共通設定を対象とする項目かどうか
    /// </summary>
    public bool IsDefaultTarget => TabKey == null;

    /// <summary>
    /// タブキーと表示名を指定してインスタンスを初期化します
    /// </summary>
    /// <param name="tabKey">対象タブキー（共通設定の場合は null）</param>
    /// <param name="displayName">UI 表示名</param>
    public TabBackgroundTargetItem(string? tabKey, string displayName)
    {
        TabKey = tabKey;
        DisplayName = displayName;
    }

    /// <summary>
    /// 選択可能な全背景対象タブ項目の一覧を生成します
    /// </summary>
    /// <returns>共通設定およびサイドパネル各タブの対象項目一覧</returns>
    public static IReadOnlyList<TabBackgroundTargetItem> CreateAllTargets() =>
    [
        new TabBackgroundTargetItem(null, "すべてのタブ共通"),
        new TabBackgroundTargetItem(nameof(ViewType.AllSongs), "すべての曲"),
        new TabBackgroundTargetItem(nameof(ViewType.Albums), "アルバム"),
        new TabBackgroundTargetItem(nameof(ViewType.Artists), "アーティスト"),
        new TabBackgroundTargetItem(nameof(ViewType.Folders), "フォルダ"),
        new TabBackgroundTargetItem(nameof(ViewType.Favorites), "お気に入り"),
        new TabBackgroundTargetItem(nameof(ViewType.Playlists), "プレイリスト"),
        new TabBackgroundTargetItem(nameof(ViewType.Recent), "最近再生した曲"),
        new TabBackgroundTargetItem(nameof(ViewType.ListeningStats), "リスニング統計"),
        new TabBackgroundTargetItem(nameof(ViewType.Equalizer), "イコライザー"),
        new TabBackgroundTargetItem(nameof(ViewType.DeviceSync), "機器転送")
    ];

    /// <summary>
    /// 指定された <see cref="ViewType"/> に適用すべき有効な背景設定を解決します
    /// （子画面は親タブの個別設定へフォールバックし、さらに未設定時は全体共通設定へフォールバックします）
    /// </summary>
    /// <param name="viewType">現在の表示ビュー種別</param>
    /// <param name="defaultConfig">全体共通の背景設定</param>
    /// <param name="tabConfigs">タブ別の個別背景設定辞書</param>
    /// <returns>適用すべき背景設定</returns>
    public static TabBackgroundConfig ResolveEffectiveConfig(
        ViewType viewType,
        TabBackgroundConfig? defaultConfig,
        IReadOnlyDictionary<string, TabBackgroundConfig>? tabConfigs)
    {
        if (tabConfigs != null)
        {
            if (tabConfigs.TryGetValue(viewType.ToString(), out var exactConfig) && exactConfig != null)
            {
                return exactConfig;
            }

            string? parentKey = viewType switch
            {
                ViewType.AlbumDetail => nameof(ViewType.Albums),
                ViewType.PlaylistTracks => nameof(ViewType.Playlists),
                _ => null
            };

            if (parentKey != null && tabConfigs.TryGetValue(parentKey, out var parentConfig) && parentConfig != null)
            {
                return parentConfig;
            }
        }

        return defaultConfig ?? new TabBackgroundConfig();
    }

    /// <inheritdoc />
    public override string ToString() => DisplayName;
}
