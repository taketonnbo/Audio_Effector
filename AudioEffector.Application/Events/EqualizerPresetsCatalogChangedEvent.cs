using System;

namespace AudioEffector.Application.Events;

/// <summary>
/// イコライザーのカスタムプリセットカタログに対する変更種別
/// </summary>
public enum EqualizerPresetCatalogChangeKind
{
    /// <summary>カスタムプリセットの新規保存または上書き編集</summary>
    Saved,

    /// <summary>カスタムプリセットの名称変更</summary>
    Renamed,

    /// <summary>カスタムプリセットの削除</summary>
    Deleted,

    /// <summary>外部更新（MCP IPC 通知等）によるプリセット一覧の再同期</summary>
    Synced
}

/// <summary>
/// カスタムイコライザープリセットの保存・編集・名称変更・削除・外部同期により
/// プリセットカタログが更新された際に発行されるアプリケーションイベント
/// </summary>
/// <param name="ChangeKind">カタログ変更の種別</param>
/// <param name="PresetName">変更対象または変更後のプリセット名（外部同期など単一対象を特定しない場合は <see langword="null"/>）</param>
/// <param name="PreviousPresetName">名称変更前のプリセット名（名称変更時のみ設定）</param>
public record EqualizerPresetsCatalogChangedEvent(
    EqualizerPresetCatalogChangeKind ChangeKind,
    string? PresetName = null,
    string? PreviousPresetName = null) : IApplicationEvent
{
    /// <summary>
    /// イベント発生日時（UTC）
    /// </summary>
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
}
