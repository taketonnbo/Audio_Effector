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

    private readonly ITagRepository _tagRepository;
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
    {
        _tagRepository = tagRepository ?? throw new ArgumentNullException(nameof(tagRepository));
        _nextRandomInt = nextRandomInt ?? (maxExclusive => Random.Shared.Next(maxExclusive));
    }

    /// <summary>
    /// タグ文字列を正規化します（前後空白トリム・先頭 # / ＃ 除去）
    /// </summary>
    /// <param name="rawTag">未正規化のタグ文字列</param>
    /// <returns>正規化済みタグ名（無効時は空文字列）</returns>
    public string NormalizeTag(string? rawTag) => TrackTagData.NormalizeTag(rawTag);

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

        return _tagRepository.GetTagsByTrackIdAsync(trackId).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 指定された単一楽曲へカスタムタグを追加します
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="rawTag">追加するタグ文字列</param>
    /// <returns>新規に追加された場合は true</returns>
    public bool AddTagToTrack(TrackId trackId, string? rawTag)
    {
        if (trackId.Value == Guid.Empty)
        {
            return false;
        }

        return AddTagToTracks([trackId], rawTag) > 0;
    }

    /// <summary>
    /// 指定された複数楽曲（アルバム全曲など）へカスタムタグを一括追加します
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

        string normalized = TrackTagData.NormalizeTag(rawTag);
        if (string.IsNullOrEmpty(normalized))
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

        int addedCount = _tagRepository.AddTagToTracksAsync(distinctIds, normalized).GetAwaiter().GetResult();

        if (addedCount > 0)
        {
            TagsChanged?.Invoke();
        }

        return addedCount;
    }

    /// <summary>
    /// 指定された単一楽曲からカスタムタグを削除します
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="rawTag">削除するタグ文字列</param>
    /// <returns>削除された場合は true</returns>
    public bool RemoveTagFromTrack(TrackId trackId, string? rawTag)
    {
        if (trackId.Value == Guid.Empty)
        {
            return false;
        }

        return RemoveTagFromTracks([trackId], rawTag) > 0;
    }

    /// <summary>
    /// 指定された複数楽曲（アルバム全曲など）からカスタムタグを一括削除します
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

        string normalized = TrackTagData.NormalizeTag(rawTag);
        if (string.IsNullOrEmpty(normalized))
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

        int removedCount = _tagRepository.RemoveTagFromTracksAsync(distinctIds, normalized).GetAwaiter().GetResult();

        if (removedCount > 0)
        {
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
        IReadOnlyDictionary<TrackId, IReadOnlyList<string>> assignments = await _tagRepository
            .GetAllTagAssignmentsAsync(cancellationToken)
            .ConfigureAwait(false);
        if (assignments.Count == 0)
        {
            return Array.Empty<string>();
        }

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (IReadOnlyList<string> tags in assignments.Values)
        {
            foreach (string tag in tags)
            {
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    result.Add(tag.Trim());
                }
            }
        }

        return result.ToList();
    }

    /// <summary>
    /// ライブラリ全体におけるカスタムタグの集計一覧（使用件数降順）を取得します
    /// </summary>
    /// <param name="libraryTracks">集計対象のライブラリ楽曲一覧（未指定時は永続化済み全楽曲を対象に集計）</param>
    /// <returns>使用件数降順のタグ集計一覧</returns>
    public IReadOnlyList<TagSummary> GetTagCloud(IEnumerable<Track>? libraryTracks = null)
    {
        IReadOnlyDictionary<TrackId, IReadOnlyList<string>> assignments = _tagRepository.GetAllTagAssignmentsAsync().GetAwaiter().GetResult();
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

        var counts = new Dictionary<string, (string DisplayTag, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<TrackId, IReadOnlyList<string>> entry in assignments)
        {
            if (allowedTrackIds != null && !allowedTrackIds.Contains(entry.Key))
            {
                continue;
            }

            foreach (string tag in entry.Value)
            {
                if (counts.TryGetValue(tag, out (string DisplayTag, int Count) existing))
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
            .ThenBy(item => item.DisplayTag, StringComparer.OrdinalIgnoreCase)
            .Select(item => new TagSummary(item.DisplayTag, item.Count))
            .ToList();
    }

    /// <summary>
    /// 入力中文字列に一致する既存タグのオートコンプリート候補一覧を抽出します（前方一致優先・使用件数降順）
    /// </summary>
    /// <param name="query">入力中文字列</param>
    /// <param name="excludeTags">候補から除外するタグ一覧（対象曲へ付与済みのタグなど）</param>
    /// <param name="maxCount">返却する最大候補数</param>
    /// <returns>オートコンプリート候補のタグ名一覧</returns>
    public IReadOnlyList<string> GetAutocompleteSuggestions(
        string? query,
        IEnumerable<string>? excludeTags = null,
        int maxCount = DefaultMaxSuggestions)
    {
        string normalizedQuery = TrackTagData.NormalizeTag(query);
        if (string.IsNullOrEmpty(normalizedQuery) || maxCount <= 0)
        {
            return Array.Empty<string>();
        }

        var excludedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (excludeTags != null)
        {
            foreach (string rawExclude in excludeTags)
            {
                string normalizedExclude = TrackTagData.NormalizeTag(rawExclude);
                if (!string.IsNullOrEmpty(normalizedExclude))
                {
                    excludedSet.Add(normalizedExclude);
                }
            }
        }

        IReadOnlyList<TagSummary> allTags = GetTagCloud();
        if (allTags.Count == 0)
        {
            return Array.Empty<string>();
        }

        return allTags
            .Where(summary => !excludedSet.Contains(summary.TagName))
            .Where(summary => summary.TagName.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(summary => summary.TagName.StartsWith(normalizedQuery, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(summary => summary.TrackCount)
            .ThenBy(summary => summary.TagName, StringComparer.OrdinalIgnoreCase)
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

        List<string> normalizedSelectedTags = NormalizeDistinctTags(selectedTags);
        if (normalizedSelectedTags.Count == 0)
        {
            return Array.Empty<Track>();
        }

        IReadOnlyDictionary<TrackId, IReadOnlyList<string>> assignments = _tagRepository.GetAllTagAssignmentsAsync().GetAwaiter().GetResult();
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

            if (!assignments.TryGetValue(track.Id, out IReadOnlyList<string>? trackTags) || trackTags.Count == 0)
            {
                continue;
            }

            bool isMatch = matchMode == TagMatchMode.And
                ? normalizedSelectedTags.All(selected =>
                    trackTags.Any(existing => string.Equals(existing, selected, StringComparison.OrdinalIgnoreCase)))
                : normalizedSelectedTags.Any(selected =>
                    trackTags.Any(existing => string.Equals(existing, selected, StringComparison.OrdinalIgnoreCase)));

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
    /// 選択中タグと一致モードから、スマートミックス用の再生リスト名を生成します
    /// （単一: #Chill / AND: #Chill &amp; #Night / OR: #Chill | #Night）
    /// </summary>
    /// <param name="selectedTags">選択されているタグ名一覧</param>
    /// <param name="matchMode">複数タグの一致判定モード</param>
    /// <returns>記号付き再生リスト名（タグ未選択時は空文字列）</returns>
    public string BuildSmartMixPlaylistName(
        IEnumerable<string>? selectedTags,
        TagMatchMode matchMode)
    {
        if (selectedTags == null)
        {
            return string.Empty;
        }

        List<string> normalizedTags = NormalizeDistinctTags(selectedTags);
        if (normalizedTags.Count == 0)
        {
            return string.Empty;
        }

        if (normalizedTags.Count == 1)
        {
            return $"#{normalizedTags[0]}";
        }

        string separator = matchMode == TagMatchMode.And ? " & " : " | ";
        return string.Join(separator, normalizedTags.Select(tag => $"#{tag}"));
    }

    private static List<string> NormalizeDistinctTags(IEnumerable<string> rawTags)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawTag in rawTags)
        {
            string normalized = TrackTagData.NormalizeTag(rawTag);
            if (!string.IsNullOrEmpty(normalized) && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }
}
