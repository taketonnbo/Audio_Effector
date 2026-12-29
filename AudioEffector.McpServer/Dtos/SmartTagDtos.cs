using System.Diagnostics.CodeAnalysis;
using AudioEffector.Domain.ReadModels;

namespace AudioEffector.McpServer.Dtos;

/// <summary>
/// <c>list_tags</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="TotalTagCount">ライブラリ全体に存在するスマートタグの総種類数（<c>limit</c> 適用前）。</param>
/// <param name="Count">今回返却されたタグ件数。</param>
/// <param name="Tags">使用件数降順のタグ集計サマリ一覧。</param>
[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1649:File name should match first type name", Justification = "カテゴリ単位の DTO 集約ファイル規約（MCPサーバ詳細設計書 5.1 準拠）")]
public sealed record ListTagsResponse(
    int TotalTagCount,
    int Count,
    IReadOnlyList<TagSummaryDto> Tags);

/// <summary>
/// MCP 応答で返却するタグクラウドの 1 件分のサマリ DTO です。
/// </summary>
/// <param name="TagName">正規化済みのタグ名。</param>
/// <param name="TrackCount">対象タグが付与されているライブラリ楽曲数。</param>
public sealed record TagSummaryDto(
    string TagName,
    int TrackCount)
{
    /// <summary>
    /// <see cref="TagSummary"/> ドメインモデルから <see cref="TagSummaryDto"/> を生成します。
    /// </summary>
    /// <param name="summary">変換元のタグ集計モデル。</param>
    /// <returns>生成された DTO。</returns>
    public static TagSummaryDto FromEntity(TagSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new TagSummaryDto(
            TagName: summary.TagName,
            TrackCount: summary.TrackCount);
    }
}

/// <summary>
/// <c>get_track_tags</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="TrackId">対象楽曲の一意トラック ID（GUID）。</param>
/// <param name="Title">楽曲タイトル。</param>
/// <param name="Artist">アーティスト名。</param>
/// <param name="FilePath">音声ファイルの絶対パス。</param>
/// <param name="TagCount">対象楽曲に付与されているスマートタグ件数。</param>
/// <param name="Tags">対象楽曲に付与されている正規化済みスマートタグ名一覧。</param>
public sealed record GetTrackTagsResponse(
    Guid TrackId,
    string Title,
    string Artist,
    string FilePath,
    int TagCount,
    IReadOnlyList<string> Tags);

/// <summary>
/// スマートタグ一括更新ツール（<c>add_tags_to_tracks</c> / <c>remove_tags_from_tracks</c>）の共通応答データ DTO です。
/// </summary>
/// <param name="Operation">実行された操作種別（<c>add_tags</c> / <c>remove_tags</c>）。</param>
/// <param name="TargetTrackCount">更新対象となった一意の楽曲数。</param>
/// <param name="NormalizedTags">正規化後のタグ名一覧。</param>
/// <param name="ChangedCount">今回実際に追加または削除された「楽曲×タグ」の件数。</param>
/// <param name="SkippedCount">既存重複または未付与のためスキップされた「楽曲×タグ」の件数。</param>
public sealed record UpdateTrackTagsResponse(
    string Operation,
    int TargetTrackCount,
    IReadOnlyList<string> NormalizedTags,
    int ChangedCount,
    int SkippedCount);

/// <summary>
/// <c>generate_smart_mix</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="MatchMode">適用された一致モード（<c>all</c> / <c>any</c>）。</param>
/// <param name="IncludeTags">適用された必須／対象タグ名一覧（正規化済み）。</param>
/// <param name="ExcludeTags">適用された除外タグ名一覧（正規化済み）。</param>
/// <param name="TotalMatchedCount"><c>maxTracks</c> 上限適用前の条件一致総件数。</param>
/// <param name="Count">今回生成・返却された楽曲件数。</param>
/// <param name="SuggestedPlaylistName">選択タグ条件から自動提案されたプレイリスト名。</param>
/// <param name="SavedAsPlaylist">生成結果をプレイリストとして永続化したかどうか。</param>
/// <param name="SavedPlaylistId">保存されたプレイリスト ID（GUID、未保存時は省略）。</param>
/// <param name="SavedPlaylistName">保存されたプレイリスト名（未保存時は省略）。</param>
/// <param name="Tracks">生成されたスマートミックスの楽曲一覧。</param>
public sealed record GenerateSmartMixResponse(
    string MatchMode,
    IReadOnlyList<string> IncludeTags,
    IReadOnlyList<string> ExcludeTags,
    int TotalMatchedCount,
    int Count,
    string SuggestedPlaylistName,
    bool SavedAsPlaylist,
    Guid? SavedPlaylistId,
    string? SavedPlaylistName,
    IReadOnlyList<TrackSummaryDto> Tracks);
