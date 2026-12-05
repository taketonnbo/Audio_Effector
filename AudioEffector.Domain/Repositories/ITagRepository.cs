using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Repositories;

/// <summary>
/// 楽曲単位のカスタムタグ集約の永続化および参照を担う集約指向リポジトリインターフェース
/// </summary>
public interface ITagRepository
{
    /// <summary>
    /// 指定された楽曲IDに付与されているタグ名一覧を取得します
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>付与済みタグ名一覧（未登録時は空一覧）</returns>
    Task<IReadOnlyList<string>> GetTagsByTrackIdAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 全楽曲に対するカスタムタグ割り当ての読み取り専用スナップショットを取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>楽曲IDごとのタグ名一覧辞書</returns>
    Task<IReadOnlyDictionary<TrackId, IReadOnlyList<string>>> GetAllTagAssignmentsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された楽曲へカスタムタグを 1 件追加して永続化します
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="tag">追加するタグ文字列</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>新規に追加された場合は true、無効または既に付与済みの場合は false</returns>
    Task<bool> AddTagAsync(
        TrackId trackId,
        string tag,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された複数楽曲へカスタムタグを一括追加して永続化します
    /// </summary>
    /// <param name="trackIds">対象楽曲のトラックID一覧</param>
    /// <param name="tag">追加するタグ文字列</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>新規にタグが追加された楽曲数</returns>
    Task<int> AddTagToTracksAsync(
        IEnumerable<TrackId> trackIds,
        string tag,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された楽曲からカスタムタグを 1 件削除して永続化します
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="tag">削除するタグ文字列</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>削除された場合は true、該当タグが存在しない場合は false</returns>
    Task<bool> RemoveTagAsync(
        TrackId trackId,
        string tag,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された複数楽曲からカスタムタグを一括削除して永続化します
    /// </summary>
    /// <param name="trackIds">対象楽曲のトラックID一覧</param>
    /// <param name="tag">削除するタグ文字列</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>タグが削除された楽曲数</returns>
    Task<int> RemoveTagFromTracksAsync(
        IEnumerable<TrackId> trackIds,
        string tag,
        CancellationToken cancellationToken = default);
}
