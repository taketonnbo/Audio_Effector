using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 拡張条件（除外タグ・最大曲数上限・新規プレイリスト保存）付きスマートミックス生成リクエストモデルです。
/// </summary>
/// <param name="LibraryTracks">抽出対象のライブラリ楽曲一覧。</param>
/// <param name="IncludeTags">抽出対象とするスマートタグ名の一覧。</param>
/// <param name="MatchMode">複数 <paramref name="IncludeTags"/> の一致判定モード（既定値: <see cref="TagMatchMode.And"/>）。</param>
/// <param name="ExcludeTags">結果から除外するスマートタグ名の一覧（いずれか 1 つでも付与されている楽曲を除外、省略可）。</param>
/// <param name="MaxTracks">返却・保存する最大楽曲数（1〜200、既定値: <see cref="SmartTagsApplicationService.DEFAULT_MAX_TRACKS"/>）。</param>
/// <param name="SaveAsPlaylist"><see langword="true"/> の場合、抽出結果（1 件以上）を新規ユーザープレイリストとして永続化します（既定値: <see langword="false"/>）。</param>
/// <param name="PlaylistName"><paramref name="SaveAsPlaylist"/> が <see langword="true"/> のときの保存プレイリスト名（省略時は <see cref="SmartTagsMixHelper.BuildSmartMixPlaylistName"/> で自動生成、1〜100 文字）。</param>
public sealed record SmartMixRequest(
    IEnumerable<Track>? LibraryTracks,
    IEnumerable<string>? IncludeTags,
    TagMatchMode MatchMode = TagMatchMode.And,
    IEnumerable<string>? ExcludeTags = null,
    int MaxTracks = SmartTagsApplicationService.DEFAULT_MAX_TRACKS,
    bool SaveAsPlaylist = false,
    string? PlaylistName = null);
