using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="SmartTagsApplicationService"/> のタグ管理・一括適用・オートコンプリート・AND/OR フィルタリング・
/// シャッフルミックス・再生リスト名生成を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class SmartTagsApplicationServiceTests
{
    private sealed class InMemoryTagRepository : ITagRepository
    {
        private readonly Dictionary<TrackId, List<TagName>> _data = new();

        public Task<IReadOnlyList<TagName>> GetTagsByTrackIdAsync(TrackId trackId, CancellationToken cancellationToken = default)
        {
            if (_data.TryGetValue(trackId, out List<TagName>? tags) && tags.Count > 0)
            {
                return Task.FromResult<IReadOnlyList<TagName>>(tags.ToArray());
            }

            return Task.FromResult<IReadOnlyList<TagName>>(Array.Empty<TagName>());
        }

        public Task<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>> GetAllTagAssignmentsAsync(CancellationToken cancellationToken = default)
        {
            var snapshot = _data.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<TagName>)kvp.Value.ToArray());
            return Task.FromResult<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>>(snapshot);
        }

        public Task<bool> AddTagAsync(TrackId trackId, TagName tag, CancellationToken cancellationToken = default)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty)
            {
                return Task.FromResult(false);
            }

            TagName canonical = ResolveCanonical(tag);
            if (!_data.TryGetValue(trackId, out List<TagName>? tags))
            {
                tags = new List<TagName>();
                _data[trackId] = tags;
            }

            if (tags.Contains(canonical))
            {
                return Task.FromResult(false);
            }

            tags.Add(canonical);
            return Task.FromResult(true);
        }

        public Task<int> AddTagToTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, CancellationToken cancellationToken = default)
        {
            if (tag.IsEmpty)
            {
                return Task.FromResult(0);
            }

            TagName canonical = ResolveCanonical(tag);
            int added = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (AddTagAsync(id, canonical, cancellationToken).GetAwaiter().GetResult())
                {
                    added++;
                }
            }

            return Task.FromResult(added);
        }

        public Task<bool> RemoveTagAsync(TrackId trackId, TagName tag, CancellationToken cancellationToken = default)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty || !_data.TryGetValue(trackId, out List<TagName>? tags))
            {
                return Task.FromResult(false);
            }

            bool removed = tags.Remove(tag);
            if (removed && tags.Count == 0)
            {
                _data.Remove(trackId);
            }

            return Task.FromResult(removed);
        }

        public Task<int> RemoveTagFromTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, CancellationToken cancellationToken = default)
        {
            if (tag.IsEmpty)
            {
                return Task.FromResult(0);
            }

            int removed = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (RemoveTagAsync(id, tag, cancellationToken).GetAwaiter().GetResult())
                {
                    removed++;
                }
            }

            return Task.FromResult(removed);
        }

        private TagName ResolveCanonical(TagName tag)
        {
            foreach (List<TagName> tags in _data.Values)
            {
                foreach (TagName existing in tags)
                {
                    if (existing == tag)
                    {
                        return existing;
                    }
                }
            }

            return tag;
        }
    }

    private static Track CreateTrack(string title, string filePath, string album = "Album A")
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(filePath),
            title: title,
            artist: "Artist A",
            album: album,
            duration: TimeSpan.FromSeconds(210),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Electronic",
            isFavorite: false,
            isLossless: true,
            isHiRes: true);
    }

    /// <summary>
    /// 単曲追加・削除で大文字・小文字が区別され、前後空白・先頭 # 除去後の完全一致のみ重複排除されることを検証します。
    /// </summary>
    [Fact]
    public void AddAndRemoveTagToTrack_大文字小文字を区別して独立管理し完全一致のみ重複排除されること()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        int changedCount = 0;
        sut.TagsChanged += () => changedCount++;

        var trackId1 = TrackId.New();
        var trackId2 = TrackId.New();

        // Act
        bool added1 = sut.AddTagToTracks([trackId1], "  #Chill  ") > 0;
        bool addedLower = sut.AddTagToTracks([trackId1], "chill") > 0;
        bool added2 = sut.AddTagToTracks([trackId2], "chill") > 0;
        bool duplicateExact = sut.AddTagToTracks([trackId1], "  Chill  ") > 0;
        bool removedLower = sut.RemoveTagFromTracks([trackId1], "#chill") > 0;
        bool removeMissingUpper = sut.RemoveTagFromTracks([trackId1], "CHILL") > 0;

        // Assert
        Assert.True(added1);
        Assert.True(addedLower);
        Assert.True(added2);
        Assert.False(duplicateExact);
        Assert.True(removedLower);
        Assert.False(removeMissingUpper);
        Assert.Equal(4, changedCount);
        Assert.Equal(["Chill"], sut.GetTagsForTrack(trackId1));
        Assert.Equal(["chill"], sut.GetTagsForTrack(trackId2));
    }

    /// <summary>
    /// アルバム全曲への一括追加・一括削除が対象全曲へ反映されることを検証します。
    /// </summary>
    [Fact]
    public void AddAndRemoveTagToTracks_アルバム全曲一括追加と一括削除_全曲へ正しく反映されること()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        TrackId[] albumTrackIds = [TrackId.New(), TrackId.New(), TrackId.New()];

        // Act
        int addedCount = sut.AddTagToTracks(albumTrackIds, "#LateNight");
        int removedCount = sut.RemoveTagFromTracks(albumTrackIds, "LateNight");

        // Assert
        Assert.Equal(3, addedCount);
        Assert.Equal(3, removedCount);
        Assert.All(albumTrackIds, id => Assert.Empty(sut.GetTagsForTrack(id)));
    }

    /// <summary>
    /// オートコンプリート候補抽出が大文字・小文字区別・前方一致優先・使用件数降順・コードポイント順・対象曲付与済みタグ除外で機能することを検証します。
    /// </summary>
    [Fact]
    public void GetAutocompleteSuggestions_クエリ入力時_大文字小文字区別と前方一致優先および付与済み除外で候補を返すこと()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        TrackId id1 = TrackId.New();
        TrackId id2 = TrackId.New();
        TrackId id3 = TrackId.New();
        sut.AddTagToTracks([id1, id2, id3], "MyChill");
        sut.AddTagToTracks([id1, id2], "Chillout");
        sut.AddTagToTracks([id1], "Chill");
        sut.AddTagToTracks([id1], "chillout");
        sut.AddTagToTracks([id1], "Rock");

        // Act
        IReadOnlyList<string> upperSuggestions = sut.GetAutocompleteSuggestions("#Ch", excludeTags: ["Chill"]);
        IReadOnlyList<string> lowerSuggestions = sut.GetAutocompleteSuggestions("#ch");
        IReadOnlyList<string> emptyQuery = sut.GetAutocompleteSuggestions("   ");

        // Assert
        Assert.Equal(["Chillout", "MyChill"], upperSuggestions);
        Assert.Equal(["chillout"], lowerSuggestions);
        // 使用件数降順 → コードポイント順 ('C' < 'R' < 'c')
        Assert.Equal(["MyChill", "Chillout", "Chill", "Rock", "chillout"], emptyQuery);
    }

    /// <summary>
    /// 空クエリ・空白クエリ・先頭記号のみのクエリでも、使用件数降順・タグ名昇順で上限 8 件の候補を返し、
    /// 付与済み除外および 0 件タグ非出現が守られることを検証します。
    /// </summary>
    [Fact]
    public void GetAutocompleteSuggestions_空クエリおよび空白クエリ時_使用件数降順とタグ名昇順で上限8件を返し付与済みタグを除外すること()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        TrackId id1 = TrackId.New();
        TrackId id2 = TrackId.New();
        TrackId id3 = TrackId.New();

        sut.AddTagToTracks([id1, id2, id3], "Pop");
        sut.AddTagToTracks([id1, id2], "Ambient");
        sut.AddTagToTracks([id1, id2], "Jazz");
        sut.AddTagToTracks([id1], "Blues");
        sut.AddTagToTracks([id1], "Chill");
        sut.AddTagToTracks([id1], "Drive");
        sut.AddTagToTracks([id1], "Electro");
        sut.AddTagToTracks([id1], "Folk");
        sut.AddTagToTracks([id1], "House");
        sut.AddTagToTracks([id1], "Indie");
        sut.AddTagToTracks([id1], "RemovedTag");
        sut.RemoveTagFromTracks([id1], "RemovedTag");

        // Act
        IReadOnlyList<string> fromEmpty = sut.GetAutocompleteSuggestions(string.Empty);
        IReadOnlyList<string> fromNull = sut.GetAutocompleteSuggestions(null);
        IReadOnlyList<string> fromWhitespace = sut.GetAutocompleteSuggestions("   ");
        IReadOnlyList<string> fromHashOnly = sut.GetAutocompleteSuggestions("###");
        IReadOnlyList<string> withExcludeMismatchCase = sut.GetAutocompleteSuggestions(string.Empty, excludeTags: ["Pop", "chill"]);
        IReadOnlyList<string> withExcludeExact = sut.GetAutocompleteSuggestions(string.Empty, excludeTags: ["Pop", "Chill"]);
        IReadOnlyList<string> zeroMax = sut.GetAutocompleteSuggestions(string.Empty, maxCount: 0);

        // Assert
        string[] expectedTop8 = ["Pop", "Ambient", "Jazz", "Blues", "Chill", "Drive", "Electro", "Folk"];
        Assert.Equal(expectedTop8, fromEmpty);
        Assert.Equal(expectedTop8, fromNull);
        Assert.Equal(expectedTop8, fromWhitespace);
        Assert.Equal(expectedTop8, fromHashOnly);
        Assert.Equal(["Ambient", "Jazz", "Blues", "Chill", "Drive", "Electro", "Folk", "House"], withExcludeMismatchCase);
        Assert.Equal(["Ambient", "Jazz", "Blues", "Drive", "Electro", "Folk", "House", "Indie"], withExcludeExact);
        Assert.DoesNotContain("RemovedTag", fromEmpty);
        Assert.Empty(zeroMax);
    }

    /// <summary>
    /// タグクラウド集計が使用件数降順で並び、ライブラリ楽曲一覧指定時は該当曲のみカウントすることを検証します。
    /// </summary>
    [Fact]
    public void GetTagCloud_ライブラリ楽曲指定時_使用件数降順で集計されること()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        Track t1 = CreateTrack("T1", @"C:\Music\1.flac");
        Track t2 = CreateTrack("T2", @"C:\Music\2.flac");
        sut.AddTagToTracks([t1.Id], "Chill");
        sut.AddTagToTracks([t2.Id], "chill");
        sut.AddTagToTracks([t1.Id], "Night");
        sut.AddTagToTracks([TrackId.New()], "OrphanTag");

        // Act
        IReadOnlyList<TagSummary> cloud = sut.GetTagCloud([t1, t2]);

        // Assert: 同件数はコードポイント順 ('C' < 'N' < 'c')
        Assert.Equal(3, cloud.Count);
        Assert.Equal(new TagSummary("Chill", 1), cloud[0]);
        Assert.Equal(new TagSummary("Night", 1), cloud[1]);
        Assert.Equal(new TagSummary("chill", 1), cloud[2]);
    }

    /// <summary>
    /// AND / OR 条件に応じた楽曲フィルタリングと 0 件時ガードが正しく機能することを検証します。
    /// </summary>
    [Fact]
    public void FilterTracks_ANDとOR条件および0件時_期待通りの楽曲リストを返すこと()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        Track t1 = CreateTrack("T1", @"C:\Music\1.flac");
        Track t2 = CreateTrack("T2", @"C:\Music\2.flac");
        Track t3 = CreateTrack("T3", @"C:\Music\3.flac");
        Track[] library = [t1, t2, t3];

        sut.AddTagToTracks([t1.Id], "Chill");
        sut.AddTagToTracks([t1.Id], "Night");
        sut.AddTagToTracks([t2.Id], "chill");
        sut.AddTagToTracks([t3.Id], "Drive");

        // Act
        IReadOnlyList<Track> andMatched = sut.FilterTracks(library, ["Chill", "Night"], TagMatchMode.And);
        IReadOnlyList<Track> orMatched = sut.FilterTracks(library, ["Night", "Drive"], TagMatchMode.Or);
        IReadOnlyList<Track> lowerChillMatched = sut.FilterTracks(library, ["chill"], TagMatchMode.Or);
        IReadOnlyList<Track> upperChillMatched = sut.FilterTracks(library, ["Chill"], TagMatchMode.Or);
        IReadOnlyList<Track> zeroMatched = sut.FilterTracks(library, ["Chill", "Drive"], TagMatchMode.And);

        // Assert
        Assert.Equal([t1], andMatched);
        Assert.Equal([t1, t3], orMatched);
        Assert.Equal([t2], lowerChillMatched);
        Assert.Equal([t1], upperChillMatched);
        Assert.Empty(zeroMatched);
    }

    /// <summary>
    /// GenerateShuffledMix が対象楽曲を漏れなくシャッフルして返却することを検証します。
    /// </summary>
    [Fact]
    public void GenerateShuffledMix_決定的乱数注入時_対象楽曲をシャッフルした順序で返すこと()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        // Fisher-Yates で毎回先頭要素 (0) と入れ替える決定的乱数
        var sut = new SmartTagsApplicationService(repo, _ => 0);
        Track t1 = CreateTrack("T1", @"C:\Music\1.flac");
        Track t2 = CreateTrack("T2", @"C:\Music\2.flac");
        Track t3 = CreateTrack("T3", @"C:\Music\3.flac");
        Track[] library = [t1, t2, t3];
        sut.AddTagToTracks(library.Select(t => t.Id), "Chill");

        // Act
        IReadOnlyList<Track> shuffled = sut.GenerateShuffledMix(library, ["Chill"], TagMatchMode.And);

        // Assert
        Assert.Equal(3, shuffled.Count);
        Assert.Equal([t2, t3, t1], shuffled);
    }

    /// <summary>
    /// BuildSmartMixPlaylistName が単一タグ・AND・OR に応じた規定フォーマットのリスト名を生成することを検証します。
    /// </summary>
    [Theory]
    [InlineData(new[] { "Chill" }, TagMatchMode.And, "#Chill")]
    [InlineData(new[] { "#Chill" }, TagMatchMode.Or, "#Chill")]
    [InlineData(new[] { "Chill", "Night" }, TagMatchMode.And, "#Chill & #Night")]
    [InlineData(new[] { "Chill", "Night" }, TagMatchMode.Or, "#Chill | #Night")]
    [InlineData(new[] { "Chill", "Night", "Study" }, TagMatchMode.And, "#Chill & #Night & #Study")]
    [InlineData(new string[0], TagMatchMode.And, "")]
    public void BuildSmartMixPlaylistName_タグ一覧とモードの組み合わせ_規定フォーマットのリスト名を返すこと(
        string[] tags,
        TagMatchMode mode,
        string expected)
    {
        // Arrange
        var sut = new SmartTagsApplicationService(new InMemoryTagRepository());

        // Act
        string actual = SmartTagsMixHelper.BuildSmartMixPlaylistName(tags, mode);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// GetAllTagNamesAsync が永続化済み全タグを重複なく取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllTagNamesAsync_複数曲へタグ付与済み_重複除去された全タグ名一覧を返すこと()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        var t1 = TrackId.New();
        var t2 = TrackId.New();
        sut.AddTagToTracks([t1], "Chill");
        sut.AddTagToTracks([t2], "chill");
        sut.AddTagToTracks([t2], "Night");

        // Act
        IReadOnlyList<string> tagNames = await sut.GetAllTagNamesAsync();

        // Assert
        Assert.Equal(3, tagNames.Count);
        Assert.Contains("Chill", tagNames, StringComparer.Ordinal);
        Assert.Contains("chill", tagNames, StringComparer.Ordinal);
        Assert.Contains("Night", tagNames, StringComparer.Ordinal);
    }

    /// <summary>
    /// Track エンティティを受け取るタグ追加・削除・ハイドレーションメソッドが永続化と Track.Tags を一貫同期することを検証します。
    /// </summary>
    [Fact]
    public void Track同期メソッド_追加削除およびハイドレーション時_TrackTagsが一貫同期されること()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        Track track1 = CreateTrack("Song 1", @"C:\Music\s1.flac");
        Track track2 = CreateTrack("Song 2", @"C:\Music\s2.flac");

        // Act & Assert: 単曲追加同期
        Assert.Equal(1, sut.AddTagToTracks([track1.Id], "#Chill", [track1]));
        Assert.Equal([TagName.From("Chill")], track1.Tags);

        // Act & Assert: 複数曲一括追加同期（大文字・小文字を区別するため別タグとして両方追加される）
        Assert.Equal(2, sut.AddTagToTracks([track1.Id, track2.Id], "CHILL", [track1, track2]));
        Assert.Equal([TagName.From("Chill"), TagName.From("CHILL")], track1.Tags);
        Assert.Equal([TagName.From("CHILL")], track2.Tags);

        // Act & Assert: 表記違い削除は対象外
        Assert.Equal(0, sut.RemoveTagFromTracks([track1.Id, track2.Id], "chill", [track1, track2]));
        Assert.Equal(2, track1.Tags.Count);

        // Act & Assert: 一括削除同期（完全一致のみ削除）
        Assert.Equal(2, sut.RemoveTagFromTracks([track1.Id, track2.Id], "CHILL", [track1, track2]));
        Assert.Equal([TagName.From("Chill")], track1.Tags);
        Assert.Empty(track2.Tags);
        Assert.Equal(1, sut.RemoveTagFromTracks([track1.Id, track2.Id], "Chill", [track1, track2]));
        Assert.Empty(track1.Tags);
        Assert.Empty(track2.Tags);

        // Act & Assert: HydrateTracksTags
        sut.AddTagToTracks([track1.Id], "Focus");
        sut.HydrateTracksTags([track1, track2]);
        Assert.Equal([TagName.From("Focus")], track1.Tags);
        Assert.Empty(track2.Tags);
    }

    /// <summary>
    /// GenerateSmartMixAsync が除外タグ（OR 除外）と最大曲数切り詰めを適用し、切り詰め前の一致総数と切り詰め後楽曲一覧を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_除外タグOR条件と最大曲数切り詰め_除外対象を除き上限件数で返すこと()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo, nextRandomInt: _ => 0);
        Track t1 = CreateTrack("T1", @"C:\Music\mix1.flac");
        Track t2 = CreateTrack("T2", @"C:\Music\mix2.flac");
        Track t3 = CreateTrack("T3", @"C:\Music\mix3.flac");
        Track t4 = CreateTrack("T4", @"C:\Music\mix4.flac");
        Track t5 = CreateTrack("T5", @"C:\Music\mix5.flac");
        Track[] library = [t1, t2, t3, t4, t5];

        sut.AddTagToTracks([t1.Id, t2.Id, t3.Id, t4.Id, t5.Id], "Drive");
        sut.AddTagToTracks([t2.Id], "Ballad");
        sut.AddTagToTracks([t4.Id], "Sleep");

        var request = new SmartMixRequest(
            LibraryTracks: library,
            IncludeTags: ["#Drive"],
            MatchMode: TagMatchMode.And,
            ExcludeTags: ["#Ballad", "Sleep"],
            MaxTracks: 2);

        // Act
        SmartMixResult result = await sut.GenerateSmartMixAsync(request);
        SmartMixResult mismatchCaseResult = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(library, ["#drive"], TagMatchMode.And));

        // Assert: t2 (Ballad) と t4 (Sleep) が OR 除外され、残り 3 曲から MaxTracks=2 へ切り詰められる
        Assert.Equal(3, result.TotalMatchedCount);
        Assert.Equal(2, result.Tracks.Count);
        Assert.Equal(["Drive"], result.NormalizedIncludeTags);
        Assert.Equal(["Ballad", "Sleep"], result.NormalizedExcludeTags);
        Assert.Equal("#Drive", result.SuggestedPlaylistName);
        Assert.False(result.SavedAsPlaylist);
        Assert.Null(result.SavedPlaylist);
        Assert.DoesNotContain(t2, result.Tracks);
        Assert.DoesNotContain(t4, result.Tracks);
        Assert.Equal(0, mismatchCaseResult.TotalMatchedCount);
        Assert.Empty(mismatchCaseResult.Tracks);
    }

    /// <summary>
    /// GenerateSmartMixAsync が最大曲数の既定値（30）および境界値（1 / 200）で正しく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_MaxTracks既定値30および境界値1と200_期待件数で返すこと()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo, nextRandomInt: _ => 0);
        List<Track> library = Enumerable.Range(1, 205)
            .Select(i => CreateTrack($"Track {i}", $@"C:\Music\t{i}.flac"))
            .ToList();
        sut.AddTagToTracks(library.Select(t => t.Id), "Chill");

        // Act
        SmartMixResult defaultResult = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(library, ["Chill"]));
        SmartMixResult minResult = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(library, ["Chill"], MaxTracks: SmartTagsApplicationService.MIN_MAX_TRACKS));
        SmartMixResult maxResult = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(library, ["Chill"], MaxTracks: SmartTagsApplicationService.MAX_MAX_TRACKS));

        // Assert
        Assert.Equal(30, SmartTagsApplicationService.DEFAULT_MAX_TRACKS);
        Assert.Equal(1, SmartTagsApplicationService.MIN_MAX_TRACKS);
        Assert.Equal(200, SmartTagsApplicationService.MAX_MAX_TRACKS);
        Assert.Equal(205, defaultResult.TotalMatchedCount);
        Assert.Equal(30, defaultResult.Tracks.Count);
        Assert.Single(minResult.Tracks);
        Assert.Equal(200, maxResult.Tracks.Count);
    }

    /// <summary>
    /// GenerateSmartMixAsync で MaxTracks 範囲外（0 / -1 / 201）や不正なプレイリスト名を指定した場合に例外をスローすることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    public async Task GenerateSmartMixAsync_MaxTracks範囲外_ArgumentOutOfRangeExceptionをスローすること(int invalidMaxTracks)
    {
        // Arrange
        var sut = new SmartTagsApplicationService(new InMemoryTagRepository());
        var request = new SmartMixRequest(Array.Empty<Track>(), ["Chill"], MaxTracks: invalidMaxTracks);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => sut.GenerateSmartMixAsync(request));
    }

    /// <summary>
    /// GenerateSmartMixAsync で空白のみまたは 101 文字のプレイリスト名を指定した場合に ArgumentException をスローすることを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_不正プレイリスト名指定時_ArgumentExceptionをスローすること()
    {
        // Arrange
        var sut = new SmartTagsApplicationService(new InMemoryTagRepository());
        string over101 = new('A', PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH + 1);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.GenerateSmartMixAsync(new SmartMixRequest(Array.Empty<Track>(), ["Chill"], SaveAsPlaylist: true, PlaylistName: "   ")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.GenerateSmartMixAsync(new SmartMixRequest(Array.Empty<Track>(), ["Chill"], SaveAsPlaylist: true, PlaylistName: over101)));
    }

    /// <summary>
    /// GenerateSmartMixAsync で SaveAsPlaylist=true 指定時、カスタム名・自動命名・100 文字超過自動命名切り詰めで新規プレイリストが保存されることを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_SaveAsPlaylist有効時_カスタム名と自動命名および100文字切り詰めで保存されること()
    {
        // Arrange
        var tagRepo = new InMemoryTagRepository();
        var savedPlaylists = new List<UserPlaylist>();
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock
            .Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((p, _) => savedPlaylists.Add(p))
            .Returns(Task.CompletedTask);
        var trackRepoMock = new Mock<ITrackRepository>();
        var eventBusMock = new Mock<IEventBus>();
        var playlistService = new PlaylistApplicationService(
            playlistRepoMock.Object,
            trackRepoMock.Object,
            eventBusMock.Object);

        var sut = new SmartTagsApplicationService(tagRepo, playlistService, nextRandomInt: _ => 0);

        Track t1 = CreateTrack("Song 1", @"C:\Music\s1.flac");
        Track t2 = CreateTrack("Song 2", @"C:\Music\s2.flac");
        string longTag1 = new('a', 60);
        string longTag2 = new('b', 60);
        sut.AddTagToTracks([t1.Id, t2.Id], "Chill");
        sut.AddTagToTracks([t1.Id], "Night");
        sut.AddTagToTracks([t1.Id], longTag1);
        sut.AddTagToTracks([t1.Id], longTag2);

        // Act 1: カスタム名で保存
        SmartMixResult customResult = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(
                LibraryTracks: [t1, t2],
                IncludeTags: ["Chill"],
                SaveAsPlaylist: true,
                PlaylistName: "  My Custom Mix  "));

        // Act 2: 省略時は自動命名で保存（OR）
        SmartMixResult autoResult = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(
                LibraryTracks: [t1, t2],
                IncludeTags: ["Chill", "Night"],
                MatchMode: TagMatchMode.Or,
                SaveAsPlaylist: true));

        // Act 3: 自動命名が 100 文字を超える場合は 100 文字へ切り詰め
        SmartMixResult truncatedResult = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(
                LibraryTracks: [t1],
                IncludeTags: [longTag1, longTag2],
                MatchMode: TagMatchMode.And,
                SaveAsPlaylist: true));

        // Assert
        Assert.True(customResult.SavedAsPlaylist);
        Assert.NotNull(customResult.SavedPlaylist);
        Assert.Equal("My Custom Mix", customResult.SavedPlaylist!.Name);
        Assert.Equal(2, customResult.SavedPlaylist.TrackCount);

        Assert.True(autoResult.SavedAsPlaylist);
        Assert.NotNull(autoResult.SavedPlaylist);
        Assert.Equal("#Chill | #Night", autoResult.SavedPlaylist!.Name);
        Assert.Equal("#Chill | #Night", autoResult.SuggestedPlaylistName);

        Assert.True(truncatedResult.SavedAsPlaylist);
        Assert.NotNull(truncatedResult.SavedPlaylist);
        Assert.Equal(PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH, truncatedResult.SavedPlaylist!.Name.Length);

        Assert.Equal(3, savedPlaylists.Count);
    }

    /// <summary>
    /// GenerateSmartMixAsync で一致楽曲が 0 件の場合、SaveAsPlaylist=true でもプレイリストを保存しないことを検証します。
    /// </summary>
    [Fact]
    public async Task GenerateSmartMixAsync_一致0件時_SaveAsPlaylist有効でもプレイリストを保存しないこと()
    {
        // Arrange
        var tagRepo = new InMemoryTagRepository();
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        var trackRepoMock = new Mock<ITrackRepository>();
        var eventBusMock = new Mock<IEventBus>();
        var playlistService = new PlaylistApplicationService(
            playlistRepoMock.Object,
            trackRepoMock.Object,
            eventBusMock.Object);

        var sut = new SmartTagsApplicationService(tagRepo, playlistService);
        Track t1 = CreateTrack("Song 1", @"C:\Music\s1.flac");

        // Act
        SmartMixResult result = await sut.GenerateSmartMixAsync(
            new SmartMixRequest(
                LibraryTracks: [t1],
                IncludeTags: ["NonExistent"],
                SaveAsPlaylist: true,
                PlaylistName: "空プレイリスト"));

        // Assert
        Assert.Equal(0, result.TotalMatchedCount);
        Assert.Empty(result.Tracks);
        Assert.False(result.SavedAsPlaylist);
        Assert.Null(result.SavedPlaylist);
        playlistRepoMock.Verify(
            r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
