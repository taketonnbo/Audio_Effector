using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using AudioEffector.Application.Common;

namespace AudioEffector.Presentation.AttachedProperties;

/// <summary>
/// アルバムアートを非同期で読み込み、3階層キャッシュ（L1 O(1) LRUメモリキャッシュ → L2 サムネイルディスクキャッシュ → L3 TagLib抽出）を提供するWPF添付プロパティクラス
/// </summary>
public static class AlbumArtLoader
{
    /// <summary>L1 メモリキャッシュの既定上限件数</summary>
    public const int DefaultMaxCacheSize = 400;

    /// <summary>サムネイルのデコード幅（ピクセル）</summary>
    public const int ThumbnailDecodePixelWidth = 150;

    /// <summary>L2 ディスクキャッシュ保存時の JPEG 品質（0〜100）</summary>
    public const int ThumbnailJpegQuality = 85;

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, LinkedListNode<CacheEntry>> CacheMap = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<CacheEntry> LruList = new();
    private static IAlbumArtDiskCache? _diskCache;
    private static int _maxCacheSize = DefaultMaxCacheSize;

    private readonly record struct CacheEntry(string Key, BitmapImage Image);

    /// <summary>
    /// テスト用フック：音声ファイルからの埋め込み画像バイト列抽出処理を差し替えます（通常時は null で TagLib を使用）
    /// </summary>
    internal static Func<string, byte[]?>? RawPictureExtractorOverride { get; set; }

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
    /// 指定キーが L1 メモリキャッシュに存在するかどうかを返します（テスト検証用）
    /// </summary>
    /// <param name="path">確認対象のファイルパス</param>
    /// <returns>キャッシュに存在する場合は <c>true</c>、それ以外は <c>false</c></returns>
    internal static bool ContainsInMemoryCache(string path)
    {
        lock (CacheLock)
        {
            return CacheMap.ContainsKey(path);
        }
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

    private static async void OnSourcePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Image image)
        {
            string? path = e.NewValue as string;

            if (string.IsNullOrEmpty(path))
            {
                image.Source = GetDefaultImage();
                return;
            }

            // L1: メモリキャッシュ参照（UIスレッド即時ヒット）
            if (TryGetFromMemoryCache(path, out var cachedImage))
            {
                image.Source = cachedImage;
                return;
            }

            // Set placeholder while loading
            image.Source = GetDefaultImage();

            try
            {
                var loadedImage = await LoadImageAsync(path);
                if (loadedImage != null)
                {
                    if (GetSourcePath(image) == path)
                    {
                        image.Source = loadedImage;
                    }
                }
                else
                {
                    if (GetSourcePath(image) == path)
                    {
                        image.Source = GetDefaultImage();
                    }
                }
            }
            catch
            {
                if (GetSourcePath(image) == path)
                {
                    image.Source = GetDefaultImage();
                }
            }
        }
    }

    /// <summary>
    /// 3階層キャッシュ（L1メモリ → L2ディスク → L3音声ファイル抽出）を用いてサムネイル画像を非同期読み込みします
    /// </summary>
    /// <param name="path">対象の音声ファイルパス</param>
    /// <returns>Freeze済みの <see cref="BitmapImage"/>（取得できない場合は <c>null</c>）</returns>
    internal static Task<BitmapImage?> LoadImageAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult<BitmapImage?>(null);
        }

        if (TryGetFromMemoryCache(path, out var memoryHit))
        {
            return Task.FromResult<BitmapImage?>(memoryHit);
        }

        return Task.Run(() =>
        {
            // バックグラウンドスレッド開始時にもう一度 L1 を確認
            if (TryGetFromMemoryCache(path, out var hit))
            {
                return hit;
            }

            IAlbumArtDiskCache? diskCache;
            lock (CacheLock)
            {
                diskCache = _diskCache;
            }

            // L2: サムネイルディスクキャッシュ参照
            if (diskCache is not null)
            {
                byte[]? cachedBytes = diskCache.TryGetThumbnailBytes(path, ThumbnailDecodePixelWidth);
                if (cachedBytes is { Length: > 0 })
                {
                    BitmapImage? decodedFromDisk = DecodeBitmapFromBytes(cachedBytes, decodePixelWidth: null);
                    if (decodedFromDisk is not null)
                    {
                        AddToMemoryCache(path, decodedFromDisk);
                        return decodedFromDisk;
                    }

                    // 破損キャッシュを安全に削除して L3 へフォールバック
                    diskCache.DeleteThumbnail(path, ThumbnailDecodePixelWidth);
                }
            }

            // L3: 音声ファイルから埋め込み画像を抽出・縮小デコードし、L2 ディスクキャッシュへ保存
            byte[]? rawPictureBytes = ExtractRawPictureBytes(path);
            if (rawPictureBytes is null || rawPictureBytes.Length == 0)
            {
                return null;
            }

            BitmapImage? decodedFromAudio = DecodeBitmapFromBytes(rawPictureBytes, ThumbnailDecodePixelWidth);
            if (decodedFromAudio is null)
            {
                return null;
            }

            if (diskCache is not null)
            {
                byte[]? jpegBytes = EncodeJpegThumbnailBytes(decodedFromAudio);
                if (jpegBytes is { Length: > 0 })
                {
                    diskCache.SaveThumbnailBytes(path, ThumbnailDecodePixelWidth, jpegBytes);
                }
            }

            AddToMemoryCache(path, decodedFromAudio);
            return decodedFromAudio;
        });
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

    private static BitmapImage? DecodeBitmapFromBytes(byte[] bytes, int? decodePixelWidth)
    {
        try
        {
            var image = new BitmapImage();
            using var mem = new MemoryStream(bytes);
            mem.Position = 0;
            image.BeginInit();
            if (decodePixelWidth.HasValue && decodePixelWidth.Value > 0)
            {
                image.DecodePixelWidth = decodePixelWidth.Value;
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

    private static bool TryGetFromMemoryCache(string key, out BitmapImage? image)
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

    private static void AddToMemoryCache(string key, BitmapImage image)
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
