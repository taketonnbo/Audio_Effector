using System;

namespace AudioEffector.Application.Events;

/// <summary>
/// 音量またはミュート状態が変更された際に発行されるアプリケーションイベント
/// </summary>
/// <param name="Volume">変更後の音量値（0.0〜1.0）</param>
/// <param name="IsMuted">ミュート状態</param>
public record VolumeChangedEvent(float Volume, bool IsMuted) : IApplicationEvent
{
    /// <summary>
    /// イベント発生日時（UTC）
    /// </summary>
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
}
