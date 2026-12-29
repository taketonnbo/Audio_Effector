using System;

namespace AudioEffector.Application.Common;

/// <summary>
/// 転送開始前の事前チェック結果（必要容量・空き容量・変換内訳）を表します
/// </summary>
public sealed class TransferPrecheckSummary
{
    /// <summary>
    /// 転送対象の総曲数を取得します
    /// </summary>
    public int TotalTrackCount { get; }

    /// <summary>
    /// 転送対象楽曲の合計サイズ（バイト）を取得します
    /// </summary>
    public long RequiredBytes { get; }

    /// <summary>
    /// 接続機器の空き容量情報を取得できているかどうかを取得します
    /// </summary>
    public bool HasStorageInfo { get; }

    /// <summary>
    /// 接続機器の空き容量（バイト）を取得します
    /// </summary>
    public long FreeSpaceBytes { get; }

    /// <summary>
    /// MP4 → M4A 変換対象曲数を取得します
    /// </summary>
    public int Mp4ToM4aCount { get; }

    /// <summary>
    /// FLAC → MP3 変換対象曲数を取得します
    /// </summary>
    public int FlacToMp3Count { get; }

    /// <summary>
    /// 無変換コピー対象曲数を取得します
    /// </summary>
    public int CopyOnlyCount { get; }

    /// <summary>
    /// 必要容量が接続機器の空き容量を超過しているかどうかを取得します
    /// </summary>
    public bool IsInsufficientSpace => HasStorageInfo && RequiredBytes > FreeSpaceBytes;

    /// <summary>
    /// <see cref="TransferPrecheckSummary"/> のインスタンスを初期化します
    /// </summary>
    /// <param name="totalTrackCount">転送対象の総曲数</param>
    /// <param name="requiredBytes">必要容量（バイト）</param>
    /// <param name="hasStorageInfo">空き容量情報を取得済みかどうか</param>
    /// <param name="freeSpaceBytes">空き容量（バイト）</param>
    /// <param name="mp4ToM4aCount">MP4 → M4A 変換対象曲数</param>
    /// <param name="flacToMp3Count">FLAC → MP3 変換対象曲数</param>
    /// <param name="copyOnlyCount">無変換コピー対象曲数</param>
    public TransferPrecheckSummary(
        int totalTrackCount,
        long requiredBytes,
        bool hasStorageInfo,
        long freeSpaceBytes,
        int mp4ToM4aCount,
        int flacToMp3Count,
        int copyOnlyCount)
    {
        TotalTrackCount = Math.Max(0, totalTrackCount);
        RequiredBytes = Math.Max(0L, requiredBytes);
        HasStorageInfo = hasStorageInfo;
        FreeSpaceBytes = Math.Max(0L, freeSpaceBytes);
        Mp4ToM4aCount = Math.Max(0, mp4ToM4aCount);
        FlacToMp3Count = Math.Max(0, flacToMp3Count);
        CopyOnlyCount = Math.Max(0, copyOnlyCount);
    }
}
