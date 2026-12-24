using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 楽曲単位のカスタムタグ管理（単曲／アルバム全曲一括追加・削除、オートコンプリート候補抽出、タグクラウド集計）および
/// タグ条件（AND / OR）に基づくスマートミックス生成を担うアプリケーションサービス
/// </summary>
public sealed class SmartTagsApplicationService
{
    /// <summary>
    /// オートコンプリート候補の既定最大件数
    /// </summary>
    public const int DefaultMaxSuggestions = 8;

    /// <summary>
    /// スマートミックス生成の最大曲数既定値。
    /// </summary>
    public const int DEFAULT_MAX_TRACKS = 30;

    /// <summary>
    /// スマートミックス生成の最大曲数下限値。
    /// </summary>
    public const int MIN_MAX_TRACKS = 1;

    /// <summary>
    /// スマートミックス生成の最大曲数上限値。
    /// </summary>
    public const int MAX_MAX_TRACKS = 200;

    private readonly ITagRepository _tagRepository;
    private readonly PlaylistApplicationService? _playlistService;
    private readonly Func<int, int> _nextRandomInt;

    /// <summary>
    /// カスタムタグデータが更新された際に発生するイベント
    /// </summary>
    public event Action? TagsChanged;

    /// <summary>
    /// <see cref="SmartTagsApplicationService"/> を初期化します
    /// </summary>
    /// <param name="tagRepository">カスタムタグ永続化リポジトリ</param>
    /// <param name="nextRandomInt">シャッフル時の乱数生成関数（0 以上 maxExclusive 未満。未指定時は <see cref="Random.Shared"/> を使用）</param>
    public SmartTagsApplicationService(
        ITagRepository tagRepository,
        Func<int, int>? nextRandomInt = null)
        : this(tagRepository, playlistService: null, nextRandomInt: nextRandomInt)
    {
    }

    /// <summary>
    /// <see cref="SmartTagsApplicationService"/> をプレイリスト保存機能付きで初期化します
    /// </summary>
    /// <param name="tagRepository">カスタムタグ永続化リポジトリ</param>
    /// <param name="playlistService">スマートミックスのユーザープレイリスト保存に使用するプレイリストアプリケーションサービス（任意）</param>
    /// <param name="nextRandomInt">シャッフル時の乱数生成関数（0 以上 maxExclusive 未満。未指定時は <see cref="Random.Shared"/> を使用）</param>
    public SmartTagsApplicationService(
        ITagRepository tagRepository,
        PlaylistApplicationService? playlistService,
        Func<int, int>? nextRandomInt = null)
    {
        _tagRepository = tagRepository ?? throw new ArgumentNullException(nameof(tagRepository));
        _playlistService = playlistService;
        _nextRandomInt = nextRandomInt ?? (maxExclusive => Random.Shared.Next(maxExclusive));
    }

    /// <summary>
    /// 指定された楽曲エンティティの <see cref="Track.Tags"/> をリポジトリの最新状態で同期（ハイドレーション）します
    /// </summary>
    /// <param name="track">同期対象の楽曲エンティティ</param>
    internal void HydrateTrackTags(Track? track)
    {
        if (track == null || track.Id.Value == Guid.Empty)
        {
            return;
        }

        IReadOnlyList<TagName> tags = _tagRepository.GetTagsByTrackIdAsync(track.Id).GetAwaiter().GetResult();
        track.ReplaceTags(tags);
    }

    /// <summary>
    /// 指定された楽曲エンティティ一覧の <see cref="Track.Tags"/> をリポジトリの最新状態で一括同期（ハイドレーション）します
    /// </summary>
    /// <param name="tracks">同期対象の楽曲エンティティ一覧</param>
    internal void HydrateTracksTags(IEnumerable<Track>? tracks)
    {
        if (tracks == null)
        {
            return;
        }

        IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>> assignments = _tagRepository
            .GetAllTagAssignmentsAsync()
            .GetAwaiter()
            .GetResult();
        LibraryTrackStateHelper.ApplyTags(assignments, tracks);
    }

    /// <summary>
    /// 指定された楽曲に付与されているタグ一覧を取得します
    /// </summary>
    /// <param name="trackId">楽曲ID</param>
    /// <returns>付与済みタグ名一覧</returns>
    public IReadOnlyList<string> GetTagsForTrack(TrackId trackId)
    {
        if (trackId.Value == Guid.Empty)
        {
            return Array.Empty<string>();
        }

        IReadOnlyList<TagName> tags = _tagRepository.GetTagsByTrackIdAsync(trackId).GetAwaiter().GetResult();
        return tags.Count == 0
            ? Array.Empty<string>()
            : tags.Select(t => t.Value).ToArray();
    }

    /// <summary>
    /// 指定された単一または複数楽曲（アルバム全曲など）へカスタムタグを追加し、任意で対象 <see cref="Track.Tags"/> を同期します
    /// </summary>
    /// <param name="trackIds">対象楽曲のトラックID一覧</param>
    /// <param name="rawTag">追加するタグ文字列</param>
    /// <param name="tracksToHydrate">永続化成功後に <see cref="Track.Tags"/> を同期する対象トラック一覧（任意）</param>
    /// <returns>新規にタグが追加された楽曲数</returns>
    public int AddTagToTracks(
        IEnumerable<TrackId>? trackIds,
        string? rawTag,
        IEnumerable<Track>? tracksToHydrate = null)
    {
        if (trackIds == null)
        {
            return 0;
        }

        if (!TagName.TryParse(rawTag, out TagName parsedTag))
        {
            return 0;
        }

        List<TrackId> distinctIds = trackIds
            .Where(id => id.Value != Guid.Empty)
            .Distinct()
            .ToList();
        if (distinctIds.Count == 0)
        {
            return 0;
        }

        int addedCount = _tagRepository.AddTagToTracksAsync(distinctIds, parsedTag).GetAwaiter().GetResult();

        if (addedCount > 0)
        {
            if (tracksToHydrate != null)
            {
                HydrateTracksTags(tracksToHydrate);
            }

            TagsChanged?.Invoke();
        }

        return addedCount;
    }

    /// <summary>
    /// 指定された単一または複数楽曲（アルバム全曲など）からカスタムタグを削除し、任意で対象 <see cref="Track.Tags"/> を同期します
    /// </summary>
    /// <param name="trackIds">対象楽曲のトラックID一覧</param>
    /// <param name="rawTag">削除するタグ文字列</param>
    /// <param name="tracksToHydrate">永続化成功後に <see cref="Track.Tags"/> を同期する対象トラック一覧（任意）</param>
    /// <returns>タグが削除された楽曲数</returns>
    public int RemoveTagFromTracks(
        IEnumerable<TrackId>? trackIds,
        string? rawTag,
        IEnumerable<Track>? tracksToHydrate = null)
    {
        if (trackIds == null)
        {
            return 0;
        }

        if (!TagName.TryParse(rawTag, out TagName parsedTag))
        {
            return 0;
        }

        List<TrackId> distinctIds = trackIds
            .Where(id => id.Value != Guid.Empty)
            .Distinct()
            .ToList();
        if (distinctIds.Count == 0)
        {
            return 0;
        }

        int removedCount = _tagRepository.RemoveTagFromTracksAsync(distinctIds, parsedTag).GetAwaiter().GetResult();

        if (removedCount > 0)
        {
            if (tracksToHydrate != null)
            {
                HydrateTracksTags(tracksToHydrate);
            }

            TagsChanged?.Invoke();
        }

        return removedCount;
    }

    /// <summary>
    /// 永続化されているすべてのカスタムタグ名（重複除去済み）を非同期で取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>登録済みカスタムタグ名一覧</returns>
    public async Task<IReadOnlyList<string>> GetAllTagNamesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>> assignments = await _tagRepository
            .GetAllTagAssignmentsAsync(cancellationToken)
            .ConfigureAwait(false);
        if (assignments.Count == 0)
        {
            return Array.Empty<string>();
        }

        var result = new HashSet<TagName>();
        foreach (IReadOnlyList<TagName> tags in assignments.Values)
        {
            foreach (TagName tag in tags)
            {
                if (!tag.IsEmpty)
                {
                    result.Add(tag);
                }
            }
        }

        return result.Select(t => t.Value).ToList();
    }

    /// <summary>
    /// ライブラリ全体におけるカスタムタグの集計一覧（使用件数降順・タグ名コードポイント順）を取得します
    /// </summary>
    /// <param name="libraryTracks">集計対象のライブラリ楽曲一覧（未指定時は永続化済み全楽曲を対象に集計）</param>
    /// <returns>使用件数降順・タグ名昇順（コードポイント順）のタグ集計一覧</returns>
    public IReadOnlyList<TagSummary> GetTagCloud(IEnumerable<Track>? libraryTracks = null)
    {
        IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>> assignments = _tagRepository.GetAllTagAssignmentsAsync().GetAwaiter().GetResult();
        if (assignments.Count == 0)
        {
            return Array.Empty<TagSummary>();
        }

        HashSet<TrackId>? allowedTrackIds = null;
        if (libraryTracks != null)
        {
            allowedTrackIds = new HashSet<TrackId>(
                libraryTracks
                    .Where(t => t != null && t.Id.Value != Guid.Empty)
                    .Select(t => t.Id));

            if (allowedTrackIds.Count == 0)
            {
                return Array.Empty<TagSummary>();
            }
        }

        var counts = new Dictionary<TagName, (TagName DisplayTag, int Count)>();
        foreach (KeyValuePair<TrackId, IReadOnlyList<TagName>> entry in assignments)
        {
            if (allowedTrackIds != null && !allowedTrackIds.Contains(entry.Key))
            {
                continue;
            }

            foreach (TagName tag in entry.Value)
            {
                if (tag.IsEmpty)
                {
                    continue;
                }

                if (counts.TryGetValue(tag, out (TagName DisplayTag, int Count) existing))
                {
                    counts[tag] = (existing.DisplayTag, existing.Count + 1);
                }
                else
                {
                    counts[tag] = (tag, 1);
                }
            }
        }

        return counts.Values
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.DisplayTag)
            .Select(item => new TagSummary(item.DisplayTag.Value, item.Count))
            .ToList();
    }

    /// <summary>
    /// 入力中文字列に一致する既存タグのオートコンプリート候補一覧を大文字・小文字を区別して抽出します（非空クエリ時は前方一致優先・使用件数降順・タグ名コードポイント順、空クエリ時は使用件数降順・タグ名コードポイント順）
    /// </summary>
    /// <param name="query">入力中文字列（空または空白のみの場合は全登録タグから上限件数まで抽出）</param>
    /// <param name="excludeTags">候補から除外するタグ一覧（対象曲へ付与済みのタグなど）</param>
    /// <param name="maxCount">返却する最大候補数</param>
    /// <returns>オートコンプリート候補のタグ名一覧</returns>
    public IReadOnlyList<string> GetAutocompleteSuggestions(
        string? query,
        IEnumerable<string>? excludeTags = null,
        int maxCount = DefaultMaxSuggestions)
    {
        if (maxCount <= 0)
        {
            return Array.Empty<string>();
        }

        string normalizedQuery = TagName.Normalize(query);

        var excludedSet = new HashSet<TagName>();
        if (excludeTags != null)
        {
            foreach (string rawExclude in excludeTags)
            {
                if (TagName.TryParse(rawExclude, out TagName excludedTag))
                {
                    excludedSet.Add(excludedTag);
                }
            }
        }

        IReadOnlyList<TagSummary> allTags = GetTagCloud();
        if (allTags.Count == 0)
        {
            return Array.Empty<string>();
        }

        IEnumerable<TagSummary> candidates = allTags
            .Where(summary => !TagName.TryParse(summary.TagName, out TagName summaryTag) || !excludedSet.Contains(summaryTag));

        if (string.IsNullOrEmpty(normalizedQuery))
        {
            return candidates
                .OrderByDescending(summary => summary.TrackCount)
                .ThenBy(summary => summary.TagName, StringComparer.Ordinal)
                .Take(maxCount)
                .Select(summary => summary.TagName)
                .ToList();
        }

        return candidates
            .Where(summary => summary.TagName.Contains(normalizedQuery, StringComparison.Ordinal))
            .OrderByDescending(summary => summary.TagName.StartsWith(normalizedQuery, StringComparison.Ordinal))
            .ThenByDescending(summary => summary.TrackCount)
            .ThenBy(summary => summary.TagName, StringComparer.Ordinal)
            .Take(maxCount)
            .Select(summary => summary.TagName)
            .ToList();
    }

    /// <summary>
    /// 指定されたタグ一覧と一致モード（AND / OR）に該当するライブラリ楽曲を抽出します
    /// </summary>
    /// <param name="libraryTracks">検索対象のライブラリ楽曲一覧</param>
    /// <param name="selectedTags">選択されているタグ名一覧</param>
    /// <param name="matchMode">複数タグの一致判定モード</param>
    /// <returns>条件に一致する楽曲一覧</returns>
    public IReadOnlyList<Track> FilterTracks(
        IEnumerable<Track>? libraryTracks,
        IEnumerable<string>? selectedTags,
        TagMatchMode matchMode)
    {
        if (libraryTracks == null || selectedTags == null)
        {
            return Array.Empty<Track>();
        }

        List<TagName> normalizedSelectedTags = NormalizeDistinctTags(selectedTags);
        if (normalizedSelectedTags.Count == 0)
        {
            return Array.Empty<Track>();
        }

        IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>> assignments = _tagRepository.GetAllTagAssignmentsAsync().GetAwaiter().GetResult();
        if (assignments.Count == 0)
        {
            return Array.Empty<Track>();
        }

        var matched = new List<Track>();
        var seenTrackIds = new HashSet<TrackId>();

        foreach (Track track in libraryTracks)
        {
            if (track == null || track.Id.Value == Guid.Empty)
            {
                continue;
            }

            if (!seenTrackIds.Add(track.Id))
            {
                continue;
            }

            if (!assignments.TryGetValue(track.Id, out IReadOnlyList<TagName>? trackTags) || trackTags.Count == 0)
            {
                continue;
            }

            bool isMatch = matchMode == TagMatchMode.And
                ? normalizedSelectedTags.All(selected => trackTags.Contains(selected))
                : normalizedSelectedTags.Any(selected => trackTags.Contains(selected));

            if (isMatch)
            {
                matched.Add(track);
            }
        }

        return matched;
    }

    /// <summary>
    /// 指定されたタグ条件に一致する楽曲を抽出し、Fisher-Yates シャッフルしたスマートミックス再生リストを生成します
    /// </summary>
    /// <param name="libraryTracks">検索対象のライブラリ楽曲一覧</param>
    /// <param name="selectedTags">選択されているタグ名一覧</param>
    /// <param name="matchMode">複数タグの一致判定モード</param>
    /// <returns>シャッフル済みの楽曲一覧（一致 0 件時は空配列）</returns>
    public IReadOnlyList<Track> GenerateShuffledMix(
        IEnumerable<Track>? libraryTracks,
        IEnumerable<string>? selectedTags,
        TagMatchMode matchMode)
    {
        IReadOnlyList<Track> filtered = FilterTracks(libraryTracks, selectedTags, matchMode);
        if (filtered.Count <= 1)
        {
            return filtered;
        }

        var shuffled = new List<Track>(filtered);
        for (int i = shuffled.Count - 1; i > 0; i--)
        {
            int swapIndex = _nextRandomInt(i + 1);
            if (swapIndex < 0 || swapIndex > i)
            {
                swapIndex = Math.Abs(swapIndex) % (i + 1);
            }

            (shuffled[i], shuffled[swapIndex]) = (shuffled[swapIndex], shuffled[i]);
        }

        return shuffled;
    }

    /// <summary>
    /// 拡張条件（除外タグ・最大曲数上限・新規ユーザープレイリスト保存）を適用してスマートミックスを生成します
    /// </summary>
    /// <param name="request">拡張スマートミックス生成リクエスト</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>抽出楽曲一覧・一致総数・提案プレイリスト名・保存結果を含む生成結果</returns>
    public async Task<SmartMixResult> GenerateSmartMixAsync(
        SmartMixRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.MaxTracks < MIN_MAX_TRACKS || request.MaxTracks > MAX_MAX_TRACKS)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.MaxTracks,
                $"maxTracks は {MIN_MAX_TRACKS}〜{MAX_MAX_TRACKS} の範囲で指定してください。");
        }

        string? normalizedPlaylistName = null;
        if (request.PlaylistName is not null)
        {
            if (string.IsNullOrWhiteSpace(request.PlaylistName))
            {
                throw new ArgumentException(
                    "playlistName に空または空白のみの文字列は指定できません（自動生成する場合は省略してください）。",
                    nameof(request));
            }

            normalizedPlaylistName = request.PlaylistName.Trim();
            if (normalizedPlaylistName.Length > PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH)
            {
                throw new ArgumentException(
                    $"playlistName は {PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH} 文字以内で指定してください。",
                    nameof(request));
            }
        }

        List<string> normalizedIncludeTags = request.IncludeTags is null
            ? new List<string>()
            : NormalizeDistinctTags(request.IncludeTags).Select(t => t.Value).ToList();

        List<string> normalizedExcludeTags = request.ExcludeTags is null
            ? new List<string>()
            : NormalizeDistinctTags(request.ExcludeTags).Select(t => t.Value).ToList();

        IReadOnlyList<Track> candidates = GenerateShuffledMix(
            request.LibraryTracks,
            normalizedIncludeTags,
            request.MatchMode);

        IReadOnlyList<Track> filteredCandidates = candidates;
        if (normalizedExcludeTags.Count > 0 && candidates.Count > 0)
        {
            IReadOnlyList<Track> excludedTracks = FilterTracks(
                candidates,
                normalizedExcludeTags,
                TagMatchMode.Or);

            if (excludedTracks.Count > 0)
            {
                var excludedTrackIds = new HashSet<TrackId>(excludedTracks.Select(t => t.Id));
                filteredCandidates = candidates
                    .Where(t => !excludedTrackIds.Contains(t.Id))
                    .ToList();
            }
        }

        int totalMatchedCount = filteredCandidates.Count;
        List<Track> selectedTracks = filteredCandidates.Take(request.MaxTracks).ToList();
        string suggestedPlaylistName = SmartTagsMixHelper.BuildSmartMixPlaylistName(
            normalizedIncludeTags,
            request.MatchMode);

        UserPlaylist? savedPlaylist = null;
        if (request.SaveAsPlaylist && selectedTracks.Count > 0)
        {
            if (_playlistService is null)
            {
                throw new InvalidOperationException(
                    "スマートミックスのプレイリスト保存には PlaylistApplicationService の注入が必要です。");
            }

            string effectiveName = normalizedPlaylistName ?? suggestedPlaylistName;
            if (effectiveName.Length > PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH)
            {
                effectiveName = effectiveName[..PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH].TrimEnd();
            }

            PlaylistCreationResult created = await _playlistService
                .CreatePlaylistAsync(
                    effectiveName,
                    initialTrackIds: null,
                    initialFilePaths: null,
                    initialTracks: selectedTracks,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            savedPlaylist = created.Playlist;
        }

        return new SmartMixResult(
            Tracks: selectedTracks,
            TotalMatchedCount: totalMatchedCount,
            NormalizedIncludeTags: normalizedIncludeTags,
            NormalizedExcludeTags: normalizedExcludeTags,
            SuggestedPlaylistName: suggestedPlaylistName,
            SavedPlaylist: savedPlaylist);
    }

    private static List<TagName> NormalizeDistinctTags(IEnumerable<string> rawTags)
    {
        var result = new List<TagName>();
        var seen = new HashSet<TagName>();
        foreach (string rawTag in rawTags)
        {
            if (TagName.TryParse(rawTag, out TagName parsed) && seen.Add(parsed))
            {
                result.Add(parsed);
            }
        }

        return result;
    }
}
