namespace AudioEffector.Domain.Enums;

/// <summary>
/// オーディオ出力バックエンドの動作モード
/// </summary>
public enum AudioOutputMode
{
    /// <summary>WASAPI 共有モード（標準・推奨。他アプリと共存可能）</summary>
    WasapiShared = 0,

    /// <summary>WASAPI 排他モード（ビットパーフェクト出力対応。再生中は他アプリの音声を停止）</summary>
    WasapiExclusive = 1,

    /// <summary>WaveOut 互換モード（レガシーデバイス向け）</summary>
    WaveOut = 2
}
