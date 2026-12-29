using System;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

[Trait("Category", "Unit")]
public class AudioContentHashTests
{
    private const string VALID_HEX_UPPER = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
    private const string VALID_HEX_LOWER = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>
    /// 有効な64文字16進文字列を指定した場合、小文字へ正規化され等価比較が成立することを検証します。
    /// </summary>
    [Fact]
    public void From_有効な大文字64桁16進文字列_小文字正規化され等価となること()
    {
        // Arrange & Act
        var sut = AudioContentHash.From($"  {VALID_HEX_UPPER}  ");
        var lower = AudioContentHash.From(VALID_HEX_LOWER);

        // Assert
        Assert.Equal(VALID_HEX_LOWER, sut.Value);
        Assert.Equal(VALID_HEX_LOWER, sut.ToString());
        Assert.Equal(lower, sut);
    }

    /// <summary>
    /// 桁数不足・非16進文字・空白などの不正文字列でArgumentExceptionがスローされることを検証します。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0123456789abcdef")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void From_不正な文字列_ArgumentExceptionをスローすること(string invalidValue)
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentException>(() => AudioContentHash.From(invalidValue));
    }

    /// <summary>
    /// TryParseへnullまたは不正文字列を渡した場合、例外を投げずnullを返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-valid-hash")]
    public void TryParse_nullまたは不正文字列_nullを返すこと(string? invalidValue)
    {
        // Arrange & Act
        AudioContentHash? sut = AudioContentHash.TryParse(invalidValue);

        // Assert
        Assert.Null(sut);
    }
}
