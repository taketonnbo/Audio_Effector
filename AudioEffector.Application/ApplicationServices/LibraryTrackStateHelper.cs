using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// トラックエンティティへのお気に入り状態およびカスタムタグ状態のインメモリ照合・同期を行う純粋補助ヘルパー
/// </summary>
public static class LibraryTrackStateHelper
{
    /// <summary>
    /// お気に入りエントリ一覧とトラック一覧を <see cref="TrackId"/> で突き合わせて各トラックの <see cref="Track.IsFavorite"/> を更新し、
    /// お気に入り登録順で一致したトラック一覧を返します
    /// </summary>
    /// <param name="entries">お気に入りエントリ一覧</param>
    /// <param name="tracks">照合対象のトラック一覧</param>
    /// <returns>お気に入り登録順に並んだ一致トラック一覧</returns>
    public static IReadOnlyList<Track> ApplyFavorites(
        IReadOnlyList<FavoriteTrackEntry> entries,
        IReadOnlyList<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(tracks);

        if (tracks.Count == 0)
        {
            return Array.Empty<Track>();
        }

        var favoriteIds = new HashSet<TrackId>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry != null && entry.TrackId.Value != Guid.Empty)
            {
                favoriteIds.Add(entry.TrackId);
            }
        }

        var tracksById = new Dictionary<TrackId, Track>(tracks.Count);
        foreach (var track in tracks)
        {
            if (track == null)
            {
                continue;
            }

            bool isFavorite = favoriteIds.Contains(track.Id);
            track.SetFavorite(isFavorite);
            if (isFavorite)
            {
                tracksById.TryAdd(track.Id, track);
            }
        }

        if (tracksById.Count == 0)
        {
            return Array.Empty<Track>();
        }

        var matched = new List<Track>(tracksById.Count);
        var added = new HashSet<TrackId>(tracksById.Count);
        foreach (var entry in entries)
        {
            if (entry != null &&
                added.Add(entry.TrackId) &&
                tracksById.TryGetValue(entry.TrackId, out var matchedTrack))
            {
                matched.Add(matchedTrack);
            }
        }

        return matched;
    }

    /// <summary>
    /// タグ割り当て辞書とトラック一覧を <see cref="TrackId"/> で突き合わせて各トラックの <see cref="Track.Tags"/> を同期（ハイドレーション）します
    /// </summary>
    /// <param name="tagAssignments">楽曲IDごとのタグ名一覧辞書</param>
    /// <param name="tracks">同期対象のトラック一覧</param>
    public static void ApplyTags(
        IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>> tagAssignments,
        IEnumerable<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(tagAssignments);
        ArgumentNullException.ThrowIfNull(tracks);

        foreach (Track track in tracks)
        {
            if (track == null || track.Id.Value == Guid.Empty)
            {
                continue;
            }

            if (tagAssignments.TryGetValue(track.Id, out IReadOnlyList<TagName>? tags) && tags.Count > 0)
            {
                track.ReplaceTags(tags);
            }
            else
            {
                track.ReplaceTags(Array.Empty<TagName>());
            }
        }
    }
}
