using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

[Trait("Category", "Unit")]
public class EqualizerPresetTests
{
    /// <summary>
    /// EqualizerPreset.CreateFlatで生成した場合、10バンドすべてが0dBで非カスタムプリセットとして初期化されるかを検証します。
    /// </summary>
    [Fact]
    public void CreateFlat_デフォルト生成_10バンドすべて0dBのプリセットが生成されること()
    {
        // Arrange & Act
        var sut = EqualizerPreset.CreateFlat("Default Flat");

        // Assert
        Assert.Equal("Default Flat", sut.Name);
        Assert.Equal(10, sut.BandCount);
        Assert.False(sut.IsCustom);
        Assert.All(sut.Bands, band => Assert.Equal(0.0f, band.Gain.Value));
    }

    /// <summary>
    /// 10要素のfloat配列を指定してCreate10Bandを呼び出した場合、各バンドに指定値が反映されるかを検証します。
    /// </summary>
    [Fact]
    public void Create10Band_10要素のゲイン配列_各バンドのゲインが正しく設定されること()
    {
        // Arrange
        float[] gains = [-2.0f, -1.0f, 0.0f, 1.0f, 2.0f, 3.0f, 2.0f, 1.0f, 0.0f, -1.0f];

        // Act
        var sut = EqualizerPreset.Create10Band("Rock", gains, isCustom: true);

        // Assert
        Assert.Equal("Rock", sut.Name);
        Assert.True(sut.IsCustom);
        Assert.Equal(10, sut.BandCount);
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(gains[i], sut.Bands[i].Gain.Value);
        }
    }

    /// <summary>
    /// 要素数が10個ではないゲイン配列を指定した場合、ArgumentExceptionがスローされるかを検証します。
    /// </summary>
    [Theory]
    [InlineData(8)]
    [InlineData(11)]
    public void Create10Band_要素数が10個以外_ArgumentExceptionをスローすること(int count)
    {
        // Arrange
        var invalidGains = new float[count];

        // Act & Assert
        Assert.Throws<ArgumentException>(() => EqualizerPreset.Create10Band("Invalid", invalidGains));
    }

    /// <summary>
    /// UpdateBandGainを呼び出した場合、指定したバンドのゲインのみが更新されるかを検証します。
    /// </summary>
    [Fact]
    public void UpdateBandGain_有効なバンドインデックス_指定バンドのゲインが更新されること()
    {
        // Arrange
        var sut = EqualizerPreset.CreateFlat();
        var newGain = Gain.FromDecibels(5.5f);

        // Act
        sut.UpdateBandGain(4, newGain);

        // Assert
        Assert.Equal(5.5f, sut.Bands[4].Gain.Value);
        Assert.Equal(0.0f, sut.Bands[3].Gain.Value); // 他のバンドは影響を受けない
    }

    /// <summary>
    /// 範囲外のバンドインデックスを指定してUpdateBandGainを呼び出した場合、ArgumentOutOfRangeExceptionがスローされるかを検証します。
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(10)]
    public void UpdateBandGain_範囲外インデックス_ArgumentOutOfRangeExceptionをスローすること(int invalidIndex)
    {
        // Arrange
        var sut = EqualizerPreset.CreateFlat();

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => sut.UpdateBandGain(invalidIndex, Gain.Zero));
    }

    /// <summary>
    /// カスタムプリセットで Rename を呼び出した場合、プリセット名が更新されつつ EqualizerPresetId と同一性が維持されることを検証します。
    /// </summary>
    [Fact]
    public void Rename_有効なプリセット名_名前が更新され同一性が維持されること()
    {
        // Arrange
        var presetId = EqualizerPresetId.New();
        var sut = EqualizerPreset.Create10Band("Before", new float[10], isCustom: true, id: presetId);
        var sameIdOtherName = EqualizerPreset.Create10Band("Other", new float[10], isCustom: true, id: presetId);

        // Act
        sut.Rename("  After  ");

        // Assert
        Assert.Equal("After", sut.Name);
        Assert.Equal(presetId, sut.Id);
        Assert.True(sut.Equals(sameIdOtherName));
        Assert.Equal(sameIdOtherName.GetHashCode(), sut.GetHashCode());
    }

    /// <summary>
    /// 組み込みプリセット（IsCustom = false）で Rename を呼び出した場合、InvalidOperationException がスローされることを検証します（CN-EQ-INV-001）。
    /// </summary>
    [Fact]
    public void Rename_組み込みプリセット_InvalidOperationExceptionをスローすること()
    {
        // Arrange
        var sut = EqualizerPreset.CreateFlat("Flat");

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => sut.Rename("Renamed Flat"));
        Assert.Equal("Flat", sut.Name);
    }

    /// <summary>
    /// 空白または空文字で Rename を呼び出した場合、ArgumentException がスローされることを検証します（CN-EQ-INV-006）。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Rename_空文字または空白_ArgumentExceptionをスローすること(string invalidName)
    {
        // Arrange
        var sut = EqualizerPreset.Create10Band("My Custom", new float[10], isCustom: true);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => sut.Rename(invalidName));
    }

    /// <summary>
    /// 同一の EqualizerPresetId を持つインスタンス同士は名前が異なっても等価と判定され、異なる ID で同名の場合は非等価と判定されることを検証します。
    /// </summary>
    [Fact]
    public void Equals_Idベース判定_同一Idは等価で異なるIdは同名でも非等価と判定されること()
    {
        // Arrange
        var sharedId = EqualizerPresetId.New();
        var sut1 = EqualizerPreset.CreateFlat("Jazz", sharedId);
        var sut2 = EqualizerPreset.CreateFlat("Acoustic", sharedId);
        var differentIdSameName = EqualizerPreset.CreateFlat("Jazz");

        // Act & Assert
        Assert.True(sut1.Equals(sut2));
        Assert.Equal(sut1.GetHashCode(), sut2.GetHashCode());
        Assert.False(sut1.Equals(differentIdSameName));
    }

    /// <summary>
    /// AudioEffector.Domain アセンブリ全体に System.Text.Json 属性および SchemaVersion メンバーが存在しないことを検証します。
    /// </summary>
    [Fact]
    public void Domain層アセンブリ_永続化シリアライズ属性とSchemaVersionが存在しないこと()
    {
        // Arrange
        Assembly domainAssembly = typeof(EqualizerPreset).Assembly;

        // Act
        Type[] types = domainAssembly.GetTypes();
        var jsonAttributedMembers = types
            .SelectMany(t => t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes(inherit: false).Any(attr => attr.GetType().Namespace?.StartsWith("System.Text.Json", StringComparison.Ordinal) == true))
            .ToList();
        var schemaVersionMembers = types
            .SelectMany(t => t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.Name.Contains("SchemaVersion", StringComparison.Ordinal))
            .ToList();

        // Assert
        Assert.Empty(jsonAttributedMembers);
        Assert.Empty(schemaVersionMembers);
    }

    /// <summary>
    /// カスタムプリセット生成時に PreampDb が -12.0〜+12.0 dB へ正規化（NaN/無限大は 0.0 dB）されて保持され、
    /// 組み込みプリセットでは PreampDb が常に null となることを検証します（#1279）。
    /// </summary>
    [Fact]
    public void Create10Band_カスタムプリセットのPreampDb指定時_正規化保持され組み込みはnullになること()
    {
        // Arrange
        float[] gains = [1f, 2f, 0f, 0f, 0f, 0f, 0f, 0f, -1f, -2f];

        // Act
        var normalCustom = EqualizerPreset.Create10Band("CustomPreamp", gains, isCustom: true, preampDb: -3.5f);
        var clampedHigh = EqualizerPreset.Create10Band("ClampHigh", gains, isCustom: true, preampDb: 25.0f);
        var clampedLow = EqualizerPreset.Create10Band("ClampLow", gains, isCustom: true, preampDb: -25.0f);
        var nanCustom = EqualizerPreset.Create10Band("NanPreamp", gains, isCustom: true, preampDb: float.NaN);
        var omittedCustom = EqualizerPreset.Create10Band("OmittedPreamp", gains, isCustom: true);
        var builtIn = EqualizerPreset.Create10Band("BuiltInRock", gains, isCustom: false, preampDb: -4.0f);

        // Assert
        Assert.Equal(-3.5f, normalCustom.PreampDb);
        Assert.Equal(12.0f, clampedHigh.PreampDb);
        Assert.Equal(-12.0f, clampedLow.PreampDb);
        Assert.Equal(0.0f, nanCustom.PreampDb);
        Assert.Null(omittedCustom.PreampDb);
        Assert.Null(builtIn.PreampDb);
    }
}
