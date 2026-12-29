using System;
using System.Collections.Generic;
using System.IO;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 転送対象トラック群・変換設定・接続機器の空き容量情報から事前確認サマリを算出する純粋評価ヘルパー
/// </summary>
public static class TransferPrecheckEvaluator
{
    /// <summary>
    /// 転送対象トラック群・変換設定・接続機器の空き容量情報から、転送前確認・警告用の事前チェック結果を構築します
    /// </summary>
    /// <param name="tracksToTransfer">転送対象の未転送トラック一覧</param>
    /// <param name="transcodeOptions">適用される音声フォーマット変換オプション</param>
    /// <param name="storageSpace">接続機器の容量情報</param>
    /// <param name="getFileSizeBytes">ファイルサイズ取得関数（省略時は <see cref="IFileSystemService.GetFileLength"/> を使用）</param>
    /// <param name="fileSystemService">ローカルファイルシステム操作サービス（省略時は既定実装を使用）</param>
    /// <returns>事前チェック結果</returns>
    public static TransferPrecheckSummary BuildSummary(
        IReadOnlyList<Track> tracksToTransfer,
        AudioTranscodeOptions transcodeOptions,
        DeviceStorageSpace storageSpace,
        Func<string, long>? getFileSizeBytes = null,
        IFileSystemService? fileSystemService = null)
    {
        ArgumentNullException.ThrowIfNull(tracksToTransfer);
        ArgumentNullException.ThrowIfNull(transcodeOptions);

        var fs = fileSystemService ?? DefaultFileSystemService.Instance;
        Func<string, long> sizeResolver = getFileSizeBytes ?? (path => fs.GetFileLength(path));

        long requiredBytes = 0L;
        int mp4ToM4aCount = 0;
        int flacToMp3Count = 0;
        int copyOnlyCount = 0;

        foreach (var track in tracksToTransfer)
        {
            string filePath = track.FilePath.Value;
            requiredBytes += Math.Max(0L, sizeResolver(filePath));

            string ext = Path.GetExtension(filePath);
            if (transcodeOptions.ConvertMp4ToM4a && ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                mp4ToM4aCount++;
            }
            else if (transcodeOptions.ConvertFlacToMp3 && ext.Equals(".flac", StringComparison.OrdinalIgnoreCase))
            {
                flacToMp3Count++;
            }
            else
            {
                copyOnlyCount++;
            }
        }

        return new TransferPrecheckSummary(
            totalTrackCount: tracksToTransfer.Count,
            requiredBytes: requiredBytes,
            hasStorageInfo: storageSpace.HasInfo,
            freeSpaceBytes: storageSpace.HasInfo ? storageSpace.FreeBytes : 0L,
            mp4ToM4aCount: mp4ToM4aCount,
            flacToMp3Count: flacToMp3Count,
            copyOnlyCount: copyOnlyCount);
    }
}
