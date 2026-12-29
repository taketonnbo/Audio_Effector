using System;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="EqualizerPresetId"/> の生成・バリデーション・等価性を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public class EqualizerPresetIdTests
{
    /// <summary>
    /// New で生成された EqualizerPresetId が非空の GUID を保持し、呼び出しごとに異なる値を返すことを検証します。
    /// </summary>
    [Fact]
    public void New_新規生成_非空かつ一意のGUIDが生成されること()
    {
        // Arrange & Act
        var sut1 = EqualizerPresetId.New();
        var sut2 = EqualizerPresetId.New();

        // Assert
        Assert.NotEqual(Guid.Empty, sut1.Value);
        Assert.NotEqual(Guid.Empty, sut2.Value);
        Assert.NotEqual(sut1, sut2);
    }

    /// <summary>
    /// 空の GUID を指定してコンストラクタまたは From を呼び出した場合、ArgumentException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_空GUID指定_ArgumentExceptionをスローすること()
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentException>(() => new EqualizerPresetId(Guid.Empty));
        Assert.Throws<ArgumentException>(() => EqualizerPresetId.From(Guid.Empty));
    }

    /// <summary>
    /// 有効な GUID 文字列から EqualizerPresetId を生成でき、ToString で元の GUID 文字列へ戻ることを検証します。
    /// </summary>
    [Fact]
    public void From_有効なGUID文字列_同一GUIDのEqualizerPresetIdを返すこと()
    {
        // Arrange
        var guid = Guid.NewGuid();

        // Act
        var sut = EqualizerPresetId.From(guid.ToString());

        // Assert
        Assert.Equal(guid, sut.Value);
        Assert.Equal(guid.ToString(), sut.ToString());
        Assert.Equal(EqualizerPresetId.From(guid), sut);
    }

    /// <summary>
    /// 不正な GUID 文字列を指定して From を呼び出した場合、ArgumentException がスローされることを検証します。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void From_不正なGUID文字列_ArgumentExceptionをスローすること(string invalidValue)
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentException>(() => EqualizerPresetId.From(invalidValue));
    }
}
