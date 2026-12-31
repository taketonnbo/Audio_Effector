using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// プレイリストの作成、削除、楽曲の追加・削除・並び替えを統括するアプリケーションサービス
/// </summary>
public class PlaylistApplicationService
{
    /// <summary>
    /// プレイリスト名の最大文字数。
    /// </summary>
    public const int MAX_PLAYLIST_NAME_LENGTH = UserPlaylist.MaxNameLength;

    private readonly IPlaylistRepository _playlistRepository;
    private readonly ITrackRepository _trackRepository;
    private readonly IEventBus _eventBus;
    private readonly IFavoriteRepository? _favoriteRepository;

    /// <summary>
    /// PlaylistApplicationServiceを初期化します
    /// </summary>
    /// <param name="playlistRepository">プレイリストリポジトリ</param>
    /// <param name="trackRepository">トラックリポジトリ</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="favoriteRepository">お気に入りリポジトリ（収録トラック詳細取得時にお気に入り状態を最新化する場合に指定）</param>
    public PlaylistApplicationService(
        IPlaylistRepository playlistRepository,
        ITrackRepository trackRepository,
        IEventBus eventBus,
        IFavoriteRepository? favoriteRepository = null)
    {
        _playlistRepository = playlistRepository ?? throw new ArgumentNullException(nameof(playlistRepository));
        _trackRepository = trackRepository ?? throw new ArgumentNullException(nameof(trackRepository));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _favoriteRepository = favoriteRepository;
    }

    /// <summary>
    /// 単一のプレイリストをリポジトリへ保存します。
    /// ディスク上の最新状態へ対象 ID のみマージするため、他プレイリストを消失させません。
    /// </summary>
    /// <param name="playlist">保存対象のプレイリスト。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>非同期タスク。</returns>
    internal async Task SavePlaylistAsync(UserPlaylist playlist, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        await _playlistRepository.SaveAsync(playlist, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// すべてのプレイリストを取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>プレイリストのリスト</returns>
    public async Task<IReadOnlyList<UserPlaylist>> GetAllPlaylistsAsync(CancellationToken cancellationToken = default)
    {
        return await _playlistRepository.GetAllAsync(cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<UserPlaylist>();
    }

    /// <summary>
    /// 指定されたプレイリスト名および任意の初期トラック（トラック ID・ファイルパス・解決済み楽曲）から新しいプレイリストを作成・永続化します。
    /// ID またはファイルパス指定されたトラックが 1 件でもライブラリに存在しない場合は <see cref="KeyNotFoundException"/> をスローし、不完全なプレイリストを保存しません。
    /// </summary>
    /// <param name="name">プレイリスト名（前後空白はトリムされ、空文字および上限超過は <see cref="ArgumentException"/>）。</param>
    /// <param name="initialTrackIds">初期登録するトラック ID 一覧（任意）。</param>
    /// <param name="initialFilePaths">初期登録する音声ファイル絶対パス一覧（任意）。</param>
    /// <param name="initialTracks">初期登録する解決済みトラックエンティティ一覧（任意、ライブラリ検索を省略してそのまま登録する場合に使用）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>作成されたプレイリスト・解決済み収録トラック一覧・重複スキップ一覧を含む結果。</returns>
    public async Task<PlaylistCreationResult> CreatePlaylistAsync(
        string name,
        IReadOnlyList<TrackId>? initialTrackIds = null,
        IReadOnlyList<string>? initialFilePaths = null,
        IReadOnlyList<Track>? initialTracks = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedName = ValidateAndNormalizePlaylistName(name);

        bool hasTrackIds = initialTrackIds is { Count: > 0 };
        bool hasFilePaths = initialFilePaths is { Count: > 0 };
        bool hasInitialTracks = initialTracks is { Count: > 0 };

        var resolvedTracks = new List<Track>();
        var skippedItems = new List<string>();
        var addedTrackIds = new HashSet<TrackId>();

        if (hasInitialTracks)
        {
            foreach (Track track in initialTracks!)
            {
                if (track is null || track.Id.Value == Guid.Empty)
                {
                    continue;
                }

                if (!addedTrackIds.Add(track.Id))
                {
                    skippedItems.Add(track.Id.ToString());
                    continue;
                }

                resolvedTracks.Add(track);
            }
        }

        if (hasTrackIds || hasFilePaths)
        {
            IReadOnlyList<Track> allTracks = await _trackRepository
                .GetAllAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? Array.Empty<Track>();

            if (_favoriteRepository is not null && allTracks.Count > 0)
            {
                IReadOnlyList<FavoriteTrackEntry> favoriteEntries = await _favoriteRepository
                    .GetAllAsync(cancellationToken)
                    .ConfigureAwait(false)
                    ?? Array.Empty<FavoriteTrackEntry>();
                LibraryTrackStateHelper.ApplyFavorites(favoriteEntries, allTracks);
            }

            var tracksById = new Dictionary<TrackId, Track>(allTracks.Count);
            var tracksByPath = new Dictionary<string, Track>(allTracks.Count, StringComparer.OrdinalIgnoreCase);

            foreach (Track track in allTracks)
            {
                tracksById.TryAdd(track.Id, track);
                if (!string.IsNullOrWhiteSpace(track.FilePath))
                {
                    tracksByPath.TryAdd(track.FilePath, track);
                }
            }

            if (hasTrackIds)
            {
                foreach (TrackId trackId in initialTrackIds!)
                {
                    if (!tracksById.TryGetValue(trackId, out Track? track))
                    {
                        throw new KeyNotFoundException($"指定されたトラック ID '{trackId}' はライブラリに存在しません。");
                    }

                    if (!addedTrackIds.Add(track.Id))
                    {
                        skippedItems.Add(trackId.ToString());
                        continue;
                    }

                    resolvedTracks.Add(track);
                }
            }

            if (hasFilePaths)
            {
                foreach (string rawPath in initialFilePaths!)
                {
                    if (string.IsNullOrWhiteSpace(rawPath))
                    {
                        throw new ArgumentException("初期トラックのファイルパスに空の値は指定できません。", nameof(initialFilePaths));
                    }

                    string trimmedPath = rawPath.Trim();
                    if (!tracksByPath.TryGetValue(trimmedPath, out Track? track))
                    {
                        throw new KeyNotFoundException($"指定されたファイルパス '{trimmedPath}' に一致するトラックはライブラリに存在しません。");
                    }

                    if (!addedTrackIds.Add(track.Id))
                    {
                        skippedItems.Add(trimmedPath);
                        continue;
                    }

                    resolvedTracks.Add(track);
                }
            }
        }

        DateTime nowUtc = DateTime.UtcNow;
        var playlist = new UserPlaylist(
            id: PlaylistId.New(),
            name: normalizedName,
            trackIds: resolvedTracks.Select(t => t.Id),
            createdAt: nowUtc,
            updatedAt: nowUtc);

        await _playlistRepository.SaveAsync(playlist, cancellationToken).ConfigureAwait(false);
        await _eventBus.PublishAsync(new PlaylistUpdatedEvent(playlist), cancellationToken).ConfigureAwait(false);

        return PlaylistCreationResult.Create(playlist, resolvedTracks, skippedItems);
    }

    private static string ValidateAndNormalizePlaylistName(string name, string paramName = "name")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("プレイリスト名を指定してください。", paramName);
        }

        string trimmed = name.Trim();
        if (trimmed.Length > MAX_PLAYLIST_NAME_LENGTH)
        {
            throw new ArgumentException(
                $"プレイリスト名は {MAX_PLAYLIST_NAME_LENGTH} 文字以内で指定してください。",
                paramName);
        }

        return trimmed;
    }

    /// <summary>
    /// 指定された ID のプレイリストを単一ロック区間内で削除・永続化し、削除前の最新プレイリスト情報を返します。
    /// 対象プレイリストが存在しない場合は削除処理およびイベント発行を行わず <see langword="null"/> を返します。
    /// </summary>
    /// <param name="id">削除対象のプレイリスト ID。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>削除されたプレイリストエンティティ（対象が存在しない場合は <see langword="null"/>）。</returns>
    public async Task<UserPlaylist?> DeletePlaylistAsync(PlaylistId id, CancellationToken cancellationToken = default)
    {
        UserPlaylist? deleted = await _playlistRepository.DeleteAndReturnAsync(id, cancellationToken).ConfigureAwait(false);
        if (deleted is null)
        {
            return null;
        }

        await _eventBus.PublishAsync(new PlaylistUpdatedEvent(deleted), cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    /// <summary>
    /// 指定されたプレイリストへ複数トラック（トラック ID・ファイルパス・解決済み楽曲）を一括追加し、1 回の排他ロックで原子的に永続化します。
    /// ID またはファイルパス指定されたトラックが 1 件でもライブラリに存在しない場合は <see cref="KeyNotFoundException"/> をスローし、プレイリストを変更しません。
    /// </summary>
    /// <param name="playlistId">編集対象のプレイリスト ID。</param>
    /// <param name="trackIds">追加するトラック ID 一覧（任意）。</param>
    /// <param name="filePaths">追加する音声ファイルの絶対パス一覧（任意）。</param>
    /// <param name="tracks">追加する解決済みトラックエンティティ一覧（任意）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>更新結果（対象プレイリストが存在しない場合は <see langword="null"/>）。</returns>
    public async Task<PlaylistUpdateResult?> AddTracksAsync(
        PlaylistId playlistId,
        IReadOnlyList<TrackId>? trackIds = null,
        IReadOnlyList<string>? filePaths = null,
        IReadOnlyList<Track>? tracks = null,
        CancellationToken cancellationToken = default)
    {
        bool hasTrackIds = trackIds is { Count: > 0 };
        bool hasFilePaths = filePaths is { Count: > 0 };
        bool hasTracks = tracks is { Count: > 0 };
        if (!hasTrackIds && !hasFilePaths && !hasTracks)
        {
            throw new ArgumentException("追加する trackIds、filePaths または tracks を 1 件以上指定してください。", nameof(trackIds));
        }

        Dictionary<TrackId, Track> tracksById = new();
        Dictionary<string, Track> tracksByPath = new(StringComparer.OrdinalIgnoreCase);

        if (hasTrackIds || hasFilePaths)
        {
            (tracksById, tracksByPath) = await LoadTrackLookupsAsync(cancellationToken).ConfigureAwait(false);
        }

        if (hasTracks)
        {
            foreach (Track track in tracks!)
            {
                if (track is not null)
                {
                    tracksById.TryAdd(track.Id, track);
                }
            }
        }

        var candidates = new List<(Track Track, string RawIdentifier)>();
        if (hasTracks)
        {
            foreach (Track track in tracks!)
            {
                if (track is not null && track.Id.Value != Guid.Empty)
                {
                    candidates.Add((track, track.Id.ToString()));
                }
            }
        }

        if (hasTrackIds)
        {
            foreach (TrackId trackId in trackIds!)
            {
                if (!tracksById.TryGetValue(trackId, out Track? track))
                {
                    throw new KeyNotFoundException($"指定されたトラック ID '{trackId}' はライブラリに存在しません。");
                }

                candidates.Add((track, trackId.ToString()));
            }
        }

        if (hasFilePaths)
        {
            foreach (string rawPath in filePaths!)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    throw new ArgumentException("追加トラックのファイルパスに空の値は指定できません。", nameof(filePaths));
                }

                string trimmedPath = rawPath.Trim();
                if (!tracksByPath.TryGetValue(trimmedPath, out Track? track))
                {
                    throw new KeyNotFoundException($"指定されたファイルパス '{trimmedPath}' に一致するトラックはライブラリに存在しません。");
                }

                candidates.Add((track, trimmedPath));
            }
        }

        int addedCount = 0;
        var skippedItems = new List<string>();

        UserPlaylist? updatedPlaylist = await _playlistRepository.UpdateAsync(
            playlistId,
            current =>
            {
                addedCount = 0;
                skippedItems.Clear();

                var mergedIds = new List<TrackId>(current.TrackIds.Count + candidates.Count);
                var existingIdSet = new HashSet<TrackId>(current.TrackIds.Count + candidates.Count);

                foreach (TrackId existingId in current.TrackIds)
                {
                    mergedIds.Add(existingId);
                    existingIdSet.Add(existingId);
                }

                foreach ((Track track, string rawIdentifier) in candidates)
                {
                    if (!existingIdSet.Add(track.Id))
                    {
                        skippedItems.Add(rawIdentifier);
                        continue;
                    }

                    mergedIds.Add(track.Id);
                    addedCount++;
                }

                if (addedCount == 0)
                {
                    return false;
                }

                current.ReplaceTracks(mergedIds);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        if (updatedPlaylist is null)
        {
            return null;
        }

        if (addedCount > 0)
        {
            await _eventBus.PublishAsync(new PlaylistUpdatedEvent(updatedPlaylist), cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<Track> resolvedTracks = ResolveTracksFromLookups(updatedPlaylist, tracksById);
        return PlaylistUpdateResult.Create(updatedPlaylist, resolvedTracks, addedCount, skippedItems);
    }

    /// <summary>
    /// 指定されたプレイリストから、インデックス配列またはトラック ID 配列に一致する楽曲を一括削除します。
    /// 複数インデックス同時指定時は降順処理によりインデックスずれを防止します。
    /// </summary>
    /// <param name="playlistId">編集対象のプレイリスト ID。</param>
    /// <param name="indices">削除する 0 始まりインデックス一覧（任意）。</param>
    /// <param name="trackIds">削除するトラック ID 一覧（任意）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>更新結果（対象プレイリストが存在しない場合は <see langword="null"/>）。</returns>
    public async Task<PlaylistUpdateResult?> RemoveTracksAsync(
        PlaylistId playlistId,
        IReadOnlyList<int>? indices = null,
        IReadOnlyList<TrackId>? trackIds = null,
        CancellationToken cancellationToken = default)
    {
        bool hasIndices = indices is { Count: > 0 };
        bool hasTrackIds = trackIds is { Count: > 0 };
        if (!hasIndices && !hasTrackIds)
        {
            throw new ArgumentException("削除する indices または trackIds を 1 件以上指定してください。", nameof(indices));
        }

        if (hasIndices)
        {
            foreach (int index in indices!)
            {
                if (index < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(indices), index, "indices には 0 以上のインデックスを指定してください。");
                }
            }
        }

        (Dictionary<TrackId, Track> tracksById, _) =
            await LoadTrackLookupsAsync(cancellationToken).ConfigureAwait(false);

        int removedCount = 0;
        var skippedItems = new List<string>();

        UserPlaylist? updatedPlaylist = await _playlistRepository.UpdateAsync(
            playlistId,
            current =>
            {
                removedCount = 0;
                skippedItems.Clear();

                int currentCount = current.TrackIds.Count;

                if (hasIndices)
                {
                    foreach (int index in indices!)
                    {
                        if (index < 0 || index >= currentCount)
                        {
                            throw new ArgumentOutOfRangeException(
                                nameof(indices),
                                index,
                                $"インデックス {index} はプレイリストの収録範囲（0〜{Math.Max(0, currentCount - 1)}）外です。");
                        }
                    }
                }

                var updatedIds = current.TrackIds.ToList();

                if (hasIndices)
                {
                    foreach (int index in indices!.Distinct().OrderByDescending(i => i))
                    {
                        updatedIds.RemoveAt(index);
                        removedCount++;
                    }
                }

                if (hasTrackIds)
                {
                    foreach (TrackId targetId in trackIds!)
                    {
                        bool matchedAny = false;
                        for (int i = updatedIds.Count - 1; i >= 0; i--)
                        {
                            if (updatedIds[i] == targetId)
                            {
                                updatedIds.RemoveAt(i);
                                removedCount++;
                                matchedAny = true;
                            }
                        }

                        if (!matchedAny)
                        {
                            skippedItems.Add(targetId.ToString());
                        }
                    }
                }

                if (removedCount == 0)
                {
                    return false;
                }

                current.ReplaceTracks(updatedIds);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        if (updatedPlaylist is null)
        {
            return null;
        }

        if (removedCount > 0)
        {
            await _eventBus.PublishAsync(new PlaylistUpdatedEvent(updatedPlaylist), cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<Track> resolvedTracks = ResolveTracksFromLookups(updatedPlaylist, tracksById);
        return PlaylistUpdateResult.Create(updatedPlaylist, resolvedTracks, removedCount, skippedItems);
    }

    /// <summary>
    /// プレイリスト内のトラック順序を並び替え、永続化します。
    /// 範囲外インデックスが指定された場合は <see cref="ArgumentOutOfRangeException"/> をスローします。
    /// </summary>
    /// <param name="playlistId">編集対象のプレイリスト ID。</param>
    /// <param name="fromIndex">移動元インデックス（0 始まり）。</param>
    /// <param name="toIndex">移動先インデックス（0 始まり）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>更新結果（対象プレイリストが存在しない場合は <see langword="null"/>）。</returns>
    public async Task<PlaylistUpdateResult?> ReorderTrackAsync(
        PlaylistId playlistId,
        int fromIndex,
        int toIndex,
        CancellationToken cancellationToken = default)
    {
        if (fromIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fromIndex), fromIndex, "fromIndex は 0 以上で指定してください。");
        }

        if (toIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(toIndex), toIndex, "toIndex は 0 以上で指定してください。");
        }

        int movedCount = 0;

        UserPlaylist? updatedPlaylist = await _playlistRepository.UpdateAsync(
            playlistId,
            current =>
            {
                movedCount = 0;
                int currentCount = current.TrackIds.Count;

                if (fromIndex >= currentCount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(fromIndex),
                        fromIndex,
                        $"fromIndex ({fromIndex}) はプレイリストの収録範囲外です。");
                }

                if (toIndex >= currentCount)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(toIndex),
                        toIndex,
                        $"toIndex ({toIndex}) はプレイリストの収録範囲外です。");
                }

                if (fromIndex == toIndex)
                {
                    return false;
                }

                current.Reorder(fromIndex, toIndex);
                movedCount = 1;
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        if (updatedPlaylist is null)
        {
            return null;
        }

        if (movedCount > 0)
        {
            await _eventBus.PublishAsync(new PlaylistUpdatedEvent(updatedPlaylist), cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<Track> resolvedTracks = await ResolvePlaylistTracksAsync(updatedPlaylist, cancellationToken).ConfigureAwait(false);
        return PlaylistUpdateResult.Create(updatedPlaylist, resolvedTracks, movedCount);
    }

    /// <summary>
    /// 指定されたプレイリストの名称を変更して永続化し、<see cref="PlaylistUpdatedEvent"/> を発行します。
    /// </summary>
    /// <param name="playlistId">編集対象のプレイリスト ID。</param>
    /// <param name="newName">新しいプレイリスト名（前後空白はトリムされ、空文字および上限超過は <see cref="ArgumentException"/>）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>更新結果（対象プレイリストが存在しない場合は <see langword="null"/>）。</returns>
    public async Task<PlaylistUpdateResult?> RenamePlaylistAsync(
        PlaylistId playlistId,
        string newName,
        CancellationToken cancellationToken = default)
    {
        string normalizedName = ValidateAndNormalizePlaylistName(newName, nameof(newName));
        int changedCount = 0;

        UserPlaylist? updatedPlaylist = await _playlistRepository.UpdateAsync(
            playlistId,
            current =>
            {
                changedCount = 0;
                if (string.Equals(current.Name, normalizedName, StringComparison.Ordinal))
                {
                    return false;
                }

                current.Rename(normalizedName);
                changedCount = 1;
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        if (updatedPlaylist is null)
        {
            return null;
        }

        if (changedCount > 0)
        {
            await _eventBus.PublishAsync(new PlaylistUpdatedEvent(updatedPlaylist), cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<Track> resolvedTracks = await ResolvePlaylistTracksAsync(updatedPlaylist, cancellationToken).ConfigureAwait(false);
        return PlaylistUpdateResult.Create(updatedPlaylist, resolvedTracks, changedCount);
    }

    private async Task<(Dictionary<TrackId, Track> TracksById, Dictionary<string, Track> TracksByPath)> LoadTrackLookupsAsync(
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Track> allTracks = await _trackRepository
            .GetAllAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<Track>();

        if (_favoriteRepository is not null && allTracks.Count > 0)
        {
            IReadOnlyList<FavoriteTrackEntry> favoriteEntries = await _favoriteRepository
                .GetAllAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? Array.Empty<FavoriteTrackEntry>();
            LibraryTrackStateHelper.ApplyFavorites(favoriteEntries, allTracks);
        }

        var tracksById = new Dictionary<TrackId, Track>(allTracks.Count);
        var tracksByPath = new Dictionary<string, Track>(allTracks.Count, StringComparer.OrdinalIgnoreCase);

        foreach (Track track in allTracks)
        {
            tracksById.TryAdd(track.Id, track);
            if (!string.IsNullOrWhiteSpace(track.FilePath))
            {
                tracksByPath.TryAdd(track.FilePath, track);
            }
        }

        return (tracksById, tracksByPath);
    }

    private static List<Track> ResolveTracksFromLookups(
        UserPlaylist playlist,
        Dictionary<TrackId, Track> tracksById)
    {
        var resolved = new List<Track>(playlist.TrackIds.Count);

        foreach (TrackId trackId in playlist.TrackIds)
        {
            if (tracksById.TryGetValue(trackId, out Track? track))
            {
                resolved.Add(track);
            }
        }

        return resolved;
    }

    /// <summary>
    /// キーワードおよびページネーションを指定してプレイリストを検索します。
    /// </summary>
    /// <param name="query">検索条件およびページネーション指定。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>一致総件数およびページ適用後のプレイリスト一覧を含む検索結果。</returns>
    public async Task<PlaylistSearchResult> SearchPlaylistsAsync(
        PlaylistSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Limit < PlaylistSearchQuery.MIN_LIMIT || query.Limit > PlaylistSearchQuery.MAX_LIMIT)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Limit,
                $"limit は {PlaylistSearchQuery.MIN_LIMIT}〜{PlaylistSearchQuery.MAX_LIMIT} の範囲で指定してください。");
        }

        if (query.Offset < PlaylistSearchQuery.DEFAULT_OFFSET)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Offset,
                $"offset は {PlaylistSearchQuery.DEFAULT_OFFSET} 以上で指定してください。");
        }

        string? trimmedKeyword = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim();

        IReadOnlyList<UserPlaylist> allPlaylists = await _playlistRepository
            .GetAllAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<UserPlaylist>();

        if (allPlaylists.Count == 0)
        {
            return new PlaylistSearchResult(Array.Empty<UserPlaylist>(), 0, query.Offset, query.Limit);
        }

        IEnumerable<UserPlaylist> filtered = allPlaylists;

        if (trimmedKeyword is not null)
        {
            filtered = filtered.Where(p => p.Name.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase));
        }

        var ordered = filtered
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id.Value)
            .ToList();

        int totalCount = ordered.Count;
        var paged = ordered
            .Skip(query.Offset)
            .Take(query.Limit)
            .ToList();

        IReadOnlyDictionary<PlaylistId, IReadOnlyList<Track>>? tracksByPlaylistId = null;
        if (query.IncludeTracks && paged.Count > 0)
        {
            tracksByPlaylistId = await ResolvePlaylistTracksMapAsync(paged, cancellationToken).ConfigureAwait(false);
        }

        return new PlaylistSearchResult(paged, totalCount, query.Offset, query.Limit, tracksByPlaylistId);
    }

    /// <summary>
    /// プレイリストに属するトラックエンティティのリストを順序通りに取得します。
    /// 既に解決済みの <paramref name="playlist"/> が渡された場合はリポジトリ再読込を省略して直接解決します。
    /// </summary>
    /// <param name="playlistId">プレイリストID</param>
    /// <param name="playlist">既に取得済みのプレイリストエンティティ（任意）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>トラックエンティティのリスト</returns>
    public async Task<IReadOnlyList<Track>> GetPlaylistTracksAsync(
        PlaylistId playlistId,
        UserPlaylist? playlist = null,
        CancellationToken cancellationToken = default)
    {
        var targetPlaylist = playlist ?? await _playlistRepository.GetByIdAsync(playlistId, cancellationToken).ConfigureAwait(false);
        if (targetPlaylist == null) return Array.Empty<Track>();

        return await ResolvePlaylistTracksAsync(targetPlaylist, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 指定されたプレイリストの <see cref="UserPlaylist.TrackIds"/> から収録トラック詳細を順序通りに解決します。
    /// </summary>
    /// <param name="playlist">対象のプレイリスト。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>解決されたトラックエンティティの読み取り専用リスト。</returns>
    internal async Task<IReadOnlyList<Track>> ResolvePlaylistTracksAsync(
        UserPlaylist playlist,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(playlist);

        IReadOnlyDictionary<PlaylistId, IReadOnlyList<Track>> map = await ResolvePlaylistTracksMapAsync(
            [playlist],
            cancellationToken).ConfigureAwait(false);

        return map.TryGetValue(playlist.Id, out IReadOnlyList<Track>? tracks)
            ? tracks
            : Array.Empty<Track>();
    }

    /// <summary>
    /// 複数のプレイリストに対して収録トラック詳細を一括解決し、プレイリスト ID ごとのマップを返します。
    /// </summary>
    /// <param name="playlists">対象のプレイリスト一覧。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>プレイリスト ID をキー、解決されたトラック一覧を値とする読み取り専用辞書。</returns>
    internal async Task<IReadOnlyDictionary<PlaylistId, IReadOnlyList<Track>>> ResolvePlaylistTracksMapAsync(
        IReadOnlyList<UserPlaylist> playlists,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(playlists);

        var result = new Dictionary<PlaylistId, IReadOnlyList<Track>>(playlists.Count);
        if (playlists.Count == 0)
        {
            return result;
        }

        IReadOnlyList<Track> allTracks = await _trackRepository.GetAllAsync(cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<Track>();

        // お気に入り永続化データ（favorites.json）を正本として全曲で読み取り専用照合を行い、収録トラックの IsFavorite を最新化する
        if (_favoriteRepository is not null && allTracks.Count > 0)
        {
            IReadOnlyList<FavoriteTrackEntry> favoriteEntries = await _favoriteRepository
                .GetAllAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? Array.Empty<FavoriteTrackEntry>();
            LibraryTrackStateHelper.ApplyFavorites(favoriteEntries, allTracks);
        }

        var tracksById = new Dictionary<TrackId, Track>(allTracks.Count);
        foreach (Track track in allTracks)
        {
            tracksById.TryAdd(track.Id, track);
        }

        foreach (UserPlaylist playlist in playlists)
        {
            result[playlist.Id] = ResolveTracksFromLookups(playlist, tracksById);
        }

        return result;
    }

    /// <summary>
    /// 削除取り消し（Undo）用にプレイリストを同一 ID・元属性・元トラック順で復元します（Gate 9 対象外の内部ヘルパー）。
    /// </summary>
    /// <param name="snapshot">復元対象のプレイリストスナップショット。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>復元後のプレイリスト。</returns>
    internal async Task<UserPlaylist> RestorePlaylistSnapshotAsync(
        UserPlaylist snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var restored = new UserPlaylist(
            snapshot.Id,
            snapshot.Name,
            snapshot.TrackIds.ToList(),
            snapshot.CreatedAt,
            snapshot.UpdatedAt);

        await _playlistRepository.SaveAsync(restored, cancellationToken).ConfigureAwait(false);
        await _eventBus.PublishAsync(new PlaylistUpdatedEvent(restored), cancellationToken).ConfigureAwait(false);
        return restored;
    }

    /// <summary>
    /// プレイリストの収録トラック ID 一覧へ指定のトラック ID を指定位置（範囲クランプ・重複除外）で再挿入します（Undo / Redo 用内部ヘルパー）。
    /// </summary>
    /// <param name="playlistId">対象プレイリスト ID。</param>
    /// <param name="entries">再挿入する (元インデックス, トラック ID) の一覧。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>更新後のプレイリスト（対象が存在しない場合は <see langword="null"/>）。</returns>
    internal async Task<UserPlaylist?> RestoreTrackEntriesAsync(
        PlaylistId playlistId,
        IReadOnlyList<(int Index, TrackId TrackId)> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return null;
        }

        bool changed = false;
        UserPlaylist? updated = await _playlistRepository.UpdateAsync(
            playlistId,
            current =>
            {
                changed = false;
                var list = current.TrackIds.ToList();
                var existing = new HashSet<TrackId>(list);
                foreach ((int rawIndex, TrackId trackId) in entries.OrderBy(e => e.Index))
                {
                    if (trackId.Value == Guid.Empty || !existing.Add(trackId))
                    {
                        continue;
                    }

                    int insertAt = Math.Clamp(rawIndex, 0, list.Count);
                    list.Insert(insertAt, trackId);
                    changed = true;
                }

                if (!changed)
                {
                    return false;
                }

                current.ReplaceTracks(list);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        if (updated is not null && changed)
        {
            await _eventBus.PublishAsync(new PlaylistUpdatedEvent(updated), cancellationToken).ConfigureAwait(false);
        }

        return updated;
    }
}
