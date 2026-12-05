using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Repositories;

/// <summary>
/// 楽曲別の累計リスニング統計および日時毎の再生履歴を管理する集約指向リポジトリインターフェース
/// </summary>
public interface IListeningStatsRepository
{
    /// <summary>
    /// 指定された楽曲IDの累計リスニング統計を取得します
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>該当楽曲の統計（未記録の場合は null）</returns>
    Task<TrackListeningStat?> GetTrackStatAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 全楽曲の累計リスニング統計一覧を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>楽曲別累計統計の読み取り専用一覧</returns>
    Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 日時毎の再生履歴イベント一覧を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>再生履歴イベントの読み取り専用一覧</returns>
    Task<IReadOnlyList<TrackPlayEvent>> GetPlayEventsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 楽曲別統計と再生イベントの一貫したスナップショットを取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>リスニング統計集約のスナップショット</returns>
    Task<ListeningStatsData> GetSnapshotAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された楽曲の再生完了を記録し、累計統計と再生イベント履歴を原子的に更新します
    /// </summary>
    /// <param name="trackId">再生完了した楽曲ID</param>
    /// <param name="playedAt">再生完了日時</param>
    /// <param name="playedDuration">今回の再生時間</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新後の楽曲別累計統計</returns>
    Task<TrackListeningStat> RecordPlaybackAsync(
        TrackId trackId,
        DateTime playedAt,
        TimeSpan playedDuration,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 永続化されているすべての楽曲別統計および日時毎の再生履歴を初期化します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task ClearAllAsync(CancellationToken cancellationToken = default);
}
