using System;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// <see cref="ShuffleSettings"/> および <see cref="ShuffleMode"/> の正規化・既定値・複製・等価性を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class ShuffleSettingsTests
{
    /// <summary>
    /// 既定コンストラクタで初期化した際、一巡保証モードかつ全パラメータが 0.0 で IsDefault が true となることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_既定値で初期化した場合_一巡保証モードかつ全パラメータ0でIsDefaultがtrueであること()
    {
        // Arrange & Act
        var sut = new ShuffleSettings();

        // Assert
        Assert.Equal(ShuffleMode.FullCycle, sut.Mode);
        Assert.Equal(0.0, sut.ArtistAffinity);
        Assert.Equal(0.0, sut.AlbumAffinity);
        Assert.Equal(0.0, sut.YearAffinity);
        Assert.Equal(0.0, sut.PlayCountBalance);
        Assert.True(sut.IsDefault);
    }

    /// <summary>
    /// 各パラメータへ範囲外の値・NaN・Infinity・負のゼロを代入した場合、安全に正規化されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(-5.0, -1.0)]
    [InlineData(-1.0, -1.0)]
    [InlineData(-0.0, 0.0)]
    [InlineData(0.5, 0.5)]
    [InlineData(1.0, 1.0)]
    [InlineData(9.9, 1.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(double.PositiveInfinity, 0.0)]
    [InlineData(double.NegativeInfinity, 0.0)]
    public void パラメータプロパティ_境界値および異常値代入時_安全に正規化されること(double input, double expected)
    {
        // Arrange & Act
        var sut = new ShuffleSettings
        {
            ArtistAffinity = input,
            AlbumAffinity = input,
            YearAffinity = input,
            PlayCountBalance = input,
        };

        // Assert
        Assert.Equal(expected, sut.ArtistAffinity);
        Assert.Equal(expected, sut.AlbumAffinity);
        Assert.Equal(expected, sut.YearAffinity);
        Assert.Equal(expected, sut.PlayCountBalance);
        if (expected == 0.0)
        {
            Assert.False(double.IsNegative(sut.ArtistAffinity));
            Assert.False(double.IsNegative(sut.AlbumAffinity));
            Assert.False(double.IsNegative(sut.YearAffinity));
            Assert.False(double.IsNegative(sut.PlayCountBalance));
        }
    }

    /// <summary>
    /// Mode に未定義の列挙値を代入した場合、既定値の FullCycle へフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void Mode_未定義の列挙値代入時_FullCycleへフォールバックすること()
    {
        // Arrange
        var initial = new ShuffleSettings { Mode = ShuffleMode.Probabilistic };

        // Act
        ShuffleSettings sut = initial.WithMode((ShuffleMode)999);

        // Assert
        Assert.Equal(ShuffleMode.FullCycle, sut.Mode);
        Assert.Equal(ShuffleMode.Probabilistic, initial.Mode);
    }

    /// <summary>
    /// With 系メソッドで更新したインスタンスは元インスタンスを変更せず、等価性判定が正しく機能することを検証します。
    /// </summary>
    [Fact]
    public void With更新メソッド_一部パラメータを変更した場合_元インスタンスへ影響せず等価性判定が正しく機能すること()
    {
        // Arrange
        var sut = new ShuffleSettings
        {
            Mode = ShuffleMode.Probabilistic,
            ArtistAffinity = -0.75,
            AlbumAffinity = 0.25,
            YearAffinity = 0.5,
            PlayCountBalance = -0.5,
        };

        // Act
        var same = new ShuffleSettings(ShuffleMode.Probabilistic, -0.75, 0.25, 0.5, -0.5);
        ShuffleSettings updated = sut.WithArtistAffinity(1.0);

        // Assert
        Assert.False(sut.IsDefault);
        Assert.Equal(sut, same);
        Assert.Equal(sut.GetHashCode(), same.GetHashCode());
        Assert.Equal(-0.75, sut.ArtistAffinity);
        Assert.Equal(1.0, updated.ArtistAffinity);
        Assert.NotEqual(sut, updated);
    }

    /// <summary>
    /// ShuffleSettings.Default が既定値（一巡保証・全パラメータ 0.0）を表すことを検証します。
    /// </summary>
    [Fact]
    public void Default_既定静的インスタンス参照時_一巡保証かつ全パラメータ0であること()
    {
        // Act
        ShuffleSettings sut = ShuffleSettings.Default;

        // Assert
        Assert.True(sut.IsDefault);
        Assert.Equal(ShuffleMode.FullCycle, sut.Mode);
        Assert.Equal(0.0, sut.ArtistAffinity);
        Assert.Equal(0.0, sut.AlbumAffinity);
        Assert.Equal(0.0, sut.YearAffinity);
        Assert.Equal(0.0, sut.PlayCountBalance);
    }
}
