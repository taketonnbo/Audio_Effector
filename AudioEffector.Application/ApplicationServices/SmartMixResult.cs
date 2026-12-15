using System.Collections.Generic;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 拡張条件付きスマートミックス生成の結果モデルです。
/// </summary>
/// <param name="Tracks">シャッフル・除外・上限切り詰め適用後の楽曲一覧。</param>
/// <param name="TotalMatchedCount">除外タグ適用後・最大曲数切り詰め前の一致楽曲総数。</param>
/// <param name="NormalizedIncludeTags">正規化・重複除去済みの対象タグ名一覧。</param>
/// <param name="NormalizedExcludeTags">正規化・重複除去済みの除外タグ名一覧。</param>
/// <param name="SuggestedPlaylistName">タグ条件から自動生成された提案プレイリスト名。</param>
/// <param name="SavedPlaylist">新規保存されたユーザープレイリスト（未保存または一致 0 件時は <see langword="null"/>）。</param>
public sealed record SmartMixResult(
    IReadOnlyList<Track> Tracks,
    int TotalMatchedCount,
    IReadOnlyList<string> NormalizedIncludeTags,
    IReadOnlyList<string> NormalizedExcludeTags,
    string SuggestedPlaylistName,
    UserPlaylist? SavedPlaylist = null)
{
    /// <summary>
    /// 生成結果がユーザープレイリストとして永続化されたかどうかを示します。
    /// </summary>
    public bool SavedAsPlaylist => SavedPlaylist is not null;
}
