using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Repositories;

/// <summary>
/// お気に入り楽曲エントリコレクションの永続化を担当するリポジトリインターフェース
/// </summary>
public interface IFavoriteRepository
{
    /// <summary>
    /// お気に入りに登録されているすべての楽曲エントリを非同期で取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>お気に入り楽曲エントリの読み取り専用リスト</returns>
    Task<IReadOnlyList<FavoriteTrackEntry>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたトラックIDをお気に入りに追加します（既に登録済みの場合は重複登録しません）
    /// </summary>
    /// <param name="trackId">追加対象のトラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task AddAsync(TrackId trackId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたトラックIDに一致するお気に入りエントリを削除します
    /// </summary>
    /// <param name="trackId">削除対象のトラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task RemoveAsync(TrackId trackId, CancellationToken cancellationToken = default);

    /// <summary>
    /// お気に入りエントリ一覧全体を上書き保存します
    /// </summary>
    /// <param name="entries">保存するお気に入りエントリ一覧</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    Task SaveAllAsync(IReadOnlyList<FavoriteTrackEntry> entries, CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたトラックIDがお気に入りに登録されているかを確認します
    /// </summary>
    /// <param name="trackId">確認対象のトラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>登録されている場合はtrue、それ以外はfalse</returns>
    Task<bool> ContainsAsync(TrackId trackId, CancellationToken cancellationToken = default);
}
