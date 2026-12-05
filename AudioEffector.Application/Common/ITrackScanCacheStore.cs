using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.Common;

/// <summary>
/// ライブラリ差分スキャン用のファイル更新日時キャッシュメタデータを管理するストア契約。
/// ドメインエンティティ（<see cref="AudioEffector.Domain.Entities.Track"/>）からキャッシュ差分検知用のインフラ関心事を分離します。
/// </summary>
public interface ITrackScanCacheStore
{
    /// <summary>
    /// 永続化されている全トラックのファイル最終更新日時（UTC）マップを取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>トラックIDをキーとする最終更新日時（UTC）の読み取り専用マップ</returns>
    Task<IReadOnlyDictionary<TrackId, DateTime>> GetFileLastWriteTimesUtcAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたトラックIDのファイル最終更新日時（UTC）をキャッシュメタデータとして保存します
    /// </summary>
    /// <param name="lastWriteTimesUtc">トラックIDごとの最終更新日時（UTC）マップ</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task SaveFileLastWriteTimesUtcAsync(
        IReadOnlyDictionary<TrackId, DateTime> lastWriteTimesUtc,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 利用可能トラック一覧とスキャンキャッシュ用ファイル最終更新日時を単一の原子的操作で同期できるストア拡張契約。
/// 既存トラック更新時の二重書き込みおよび「旧トラック＋新更新日時」のキャッシュ陳腐化を構造的に防止します。
/// </summary>
public interface IAtomicTrackSyncStore : ITrackScanCacheStore
{
    /// <summary>
    /// 利用可能トラック一覧とファイル最終更新日時（UTC）マップを単一の原子的操作で同期します
    /// </summary>
    /// <param name="availableTracks">現在利用可能な確定済みトラックコレクション</param>
    /// <param name="lastWriteTimesUtc">トラックIDごとの最終更新日時（UTC）マップ</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task SyncAvailabilityWithLastWriteTimesUtcAsync(
        IEnumerable<Track> availableTracks,
        IReadOnlyDictionary<TrackId, DateTime> lastWriteTimesUtc,
        CancellationToken cancellationToken = default);
}
