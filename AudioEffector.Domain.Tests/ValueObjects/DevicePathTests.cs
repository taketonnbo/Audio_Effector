using System;
using System.Collections.Generic;
using System.ComponentModel;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="DevicePath"/> 値オブジェクトの生成・正規化・大文字小文字非区別等価性・比較・型変換を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class DevicePathTests
{
    /// <summary>
    /// Create で前後空白がトリミングされ、空・空白文字列では ArgumentException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void Create_有効パスと空パス_トリミングおよび例外検証が正しく機能すること()
    {
        // Act
        var path = DevicePath.Create(@"  E:\Music\Artist\01.flac  ");

        // Assert
        Assert.Equal(@"E:\Music\Artist\01.flac", path.Value);
        Assert.Equal("01.flac", path.FileName);
        Assert.False(path.IsEmpty);

        Assert.Throws<ArgumentException>(() => DevicePath.Create(""));
        Assert.Throws<ArgumentException>(() => DevicePath.Create("   "));
        Assert.Throws<ArgumentException>(() => DevicePath.Create(null!));
    }

    /// <summary>
    /// TryCreate および FromNullable が空・null を安全に処理することを検証します。
    /// </summary>
    [Fact]
    public void TryCreateおよびFromNullable_nullや空白時_安全にnullまたはEmptyを返すこと()
    {
        // Assert
        Assert.Null(DevicePath.TryCreate(null));
        Assert.Null(DevicePath.TryCreate("   "));
        Assert.Equal(DevicePath.Create(@"\Music\Album"), DevicePath.TryCreate(@" \Music\Album "));

        Assert.Equal(DevicePath.Empty, DevicePath.FromNullable(null));
        Assert.Equal(DevicePath.Empty, DevicePath.FromNullable("  "));
        Assert.True(DevicePath.Empty.IsEmpty);
        Assert.Equal(string.Empty, DevicePath.Empty.Value);
        Assert.Equal(string.Empty, DevicePath.Empty.FileName);
    }

    /// <summary>
    /// 大文字・小文字が異なる同一パスが等価かつ同一ハッシュコードとなり、比較演算子も一貫することを検証します。
    /// </summary>
    [Fact]
    public void EqualsおよびGetHashCodeおよび比較演算子_大文字小文字非区別で一貫すること()
    {
        // Arrange
        var upper = DevicePath.Create(@"E:\MUSIC\ALBUM\01.MP3");
        var lower = DevicePath.Create(@"e:\music\album\01.mp3");
        var next = DevicePath.Create(@"E:\Music\Album\02.mp3");

        // Act
        var set = new HashSet<DevicePath> { upper, lower, next };

        // Assert
        Assert.Equal(upper, lower);
        Assert.True(upper == lower);
        Assert.False(upper != lower);
        Assert.Equal(upper.GetHashCode(), lower.GetHashCode());
        Assert.Equal(2, set.Count);
        Assert.True(upper < next);
        Assert.True(upper <= lower);
        Assert.True(next > upper);
        Assert.True(next >= lower);
        Assert.Equal(0, upper.CompareTo(lower));
        Assert.Equal(1, upper.CompareTo((object?)null));
        Assert.Throws<ArgumentException>(() => upper.CompareTo((object)123));
    }

    /// <summary>
    /// string との暗黙変換および TypeConverter が正しく相互変換できることを検証します。
    /// </summary>
    [Fact]
    public void 暗黙変換およびTypeConverter_stringと相互変換できること()
    {
        // Act
        DevicePath fromString = @"\Music\Album";
        string toString = fromString;

        var converter = TypeDescriptor.GetConverter(typeof(DevicePath));
        var convertedFrom = converter.ConvertFrom(@"\Music\Track.mp3");
        var convertedTo = converter.ConvertTo(fromString, typeof(string));

        // Assert
        Assert.Equal(@"\Music\Album", toString);
        Assert.Equal(DevicePath.Create(@"\Music\Track.mp3"), convertedFrom);
        Assert.Equal(@"\Music\Album", convertedTo);
    }
}
