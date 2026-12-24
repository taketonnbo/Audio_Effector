using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 楽曲・アルバムの UI 表示用フォーマット文字列および代表アートワークパスを生成するヘルパークラス
/// </summary>
public static class TrackDisplayFormatter
{
    /// <summary>
    /// 再生時間を表示用文字列（例: <c>03:45</c> または <c>1:23:45</c>）へフォーマットします
    /// </summary>
    /// <param name="duration">再生時間</param>
    /// <returns>フォーマット済みの再生時間文字列</returns>
    public static string FormatDuration(TimeSpan duration)
    {
        TimeSpan normalized = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        return normalized.TotalHours >= 1
            ? normalized.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : normalized.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 楽曲一覧ヘッダ用の合計再生時間を表示用文字列（例: <c>0 分</c>、<c>1分未満</c>、<c>12 分</c>、<c>2.5 時間</c>）へフォーマットします
    /// </summary>
    /// <param name="totalDuration">合計再生時間</param>
    /// <returns>フォーマット済みの合計再生時間文字列</returns>
    public static string FormatTotalDuration(TimeSpan totalDuration)
    {
        if (totalDuration <= TimeSpan.Zero)
        {
            return "0 分";
        }

        if (totalDuration < TimeSpan.FromMinutes(1))
        {
            return "1分未満";
        }

        if (totalDuration.TotalHours >= 1.0)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F1} 時間", totalDuration.TotalHours);
        }

        return string.Format(CultureInfo.InvariantCulture, "{0} 分", (int)Math.Round(totalDuration.TotalMinutes));
    }

    /// <summary>
    /// 楽曲エンティティの音質情報を表示用文字列（例: <c>24bit/96.0kHz FLAC</c>、<c>320kbps/44.1kHz MP3</c>、<c>1bit/2.8MHz DSF (DSD64)</c>）へフォーマットします
    /// </summary>
    /// <param name="track">対象楽曲エンティティ</param>
    /// <returns>フォーマット済みの音質情報文字列</returns>
    public static string FormatQualityInfo(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        return FormatQualityInfo(track.Bitrate, track.SampleRate, track.BitsPerSample, track.Format);
    }

    /// <summary>
    /// 音質属性から表示用文字列へフォーマットします
    /// </summary>
    /// <param name="bitrate">ビットレート（kbps）</param>
    /// <param name="sampleRate">サンプリング周波数（Hz）</param>
    /// <param name="bitsPerSample">量子化ビット数（bit）</param>
    /// <param name="format">フォーマット名</param>
    /// <returns>フォーマット済みの音質情報文字列</returns>
    public static string FormatQualityInfo(int bitrate, int sampleRate, int bitsPerSample, string format)
    {
        string safeFormat = format ?? string.Empty;
        if (IsDsdFormat(sampleRate, bitsPerSample, safeFormat))
        {
            string mhz = (sampleRate / 1_000_000.0).ToString("F1", CultureInfo.InvariantCulture);
            string dsdRateLabel = ResolveDsdRateLabel(sampleRate);
            return string.IsNullOrEmpty(dsdRateLabel)
                ? $"1bit/{mhz}MHz {safeFormat}"
                : $"1bit/{mhz}MHz {safeFormat} ({dsdRateLabel})";
        }

        string khz = (sampleRate / 1000.0).ToString("F1", CultureInfo.InvariantCulture);

        if (bitsPerSample > 0)
        {
            return $"{bitsPerSample}bit/{khz}kHz {safeFormat}";
        }

        if (bitrate > 0)
        {
            return $"{bitrate}kbps/{khz}kHz {safeFormat}";
        }

        return $"{khz}kHz {safeFormat}";
    }

    /// <summary>
    /// 楽曲エンティティの音質バッジ表示ラベル（<c>Hi-Res</c> / <c>Lossless</c> / 空文字）を返します
    /// </summary>
    /// <param name="track">対象楽曲エンティティ</param>
    /// <returns>音質バッジラベル</returns>
    public static string FormatQualityLabel(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        return FormatQualityLabel(track.IsHiRes, track.IsLossless);
    }

    /// <summary>
    /// ハイレゾ・ロスレス判定から音質バッジ表示ラベルを返します
    /// </summary>
    /// <param name="isHiRes">ハイレゾ音源かどうか</param>
    /// <param name="isLossless">可逆圧縮音源かどうか</param>
    /// <returns>音質バッジラベル</returns>
    public static string FormatQualityLabel(bool isHiRes, bool isLossless) =>
        isHiRes ? "Hi-Res" : (isLossless ? "Lossless" : string.Empty);

    /// <summary>
    /// カバーアート読み込み用の代表トラックファイルパスを解決します（見つからない場合は空文字）
    /// </summary>
    /// <param name="tracks">候補トラック一覧</param>
    /// <returns>最初に見つかった非空の音声ファイルパス、または空文字</returns>
    public static string GetRepresentativeTrackFilePath(IEnumerable<Track>? tracks)
    {
        if (tracks is null)
        {
            return string.Empty;
        }

        return tracks.FirstOrDefault(t => t is not null && !t.FilePath.IsEmpty)?.FilePath.Value ?? string.Empty;
    }

    private static bool IsDsdFormat(int sampleRate, int bitsPerSample, string format)
    {
        if (sampleRate < 1_000_000)
        {
            return false;
        }

        if (bitsPerSample == 1)
        {
            return true;
        }

        return string.Equals(format, "DSF", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "DFF", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "DSD", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveDsdRateLabel(int sampleRateHz)
    {
        return sampleRateHz switch
        {
            >= 36_000_000 => "DSD1024",
            >= 18_000_000 => "DSD512",
            >= 9_000_000 => "DSD256",
            >= 4_500_000 => "DSD128",
            >= 2_000_000 => "DSD64",
            _ => string.Empty
        };
    }
}
