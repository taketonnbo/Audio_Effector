using AudioEffector.Domain.ValueObjects;
using AudioEffector.McpServer.Dtos;

namespace AudioEffector.McpServer.Gateways;

/// <summary>
/// 起動中の Audio Effector（WPF 本体）へリアルタイム再生制御コマンドを送信するゲートウェイインターフェースです。
/// </summary>
public interface IPlaybackControlGateway
{
    /// <summary>
    /// 起動中の Audio Effector 本体から現在の再生状態スナップショットを取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>現在の再生状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlaybackStateResponse>> GetPlaybackStateAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体から現在の再生キュー（現在トラック・予約キュー・アルバム残り曲キュー）を取得します。
    /// </summary>
    /// <param name="limit">予約キュー・アルバム残り曲キューそれぞれで返却する最大トラック件数（1〜200、既定値: 50）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>現在の再生キューまたは標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlaybackQueueResponse>> GetPlaybackQueueAsync(
        int limit = 50,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定された楽曲（トラック ID 一覧・音声ファイルパス一覧）またはアルバムを起動中の Audio Effector 本体の再生キューへ追加します。
    /// </summary>
    /// <param name="trackIds">キューへ追加するトラック ID 一覧（省略可）。</param>
    /// <param name="filePaths">キューへ追加する音声ファイル絶対パス一覧（省略可）。</param>
    /// <param name="albumId">アルバム単位でキューへ追加する場合のアルバム ID（省略可）。</param>
    /// <param name="playNext"><see langword="true"/> の場合は「次に再生」、<see langword="false"/> の場合は「キュー末尾に追加」。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>キュー追加結果または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<EnqueueTracksResponse>> EnqueueTracksAsync(
        IReadOnlyList<TrackId>? trackIds,
        IReadOnlyList<string>? filePaths,
        AlbumId? albumId,
        bool playNext,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体の再生を一時停止します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>一時停止後の再生状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlaybackActionResponse>> PausePlaybackAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体の一時停止中の再生を再開します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>再開後の再生状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlaybackActionResponse>> ResumePlaybackAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体の再生を停止します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>停止後の再生状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlaybackActionResponse>> StopPlaybackAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体で次の楽曲へ移動します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>移動後の再生状態およびトラック情報、または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlaybackActionResponse>> NextTrackAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体で前の楽曲（または現在曲の先頭）へ戻ります。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>移動後の再生状態およびトラック情報、または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlaybackActionResponse>> PreviousTrackAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体の音量を絶対値または相対増減値で変更します。
    /// </summary>
    /// <param name="volume">設定する音量値（0.0〜1.0、絶対指定。<paramref name="delta"/> と排他）。</param>
    /// <param name="delta">現在音量からの相対増減値（-1.0〜+1.0。<paramref name="volume"/> と排他）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>変更後の音量・ミュート状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<VolumeActionResponse>> SetVolumeAsync(
        float? volume,
        float? delta,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体のミュート状態を設定または反転します。
    /// </summary>
    /// <param name="muted">設定するミュート状態（<see langword="null"/> の場合は現在状態を反転）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>変更後の音量・ミュート状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<VolumeActionResponse>> ToggleMuteAsync(
        bool? muted,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体の再生位置を秒数・割合・相対オフセットのいずれかでシークします。
    /// </summary>
    /// <param name="positionSeconds">シーク先の再生位置（秒、0 以上。他 2 パラメータと排他）。</param>
    /// <param name="percentage">シーク先の再生位置割合（0.0〜1.0。他 2 パラメータと排他）。</param>
    /// <param name="offsetSeconds">現在位置からの相対シーク秒数（正負可。他 2 パラメータと排他）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>シーク後の再生位置・トラック情報または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<SeekPlaybackResponse>> SeekPlaybackAsync(
        double? positionSeconds,
        double? percentage,
        double? offsetSeconds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたトラック ID または音声ファイルパスの楽曲を Audio Effector 本体で再生開始します。
    /// </summary>
    /// <param name="trackId">再生対象トラックの ID（省略可）。</param>
    /// <param name="filePath">再生対象音声ファイルの絶対パス（<paramref name="trackId"/> 未指定時に使用）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>再生開始結果または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlayTrackResponse>> PlayTrackAsync(
        TrackId? trackId,
        string? filePath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたアルバムを Audio Effector 本体で再生開始し、残りの収録曲をキューへ展開します。
    /// </summary>
    /// <param name="albumId">再生対象アルバムの ID（省略可。<paramref name="albumName"/> と両方指定時は優先）。</param>
    /// <param name="albumName">再生対象アルバム名（<paramref name="albumId"/> 未指定時に使用）。</param>
    /// <param name="artist">同名アルバム絞り込み用アーティスト名（省略可）。</param>
    /// <param name="startTrackId">開始トラック ID（省略可。<paramref name="startTrackIndex"/> より優先）。</param>
    /// <param name="startTrackIndex">開始トラックの 0 始まりインデックス（省略可）。</param>
    /// <param name="shuffle">シャッフル再生の有効／無効（省略時は現在設定を維持）。</param>
    /// <param name="repeat">リピート再生の有効／無効（省略時は現在設定を維持）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>コレクション再生開始結果または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlayCollectionResponse>> PlayAlbumAsync(
        AlbumId? albumId,
        string? albumName,
        string? artist,
        TrackId? startTrackId,
        int? startTrackIndex,
        bool? shuffle,
        bool? repeat,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたユーザー作成プレイリストを Audio Effector 本体で再生開始し、残りの収録曲をキューへ展開します。
    /// </summary>
    /// <param name="playlistId">再生対象プレイリストの ID（省略可。<paramref name="playlistName"/> と両方指定時は優先）。</param>
    /// <param name="playlistName">再生対象プレイリスト名（<paramref name="playlistId"/> 未指定時に使用）。</param>
    /// <param name="startTrackId">開始トラック ID（省略可。<paramref name="startTrackIndex"/> より優先）。</param>
    /// <param name="startTrackIndex">開始トラックの 0 始まりインデックス（省略可）。</param>
    /// <param name="shuffle">シャッフル再生の有効／無効（省略時は現在設定を維持）。</param>
    /// <param name="repeat">リピート再生の有効／無効（省略時は現在設定を維持）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>コレクション再生開始結果または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<PlayCollectionResponse>> PlayPlaylistAsync(
        PlaylistId? playlistId,
        string? playlistName,
        TrackId? startTrackId,
        int? startTrackIndex,
        bool? shuffle,
        bool? repeat,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体から現在のイコライザー状態（適用中プリセット・10 バンド・有効状態・プリアンプ・リミッター）を取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>現在のイコライザー状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<EqualizerStateResponse>> GetEqualizerStateAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 指定されたプリセット名を起動中の Audio Effector 本体へリアルタイム適用します。
    /// </summary>
    /// <param name="presetName">適用対象のプリセット名（大文字・小文字区別なし完全一致）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>適用後のイコライザー状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<EqualizerStateResponse>> ApplyEqualizerPresetAsync(
        string presetName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体へ 10 バンドゲイン・単一バンドゲイン・バイパス・プリアンプ・リミッター設定をリアルタイム適用します。
    /// </summary>
    /// <param name="bandGains">10 バンドすべてのゲイン値一覧（dB、-12.0〜+12.0、省略可）。</param>
    /// <param name="bandIndex">単一バンド調整時のバンドインデックス（0〜9、省略可）。</param>
    /// <param name="bandGainDb">単一バンド調整時のゲイン値（dB、-12.0〜+12.0、省略可）。</param>
    /// <param name="isEnabled">イコライザー有効状態（<see langword="false"/> でバイパス、省略時は現在値を維持）。</param>
    /// <param name="preampDb">プリアンプゲイン（dB、-12.0〜+12.0、省略時は現在値を維持）。</param>
    /// <param name="isLimiterEnabled">ソフトリミッター有効状態（省略時は現在値を維持）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>適用後のイコライザー状態または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<EqualizerStateResponse>> SetEqualizerBandsAsync(
        IReadOnlyList<float>? bandGains,
        int? bandIndex,
        float? bandGainDb,
        bool? isEnabled,
        float? preampDb,
        bool? isLimiterEnabled,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体で現在再生中または一時停止中の楽曲をお気に入り登録または解除します。
    /// </summary>
    /// <param name="isFavorite">設定するお気に入り状態（<see langword="true"/>: 登録 / <see langword="false"/>: 解除）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>お気に入り設定結果または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<FavoriteTrackResponse>> SetCurrentTrackFavoriteAsync(
        bool isFavorite,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体へ指定トラックのお気に入り設定コマンドを送信し、永続化と WPF 画面同期を行います。
    /// </summary>
    /// <param name="trackId">対象トラックの ID（省略可。<paramref name="filePath"/> と両方指定時は優先）。</param>
    /// <param name="filePath">対象音声ファイルの絶対パス（<paramref name="trackId"/> 未指定時に使用）。</param>
    /// <param name="isFavorite">設定するお気に入り状態（<see langword="true"/>: 登録 / <see langword="false"/>: 解除）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>お気に入り設定結果または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<FavoriteTrackResponse>> SetTrackFavoriteAsync(
        TrackId? trackId,
        string? filePath,
        bool isFavorite,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体へプレイリスト一覧の外部更新を通知し、WPF 画面の再同期を要求します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>通知成功または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<bool>> NotifyPlaylistsChangedAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体へイコライザープリセット一覧の外部更新を通知し、WPF 画面の再同期を要求します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>通知成功または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<bool>> NotifyEqualizerPresetsChangedAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 起動中の Audio Effector 本体へスマートタグの外部更新を通知し、WPF 画面の再同期を要求します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>通知成功または標準エラーコードを含む処理結果。</returns>
    Task<PlaybackControlResult<bool>> NotifySmartTagsChangedAsync(
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 再生制御ゲートウェイの実行結果（成功データまたは標準 MCP エラー情報）を表します。
/// </summary>
/// <typeparam name="T">成功時のデータ型。</typeparam>
public sealed class PlaybackControlResult<T>
{
    private PlaybackControlResult(bool isSuccess, T? value, string? errorCode, string? errorMessage, object? details)
    {
        IsSuccess = isSuccess;
        Value = value;
        ErrorCode = errorCode;
        ErrorMessage = errorMessage;
        Details = details;
    }

    /// <summary>
    /// 操作が成功したかどうかを取得します。
    /// </summary>
    public bool IsSuccess { get; }

    /// <summary>
    /// 成功時の応答データを取得します。
    /// </summary>
    public T? Value { get; }

    /// <summary>
    /// 失敗時の標準エラーコードを取得します。
    /// </summary>
    public string? ErrorCode { get; }

    /// <summary>
    /// 失敗時のクライアント公開用エラーメッセージを取得します。
    /// </summary>
    public string? ErrorMessage { get; }

    /// <summary>
    /// 失敗時の補助詳細情報を取得します。
    /// </summary>
    public object? Details { get; }

    /// <summary>
    /// 成功結果を生成します。
    /// </summary>
    /// <param name="value">成功データ。</param>
    /// <returns>成功を表す <see cref="PlaybackControlResult{T}"/>。</returns>
    public static PlaybackControlResult<T> Success(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new PlaybackControlResult<T>(true, value, null, null, null);
    }

    /// <summary>
    /// 失敗結果を生成します。
    /// </summary>
    /// <param name="errorCode">標準エラーコード。</param>
    /// <param name="errorMessage">クライアント公開用エラーメッセージ。</param>
    /// <param name="details">補助詳細情報（任意）。</param>
    /// <returns>失敗を表す <see cref="PlaybackControlResult{T}"/>。</returns>
    public static PlaybackControlResult<T> Failure(string errorCode, string errorMessage, object? details = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);
        return new PlaybackControlResult<T>(false, default, errorCode, errorMessage, details);
    }
}
