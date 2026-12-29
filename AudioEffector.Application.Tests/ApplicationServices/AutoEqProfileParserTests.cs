using System;
using System.Collections.Generic;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="AutoEqProfileParser"/> および <see cref="EqualizerPresetTransferService"/> の解析・変換・エラーハンドリングを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class AutoEqProfileParserTests
{
    /// <summary>
    /// Equalizer APO の ParametricEQ 形式テキストからプリアンプ値および 10 バンドゲインが正しく抽出・マッピングされることを検証します。
    /// </summary>
    [Fact]
    public void Parse_ParametricEQ形式_プリアンプと10バンドゲインが正しく抽出されること()
    {
        // Arrange
        const string text = """
            Preamp: -4.2 dB
            Filter 1: ON PK Fc 1000 Hz Gain 6.0 dB Q 1.0
            Filter 2: OFF PK Fc 250 Hz Gain 8.0 dB Q 1.0
            Filter 3: ON PK Fc 62.5 Hz Gain -3.0 dB Q 0.9
            """;

        // Act
        var result = AutoEqProfileParser.Parse(text, "HD650 AutoEQ");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("ParametricEQ", result.Value.SourceFormat);
        Assert.Equal(2, result.Value.ParsedFilterCount);
        Assert.Equal(-4.2f, result.Value.PreampDb!.Value, 3);
        Assert.Equal("HD650 AutoEQ", result.Value.Preset.Name);
        Assert.True(result.Value.Preset.IsCustom);
        Assert.Equal(10, result.Value.Preset.Bands.Count);
        Assert.InRange(result.Value.Preset.Bands[5].Gain.Value, 5.0f, 6.5f); // 1kHz 付近がブースト
        Assert.InRange(result.Value.Preset.Bands[1].Gain.Value, -3.5f, -2.0f); // 62.5Hz 付近がカット
    }

    /// <summary>
    /// Equalizer APO の GraphicEQ 形式テキストが対数周波数空間で 10 バンドへ補間・クランプされることを検証します。
    /// </summary>
    [Fact]
    public void Parse_GraphicEQ形式_対数補間と範囲クランプが正しく行われること()
    {
        // Arrange
        const string text = """
            Preamp: -5.5 dB
            GraphicEQ: 25 14.0; 1000 4.0; 16000 -15.0
            """;

        // Act
        var result = AutoEqProfileParser.Parse(text, "Graphic Headphone");

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("GraphicEQ", result.Value.SourceFormat);
        Assert.Equal(3, result.Value.ParsedFilterCount);
        Assert.Equal(-5.5f, result.Value.PreampDb!.Value, 3);
        Assert.Equal(10.0f, result.Value.Preset.Bands[0].Gain.Value, 3); // +10dB クランプ
        Assert.Equal(4.0f, result.Value.Preset.Bands[5].Gain.Value, 3); // 1kHz 一致
        Assert.Equal(-10.0f, result.Value.Preset.Bands[9].Gain.Value, 3); // -10dB クランプ
    }

    /// <summary>
    /// 空テキストや不正形式を入力した場合、例外をスローせず日本語の失敗メッセージを返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("これは AutoEQ ではないテキストです")]
    public void Parse_不正テキスト入力時_日本語エラーメッセージで失敗結果を返すこと(string invalidText)
    {
        // Arrange & Act
        var result = AutoEqProfileParser.Parse(invalidText, "Invalid");

        // Assert
        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    /// <summary>
    /// JSON シリアライズおよびデシリアライズが往復一致し、破損 JSON 入力時は日本語エラーメッセージを返すことを検証します。
    /// </summary>
    [Fact]
    public void EqualizerPresetTransferService_JSON往復変換と破損JSONエラーハンドリングが正しく動作すること()
    {
        // Arrange
        var preset = EqualizerPreset.CreateFlat("Studio Ref");
        preset.UpdateBandGain(0, Gain.FromDecibels(3.5f));
        preset.UpdateBandGain(5, Gain.FromDecibels(-2.0f));

        // Act
        string json = EqualizerPresetTransferService.SerializeToJson([preset], preampDb: -3.5f);
        var roundTrip = EqualizerPresetTransferService.DeserializeFromJson(json);
        var corrupted = EqualizerPresetTransferService.DeserializeFromJson("{ invalid json");

        // Assert
        Assert.True(roundTrip.IsSuccess);
        Assert.Single(roundTrip.Value!);
        Assert.Equal("Studio Ref", roundTrip.Value![0].Name);
        Assert.Equal(-3.5f, roundTrip.Value[0].PreampDb!.Value, 3);
        Assert.Equal(3.5f, roundTrip.Value[0].GainsDb[0], 3);
        Assert.Equal(-2.0f, roundTrip.Value[0].GainsDb[5], 3);
        Assert.False(corrupted.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(corrupted.ErrorMessage));
    }

    /// <summary>
    /// Low Shelf (LSC) および High Shelf (HSC) フィルターが Peaking EQ ではなくシェルフ特性（通過帯域全体）として評価されることを検証します。
    /// </summary>
    [Fact]
    public void Parse_LSCおよびHSCシェルフフィルター指定時_低域および高域全体がシェルフ応答で変換されること()
    {
        // Arrange
        const string text = """
            Preamp: -4.0 dB
            Filter 1: ON LSC Fc 105 Hz Gain 4.0 dB Q 0.7
            Filter 2: ON HSC Fc 6000 Hz Gain -3.0 dB Q 0.7
            """;

        // Act
        var result = AutoEqProfileParser.Parse(text, "Shelf Test");

        // Assert
        Assert.True(result.IsSuccess);
        var bands = result.Value.Preset.Bands;
        Assert.InRange(bands[0].Gain.Value, 3.0f, 4.5f);   // 31.25Hz: Low Shelf 通過帯域
        Assert.InRange(bands[1].Gain.Value, 2.5f, 4.5f);   // 62.5Hz: Low Shelf 通過帯域
        Assert.InRange(bands[5].Gain.Value, -0.5f, 0.5f);  // 1kHz: ほぼフラット
        Assert.InRange(bands[9].Gain.Value, -3.5f, -2.0f); // 16kHz: High Shelf 通過帯域
    }
}
