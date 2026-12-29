using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using AudioEffector.Domain.Enums;

namespace AudioEffector.McpServer.Dtos;

/// <summary>
/// <c>audioeffector://playback/now-playing</c> リソースの応答データ DTO です。
/// </summary>
/// <param name="AppRunning">Audio Effector（WPF 本体）が起動中かどうか。</param>
/// <param name="PlaybackState">現在の再生状態（<c>playing</c> / <c>paused</c> / <c>stopped</c>）。</param>
/// <param name="Track">現在再生中または一時停止中のトラック情報（未起動・停止・未選択時は <see langword="null"/>）。</param>
/// <param name="PositionSeconds">現在再生位置（秒、WPF 未起動時は省略）。</param>
/// <param name="PositionString">フォーマット済み現在再生位置文字列（WPF 未起動時は省略）。</param>
/// <param name="DurationSeconds">総再生時間（秒、WPF 未起動時は省略）。</param>
/// <param name="DurationString">フォーマット済み総再生時間文字列（WPF 未起動時は省略）。</param>
/// <param name="Volume">現在の音量（0.0〜1.0、WPF 未起動時は省略）。</param>
/// <param name="IsMuted">現在のミュート状態（WPF 未起動時は省略）。</param>
/// <param name="IsShuffleEnabled">シャッフル再生の有効状態（WPF 未起動時は省略）。</param>
/// <param name="IsRepeatEnabled">リピート再生の有効状態（WPF 未起動時は省略）。</param>
/// <param name="UserQueueCount">予約キューの件数（WPF 未起動時は省略）。</param>
/// <param name="AlbumQueueCount">アルバム残り曲キューの件数（WPF 未起動時は省略）。</param>
[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1649:File name should match first type name", Justification = "カテゴリ単位の DTO 集約ファイル規約（MCPサーバ詳細設計書 5.1 準拠）")]
public sealed record NowPlayingResourceDto(
    bool AppRunning,
    string PlaybackState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PlayedTrackDto? Track,
    double? PositionSeconds = null,
    string? PositionString = null,
    double? DurationSeconds = null,
    string? DurationString = null,
    double? Volume = null,
    bool? IsMuted = null,
    bool? IsShuffleEnabled = null,
    bool? IsRepeatEnabled = null,
    int? UserQueueCount = null,
    int? AlbumQueueCount = null)
{
    /// <summary>
    /// Audio Effector（WPF 本体）未起動時の安全なスナップショットを生成します。
    /// </summary>
    /// <returns><c>appRunning: false</c>・<c>playbackState: "stopped"</c>・<c>track: null</c> のスナップショット。</returns>
    public static NowPlayingResourceDto AppNotRunning() =>
        new(
            AppRunning: false,
            PlaybackState: "stopped",
            Track: null);

    /// <summary>
    /// 起動中 WPF 本体の再生状態応答から <see cref="NowPlayingResourceDto"/> を生成します。
    /// </summary>
    /// <param name="state">再生状態応答 DTO。</param>
    /// <returns>生成されたスナップショット DTO。</returns>
    public static NowPlayingResourceDto FromPlaybackState(PlaybackStateResponse state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return new NowPlayingResourceDto(
            AppRunning: true,
            PlaybackState: state.PlaybackState,
            Track: state.Track,
            PositionSeconds: state.PositionSeconds,
            PositionString: state.PositionString,
            DurationSeconds: state.DurationSeconds,
            DurationString: state.DurationString,
            Volume: state.Volume,
            IsMuted: state.IsMuted,
            IsShuffleEnabled: state.IsShuffleEnabled,
            IsRepeatEnabled: state.IsRepeatEnabled,
            UserQueueCount: state.UserQueueCount,
            AlbumQueueCount: state.AlbumQueueCount);
    }
}

/// <summary>
/// <c>audioeffector://library/summary</c> リソースの応答データ DTO です。
/// </summary>
/// <param name="TotalTrackCount">ライブラリに登録されている総曲数。</param>
/// <param name="TotalAlbumCount">ライブラリ内の総アルバム数。</param>
/// <param name="TotalArtistCount">ライブラリ内のユニークアーティスト数。</param>
/// <param name="FavoriteTrackCount">お気に入り登録済みの曲数。</param>
/// <param name="TotalDurationSeconds">ライブラリ全曲の総再生時間（秒）。</param>
/// <param name="TotalDurationString">フォーマット済み総再生時間文字列。</param>
/// <param name="HiResTrackCount">ハイレゾ音源の曲数。</param>
/// <param name="LosslessTrackCount">標準ロスレス音源（ハイレゾ除く）の曲数。</param>
/// <param name="TotalPlayCount">全期間の累計再生回数。</param>
/// <param name="TotalListeningSeconds">全期間の累計再生時間（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列。</param>
/// <param name="TopGenres">主要ジャンル一覧（曲数降順、最大 10 件）。</param>
public sealed record LibrarySummaryResourceDto(
    int TotalTrackCount,
    int TotalAlbumCount,
    int TotalArtistCount,
    int FavoriteTrackCount,
    double TotalDurationSeconds,
    string TotalDurationString,
    int HiResTrackCount,
    int LosslessTrackCount,
    int TotalPlayCount,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    IReadOnlyList<GenreDistributionItemDto> TopGenres);

/// <summary>
/// <c>audioeffector://tags/cloud</c> リソースの応答データ DTO です。
/// </summary>
/// <param name="TotalTagCount">ライブラリ全体に存在するスマートタグの総種類数。</param>
/// <param name="Tags">使用件数降順のスマートタグ集計一覧。</param>
public sealed record TagCloudResourceDto(
    int TotalTagCount,
    IReadOnlyList<TagSummaryDto> Tags);

/// <summary>
/// <c>audioeffector://playlists/list</c> リソースの応答データ DTO です。
/// </summary>
/// <param name="TotalCount">登録されているユーザー作成プレイリストの総件数。</param>
/// <param name="Playlists">ユーザー作成プレイリストのサマリ一覧。</param>
public sealed record PlaylistListResourceDto(
    int TotalCount,
    IReadOnlyList<PlaylistSummaryDto> Playlists);
