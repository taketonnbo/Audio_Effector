using System.Threading;
using System.Threading.Tasks;

namespace AudioEffector.Application.Common;

/// <summary>
/// 元に戻す（Undo）およびやり直す（Redo）ことができる可逆操作の抽象契約
/// </summary>
public interface IUndoableOperation
{
    /// <summary>
    /// メニューやトースト通知に表示する操作名
    /// </summary>
    string Description { get; }

    /// <summary>
    /// 連続操作の合算判定に使用するキー（合算しない離散操作は <see langword="null"/>）
    /// </summary>
    string? MergeKey => null;

    /// <summary>
    /// 直後の同一 <see cref="MergeKey"/> 操作を現在のエントリへ合算できるか判定し、可能な場合は状態を更新します
    /// </summary>
    /// <param name="next">後続の新規操作</param>
    /// <returns>合算を適用した場合は <see langword="true"/></returns>
    bool TryMerge(IUndoableOperation next) => false;

    /// <summary>
    /// 操作を取り消して直前の状態へ戻します
    /// </summary>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>非同期タスク</returns>
    Task UndoAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 取り消した操作を再適用します
    /// </summary>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>非同期タスク</returns>
    Task RedoAsync(CancellationToken cancellationToken = default);
}
