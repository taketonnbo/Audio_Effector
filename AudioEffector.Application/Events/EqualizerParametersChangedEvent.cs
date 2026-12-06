using System;

namespace AudioEffector.Application.Events;

/// <summary>
/// イコライザーの有効／バイパス、プリアンプゲイン、またはソフトリミッター状態が変更された際に発行されるアプリケーションイベント
/// </summary>
/// <param name="IsEnabled">イコライザーが有効かどうか（<see langword="false"/> の場合はバイパス）</param>
/// <param name="PreampDb">現在のプリアンプゲイン（dB）</param>
/// <param name="IsLimiterEnabled">ソフトリミッターが有効かどうか</param>
public record EqualizerParametersChangedEvent(bool IsEnabled, float PreampDb, bool IsLimiterEnabled) : IApplicationEvent
{
    /// <summary>
    /// イベント発生日時（UTC）
    /// </summary>
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
}
