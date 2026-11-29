using System;
using System.Collections.Generic;
using System.IO;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Services;

/// <summary>
/// 音声フォーマット表示名の正規化および Lossless / Hi-Res の統一音質判定を提供するドメインサービス
/// </summary>
public static class AudioQualityClassifier
{
    /// <summary>
    /// ファイル拡張子（またはファイルパス）とコーデック説明情報から正規化されたフォーマット表示名を解決します
    /// </summary>
    /// <param name="pathOrExtension">音声ファイルパスまたは拡張子</param>
    /// <param name="codecDescriptions">コンテナ内の音声コーデック説明文字列一覧（任意）</param>
    /// <returns>正規化されたフォーマット名（例: "FLAC", "AIFF", "ALAC", "WMA Lossless", "DSF"）</returns>
    public static string ResolveFormatName(string? pathOrExtension, IEnumerable<string?>? codecDescriptions = null)
    {
        string ext = ExtractNormalizedExtension(pathOrExtension);

        if (codecDescriptions != null)
        {
            foreach (string? desc in codecDescriptions)
            {
                if (string.IsNullOrWhiteSpace(desc))
                {
                    continue;
                }

                if (IsAlacCodecDescription(desc))
                {
                    return "ALAC";
                }

                if (IsWmaLosslessCodecDescription(desc))
                {
                    return "WMA Lossless";
                }
            }
        }

        if (string.Equals(ext, ".aif", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".aiff", StringComparison.OrdinalIgnoreCase))
        {
            return "AIFF";
        }

        string trimmed = ext.TrimStart('.').ToUpperInvariant();
        return string.IsNullOrWhiteSpace(trimmed) ? "AUDIO" : trimmed;
    }

    /// <summary>
    /// 拡張子・コーデック説明・フォーマット名に基づいて可逆圧縮／非圧縮（Lossless）音源かどうかを統一判定します
    /// </summary>
    /// <param name="pathOrExtension">音声ファイルパスまたは拡張子</param>
    /// <param name="codecDescriptions">コンテナ内の音声コーデック説明文字列一覧（任意）</param>
    /// <param name="formatName">フォーマット表示名（任意）</param>
    /// <returns>ロスレス音源の場合は true、それ以外は false</returns>
    public static bool IsLossless(
        string? pathOrExtension,
        IEnumerable<string?>? codecDescriptions = null,
        string? formatName = null)
    {
        if (AudioPath.IsLosslessExtension(pathOrExtension))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(formatName))
        {
            string trimmedFormat = formatName.Trim();
            if (trimmedFormat.Equals("FLAC", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("WAV", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("AIFF", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("AIF", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("ALAC", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("DSF", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("DFF", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("DSD", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Equals("WMA Lossless", StringComparison.OrdinalIgnoreCase)
                || trimmedFormat.Contains("Lossless", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (codecDescriptions != null)
        {
            foreach (string? desc in codecDescriptions)
            {
                if (string.IsNullOrWhiteSpace(desc))
                {
                    continue;
                }

                if (IsAlacCodecDescription(desc)
                    || IsWmaLosslessCodecDescription(desc)
                    || desc.Contains("Lossless", StringComparison.OrdinalIgnoreCase)
                    || desc.Contains("FLAC", StringComparison.OrdinalIgnoreCase)
                    || IsLinearPcmCodecDescription(desc))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// サンプリング周波数・量子化ビット数・フォーマット名に基づいてハイレゾ音源（Hi-Res）かどうかを統一判定します。
    /// PCM 系は 48kHz 超（例: 88.2kHz/96kHz/192kHz）または 16bit 超（例: 20bit/24bit/32bit）、DSD 形式は常に true を返します。
    /// </summary>
    /// <param name="sampleRate">サンプリング周波数（Hz）</param>
    /// <param name="bitsPerSample">量子化ビット数（bit）</param>
    /// <param name="formatName">フォーマット表示名（任意）</param>
    /// <returns>ハイレゾ音源の場合は true、それ以外は false</returns>
    public static bool IsHiRes(int sampleRate, int bitsPerSample, string? formatName = null)
    {
        if (IsDsdFormatName(formatName))
        {
            return true;
        }

        return sampleRate > 48000 || bitsPerSample > 16;
    }

    /// <summary>
    /// 指定されたフォーマット表示名が DSD 形式かどうかを判定します
    /// </summary>
    /// <param name="formatName">フォーマット表示名</param>
    /// <returns>DSD 形式の場合は true</returns>
    public static bool IsDsdFormatName(string? formatName)
    {
        if (string.IsNullOrWhiteSpace(formatName))
        {
            return false;
        }

        string trimmed = formatName.Trim();
        return trimmed.Equals("DSF", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("DFF", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("DSD", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAlacCodecDescription(string description)
    {
        return description.Contains("ALAC", StringComparison.OrdinalIgnoreCase)
            || description.Contains("Apple Lossless", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWmaLosslessCodecDescription(string description)
    {
        return description.Contains("Lossless", StringComparison.OrdinalIgnoreCase)
            && (description.Contains("WMA", StringComparison.OrdinalIgnoreCase)
                || description.Contains("Windows Media Audio", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLinearPcmCodecDescription(string description)
    {
        if (description.Contains("ADPCM", StringComparison.OrdinalIgnoreCase)
            || description.Contains("DPCM", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return description.Contains("PCM", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractNormalizedExtension(string? pathOrExtension)
    {
        if (string.IsNullOrWhiteSpace(pathOrExtension))
        {
            return string.Empty;
        }

        string trimmed = pathOrExtension.Trim();
        if (trimmed.StartsWith('.') && trimmed.IndexOfAny(['\\', '/', ':']) < 0)
        {
            return trimmed.ToLowerInvariant();
        }

        return Path.GetExtension(trimmed).ToLowerInvariant();
    }
}
