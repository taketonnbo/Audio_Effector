using System;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.Events;

/// <summary>
/// イコライザープリセットまたはバンドゲインが変更された際に発行されるアプリケーションイベント
/// </summary>
/// <param name="Preset">適用されたイコライザープリセット</param>
public record EqualizerPresetChangedEvent(EqualizerPreset Preset) : IApplicationEvent
{
    /// <summary>
    /// イベント発生日時（UTC）
    /// </summary>
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
}
