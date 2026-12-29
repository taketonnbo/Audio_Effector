namespace AudioEffector.Domain.Enums;

/// <summary>
/// シャッフル再生の選曲モードを表す列挙体
/// </summary>
public enum ShuffleMode
{
    /// <summary>全曲を一巡してから再シャッフルするモード（既定値）</summary>
    FullCycle = 0,

    /// <summary>重み・連続性スコアに応じて毎曲確率抽選するモード（ラジオ風）</summary>
    Probabilistic = 1
}
