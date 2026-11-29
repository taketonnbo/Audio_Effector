using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// タブ背景用のカスタム画像をファイルロックなし・Freeze 済み・キャッシュ付きで安全に読み込むローダー
/// </summary>
internal sealed class TabBackgroundImageLoader
{
    /// <summary>メイン背景表示時の既定デコード幅（px）</summary>
    public const int DefaultMainDecodePixelWidth = 1280;

    /// <summary>設定画面プレビュー表示時の既定デコード幅（px）</summary>
    public const int DefaultPreviewDecodePixelWidth = 480;

    private const int MaxCacheEntries = 12;

    private readonly object _cacheLock = new();
    private readonly Dictionary<CacheKey, BitmapImage> _cache = new();

    private readonly record struct CacheKey(string FullPath, int DecodePixelWidth, long LastWriteTicks, long FileLength);

    /// <summary>
    /// 指定された画像ファイルパスから Freeze 済みの <see cref="BitmapImage"/> を読み込みます。
    /// ファイル不存在・破損・非対応形式・アクセスエラー時は例外を投げず null を返します。
    /// </summary>
    /// <param name="imagePath">画像ファイルのパス</param>
    /// <param name="decodePixelWidth">デコード幅の上限（px、0 以下で原寸）</param>
    /// <returns>読み込まれた Freeze 済み画像、または失敗時は null</returns>
    public ImageSource? LoadImage(string? imagePath, int decodePixelWidth = DefaultMainDecodePixelWidth)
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

            var key = new CacheKey(
                fullPath.ToUpperInvariant(),
                Math.Max(0, decodePixelWidth),
                fileInfo.LastWriteTimeUtc.Ticks,
                fileInfo.Length);

            lock (_cacheLock)
            {
                if (_cache.TryGetValue(key, out var cached))
                {
                    return cached;
                }
            }

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (decodePixelWidth > 0)
            {
                bitmap.DecodePixelWidth = decodePixelWidth;
            }
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();

            lock (_cacheLock)
            {
                if (_cache.Count >= MaxCacheEntries)
                {
                    _cache.Clear();
                }

                _cache[key] = bitmap;
            }

            return bitmap;
        }
        catch (Exception ex) when (IsHandledLoadException(ex))
        {
            return null;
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
            _cache.Clear();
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
