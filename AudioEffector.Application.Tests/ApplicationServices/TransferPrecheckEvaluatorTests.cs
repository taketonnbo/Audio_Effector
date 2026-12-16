using System;
using System.IO;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="TransferPrecheckEvaluator"/> の容量不足判定および形式変換内訳集計を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class TransferPrecheckEvaluatorTests
{
    /// <summary>
    /// 複数形式トラックと空き容量を指定した場合、必要容量・変換内訳・容量不足判定を正確に算出することを検証します。
    /// </summary>
    [Fact]
    public void BuildSummary_変換対象混在と空き容量不足時_内訳と容量不足判定を正確に返すこと()
    {
        // Arrange
        var tracks = new[]
        {
            new Track(TrackId.New(), AudioPath.Create(@"C:\Music\01.mp4"), "T1", "A", "Alb", TimeSpan.FromMinutes(3)),
            new Track(TrackId.New(), AudioPath.Create(@"C:\Music\02.flac"), "T2", "A", "Alb", TimeSpan.FromMinutes(3)),
            new Track(TrackId.New(), AudioPath.Create(@"C:\Music\03.mp3"), "T3", "A", "Alb", TimeSpan.FromMinutes(3))
        };
        var options = new AudioTranscodeOptions { ConvertMp4ToM4a = true, ConvertFlacToMp3 = true };
        var space = new DeviceStorageSpace(true, 10_000L, 2_500L);

        // Act
        var summary = TransferPrecheckEvaluator.BuildSummary(tracks, options, space, _ => 1_000L);

        // Assert
        Assert.Equal(3, summary.TotalTrackCount);
        Assert.Equal(3_000L, summary.RequiredBytes);
        Assert.True(summary.IsInsufficientSpace);
        Assert.Equal(1, summary.Mp4ToM4aCount);
        Assert.Equal(1, summary.FlacToMp3Count);
        Assert.Equal(1, summary.CopyOnlyCount);
    }

    /// <summary>
    /// ファイルサイズ取得関数を省略した場合でも IFileSystemService 経由でファイルサイズを集計できることを検証します。
    /// </summary>
    [Fact]
    public void BuildSummary_サイズ取得関数省略時_IFileSystemService経由でサイズ集計すること()
    {
        // Arrange
        var track = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\01.flac"), "T1", "A", "Alb", TimeSpan.FromMinutes(3));
        var mockFs = new Mock<IFileSystemService>();
        mockFs.Setup(f => f.GetFileLength(track.FilePath.Value)).Returns(4_096L);
        var options = new AudioTranscodeOptions();
        var space = new DeviceStorageSpace(true, 10_000L, 8_000L);

        // Act
        var summary = TransferPrecheckEvaluator.BuildSummary([track], options, space, fileSystemService: mockFs.Object);

        // Assert
        Assert.Equal(4_096L, summary.RequiredBytes);
        Assert.False(summary.IsInsufficientSpace);
        Assert.Equal(1, summary.CopyOnlyCount);
    }
}
