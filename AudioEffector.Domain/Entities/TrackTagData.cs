using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 楽曲ID（<see cref="TrackId"/>）ごとのカスタムタグ一覧を保持する永続化データモデル。
/// 音声ファイル自体のメタデータは改変せず、アプリ独自の独立データとして管理します。
/// </summary>
public sealed class TrackTagData
{
    /// <summary>
    /// 現行の永続化スキーマバージョン
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// 永続化スキーマバージョン
    /// </summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// 楽曲ID（<see cref="TrackId"/>）をキーとした正規化済みタグ名リストの辞書
    /// </summary>
    public Dictionary<TrackId, List<string>> TrackTags { get; }

    /// <summary>
    /// 空の <see cref="TrackTagData"/> を初期化します
    /// </summary>
    public TrackTagData()
    {
        TrackTags = new Dictionary<TrackId, List<string>>();
    }

    /// <summary>
    /// 指定されたタグ辞書とスキーマバージョンで <see cref="TrackTagData"/> を初期化します
    /// </summary>
    /// <param name="trackTags">楽曲IDごとのタグ一覧</param>
    /// <param name="schemaVersion">スキーマバージョン</param>
    public TrackTagData(
        IDictionary<TrackId, List<string>>? trackTags,
        int schemaVersion = CurrentSchemaVersion)
    {
        SchemaVersion = schemaVersion > 0 ? schemaVersion : CurrentSchemaVersion;
        TrackTags = new Dictionary<TrackId, List<string>>();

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

        if (TrackTags.TryGetValue(trackId, out List<string>? tags) && tags.Count > 0)
        {
            return tags.ToArray();
        }

        return Array.Empty<string>();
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

        if (!TrackTags.TryGetValue(trackId, out List<string>? tags))
        {
            tags = new List<string>();
            TrackTags[trackId] = tags;
        }

        if (tags.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        tags.Add(normalized);
        return true;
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

        if (!TrackTags.TryGetValue(trackId, out List<string>? tags))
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
            TrackTags.Remove(trackId);
        }

        return true;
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

        return TrackTags.TryGetValue(trackId, out List<string>? tags)
            && tags.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 全楽曲・全タグのディープコピーを生成します
    /// </summary>
    /// <returns>複製された <see cref="TrackTagData"/></returns>
    public TrackTagData Clone()
    {
        var copy = new TrackTagData { SchemaVersion = SchemaVersion };
        foreach (KeyValuePair<TrackId, List<string>> entry in TrackTags)
        {
            copy.TrackTags[entry.Key] = new List<string>(entry.Value);
        }

        return copy;
    }
}
