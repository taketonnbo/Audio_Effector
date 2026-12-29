using System;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="EqualizerSettings"/> の純粋計算ロジック（Auto Gain 推奨プリアンプ算出等）を検証する単体テストです
/// </summary>
[Trait("Category", "Unit")]
public sealed class EqualizerSettingsTests
{
    /// <summary>
    /// CalculateAutoGainPreampDb が null・空・負ゲインのみの場合は 0dB を返し、正ブースト時は最大値の負値（下限 -12dB クランプ）を返すことを検証します
    /// </summary>
    [Fact]
    public void CalculateAutoGainPreampDb_入力パターンに応じて適切な推奨プリアンプゲインを算出すること()
    {
        // Arrange
        float[] negativeOnly = [-6.0f, -1.5f, 0.0f];
        float[] mixedBoost = [-3.0f, 5.5f, 2.0f];
        float[] overLimit = [15.0f, 4.0f];
        float[] withNonFinite = [float.NaN, float.PositiveInfinity, 4.0f];

        // Act
        float nullResult = EqualizerSettings.CalculateAutoGainPreampDb(null);
        float emptyResult = EqualizerSettings.CalculateAutoGainPreampDb(Array.Empty<float>());
        float negativeResult = EqualizerSettings.CalculateAutoGainPreampDb(negativeOnly);
        float mixedResult = EqualizerSettings.CalculateAutoGainPreampDb(mixedBoost);
        float clampedResult = EqualizerSettings.CalculateAutoGainPreampDb(overLimit);
        float nonFiniteIgnoredResult = EqualizerSettings.CalculateAutoGainPreampDb(withNonFinite);

        // Assert
        Assert.Equal(0.0f, nullResult);
        Assert.Equal(0.0f, emptyResult);
        Assert.Equal(0.0f, negativeResult);
        Assert.Equal(-5.5f, mixedResult, precision: 2);
        Assert.Equal(-12.0f, clampedResult, precision: 2);
        Assert.Equal(-4.0f, nonFiniteIgnoredResult, precision: 2);
    }

    /// <summary>
    /// TagPresetMappings がタグ名キーの大文字・小文字を区別して独立保持・等価判定し、
    /// GenrePresetMappings / DevicePresetMappings は従来通り大文字・小文字非区別であることを検証します
    /// </summary>
    [Fact]
    public void TagPresetMappings_大文字小文字を区別して独立保持および等価判定されること()
    {
        // Arrange & Act
        var settings = EqualizerSettings.Default
            .WithTagPresetMappings(
            [
                new("  Chill  ", "Jazz"),
                new("chill", "Rock"),
                new("   ", "Pop")
            ])
            .WithGenrePresetMappings(
            [
                new("rock", "Rock"),
                new("ROCK", "Classic")
            ]);

        var same = EqualizerSettings.Default
            .WithTagPresetMappings(
            [
                new("chill", "Rock"),
                new("Chill", "Jazz")
            ])
            .WithGenrePresetMappings(
            [
                new("Rock", "Classic")
            ]);

        var differentCaseOnly = EqualizerSettings.Default
            .WithTagPresetMappings(
            [
                new("CHILL", "Jazz"),
                new("chill", "Rock")
            ])
            .WithGenrePresetMappings(
            [
                new("Rock", "Classic")
            ]);

        // Assert
        Assert.Equal(2, settings.TagPresetMappings.Count);
        Assert.Equal("Jazz", settings.TagPresetMappings["Chill"]);
        Assert.Equal("Rock", settings.TagPresetMappings["chill"]);
        Assert.False(settings.TagPresetMappings.ContainsKey("CHILL"));
        Assert.Single(settings.GenrePresetMappings);
        Assert.Equal("Classic", settings.GenrePresetMappings["rock"]);
        Assert.Equal(settings, same);
        Assert.Equal(settings.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(settings, differentCaseOnly);
    }
}
