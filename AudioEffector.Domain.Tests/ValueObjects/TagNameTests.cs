using System;
using System.Collections.Generic;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="TagName"/> 値オブジェクトの正規化・空文字拒否・大文字小文字区別等価性・コードポイント順比較を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class TagNameTests
{
    /// <summary>
    /// Normalize が前後空白および先頭の半角・全角シャープを除去して正規化することを検証します。
    /// </summary>
    [Theory]
    [InlineData("Chill", "Chill")]
    [InlineData("  #Chill  ", "Chill")]
    [InlineData("###Night", "Night")]
    [InlineData("  ＃＃作業用  ", "作業用")]
    [InlineData("   ", "")]
    [InlineData("###", "")]
    [InlineData("＃＃", "")]
    [InlineData(null, "")]
    public void Normalize_各種入力文字列_前後空白と先頭シャープを正規化して返す(string? rawTag, string expected)
    {
        // Act
        string actual = TagName.Normalize(rawTag);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// From およびコンストラクタが有効なタグ文字列を正規化して生成し、無効入力で ArgumentException を送出することを検証します。
    /// </summary>
    [Fact]
    public void From_有効文字列と無効文字列_正規化生成および空文字拒否が成立すること()
    {
        // Act
        TagName tag = TagName.From("  #LateNight  ");

        // Assert
        Assert.Equal("LateNight", tag.Value);
        Assert.Equal("LateNight", tag.ToString());
        Assert.False(tag.IsEmpty);

        Assert.Throws<ArgumentException>(() => TagName.From(""));
        Assert.Throws<ArgumentException>(() => TagName.From("   "));
        Assert.Throws<ArgumentException>(() => TagName.From("###"));
        Assert.Throws<ArgumentException>(() => TagName.From("＃＃ "));
    }

    /// <summary>
    /// TryParse が有効入力で true と正規化済み TagName を返し、無効入力で false と空の既定値を返すことを検証します。
    /// </summary>
    [Fact]
    public void TryParse_有効入力と無効入力_期待通り解析結果を返すこと()
    {
        // Act & Assert (有効)
        Assert.True(TagName.TryParse("＃作業用 ", out TagName valid));
        Assert.Equal("作業用", valid.Value);
        Assert.False(valid.IsEmpty);

        // Act & Assert (無効)
        Assert.False(TagName.TryParse(null, out TagName emptyNull));
        Assert.True(emptyNull.IsEmpty);
        Assert.Equal(string.Empty, emptyNull.Value);

        Assert.False(TagName.TryParse("  ###  ", out TagName emptySharp));
        Assert.True(emptySharp.IsEmpty);
    }

    /// <summary>
    /// 大文字・小文字を区別する値等価性・ハッシュコード・HashSet 重複排除およびコードポイント順の順序比較が成立することを検証します。
    /// </summary>
    [Fact]
    public void 等価性とハッシュコード_大文字小文字を区別しつつ前後空白と先頭シャープ正規化後に重複排除されること()
    {
        // Arrange
        TagName a = TagName.From("Chill");
        TagName aPadded = TagName.From("  #Chill  ");
        TagName b = TagName.From("#chill");
        TagName c = TagName.From("CHILL");
        TagName other = TagName.From("Night");

        // Assert: 正規化後完全一致は等価
        Assert.Equal(a, aPadded);
        Assert.True(a == aPadded);
        Assert.False(a != aPadded);
        Assert.Equal(a.GetHashCode(), aPadded.GetHashCode());

        // Assert: 大文字・小文字のみ異なるタグは別タグ
        Assert.NotEqual(a, b);
        Assert.NotEqual(a, c);
        Assert.NotEqual(b, c);
        Assert.False(a == b);
        Assert.True(a != c);
        Assert.NotEqual(a, other);

        // Assert: コードポイント順 ('C' < 'N' < 'c')
        Assert.True(c < a);
        Assert.True(a < other);
        Assert.True(other < b);
        Assert.True(b > a);

        var set = new HashSet<TagName> { a, aPadded, b, c, other };
        Assert.Equal(4, set.Count);
        Assert.Contains(TagName.From("Chill"), set);
        Assert.Contains(TagName.From("chill"), set);
        Assert.Contains(TagName.From("CHILL"), set);
        Assert.Contains(TagName.From("Night"), set);
        Assert.DoesNotContain(TagName.From("chIlL"), set);
    }
}
