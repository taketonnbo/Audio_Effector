namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// スペクトラムアナライザ中央ペインの表示モード
/// </summary>
public enum SpectrumDisplayMode
{
    /// <summary>
    /// 64バンドバー＋ピークホールド表示（既定）
    /// </summary>
    Bars = 0,

    /// <summary>
    /// Mid / Side 成分の 2 色重ね合わせ表示
    /// </summary>
    MidSide = 1,

    /// <summary>
    /// 時間×周波数×強度のウォーターフォール（スペクトログラム）表示
    /// </summary>
    Spectrogram = 2
}
