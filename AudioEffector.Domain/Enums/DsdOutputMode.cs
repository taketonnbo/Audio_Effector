namespace AudioEffector.Domain.Enums;

/// <summary>
/// DSD 音源（.dsf / .dff）の出力方式
/// </summary>
public enum DsdOutputMode
{
    /// <summary>リアルタイム PCM 変換出力（標準。10バンド EQ・スペクトラム・音量調整が利用可能）</summary>
    PcmConversion = 0,

    /// <summary>DoP (DSD over PCM v1.1) ネイティブ出力（WASAPI 排他モード時のみ有効。EQ・ソフト音量を自動バイパス）</summary>
    DoP = 1
}
