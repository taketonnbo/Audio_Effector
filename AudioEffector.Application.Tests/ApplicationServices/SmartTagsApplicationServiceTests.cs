using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="SmartTagsApplicationService"/> のタグ管理・一括適用・オートコンプリート・AND/OR フィルタリング・
/// シャッフルミックス・再生リスト名生成を検証するテストクラス
/// </summary>
public sealed class SmartTagsApplicationServiceTests
{
    private sealed class InMemoryTagRepository : ITagRepository
    {
        private TrackTagData _data = new();

        public TrackTagData Load() => _data.Clone();

        public void Save(TrackTagData data) => _data = data.Clone();

        public TrackTagData Update(Action<TrackTagData> update)
        {
            TrackTagData working = _data.Clone();
            update(working);
            _data = working.Clone();
            return _data.Clone();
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
    /// 単曲追加・削除および既存タグ表記への正規化統一が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public void AddAndRemoveTagToTrack_単曲追加削除および表記揺れ統一_期待通り永続化されること()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        int changedCount = 0;
        sut.TagsChanged += () => changedCount++;

        // Act
        bool added1 = sut.AddTagToTrack(@"C:\Music\1.flac", " #Chill ");
        bool added2 = sut.AddTagToTrack(@"C:\Music\2.flac", "chill");
        bool duplicate = sut.AddTagToTrack(@"C:\Music\1.flac", "CHILL");
        bool removed = sut.RemoveTagFromTrack(@"C:\Music\1.flac", "#chill");

        // Assert
        Assert.True(added1);
        Assert.True(added2);
        Assert.False(duplicate);
        Assert.True(removed);
        Assert.Equal(3, changedCount);
        Assert.Empty(sut.GetTagsForTrack(@"C:\Music\1.flac"));
        Assert.Equal(["Chill"], sut.GetTagsForTrack(@"C:\Music\2.flac"));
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
        string[] albumPaths = [@"C:\Music\a1.flac", @"C:\Music\a2.flac", @"C:\Music\a3.flac"];

        // Act
        int addedCount = sut.AddTagToTracks(albumPaths, "#LateNight");
        int removedCount = sut.RemoveTagFromTracks(albumPaths, "LateNight");

        // Assert
        Assert.Equal(3, addedCount);
        Assert.Equal(3, removedCount);
        Assert.All(albumPaths, p => Assert.Empty(sut.GetTagsForTrack(p)));
    }

    /// <summary>
    /// オートコンプリート候補抽出が前方一致優先・使用件数降順・対象曲付与済みタグ除外で機能することを検証します。
    /// </summary>
    [Fact]
    public void GetAutocompleteSuggestions_クエリ入力時_前方一致優先および付与済み除外で候補を返すこと()
    {
        // Arrange
        var repo = new InMemoryTagRepository();
        var sut = new SmartTagsApplicationService(repo);
        sut.AddTagToTracks([@"C:\Music\1.flac", @"C:\Music\2.flac", @"C:\Music\3.flac"], "MyChill");
        sut.AddTagToTracks([@"C:\Music\1.flac", @"C:\Music\2.flac"], "Chillout");
        sut.AddTagToTrack(@"C:\Music\1.flac", "Chill");
        sut.AddTagToTrack(@"C:\Music\1.flac", "Rock");

        // Act
        IReadOnlyList<string> suggestions = sut.GetAutocompleteSuggestions("#ch", excludeTags: ["Chill"]);
        IReadOnlyList<string> emptyQuery = sut.GetAutocompleteSuggestions("   ");

        // Assert
        Assert.Equal(["Chillout", "MyChill"], suggestions);
        Assert.Empty(emptyQuery);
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
        sut.AddTagToTracks([t1.FilePath, t2.FilePath], "Chill");
        sut.AddTagToTrack(t1.FilePath, "Night");
        sut.AddTagToTrack(@"C:\Music\removed.flac", "OrphanTag");

        // Act
        IReadOnlyList<TagSummary> cloud = sut.GetTagCloud([t1, t2]);

        // Assert
        Assert.Equal(2, cloud.Count);
        Assert.Equal(new TagSummary("Chill", 2), cloud[0]);
        Assert.Equal(new TagSummary("Night", 1), cloud[1]);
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

        sut.AddTagToTrack(t1.FilePath, "Chill");
        sut.AddTagToTrack(t1.FilePath, "Night");
        sut.AddTagToTrack(t2.FilePath, "Chill");
        sut.AddTagToTrack(t3.FilePath, "Drive");

        // Act
        IReadOnlyList<Track> andMatched = sut.FilterTracks(library, ["Chill", "Night"], TagMatchMode.And);
        IReadOnlyList<Track> orMatched = sut.FilterTracks(library, ["Night", "Drive"], TagMatchMode.Or);
        IReadOnlyList<Track> zeroMatched = sut.FilterTracks(library, ["Chill", "Drive"], TagMatchMode.And);

        // Assert
        Assert.Equal([t1], andMatched);
        Assert.Equal([t1, t3], orMatched);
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
        sut.AddTagToTracks(library.Select(t => t.FilePath), "Chill");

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
        string actual = sut.BuildSmartMixPlaylistName(tags, mode);

        // Assert
        Assert.Equal(expected, actual);
    }
}
