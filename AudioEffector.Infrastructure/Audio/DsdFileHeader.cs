using System;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// DSD ファイル（.dsf / .dff）から解析されたヘッダ・ストリーム構造情報
/// </summary>
public sealed record DsdFileHeader(
    DsdContainerType ContainerType,
    int Channels,
    int SampleRate,
    long SampleCountPerChannel,
    bool IsLsbFirst,
    int BlockSizePerChannel,
    long AudioDataOffset,
    long AudioDataSize,
    bool IsDstCompressed,
    long Id3Offset,
    long Id3Size)
{
    /// <summary>
    /// フォーマット表示名（"DSF" または "DFF"）
    /// </summary>
    public string FormatName => ContainerType == DsdContainerType.Dsf ? "DSF" : "DFF";

    /// <summary>
    /// 推定再生時間
    /// </summary>
    public TimeSpan Duration => SampleRate > 0 && SampleCountPerChannel > 0
        ? TimeSpan.FromSeconds((double)SampleCountPerChannel / SampleRate)
        : TimeSpan.Zero;

    /// <summary>
    /// ビットレート（kbps）
    /// </summary>
    public int BitrateKbps => SampleRate > 0 && Channels > 0
        ? (int)Math.Clamp((long)SampleRate * Channels / 1000L, 0L, int.MaxValue)
        : 0;
}

/// <summary>
/// DSD コンテナ形式の種別
/// </summary>
public enum DsdContainerType
{
    /// <summary>DSD Stream File (.dsf)</summary>
    Dsf,

    /// <summary>DSDIFF (.dff)</summary>
    Dsdiff
}
