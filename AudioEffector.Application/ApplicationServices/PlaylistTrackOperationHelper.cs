using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// プレイリスト（<see cref="UserPlaylist"/>）に対する収録トラック集合のインメモリ操作補助ヘルパー
/// </summary>
public static class PlaylistTrackOperationHelper
{
    /// <summary>
    /// プレイリストの既存収録曲（<see cref="UserPlaylist.TrackIds"/>）の順序と未解決参照を保持したまま、
    /// 指定された楽曲を重複なく末尾へ追加します。
    /// </summary>
    /// <param name="playlist">編集対象のプレイリスト。</param>
    /// <param name="tracksToAdd">追加する楽曲一覧。</param>
    /// <returns>実際に追加された楽曲の読み取り専用リスト。</returns>
    public static IReadOnlyList<Track> AddTracksPreservingOrder(UserPlaylist playlist, IEnumerable<Track> tracksToAdd)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(tracksToAdd);

        List<Track> candidatesToAdd = tracksToAdd.Where(t => t != null).ToList();
        if (candidatesToAdd.Count == 0)
        {
            return Array.Empty<Track>();
        }

        var mergedIds = new List<TrackId>(playlist.TrackIds.Count + candidatesToAdd.Count);
        var existingIdSet = new HashSet<TrackId>(playlist.TrackIds.Count + candidatesToAdd.Count);

        foreach (TrackId existingId in playlist.TrackIds)
        {
            mergedIds.Add(existingId);
            existingIdSet.Add(existingId);
        }

        var addedTracks = new List<Track>();
        foreach (Track track in candidatesToAdd)
        {
            if (!existingIdSet.Add(track.Id))
            {
                continue;
            }

            mergedIds.Add(track.Id);
            addedTracks.Add(track);
        }

        if (addedTracks.Count > 0)
        {
            playlist.ReplaceTracks(mergedIds);
        }

        return addedTracks;
    }

    /// <summary>
    /// プレイリストに保存されている未解決トラック参照を保持したまま、指定された楽曲に対応する参照のみを取り除きます。
    /// </summary>
    /// <param name="playlist">編集対象のプレイリスト。</param>
    /// <param name="trackToRemove">削除する楽曲。</param>
    /// <returns>参照が削除された場合は <see langword="true"/>、一致する参照がなかった場合は <see langword="false"/>。</returns>
    public static bool RemoveTrackPreservingUnresolved(UserPlaylist playlist, Track trackToRemove)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(trackToRemove);

        var updatedIds = playlist.TrackIds.ToList();
        int idIndex = updatedIds.FindIndex(id => id == trackToRemove.Id);
        if (idIndex < 0)
        {
            return false;
        }

        updatedIds.RemoveAt(idIndex);
        playlist.ReplaceTracks(updatedIds);
        return true;
    }

    /// <summary>
    /// 指定された楽曲一覧からプレイリストの <see cref="UserPlaylist.TrackIds"/> を順序通りに同期更新します。
    /// </summary>
    /// <param name="playlist">更新対象のプレイリスト。</param>
    /// <param name="tracks">確定済みの収録楽曲一覧。</param>
    public static void SyncPlaylistTracks(UserPlaylist playlist, IEnumerable<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(tracks);

        var trackList = tracks.Where(t => t != null).ToList();
        playlist.ReplaceTracks(trackList.Select(t => t.Id));
    }
}
