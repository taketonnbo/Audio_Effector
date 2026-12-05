using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 楽曲ID（<see cref="TrackId"/>）ごとのカスタムタグ一覧を保持するドメイン集約モデル。
/// 音声ファイル自体のメタデータは改変せず、アプリ独自の独立データとして管理します。
/// </summary>
public sealed class TrackTagData
{
    private readonly Dictionary<TrackId, List<string>> _trackTags = new();
    private readonly Dictionary<TrackId, IReadOnlyList<string>> _readOnlyTagViews = new();
    private readonly ReadOnlyDictionary<TrackId, IReadOnlyList<string>> _readOnlyTrackTags;

    /// <summary>
    /// 楽曲ID（<see cref="TrackId"/>）をキーとした正規化済みタグ名一覧の読み取り専用辞書
    /// </summary>
    public IReadOnlyDictionary<TrackId, IReadOnlyList<string>> TrackTags => _readOnlyTrackTags;

    /// <summary>
    /// タグが付与されている楽曲数
    /// </summary>
    public int TrackCount => _trackTags.Count;

    /// <summary>
    /// 空の <see cref="TrackTagData"/> を初期化します
    /// </summary>
    public TrackTagData()
    {
        _readOnlyTrackTags = new ReadOnlyDictionary<TrackId, IReadOnlyList<string>>(_readOnlyTagViews);
    }

    /// <summary>
    /// 指定されたタグ割り当て一覧で <see cref="TrackTagData"/> を初期化します
    /// </summary>
    /// <param name="trackTags">楽曲IDごとのタグ一覧</param>
    public TrackTagData(IEnumerable<KeyValuePair<TrackId, IReadOnlyList<string>>>? trackTags)
        : this()
    {
        if (trackTags == null)
        {
            return;
        }

        foreach (KeyValuePair<TrackId, IReadOnlyList<string>> entry in trackTags)
        {
            if (entry.Key.Value == Guid.Empty || entry.Value == null)
            {
                continue;
            }

            foreach (string rawTag in entry.Value)
            {
                AddTag(entry.Key, rawTag);
            }
        }
    }

    /// <summary>
    /// 指定されたタグ辞書で <see cref="TrackTagData"/> を初期化します
    /// </summary>
    /// <param name="trackTags">楽曲IDごとのタグ一覧</param>
    public TrackTagData(IDictionary<TrackId, List<string>>? trackTags)
        : this()
    {
        if (trackTags == null)
        {
            return;
        }

        foreach (KeyValuePair<TrackId, List<string>> entry in trackTags)
        {
            if (entry.Key.Value == Guid.Empty || entry.Value == null)
            {
                continue;
            }

            foreach (string rawTag in entry.Value)
            {
                AddTag(entry.Key, rawTag);
            }
        }
    }

    /// <summary>
    /// タグ入力文字列から前後空白および先頭の # / ＃ を除去して正規化します
    /// </summary>
    /// <param name="rawTag">未正規化のタグ文字列</param>
    /// <returns>正規化済みタグ名（有効な文字が残らない場合は空文字列）</returns>
    public static string NormalizeTag(string? rawTag)
    {
        if (string.IsNullOrWhiteSpace(rawTag))
        {
            return string.Empty;
        }

        string trimmed = rawTag.Trim();
        trimmed = trimmed.TrimStart('#', '＃').Trim();
        return trimmed;
    }

    /// <summary>
    /// 指定されたタグ名に大文字・小文字非区別で一致する既存の正規表記があれば返し、なければ正規化済みタグ名を返します
    /// </summary>
    /// <param name="rawTag">対象タグ文字列</param>
    /// <returns>既存の正規表記、または正規化済みタグ名（無効時は空文字列）</returns>
    public string ResolveCanonicalTagName(string? rawTag)
    {
        string normalized = NormalizeTag(rawTag);
        if (string.IsNullOrEmpty(normalized))
        {
            return string.Empty;
        }

        foreach (List<string> tags in _trackTags.Values)
        {
            foreach (string existing in tags)
            {
                if (string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return existing;
                }
            }
        }

        return normalized;
    }

    /// <summary>
    /// 指定された楽曲IDに付与されているタグ一覧を取得します
    /// </summary>
    /// <param name="trackId">楽曲ID</param>
    /// <returns>タグ名一覧（未登録時は空配列）</returns>
    public IReadOnlyList<string> GetTags(TrackId trackId)
    {
        if (trackId.Value == Guid.Empty)
        {
            return Array.Empty<string>();
        }

        if (_trackTags.TryGetValue(trackId, out List<string>? tags) && tags.Count > 0)
        {
            return tags.ToArray();
        }

        return Array.Empty<string>();
    }

    /// <summary>
    /// 全楽曲のタグ割り当ての独立した読み取り専用スナップショットを生成します
    /// </summary>
    /// <returns>楽曲IDごとのタグ名配列の読み取り専用辞書</returns>
    public IReadOnlyDictionary<TrackId, IReadOnlyList<string>> ToReadOnlySnapshot()
    {
        var snapshot = new Dictionary<TrackId, IReadOnlyList<string>>(_trackTags.Count);
        foreach (KeyValuePair<TrackId, List<string>> entry in _trackTags)
        {
            if (entry.Value.Count > 0)
            {
                snapshot[entry.Key] = entry.Value.ToArray();
            }
        }

        return new ReadOnlyDictionary<TrackId, IReadOnlyList<string>>(snapshot);
    }

    /// <summary>
    /// 指定された楽曲へタグを 1 件追加します（正規化および大文字小文字非区別での重複防止を行います）
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="rawTag">追加するタグ文字列</param>
    /// <returns>新規に追加された場合は true、無効または既に付与済みの場合は false</returns>
    public bool AddTag(TrackId trackId, string? rawTag)
    {
        if (trackId.Value == Guid.Empty)
        {
            return false;
        }

        string normalized = NormalizeTag(rawTag);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        if (!_trackTags.TryGetValue(trackId, out List<string>? tags))
        {
            tags = new List<string>();
            _trackTags[trackId] = tags;
            _readOnlyTagViews[trackId] = tags.AsReadOnly();
        }

        if (tags.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        tags.Add(normalized);
        return true;
    }

    /// <summary>
    /// 指定された複数楽曲へタグを一括追加します（既存タグの大文字・小文字表記へ自動統一します）
    /// </summary>
    /// <param name="trackIds">対象楽曲のトラックID一覧</param>
    /// <param name="rawTag">追加するタグ文字列</param>
    /// <returns>新規にタグが追加された楽曲数</returns>
    public int AddTagToTracks(IEnumerable<TrackId>? trackIds, string? rawTag)
    {
        if (trackIds == null)
        {
            return 0;
        }

        string canonicalTag = ResolveCanonicalTagName(rawTag);
        if (string.IsNullOrEmpty(canonicalTag))
        {
            return 0;
        }

        int addedCount = 0;
        foreach (TrackId trackId in trackIds.Where(id => id.Value != Guid.Empty).Distinct())
        {
            if (AddTag(trackId, canonicalTag))
            {
                addedCount++;
            }
        }

        return addedCount;
    }

    /// <summary>
    /// 指定された楽曲からタグを 1 件削除します（残タグが 0 件になった場合は楽曲エントリ自体も削除します）
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="rawTag">削除するタグ文字列</param>
    /// <returns>削除された場合は true、該当タグが存在しない場合は false</returns>
    public bool RemoveTag(TrackId trackId, string? rawTag)
    {
        if (trackId.Value == Guid.Empty)
        {
            return false;
        }

        string normalized = NormalizeTag(rawTag);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        if (!_trackTags.TryGetValue(trackId, out List<string>? tags))
        {
            return false;
        }

        int index = tags.FindIndex(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        tags.RemoveAt(index);
        if (tags.Count == 0)
        {
            _trackTags.Remove(trackId);
            _readOnlyTagViews.Remove(trackId);
        }

        return true;
    }

    /// <summary>
    /// 指定された複数楽曲からタグを一括削除します
    /// </summary>
    /// <param name="trackIds">対象楽曲のトラックID一覧</param>
    /// <param name="rawTag">削除するタグ文字列</param>
    /// <returns>タグが削除された楽曲数</returns>
    public int RemoveTagFromTracks(IEnumerable<TrackId>? trackIds, string? rawTag)
    {
        if (trackIds == null)
        {
            return 0;
        }

        string normalized = NormalizeTag(rawTag);
        if (string.IsNullOrEmpty(normalized))
        {
            return 0;
        }

        int removedCount = 0;
        foreach (TrackId trackId in trackIds.Where(id => id.Value != Guid.Empty).Distinct())
        {
            if (RemoveTag(trackId, normalized))
            {
                removedCount++;
            }
        }

        return removedCount;
    }

    /// <summary>
    /// 指定された楽曲が対象タグを持っているかどうかを判定します
    /// </summary>
    /// <param name="trackId">楽曲ID</param>
    /// <param name="rawTag">判定するタグ文字列</param>
    /// <returns>付与されている場合は true</returns>
    public bool HasTag(TrackId trackId, string? rawTag)
    {
        if (trackId.Value == Guid.Empty)
        {
            return false;
        }

        string normalized = NormalizeTag(rawTag);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        return _trackTags.TryGetValue(trackId, out List<string>? tags)
            && tags.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 全楽曲・全タグのディープコピーを生成します
    /// </summary>
    /// <returns>複製された <see cref="TrackTagData"/></returns>
    public TrackTagData Clone()
    {
        var copy = new TrackTagData();
        foreach (KeyValuePair<TrackId, List<string>> entry in _trackTags)
        {
            var clonedList = new List<string>(entry.Value);
            copy._trackTags[entry.Key] = clonedList;
            copy._readOnlyTagViews[entry.Key] = clonedList.AsReadOnly();
        }

        return copy;
    }
}
