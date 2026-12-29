using System.Diagnostics.CodeAnalysis;
using AudioEffector.Domain.Enums;

namespace AudioEffector.Infrastructure.Ipc;

/// <summary>
/// Named Pipe IPC 応答で使用するエラーコード定数を定義します。
/// </summary>
[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1649:File name should match first type name", Justification = "Named Pipe IPC のプロトコルメッセージ型を集約するファイルのため")]
public static class AppIpcErrorCodes
{
    /// <summary>
    /// 入力パラメータの不正または必須項目未指定。
    /// </summary>
    public const string INVALID_PARAMETER = "INVALID_PARAMETER";

    /// <summary>
    /// 指定されたトラック ID に一致するトラックが存在しない。
    /// </summary>
    public const string NOT_FOUND = "NOT_FOUND";

    /// <summary>
    /// 指定された音声ファイルがディスク上に存在しない。
    /// </summary>
    public const string FILE_NOT_FOUND = "FILE_NOT_FOUND";

    /// <summary>
    /// 未対応の IPC コマンド。
    /// </summary>
    public const string UNSUPPORTED_COMMAND = "UNSUPPORTED_COMMAND";

    /// <summary>
    /// リクエスト JSON の構文不正。
    /// </summary>
    public const string INVALID_JSON = "INVALID_JSON";

    /// <summary>
    /// IPC サーバ側の予期しない内部エラー。
    /// </summary>
    public const string INTERNAL_ERROR = "INTERNAL_ERROR";
}

/// <summary>
/// Named Pipe IPC のエラー応答でクライアントへ安全な案内を伝えるための構造化理由コード定数を定義します。
/// </summary>
public static class AppIpcErrorReasons
{
    /// <summary>
    /// 同名アルバムが複数存在し一意に特定できない。
    /// </summary>
    public const string AMBIGUOUS_ALBUM = "AMBIGUOUS_ALBUM";

    /// <summary>
    /// 同名プレイリストが複数存在し一意に特定できない。
    /// </summary>
    public const string AMBIGUOUS_PLAYLIST = "AMBIGUOUS_PLAYLIST";

    /// <summary>
    /// 現在再生中または一時停止中のトラックが存在しないため操作を実行できない。
    /// </summary>
    public const string NO_ACTIVE_TRACK = "NO_ACTIVE_TRACK";
}

/// <summary>
/// MCP サーバから Audio Effector（WPF 本体）へ送信する Named Pipe IPC リクエストを表します。
/// </summary>
/// <param name="Command">実行するコマンド名（例: <c>ping</c>, <c>get_playback_state</c>, <c>get_playback_queue</c>, <c>enqueue_tracks</c>, <c>pause_playback</c>, <c>resume_playback</c>, <c>stop_playback</c>, <c>next_track</c>, <c>previous_track</c>, <c>play_track</c>, <c>play_album</c>, <c>play_playlist</c>）。</param>
/// <param name="TrackId">再生対象トラックの GUID 文字列（任意）。</param>
/// <param name="FilePath">再生対象音声ファイルの絶対パス（任意）。</param>
/// <param name="DeadlineUtc">クライアント側が設定した要求の有効期限（UTC、任意）。期限超過時は処理を実行しない。</param>
/// <param name="AlbumId">再生対象アルバムの GUID 文字列（任意）。</param>
/// <param name="AlbumName">再生対象アルバム名（任意）。</param>
/// <param name="Artist">同名アルバム絞り込み用アーティスト名（任意）。</param>
/// <param name="PlaylistId">再生対象プレイリストの GUID 文字列（任意）。</param>
/// <param name="PlaylistName">再生対象プレイリスト名（任意）。</param>
/// <param name="StartTrackId">コレクション再生時の開始トラック GUID 文字列（任意）。</param>
/// <param name="StartTrackIndex">コレクション再生時の開始トラック 0 始まりインデックス（任意）。</param>
/// <param name="Shuffle">シャッフル再生の有効／無効（任意、省略時は現在設定を維持）。</param>
/// <param name="Repeat">リピート再生の有効／無効（任意、省略時は現在設定を維持）。</param>
/// <param name="TrackFilePaths">カスタムデータディレクトリ使用時に MCP 側で解決済みの再生対象音声ファイルパス一覧（順序保持、任意）。</param>
/// <param name="SourceId">解決済みコレクションのソース ID（任意）。</param>
/// <param name="SourceName">解決済みコレクションのソース名（キュー見出し同期用、任意）。</param>
/// <param name="Limit">再生キュー取得等の最大返却件数（任意）。</param>
/// <param name="TrackIds">キュー追加対象トラックの GUID 文字列一覧（任意）。</param>
/// <param name="FilePaths">キュー追加対象音声ファイルの絶対パス一覧（任意）。</param>
/// <param name="PlayNext">キュー追加位置（<see langword="true"/>: 次に再生 / <see langword="false"/>: キュー末尾に追加、任意）。</param>
/// <param name="PresetName">適用対象のイコライザープリセット名（任意）。</param>
/// <param name="BandGains">10 バンドイコライザーのゲイン値一覧（dB、-12.0〜+12.0、任意）。</param>
/// <param name="BandIndex">単一バンド調整時のバンドインデックス（0〜9、任意）。</param>
/// <param name="BandGainDb">単一バンド調整時のゲイン値（dB、-12.0〜+12.0、任意）。</param>
/// <param name="IsEqualizerEnabled">イコライザー有効状態（<see langword="false"/> でバイパス、任意）。</param>
/// <param name="PreampDb">プリアンプゲイン（dB、-12.0〜+12.0、任意）。</param>
/// <param name="IsLimiterEnabled">ソフトリミッター有効状態（任意）。</param>
/// <param name="Volume">設定する音量値（0.0〜1.0、絶対指定、任意）。</param>
/// <param name="VolumeDelta">現在音量からの相対増減値（-1.0〜+1.0、任意）。</param>
/// <param name="Muted">設定するミュート状態（省略時はトグル、任意）。</param>
/// <param name="PositionSeconds">シーク先の再生位置（秒、0 以上、任意）。</param>
/// <param name="Percentage">シーク先の再生位置割合（0.0〜1.0、任意）。</param>
/// <param name="OffsetSeconds">現在再生位置からの相対シーク秒数（正負可、任意）。</param>
/// <param name="IsFavorite">お気に入り設定状態（<see langword="true"/>: 登録 / <see langword="false"/>: 解除、任意）。</param>
/// <param name="TargetCurrentTrack"><see langword="true"/> の場合、現在再生中または一時停止中のトラックを対象とする（任意）。</param>
public sealed record AppIpcRequest(
    string Command,
    string? TrackId = null,
    string? FilePath = null,
    DateTimeOffset? DeadlineUtc = null,
    string? AlbumId = null,
    string? AlbumName = null,
    string? Artist = null,
    string? PlaylistId = null,
    string? PlaylistName = null,
    string? StartTrackId = null,
    int? StartTrackIndex = null,
    bool? Shuffle = null,
    bool? Repeat = null,
    IReadOnlyList<string>? TrackFilePaths = null,
    Guid? SourceId = null,
    string? SourceName = null,
    int? Limit = null,
    IReadOnlyList<string>? TrackIds = null,
    IReadOnlyList<string>? FilePaths = null,
    bool? PlayNext = null,
    string? PresetName = null,
    IReadOnlyList<float>? BandGains = null,
    int? BandIndex = null,
    float? BandGainDb = null,
    bool? IsEqualizerEnabled = null,
    float? PreampDb = null,
    bool? IsLimiterEnabled = null,
    float? Volume = null,
    float? VolumeDelta = null,
    bool? Muted = null,
    double? PositionSeconds = null,
    double? Percentage = null,
    double? OffsetSeconds = null,
    bool? IsFavorite = null,
    bool? TargetCurrentTrack = null);

/// <summary>
/// Named Pipe IPC 応答で返却するイコライザーの 1 バンド情報です。
/// </summary>
/// <param name="Index">バンドインデックス（0〜9）。</param>
/// <param name="FrequencyHz">中心周波数（Hz）。</param>
/// <param name="GainDb">ゲイン値（dB）。</param>
public sealed record AppIpcEqualizerBandInfo(
    int Index,
    float FrequencyHz,
    float GainDb);

/// <summary>
/// Named Pipe IPC 応答で返却する再生中トラック情報です。
/// </summary>
/// <param name="Id">トラック ID（GUID）。</param>
/// <param name="Title">楽曲タイトル。</param>
/// <param name="Artist">アーティスト名。</param>
/// <param name="Album">アルバム名。</param>
/// <param name="DurationSeconds">再生時間（秒）。</param>
/// <param name="DurationString">フォーマット済み再生時間文字列（例: <c>03:45</c>）。</param>
/// <param name="FilePath">音声ファイルの絶対パス。</param>
public sealed record AppIpcTrackInfo(
    Guid Id,
    string Title,
    string Artist,
    string Album,
    double DurationSeconds,
    string DurationString,
    string FilePath);

/// <summary>
/// Audio Effector（WPF 本体）から MCP サーバへ返却する Named Pipe IPC 応答を表します。
/// </summary>
/// <param name="Ok">コマンド実行が成功したかどうか。</param>
/// <param name="PlaybackState">現在の再生状態（<c>playing</c> / <c>paused</c> / <c>stopped</c>）。</param>
/// <param name="Track">再生中・一時停止中または再生開始したトラック情報（停止・未選択時は <see langword="null"/>）。</param>
/// <param name="ErrorCode">失敗時の標準エラーコード（<see cref="AppIpcErrorCodes"/>）。</param>
/// <param name="Error">失敗時のエラー説明。</param>
/// <param name="SourceType">コレクション再生時のソース種別（<c>album</c> / <c>playlist</c>）。</param>
/// <param name="SourceId">コレクション再生時のソース ID（アルバム ID またはプレイリスト ID）。</param>
/// <param name="SourceName">コレクション再生時のソース名（アルバム名またはプレイリスト名）。</param>
/// <param name="TotalTracks">コレクション再生時の総トラック数（再生可能ファイル数）。</param>
/// <param name="IsShuffleEnabled">シャッフル再生の有効状態。</param>
/// <param name="IsRepeatEnabled">リピート再生の有効状態。</param>
/// <param name="ErrorReason">失敗時の構造化理由コード（<see cref="AppIpcErrorReasons"/>、任意）。</param>
/// <param name="PositionSeconds">現在の再生位置（秒）。</param>
/// <param name="PositionString">フォーマット済み現在再生位置文字列（例: <c>01:23</c>）。</param>
/// <param name="DurationSeconds">総再生時間（秒）。</param>
/// <param name="DurationString">フォーマット済み総再生時間文字列（例: <c>03:45</c>）。</param>
/// <param name="Volume">現在の音量（0.0〜1.0）。</param>
/// <param name="UserQueueCount">予約キューの件数。</param>
/// <param name="AlbumQueueCount">アルバム残り曲キューの件数。</param>
/// <param name="UserQueue">予約キューのトラック一覧（順序保持、任意）。</param>
/// <param name="AlbumQueue">アルバム残り曲キューのトラック一覧（順序保持、任意）。</param>
/// <param name="Position">キュー追加位置（<c>next</c> / <c>last</c>、任意）。</param>
/// <param name="AddedCount">キューへ追加されたトラック件数（任意）。</param>
/// <param name="AddedTracks">キューへ追加されたトラック一覧（順序保持、任意）。</param>
/// <param name="EqualizerPresetName">現在適用中のイコライザープリセット名（任意）。</param>
/// <param name="IsEqualizerCustom">現在適用中のイコライザー設定がカスタムかどうか（任意）。</param>
/// <param name="IsEqualizerEnabled">イコライザー有効状態（<see langword="false"/> でバイパス、任意）。</param>
/// <param name="EqualizerPreampDb">現在のプリアンプゲイン（dB、任意）。</param>
/// <param name="IsEqualizerLimiterEnabled">ソフトリミッター有効状態（任意）。</param>
/// <param name="EqualizerBands">10 バンドイコライザーの各バンド周波数・ゲイン一覧（任意）。</param>
/// <param name="IsMuted">現在のミュート状態（任意）。</param>
/// <param name="PreviousVolume">音量・ミュート変更操作前の音量（0.0〜1.0、任意）。</param>
/// <param name="Percentage">シーク後の再生位置割合（0.0〜1.0、任意）。</param>
/// <param name="IsFavorite">更新後のお気に入り状態（任意）。</param>
/// <param name="Changed">操作によってお気に入り状態が実際に変化したかどうか（任意）。</param>
public sealed record AppIpcResponse(
    bool Ok,
    string? PlaybackState = null,
    AppIpcTrackInfo? Track = null,
    string? ErrorCode = null,
    string? Error = null,
    string? SourceType = null,
    Guid? SourceId = null,
    string? SourceName = null,
    int? TotalTracks = null,
    bool? IsShuffleEnabled = null,
    bool? IsRepeatEnabled = null,
    string? ErrorReason = null,
    double? PositionSeconds = null,
    string? PositionString = null,
    double? DurationSeconds = null,
    string? DurationString = null,
    double? Volume = null,
    int? UserQueueCount = null,
    int? AlbumQueueCount = null,
    IReadOnlyList<AppIpcTrackInfo>? UserQueue = null,
    IReadOnlyList<AppIpcTrackInfo>? AlbumQueue = null,
    string? Position = null,
    int? AddedCount = null,
    IReadOnlyList<AppIpcTrackInfo>? AddedTracks = null,
    string? EqualizerPresetName = null,
    bool? IsEqualizerCustom = null,
    bool? IsEqualizerEnabled = null,
    float? EqualizerPreampDb = null,
    bool? IsEqualizerLimiterEnabled = null,
    IReadOnlyList<AppIpcEqualizerBandInfo>? EqualizerBands = null,
    bool? IsMuted = null,
    double? PreviousVolume = null,
    double? Percentage = null,
    bool? IsFavorite = null,
    bool? Changed = null)
{
    /// <summary>
    /// 疎通確認（<c>ping</c>）の成功応答を生成します。
    /// </summary>
    /// <returns>成功を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessPing() => new(Ok: true);

    /// <summary>
    /// 楽曲再生コマンドの成功応答を生成します。
    /// </summary>
    /// <param name="playbackState">再生状態文字列（例: <c>playing</c>）。</param>
    /// <param name="track">再生対象トラック情報。</param>
    /// <returns>再生開始結果を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessPlayback(string playbackState, AppIpcTrackInfo track)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playbackState);
        ArgumentNullException.ThrowIfNull(track);
        return new AppIpcResponse(Ok: true, PlaybackState: playbackState, Track: track);
    }

    /// <summary>
    /// 基本再生制御コマンド（一時停止・再開・停止・次曲・前曲）の成功応答を生成します。
    /// </summary>
    /// <param name="playbackState">操作後の再生状態文字列（<c>playing</c> / <c>paused</c> / <c>stopped</c>）。</param>
    /// <param name="track">操作後の現在トラック情報（停止時・次曲なし時は <see langword="null"/>）。</param>
    /// <returns>再生制御結果を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessPlaybackControl(string playbackState, AppIpcTrackInfo? track = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playbackState);
        return new AppIpcResponse(Ok: true, PlaybackState: playbackState, Track: track);
    }

    /// <summary>
    /// 再生状態取得コマンド（<c>get_playback_state</c>）の成功応答を生成します。
    /// </summary>
    /// <param name="playbackState">再生状態文字列（<c>playing</c> / <c>paused</c> / <c>stopped</c>）。</param>
    /// <param name="track">再生中または一時停止中のトラック情報（停止・未選択時は <see langword="null"/>）。</param>
    /// <param name="positionSeconds">現在再生位置（秒）。</param>
    /// <param name="positionString">フォーマット済み現在再生位置文字列。</param>
    /// <param name="durationSeconds">総再生時間（秒）。</param>
    /// <param name="durationString">フォーマット済み総再生時間文字列。</param>
    /// <param name="volume">現在の音量（0.0〜1.0）。</param>
    /// <param name="isShuffleEnabled">シャッフル再生の有効状態。</param>
    /// <param name="isRepeatEnabled">リピート再生の有効状態。</param>
    /// <param name="userQueueCount">予約キュー件数。</param>
    /// <param name="albumQueueCount">アルバム残り曲キュー件数。</param>
    /// <param name="isMuted">現在のミュート状態。</param>
    /// <returns>再生状態スナップショットを表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessPlaybackState(
        string playbackState,
        AppIpcTrackInfo? track,
        double positionSeconds,
        string positionString,
        double durationSeconds,
        string durationString,
        double volume,
        bool isShuffleEnabled,
        bool isRepeatEnabled,
        int userQueueCount,
        int albumQueueCount,
        bool isMuted = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playbackState);
        ArgumentException.ThrowIfNullOrWhiteSpace(positionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(durationString);
        ArgumentOutOfRangeException.ThrowIfNegative(userQueueCount);
        ArgumentOutOfRangeException.ThrowIfNegative(albumQueueCount);

        return new AppIpcResponse(
            Ok: true,
            PlaybackState: playbackState,
            Track: track,
            IsShuffleEnabled: isShuffleEnabled,
            IsRepeatEnabled: isRepeatEnabled,
            PositionSeconds: positionSeconds,
            PositionString: positionString,
            DurationSeconds: durationSeconds,
            DurationString: durationString,
            Volume: volume,
            UserQueueCount: userQueueCount,
            AlbumQueueCount: albumQueueCount,
            IsMuted: isMuted);
    }

    /// <summary>
    /// 音量・ミュート制御コマンド（<c>set_volume</c>・<c>toggle_mute</c>）の成功応答を生成します。
    /// </summary>
    /// <param name="volume">操作後の音量（0.0〜1.0）。</param>
    /// <param name="isMuted">操作後のミュート状態。</param>
    /// <param name="previousVolume">操作前の音量（0.0〜1.0）。</param>
    /// <returns>音量・ミュート制御結果を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessVolumeControl(
        double volume,
        bool isMuted,
        double previousVolume)
    {
        return new AppIpcResponse(
            Ok: true,
            Volume: volume,
            IsMuted: isMuted,
            PreviousVolume: previousVolume);
    }

    /// <summary>
    /// 再生位置シークコマンド（<c>seek_playback</c>）の成功応答を生成します。
    /// </summary>
    /// <param name="playbackState">現在の再生状態（<c>playing</c> / <c>paused</c>）。</param>
    /// <param name="positionSeconds">シーク後の再生位置（秒）。</param>
    /// <param name="positionString">フォーマット済みシーク後再生位置文字列。</param>
    /// <param name="durationSeconds">総再生時間（秒）。</param>
    /// <param name="durationString">フォーマット済み総再生時間文字列。</param>
    /// <param name="percentage">シーク後の再生位置割合（0.0〜1.0）。</param>
    /// <param name="track">シーク対象トラック情報。</param>
    /// <returns>シーク結果を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessSeekPlayback(
        string playbackState,
        double positionSeconds,
        string positionString,
        double durationSeconds,
        string durationString,
        double percentage,
        AppIpcTrackInfo track)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playbackState);
        ArgumentException.ThrowIfNullOrWhiteSpace(positionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(durationString);
        ArgumentNullException.ThrowIfNull(track);

        return new AppIpcResponse(
            Ok: true,
            PlaybackState: playbackState,
            Track: track,
            PositionSeconds: positionSeconds,
            PositionString: positionString,
            DurationSeconds: durationSeconds,
            DurationString: durationString,
            Percentage: percentage);
    }

    /// <summary>
    /// 再生キュー取得コマンド（<c>get_playback_queue</c>）の成功応答を生成します。
    /// </summary>
    /// <param name="currentTrack">現在再生中または選択中のトラック情報（停止・未選択時は <see langword="null"/>）。</param>
    /// <param name="userQueueCount">予約キューの総件数。</param>
    /// <param name="albumQueueCount">アルバム残り曲キューの総件数。</param>
    /// <param name="userQueue">予約キューのトラック一覧（順序保持）。</param>
    /// <param name="albumQueue">アルバム残り曲キューのトラック一覧（順序保持）。</param>
    /// <returns>再生キュースナップショットを表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessPlaybackQueue(
        AppIpcTrackInfo? currentTrack,
        int userQueueCount,
        int albumQueueCount,
        IReadOnlyList<AppIpcTrackInfo> userQueue,
        IReadOnlyList<AppIpcTrackInfo> albumQueue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(userQueueCount);
        ArgumentOutOfRangeException.ThrowIfNegative(albumQueueCount);
        ArgumentNullException.ThrowIfNull(userQueue);
        ArgumentNullException.ThrowIfNull(albumQueue);

        return new AppIpcResponse(
            Ok: true,
            Track: currentTrack,
            UserQueueCount: userQueueCount,
            AlbumQueueCount: albumQueueCount,
            UserQueue: userQueue,
            AlbumQueue: albumQueue);
    }

    /// <summary>
    /// 再生キュー追加コマンド（<c>enqueue_tracks</c>）の成功応答を生成します。
    /// </summary>
    /// <param name="position">キューへの追加位置（<c>next</c> / <c>last</c>）。</param>
    /// <param name="addedCount">キューへ追加されたトラック件数。</param>
    /// <param name="userQueueCount">追加後の予約キュー総件数。</param>
    /// <param name="albumQueueCount">追加後のアルバム残り曲キュー総件数。</param>
    /// <param name="addedTracks">キューへ追加されたトラック一覧（順序保持）。</param>
    /// <returns>キュー追加結果を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessEnqueueTracks(
        string position,
        int addedCount,
        int userQueueCount,
        int albumQueueCount,
        IReadOnlyList<AppIpcTrackInfo> addedTracks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(position);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(addedCount);
        ArgumentOutOfRangeException.ThrowIfNegative(userQueueCount);
        ArgumentOutOfRangeException.ThrowIfNegative(albumQueueCount);
        ArgumentNullException.ThrowIfNull(addedTracks);

        return new AppIpcResponse(
            Ok: true,
            UserQueueCount: userQueueCount,
            AlbumQueueCount: albumQueueCount,
            Position: position,
            AddedCount: addedCount,
            AddedTracks: addedTracks);
    }

    /// <summary>
    /// アルバム・プレイリスト再生コマンドの成功応答を生成します。
    /// </summary>
    /// <param name="sourceType">再生ソース種別（<c>album</c> / <c>playlist</c>）。</param>
    /// <param name="sourceId">再生ソース ID（アルバム ID またはプレイリスト ID）。</param>
    /// <param name="sourceName">再生ソース名。</param>
    /// <param name="playbackState">再生状態文字列（例: <c>playing</c>）。</param>
    /// <param name="totalTracks">再生対象コレクションの総トラック数。</param>
    /// <param name="isShuffleEnabled">適用後のシャッフル再生有効状態。</param>
    /// <param name="isRepeatEnabled">適用後のリピート再生有効状態。</param>
    /// <param name="track">再生を開始したトラック情報。</param>
    /// <returns>コレクション再生開始結果を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessCollectionPlayback(
        string sourceType,
        Guid sourceId,
        string sourceName,
        string playbackState,
        int totalTracks,
        bool isShuffleEnabled,
        bool isRepeatEnabled,
        AppIpcTrackInfo track)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceType);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(playbackState);
        ArgumentNullException.ThrowIfNull(track);
        return new AppIpcResponse(
            Ok: true,
            PlaybackState: playbackState,
            Track: track,
            SourceType: sourceType,
            SourceId: sourceId,
            SourceName: sourceName,
            TotalTracks: totalTracks,
            IsShuffleEnabled: isShuffleEnabled,
            IsRepeatEnabled: isRepeatEnabled);
    }

    /// <summary>
    /// イコライザー制御コマンド（<c>get_equalizer_state</c>・<c>apply_equalizer_preset</c>・<c>set_equalizer_bands</c>）の成功応答を生成します。
    /// </summary>
    /// <param name="presetName">現在適用中のプリセット名。</param>
    /// <param name="isCustom">カスタム設定かどうか。</param>
    /// <param name="isEnabled">イコライザー有効状態（<see langword="false"/> でバイパス）。</param>
    /// <param name="preampDb">現在のプリアンプゲイン（dB）。</param>
    /// <param name="isLimiterEnabled">ソフトリミッター有効状態。</param>
    /// <param name="bands">10 バンドの周波数・ゲイン一覧。</param>
    /// <returns>イコライザー現在状態を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessEqualizerState(
        string presetName,
        bool isCustom,
        bool isEnabled,
        float preampDb,
        bool isLimiterEnabled,
        IReadOnlyList<AppIpcEqualizerBandInfo> bands)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);
        ArgumentNullException.ThrowIfNull(bands);

        return new AppIpcResponse(
            Ok: true,
            EqualizerPresetName: presetName,
            IsEqualizerCustom: isCustom,
            IsEqualizerEnabled: isEnabled,
            EqualizerPreampDb: preampDb,
            IsEqualizerLimiterEnabled: isLimiterEnabled,
            EqualizerBands: bands);
    }

    /// <summary>
    /// お気に入り設定コマンド（<c>set_favorite</c>）の成功応答を生成します。
    /// </summary>
    /// <param name="track">お気に入り設定対象のトラック情報。</param>
    /// <param name="isFavorite">更新後のお気に入り状態。</param>
    /// <param name="changed">この操作によって状態が変化したかどうか。</param>
    /// <returns>お気に入り設定結果を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessSetFavorite(
        AppIpcTrackInfo track,
        bool isFavorite,
        bool changed)
    {
        ArgumentNullException.ThrowIfNull(track);

        return new AppIpcResponse(
            Ok: true,
            Track: track,
            IsFavorite: isFavorite,
            Changed: changed);
    }

    /// <summary>
    /// プレイリスト変更同期通知コマンド（<c>sync_playlists</c>）の成功応答を生成します。
    /// </summary>
    /// <returns>成功を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessSyncPlaylists() => new(Ok: true);

    /// <summary>
    /// イコライザープリセット変更同期通知コマンド（<c>sync_equalizer_presets</c>）の成功応答を生成します。
    /// </summary>
    /// <returns>成功を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessSyncEqualizerPresets() => new(Ok: true);

    /// <summary>
    /// スマートタグ変更同期通知コマンド（<c>sync_smart_tags</c>）の成功応答を生成します。
    /// </summary>
    /// <returns>成功を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse SuccessSyncSmartTags() => new(Ok: true);

    /// <summary>
    /// エラーコードと説明を含む失敗応答を生成します。
    /// </summary>
    /// <param name="errorCode">標準エラーコード（<see cref="AppIpcErrorCodes"/>）。</param>
    /// <param name="error">エラー説明。</param>
    /// <param name="errorReason">クライアント向け案内生成用の構造化理由コード（<see cref="AppIpcErrorReasons"/>、任意）。</param>
    /// <returns>失敗を表す <see cref="AppIpcResponse"/>。</returns>
    public static AppIpcResponse Failure(string errorCode, string error, string? errorReason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new AppIpcResponse(Ok: false, ErrorCode: errorCode, Error: error, ErrorReason: errorReason);
    }
}
