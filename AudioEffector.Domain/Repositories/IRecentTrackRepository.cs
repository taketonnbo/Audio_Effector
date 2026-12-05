using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Repositories;

/// <summary>
/// 最近再生した曲の履歴を管理する集約指向リポジトリインターフェース
/// </summary>
public interface IRecentTrackRepository
{
    /// <summary>
    /// 最近再生した曲の履歴一覧（新しい順）を取得します
    /// </summary>
    /// <param name="maxCount">取得する最大件数（null の場合は全件）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>再生履歴エントリ一覧（新しい順）</returns>
    Task<IReadOnlyList<RecentTrackEntry>> GetRecentAsync(
        int? maxCount = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された楽曲の再生履歴を記録し、更新後の履歴一覧（新しい順）を返します
    /// </summary>
    /// <param name="trackId">再生された楽曲ID</param>
    /// <param name="playedAt">再生日時</param>
    /// <param name="maxCount">返却・保持する最大件数（null の場合は制限なし）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新後の再生履歴エントリ一覧（新しい順）</returns>
    Task<IReadOnlyList<RecentTrackEntry>> RecordPlayedAsync(
        TrackId trackId,
        DateTime playedAt,
        int? maxCount = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された楽曲を最近再生した曲の履歴から削除し、更新後の履歴一覧を返します
    /// </summary>
    /// <param name="trackId">削除対象の楽曲ID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新後の再生履歴エントリ一覧（新しい順）</returns>
    Task<IReadOnlyList<RecentTrackEntry>> RemoveAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 最近再生した曲の履歴をすべて消去します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task ClearAsync(CancellationToken cancellationToken = default);
}
