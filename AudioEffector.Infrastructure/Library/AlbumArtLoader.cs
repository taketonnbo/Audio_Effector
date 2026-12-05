using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Infrastructure.Library;

/// <summary>
/// アルバムアート原寸画像を非同期で読み込み、O(1) LRUメモリキャッシュを提供するクラス（NowPlaying等の高解像度表示用）
/// </summary>
public class AlbumArtLoader : IAlbumArtLoader
{
    /// <summary>原寸バイト配列メモリキャッシュの既定上限件数</summary>
    public const int DefaultMaxCacheSize = 200;

    private readonly int _maxCacheSize;
    private readonly TagLibMetadataExtractor _extractor;
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _lruList = new();
    private readonly object _lock = new();

    private readonly record struct CacheEntry(string Key, byte[] Data);

    /// <summary>
    /// AlbumArtLoaderを初期化します
    /// </summary>
    /// <param name="extractor">メタデータ抽出器</param>
    /// <param name="maxCacheSize">メモリキャッシュ上限件数（既定値: 200）</param>
    public AlbumArtLoader(TagLibMetadataExtractor? extractor = null, int maxCacheSize = DefaultMaxCacheSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCacheSize, 1);
        _extractor = extractor ?? new TagLibMetadataExtractor();
        _maxCacheSize = maxCacheSize;
    }

    /// <summary>
    /// 指定された音声ファイルからアルバムアート画像のバイト配列を非同期で取得します（O(1) LRUキャッシュ機能付き）
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>画像のバイト配列（存在しない場合はnull）</returns>
    public async Task<byte[]?> GetAlbumArtBytesAsync(AudioPath filePath, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(filePath.Value, out var node))
            {
                // O(1) LRU更新
                if (!ReferenceEquals(_lruList.First, node))
                {
                    _lruList.Remove(node);
                    _lruList.AddFirst(node);
                }

                return node.Value.Data;
            }
        }

        var imageBytes = await _extractor.ExtractAlbumArtBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (imageBytes != null)
        {
            lock (_lock)
            {
                if (_cache.TryGetValue(filePath.Value, out var existingNode))
                {
                    if (!ReferenceEquals(_lruList.First, existingNode))
                    {
                        _lruList.Remove(existingNode);
                        _lruList.AddFirst(existingNode);
                    }
                }
                else
                {
                    if (_lruList.Count >= _maxCacheSize && _lruList.Last is { } oldest)
                    {
                        _lruList.RemoveLast();
                        _cache.Remove(oldest.Value.Key);
                    }

                    var newNode = new LinkedListNode<CacheEntry>(new CacheEntry(filePath.Value, imageBytes));
                    _lruList.AddFirst(newNode);
                    _cache[filePath.Value] = newNode;
                }
            }
        }

        return imageBytes;
    }

    /// <summary>
    /// 指定された音声ファイルのアルバムアート画像をStreamとして非同期で取得します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>画像のMemoryStream（存在しない場合はnull）</returns>
    public async Task<Stream?> GetAlbumArtStreamAsync(AudioPath filePath, CancellationToken cancellationToken = default)
    {
        var bytes = await GetAlbumArtBytesAsync(filePath, cancellationToken);
        return bytes != null ? new MemoryStream(bytes) : null;
    }

    /// <summary>
    /// メモリキャッシュをクリアします
    /// </summary>
    public void ClearCache()
    {
        lock (_lock)
        {
            _cache.Clear();
            _lruList.Clear();
        }
    }
}
