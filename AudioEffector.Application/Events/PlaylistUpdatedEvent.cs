using System;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.Events;

/// <summary>
/// プレイリストの内容（楽曲追加・削除・並び替え等）が変更された際に発行されるアプリケーションイベント
/// </summary>
/// <param name="Playlist">更新されたプレイリストエンティティ</param>
public record PlaylistUpdatedEvent(UserPlaylist Playlist) : IApplicationEvent
{
    /// <summary>
    /// イベント発生日時（UTC）
    /// </summary>
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
}
