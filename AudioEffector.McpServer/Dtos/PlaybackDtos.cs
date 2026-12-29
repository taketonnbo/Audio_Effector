using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Infrastructure.Ipc;

namespace AudioEffector.McpServer.Dtos;

/// <summary>
/// <c>get_playback_state</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="PlaybackState">現在の再生状態（<c>playing</c> / <c>paused</c> / <c>stopped</c>）。</param>
/// <param name="Track">再生中または一時停止中のトラック情報（停止・未選択時は <see langword="null"/>）。</param>
/// <param name="PositionSeconds">現在再生位置（秒）。</param>
/// <param name="PositionString">フォーマット済み現在再生位置文字列（例: <c>01:23</c>）。</param>
/// <param name="DurationSeconds">総再生時間（秒）。</param>
/// <param name="DurationString">フォーマット済み総再生時間文字列（例: <c>03:45</c>）。</param>
/// <param name="Volume">現在の音量（0.0〜1.0）。</param>
/// <param name="IsShuffleEnabled">シャッフル再生の有効状態。</param>
/// <param name="IsRepeatEnabled">リピート再生の有効状態。</param>
/// <param name="UserQueueCount">予約キューの件数。</param>
/// <param name="AlbumQueueCount">アルバム残り曲キューの件数。</param>
/// <param name="IsMuted">現在のミュート状態。</param>
[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1649:File name should match first type name", Justification = "カテゴリ単位の DTO 集約ファイル規約（MCPサーバ詳細設計書 5.1 準拠）")]
public sealed record PlaybackStateResponse(
    string PlaybackState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PlayedTrackDto? Track,
    double PositionSeconds,
    string PositionString,
    double DurationSeconds,
    string DurationString,
    double Volume,
    bool IsShuffleEnabled,
    bool IsRepeatEnabled,
    int UserQueueCount,
    int AlbumQueueCount,
    bool IsMuted = false);

/// <summary>
/// <c>get_playback_queue</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="CurrentTrack">現在再生中または選択中のトラック情報（停止・未選択時は <see langword="null"/>）。</param>
/// <param name="Limit">予約キュー・アルバム残り曲キューそれぞれに適用された最大返却件数。</param>
/// <param name="UserQueueCount">予約キューの総件数。</param>
/// <param name="AlbumQueueCount">アルバム残り曲キューの総件数。</param>
/// <param name="UserQueue">ユーザーが追加した予約キューのトラック一覧（順序保持）。</param>
/// <param name="AlbumQueue">アルバム／プレイリスト残り曲キューのトラック一覧（順序保持）。</param>
public sealed record PlaybackQueueResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PlayedTrackDto? CurrentTrack,
    int Limit,
    int UserQueueCount,
    int AlbumQueueCount,
    IReadOnlyList<PlayedTrackDto> UserQueue,
    IReadOnlyList<PlayedTrackDto> AlbumQueue);

/// <summary>
/// <c>enqueue_tracks</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="Position">キューへの追加位置（<c>next</c>: 次に再生 / <c>last</c>: キュー末尾に追加）。</param>
/// <param name="AddedCount">キューへ追加されたトラック件数。</param>
/// <param name="UserQueueCount">追加後の予約キュー総件数。</param>
/// <param name="AlbumQueueCount">追加後のアルバム残り曲キュー総件数。</param>
/// <param name="AddedTracks">キューへ追加されたトラック情報一覧（順序保持）。</param>
public sealed record EnqueueTracksResponse(
    string Position,
    int AddedCount,
    int UserQueueCount,
    int AlbumQueueCount,
    IReadOnlyList<PlayedTrackDto> AddedTracks);

/// <summary>
/// 基本再生制御ツール（<c>pause_playback</c>・<c>resume_playback</c>・<c>stop_playback</c>・<c>next_track</c>・<c>previous_track</c>）の統一応答データ DTO です。
/// </summary>
/// <param name="Action">実行された操作名（<c>pause_playback</c> / <c>resume_playback</c> / <c>stop_playback</c> / <c>next_track</c> / <c>previous_track</c>）。</param>
/// <param name="PlaybackState">操作実行後の再生状態（<c>playing</c> / <c>paused</c> / <c>stopped</c>）。</param>
/// <param name="Track">操作実行後の現在トラック情報（停止時・次曲なし時は <see langword="null"/>）。</param>
public sealed record PlaybackActionResponse(
    string Action,
    string PlaybackState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PlayedTrackDto? Track);

/// <summary>
/// 音量・ミュート制御ツール（<c>set_volume</c>・<c>toggle_mute</c>）の応答データ DTO です。
/// </summary>
/// <param name="Action">実行された操作名（<c>set_volume</c> / <c>toggle_mute</c>）。</param>
/// <param name="Volume">操作実行後の音量（0.0〜1.0）。</param>
/// <param name="IsMuted">操作実行後のミュート状態。</param>
/// <param name="PreviousVolume">操作実行前の音量（0.0〜1.0）。</param>
public sealed record VolumeActionResponse(
    string Action,
    double Volume,
    bool IsMuted,
    double PreviousVolume);

/// <summary>
/// <c>seek_playback</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="PositionSeconds">シーク後の再生位置（秒）。</param>
/// <param name="PositionString">フォーマット済みシーク後再生位置文字列（例: <c>01:20</c>）。</param>
/// <param name="DurationSeconds">総再生時間（秒）。</param>
/// <param name="DurationString">フォーマット済み総再生時間文字列（例: <c>03:45</c>）。</param>
/// <param name="Percentage">シーク後の再生位置割合（0.0〜1.0）。</param>
/// <param name="PlaybackState">現在の再生状態（<c>playing</c> / <c>paused</c>）。</param>
/// <param name="Track">シーク対象のトラック情報。</param>
public sealed record SeekPlaybackResponse(
    double PositionSeconds,
    string PositionString,
    double DurationSeconds,
    string DurationString,
    double Percentage,
    string PlaybackState,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PlayedTrackDto? Track);

/// <summary>
/// <c>play_track</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="PlaybackState">現在の再生状態（例: <c>playing</c>）。</param>
/// <param name="Track">再生を開始した楽曲情報。</param>
public sealed record PlayTrackResponse(
    string PlaybackState,
    PlayedTrackDto Track);

/// <summary>
/// <c>play_album</c> および <c>play_playlist</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="SourceType">再生対象コレクションの種別（<c>album</c> または <c>playlist</c>）。</param>
/// <param name="SourceId">再生対象コレクションの一意 ID（<c>AlbumId</c> または <c>PlaylistId</c> の GUID）。</param>
/// <param name="SourceName">再生対象コレクション名（アルバム名またはプレイリスト名）。</param>
/// <param name="PlaybackState">現在の再生状態（例: <c>playing</c>）。</param>
/// <param name="TotalTracks">再生対象コレクション内の再生可能トラック総数。</param>
/// <param name="IsShuffleEnabled">適用後のシャッフル再生有効状態。</param>
/// <param name="IsRepeatEnabled">適用後のリピート再生有効状態。</param>
/// <param name="Track">再生を開始したトラック情報。</param>
public sealed record PlayCollectionResponse(
    string SourceType,
    Guid SourceId,
    string SourceName,
    string PlaybackState,
    int TotalTracks,
    bool IsShuffleEnabled,
    bool IsRepeatEnabled,
    PlayedTrackDto Track);

/// <summary>
/// <c>favorite_current_track</c> および <c>set_track_favorite</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="Track">お気に入り設定の対象となった楽曲情報。</param>
/// <param name="IsFavorite">更新後のお気に入り状態（<see langword="true"/>: お気に入り登録済み / <see langword="false"/>: 未登録）。</param>
/// <param name="Changed">この操作によってお気に入り状態が実際に変化したかどうか（すでに期待状態だった場合は <see langword="false"/>）。</param>
public sealed record FavoriteTrackResponse(
    PlayedTrackDto Track,
    bool IsFavorite,
    bool Changed);

/// <summary>
/// 再生制御応答で返却する楽曲情報 DTO です。
/// </summary>
/// <param name="Id">一意のトラック ID（GUID）。</param>
/// <param name="Title">楽曲タイトル。</param>
/// <param name="Artist">アーティスト名。</param>
/// <param name="Album">アルバム名。</param>
/// <param name="DurationSeconds">再生時間（秒）。</param>
/// <param name="DurationString">フォーマット済み再生時間文字列（例: <c>03:45</c>）。</param>
/// <param name="FilePath">音声ファイルの絶対パス。</param>
public sealed record PlayedTrackDto(
    Guid Id,
    string Title,
    string Artist,
    string Album,
    double DurationSeconds,
    string DurationString,
    string FilePath)
{
    /// <summary>
    /// IPC 応答の <see cref="AppIpcTrackInfo"/> から <see cref="PlayedTrackDto"/> を生成します。
    /// </summary>
    /// <param name="track">IPC 応答トラック情報。</param>
    /// <returns>生成された DTO。</returns>
    public static PlayedTrackDto FromIpcTrackInfo(AppIpcTrackInfo track)
    {
        ArgumentNullException.ThrowIfNull(track);

        return new PlayedTrackDto(
            Id: track.Id,
            Title: track.Title,
            Artist: track.Artist,
            Album: track.Album,
            DurationSeconds: track.DurationSeconds,
            DurationString: track.DurationString,
            FilePath: track.FilePath);
    }

    /// <summary>
    /// <see cref="Track"/> ドメインエンティティから <see cref="PlayedTrackDto"/> を生成します。
    /// </summary>
    /// <param name="track">変換元のトラックエンティティ。</param>
    /// <returns>生成された DTO。</returns>
    public static PlayedTrackDto FromEntity(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);

        return new PlayedTrackDto(
            Id: track.Id.Value,
            Title: track.Title,
            Artist: track.Artist,
            Album: track.Album,
            DurationSeconds: Math.Round(track.Duration.TotalSeconds, 3),
            DurationString: FormatDuration(track.Duration),
            FilePath: track.FilePath);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        TimeSpan normalized = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        return normalized.TotalHours >= 1
            ? normalized.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
            : normalized.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
    }
}
