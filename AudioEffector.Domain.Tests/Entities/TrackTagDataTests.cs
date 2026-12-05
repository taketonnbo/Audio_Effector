using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// <see cref="TrackTagData"/> のタグ正規化・重複防止・追加/削除・クローン独立性を検証するテストクラス
/// </summary>
public sealed class TrackTagDataTests
{
    /// <summary>
    /// NormalizeTag が前後空白および先頭の半角・全角シャープを除去して正規化することを検証します。
    /// </summary>
    [Theory]
    [InlineData("Chill", "Chill")]
    [InlineData("  #Chill  ", "Chill")]
    [InlineData("###Night", "Night")]
    [InlineData("  ＃＃作業用  ", "作業用")]
    [InlineData("   ", "")]
    [InlineData("###", "")]
    [InlineData(null, "")]
    public void NormalizeTag_各種入力文字列_前後空白と先頭シャープを正規化して返す(string? rawTag, string expected)
    {
        // Arrange & Act
        string actual = TrackTagData.NormalizeTag(rawTag);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// AddTag が大文字小文字を区別せず重複登録を防止することを検証します。
    /// </summary>
    [Fact]
    public void AddTag_同一タグの表記ゆれや先頭シャープ付き入力_重複登録を防止する()
    {
        // Arrange
        var sut = new TrackTagData();
        var trackId = TrackId.New();

        // Act
        bool first = sut.AddTag(trackId, "  #Chill ");
        bool second = sut.AddTag(trackId, "chill");
        bool third = sut.AddTag(trackId, "#CHILL");
        bool fourth = sut.AddTag(trackId, "Night");

        // Assert
        Assert.True(first);
        Assert.False(second);
        Assert.False(third);
        Assert.True(fourth);
        Assert.Equal(["Chill", "Night"], sut.GetTags(trackId));
    }

    /// <summary>
    /// RemoveTag で楽曲の最後のタグを削除すると、楽曲ファイルパスエントリ自体も辞書から除去されることを検証します。
    /// </summary>
    [Fact]
    public void RemoveTag_最後のタグを削除した場合_楽曲エントリ自体が辞書から除去される()
    {
        // Arrange
        var sut = new TrackTagData();
        var trackId = TrackId.New();
        sut.AddTag(trackId, "Chill");

        // Act
        bool removed = sut.RemoveTag(trackId, "#chill");

        // Assert
        Assert.True(removed);
        Assert.Empty(sut.GetTags(trackId));
        Assert.False(sut.TrackTags.ContainsKey(trackId));
    }

    /// <summary>
    /// Clone で生成されたコピーへの変更が元のインスタンスへ影響しないことを検証します。
    /// </summary>
    [Fact]
    public void Clone_複製後に変更を加えた場合_元データへ影響しないこと()
    {
        // Arrange
        var sut = new TrackTagData();
        var trackId = TrackId.New();
        sut.AddTag(trackId, "Chill");

        // Act
        TrackTagData clone = sut.Clone();
        clone.AddTag(trackId, "Night");

        // Assert
        Assert.Equal(["Chill"], sut.GetTags(trackId));
        Assert.Equal(["Chill", "Night"], clone.GetTags(trackId));
    }

    /// <summary>
    /// AddTagToTracks が既存タグの正規表記へ大文字小文字を統一し、TrackTags が読み取り専用であることを検証します。
    /// </summary>
    [Fact]
    public void AddTagToTracksとTrackTags_一括追加と読み取り専用保護_正規表記統一と外部変更禁止が成立する()
    {
        // Arrange
        var sut = new TrackTagData();
        var track1 = TrackId.New();
        var track2 = TrackId.New();
        sut.AddTag(track1, "Chill");

        // Act
        int added = sut.AddTagToTracks([track1, track2], "#CHILL");
        int removed = sut.RemoveTagFromTracks([track1, track2], "chill");

        // Assert
        Assert.Equal(1, added);
        Assert.Equal(2, removed);
        Assert.Empty(sut.TrackTags);
        Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IDictionary<TrackId, System.Collections.Generic.IReadOnlyList<string>>)sut.TrackTags).Clear());
    }
}
