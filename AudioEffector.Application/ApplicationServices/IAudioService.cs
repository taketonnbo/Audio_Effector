using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// オーディオ再生パイプライン（WASAPI / DSD / 10バンドEQ）、キュー実体保持、およびリアルタイム状態・FFT テレメトリ取得を担う低レベルオーディオサービス契約。
/// Presentation 層からのユーザー操作起因の再生・キュー変更コマンドは原則 <see cref="AudioApplicationService"/> を経由して実行し、
/// 本インターフェースは読み取り専用の状態参照・イベント購読・高頻度 FFT/波形取得の契約として利用します。
/// </summary>
public interface IAudioService : IDisposable
{
    /// <summary>
    /// 予約キュー（<see cref="UserQueue"/>）の公開スライディングウィンドウ上限件数
    /// </summary>
    const int UserQueueWindowSize = 100;

    /// <summary>
    /// アルバム残り曲キュー（<see cref="AlbumQueue"/>）の公開スライディングウィンドウ上限件数
    /// </summary>
    const int AlbumQueueWindowSize = 100;

    /// <summary>
    /// 再生トラックが変更された際に発生するイベント（未選択・キュー空時は null）
    /// </summary>
    event Action<Track?> TrackChanged;

    /// <summary>
    /// 再生状態（再生中/一時停止）が変更された際に発生するイベント
    /// </summary>
    event Action<bool> PlaybackStateChanged;

    /// <summary>
    /// 再生準備中（楽曲ロード・出力デバイス初期化中）状態が変更された際に発生するイベント
    /// </summary>
    event Action<bool>? PlaybackLoadingStateChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// 再生が停止した際に発生するイベント
    /// </summary>
    event Action PlaybackStopped;

    /// <summary>
    /// プレイリスト末尾まで再生が終了した際に発生するイベント
    /// </summary>
    event EventHandler PlaylistEnded;

    /// <summary>
    /// 楽曲の再生が終了（完奏または一定時間以上の再生後の遷移・停止）した際に発生するイベント
    /// </summary>
    event Action<Track>? TrackPlaybackEnded;

    /// <summary>
    /// FFT計算が完了した際に発生するイベント
    /// </summary>
    event EventHandler<FftEventArgs>? FftCalculated;

    /// <summary>
    /// プレイリスト内容が変更された際に発生するイベント
    /// </summary>
    event Action<List<Track>> PlaylistChanged;

    /// <summary>
    /// 音量が変更された際に発生するイベント
    /// </summary>
    event Action<float> VolumeChanged;

    /// <summary>
    /// ミュート状態が変更された際に発生するイベント
    /// </summary>
    event Action<bool>? MutedChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// シーク操作により再生位置が明示的に変更された際に発生するイベント
    /// </summary>
    event Action<TimeSpan>? PositionChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// シャッフル再生の有効状態が変更された際に発生するイベント
    /// </summary>
    event Action<bool>? ShuffleChanged;

    /// <summary>
    /// リピート再生の有効状態が変更された際に発生するイベント
    /// </summary>
    event Action<bool>? RepeatChanged;

    /// <summary>
    /// コレクション再生によりキュー生成元リスト名（アルバム名・プレイリスト名）が変更された際に発生するイベント
    /// </summary>
    event Action<string>? QueueSourceNameChanged;

    /// <summary>
    /// ユーザーが手動で追加した予約キュー（最大 <see cref="UserQueueWindowSize"/> 件のスライディングウィンドウ）
    /// </summary>
    IReadOnlyList<Track> UserQueue { get; }

    /// <summary>
    /// 予約キューの実際の残り総曲数（<see cref="UserQueue"/> の表示分と未補充の予定曲数の合算）
    /// </summary>
    int RemainingUserQueueCount => UserQueue.Count;

    /// <summary>
    /// アルバムから引き続いて再生される予定のキュー（最大 <see cref="AlbumQueueWindowSize"/> 件のスライディングウィンドウ）
    /// </summary>
    IReadOnlyList<Track> AlbumQueue { get; }

    /// <summary>
    /// アルバム残り曲キューの実際の残り総曲数（<see cref="AlbumQueue"/> の表示分と未補充の予定曲数の合算）
    /// </summary>
    int RemainingAlbumQueueCount => AlbumQueue.Count;

    /// <summary>
    /// 現在再生中の楽曲および再生状態を維持したまま、予約キューおよびアルバム残り曲キューをすべてクリアします
    /// </summary>
    [LogDescription("再生キューをすべてクリアします")]
    void ClearQueue();

    /// <summary>
    /// 予約キューのみを全クリアします
    /// </summary>
    [LogDescription("予約キューをクリアします")]
    void ClearUserQueue();

    /// <summary>
    /// 予約キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    [LogDescription("予約キュー内の再生順を変更します")]
    void MoveUserQueueItem(int fromIndex, int toIndex);

    /// <summary>
    /// アルバム残り曲キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    [LogDescription("アルバムキュー内の再生順を変更します")]
    void MoveAlbumQueueItem(int fromIndex, int toIndex);

    /// <summary>
    /// アルバム残り曲キューの指定トラックを予約キューの指定位置へ昇格移動します
    /// </summary>
    /// <param name="fromAlbumIndex">移動元のアルバムキューインデックス（0始まり）</param>
    /// <param name="toUserIndex">移動先の予約キュー挿入インデックス（0始まり、末尾追加時は件数と一致）</param>
    [LogDescription("アルバムキューの楽曲を予約キューへ移動します")]
    void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex);

    /// <summary>
    /// 現在ロード・再生対象のトラック（未選択・完全停止時は null）
    /// </summary>
    Track? CurrentTrack { get; }

    /// <summary>
    /// 現在再生中かどうか
    /// </summary>
    bool IsPlaying { get; }

    /// <summary>
    /// 現在一時停止中かどうか
    /// </summary>
    bool IsPaused { get; }

    /// <summary>
    /// 現在再生準備中（楽曲ロード・出力デバイス初期化中）かどうか
    /// </summary>
    bool IsPlaybackLoading => false;

    /// <summary>
    /// シャッフル再生が有効かどうか
    /// </summary>
    bool IsShuffleEnabled { get; set; }

    /// <summary>
    /// 現在適用されているシャッフル再生のカスタマイズ設定を取得します
    /// </summary>
    ShuffleSettings ShuffleSettings => new();

    /// <summary>
    /// シャッフル再生のカスタマイズ設定を適用します
    /// </summary>
    /// <param name="settings">適用するシャッフル設定（<see langword="null"/> の場合は既定値を適用）</param>
    [LogDescription("シャッフル再生のカスタマイズ設定を適用します")]
    void ApplyShuffleSettings(ShuffleSettings? settings)
    {
    }

    /// <summary>
    /// リピート再生が有効かどうか
    /// </summary>
    bool IsRepeatEnabled { get; set; }

    /// <summary>
    /// 現在の再生時間位置
    /// </summary>
    TimeSpan CurrentTime { get; }

    /// <summary>
    /// 現在ロード中の楽曲の総再生時間
    /// </summary>
    TimeSpan TotalTime { get; }

    /// <summary>
    /// 音量値（0.0〜1.0）
    /// </summary>
    float Volume { get; set; }

    /// <summary>
    /// 現在ミュート状態かどうかを取得します
    /// </summary>
    bool IsMuted => false;

    /// <summary>
    /// ミュート状態を設定します（解除時はミュート前の音量へ復元します）
    /// </summary>
    /// <param name="muted">ミュートする場合は <see langword="true"/>、解除する場合は <see langword="false"/></param>
    [LogDescription("ミュート状態を設定します")]
    void SetMuted(bool muted)
    {
    }

    /// <summary>
    /// ミュート状態を反転します
    /// </summary>
    /// <returns>切り替え後のミュート状態</returns>
    [LogDescription("ミュート状態を切り替えます")]
    bool ToggleMute() => false;

    /// <summary>
    /// イコライザーの中心周波数一覧
    /// </summary>
    float[] Frequencies { get; }

    /// <summary>
    /// プレイリストを設定します
    /// </summary>
    /// <param name="tracks">設定するトラックのリスト</param>
    /// <param name="startTrack">最初に再生対象とするトラック（省略可）</param>
    [LogDescription("プレイリストを設定します")]
    void SetPlaylist(List<Track> tracks, Track? startTrack = null);

    /// <summary>
    /// トラックコレクションをキューに追加します（単曲またはアルバム）
    /// </summary>
    /// <param name="tracks">追加するトラックコレクション</param>
    /// <param name="playNext">trueの場合、現在再生中の楽曲の直後に追加（次に再生）。falseの場合、キュー末尾に追加。</param>
    [LogDescription("トラックコレクションをキューに追加します")]
    void EnqueueTracks(IReadOnlyList<Track> tracks, bool playNext);

    /// <summary>
    /// 指定されたトラックをキューから削除します
    /// </summary>
    /// <param name="track">削除対象のトラック</param>
    [LogDescription("指定されたトラックをキューから削除します")]
    void RemoveTrack(Track track);

    /// <summary>
    /// 指定された楽曲を再生します
    /// </summary>
    /// <param name="track">再生対象のトラック</param>
    [LogDescription("指定された楽曲を再生します")]
    void PlayTrack(Track track);

    /// <summary>
    /// 指定された楽曲を再生します
    /// </summary>
    /// <param name="track">再生対象のトラック</param>
    /// <param name="insertAtBeginning">再生キューの先頭に挿入して再生するかどうか</param>
    [LogDescription("指定された楽曲を再生します")]
    void PlayTrack(Track track, bool insertAtBeginning);

    /// <summary>
    /// 指定された楽曲を再生し、デコードおよび出力デバイスの初期化・再生開始完了まで非同期で待機します
    /// </summary>
    /// <param name="track">再生対象のトラック</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>対象トラックの再生が正常に開始された場合は <see langword="true"/>、デコードやデバイス初期化に失敗または後続リクエストで中断された場合は <see langword="false"/></returns>
    [LogDescription("指定された楽曲を再生し開始完了を待機します")]
    Task<bool> PlayTrackAsync(Track track, CancellationToken cancellationToken = default);

    /// <summary>
    /// トラックコレクションのキュー設定・シャッフル／リピート適用・開始曲の再生開始完了待機までを一貫して非同期実行します
    /// </summary>
    /// <param name="tracks">再生対象のトラックコレクション</param>
    /// <param name="startTrack">最初に再生開始するトラック（省略時は通常順なら先頭曲、シャッフル有効時はランダム選出）</param>
    /// <param name="shuffle">シャッフル再生の有効／無効（省略時は現在設定を維持）</param>
    /// <param name="repeat">リピート再生の有効／無効（省略時は現在設定を維持）</param>
    /// <param name="sourceName">キュー生成元のリスト名（アルバム名またはプレイリスト名、省略可）</param>
    /// <param name="startTrackIndex">コレクション内における開始曲の 0 始まり出現位置（同一トラック重複時の位置保持用、省略可）</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>再生が正常に開始された場合は開始トラック、トラック空または再生開始に失敗・中断された場合は <see langword="null"/></returns>
    [LogDescription("プレイリストを設定して再生し開始完了を待機します")]
    Task<Track?> PlayPlaylistAsync(
        IReadOnlyList<Track> tracks,
        Track? startTrack = null,
        bool? shuffle = null,
        bool? repeat = null,
        string? sourceName = null,
        int? startTrackIndex = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 再生と一時停止を切り替えます
    /// </summary>
    [LogDescription("再生/一時停止を切り替えます")]
    void TogglePlayPause();

    /// <summary>
    /// 再生を一時停止します（すでに一時停止中の場合は状態を維持して <see langword="true"/> を返します）
    /// </summary>
    /// <returns>一時停止状態になった、またはすでに一時停止中だった場合は <see langword="true"/>、停止中（トラック未ロード）で一時停止できない場合は <see langword="false"/></returns>
    [LogDescription("再生を一時停止します")]
    bool Pause();

    /// <summary>
    /// 一時停止中の再生を再開、または待機中トラック／キュー先頭の再生を開始します（すでに再生中の場合は状態を維持して <see langword="true"/> を返します）
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>再生状態になった、またはすでに再生中だった場合は <see langword="true"/>、再開対象トラックが存在しないまたは再生開始に失敗した場合は <see langword="false"/></returns>
    [LogDescription("再生を再開します")]
    Task<bool> ResumeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 次の楽曲へ進みます
    /// </summary>
    [LogDescription("次の曲へ進みます")]
    void Next();

    /// <summary>
    /// 次の楽曲へ進み、遷移先の再生開始完了またはキュー末尾での停止まで非同期で待機します
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>次曲遷移の結果（<see cref="NextTrackResult"/>）</returns>
    [LogDescription("次の曲へ進み完了を待機します")]
    Task<NextTrackResult> NextAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 前の楽曲に戻ります
    /// </summary>
    [LogDescription("前の曲に戻ります")]
    void Previous();

    /// <summary>
    /// 前の楽曲（または再生位置が 3 秒超の場合は現在曲の先頭）へ戻り、切り替え完了まで非同期で待機します
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>先頭シークまたは遷移先楽曲の再生開始に成功した場合は <see langword="true"/>、対象トラックが存在しないまたは再生開始に失敗した場合は <see langword="false"/></returns>
    [LogDescription("前の曲へ戻り完了を待機します")]
    Task<bool> PreviousAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 再生を停止します
    /// </summary>
    /// <param name="internalStop">内部要因による停止かどうか</param>
    [LogDescription("再生を停止します")]
    void Stop(bool internalStop = false);

    /// <summary>
    /// 指定位置（パーセンテージ）へシークします
    /// </summary>
    /// <param name="percentage">シーク位置（0.0〜1.0）</param>
    [LogDescription("指定位置へシークします")]
    void SeekTo(double percentage);

    /// <summary>
    /// シーク操作のために再生を一時停止します
    /// </summary>
    [LogDescription("シークのために一時停止します")]
    void PauseForSeek();

    /// <summary>
    /// シーク操作完了後に再生を再開します
    /// </summary>
    [LogDescription("シーク後の再生を再開します")]
    void ResumeAfterSeek();

    /// <summary>
    /// イコライザー特定バンドのゲインを設定します
    /// </summary>
    /// <param name="bandIndex">バンドインデックス（0〜9）</param>
    /// <param name="gain">ゲイン値（dB）</param>
    [LogDescription("イコライザーのゲインを設定します")]
    void SetGain(int bandIndex, float gain);

    /// <summary>
    /// イコライザーの有効／バイパス状態を設定します
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/>、バイパスする場合は <see langword="false"/></param>
    [LogDescription("イコライザーのバイパス状態を設定します")]
    void SetEqualizerEnabled(bool enabled) { }

    /// <summary>
    /// イコライザーのプリアンプゲイン（-12.0dB〜+12.0dB）を設定します
    /// </summary>
    /// <param name="preampDb">プリアンプゲイン（dB）</param>
    [LogDescription("イコライザーのプリアンプゲインを設定します")]
    void SetEqualizerPreamp(float preampDb) { }

    /// <summary>
    /// イコライザー出力のソフトリミッター有効／無効を設定します
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/></param>
    [LogDescription("イコライザーのリミッター状態を設定します")]
    void SetEqualizerLimiterEnabled(bool enabled) { }

    /// <summary>
    /// イコライザー処理後の最新出力ピークレベル（リニア最大絶対振幅）を取得します
    /// </summary>
    /// <returns>ピークレベル（未再生時は 0.0f）</returns>
    float GetEqualizerPeakLevel() => 0.0f;

    /// <summary>
    /// サンプリングレートおよびバッファサイズを更新します
    /// </summary>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <param name="bufferSizeMs">バッファサイズ（ミリ秒）</param>
    [LogDescription("オーディオプロパティを更新します")]
    void UpdateAudioProperties(int sampleRate, int bufferSizeMs);

    /// <summary>
    /// 出力モード・ソースサンプルレート自動追従・DSD 出力方式を更新します
    /// </summary>
    /// <param name="outputMode">オーディオ出力モード</param>
    /// <param name="followSourceSampleRate">ソースサンプルレート自動追従の有効状態</param>
    /// <param name="dsdOutputMode">DSD 出力方式</param>
    [LogDescription("オーディオ出力設定を更新します")]
    void UpdateAudioOutputSettings(AudioOutputMode outputMode, bool followSourceSampleRate, DsdOutputMode dsdOutputMode)
    {
    }

    /// <summary>
    /// 使用する音声出力デバイス識別子を更新します（<see langword="null"/> または空白でシステム既定デバイス）。
    /// 再生中または一時停止中の場合は、再生位置と再生状態を保持したまま新しい出力デバイスへ再初期化します
    /// </summary>
    /// <param name="outputDeviceId">出力デバイス識別子（WASAPI <c>MMDevice.ID</c>。<see langword="null"/> でシステム既定）</param>
    [LogDescription("音声出力デバイスを更新します")]
    void UpdateOutputDevice(string? outputDeviceId)
    {
    }

    /// <summary>
    /// アプリ側で設定された音声出力デバイス識別子が変更された際に発生するイベント（システム既定時は <see langword="null"/>）
    /// </summary>
    event Action<string?>? OutputDeviceChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// 現在 DoP (DSD over PCM) ネイティブ出力がアクティブかどうかを取得します
    /// </summary>
    bool IsDoPActive => false;

    /// <summary>
    /// 現在の出力方式またはフォールバック状態を表すステータス文字列を取得します
    /// </summary>
    string ActiveOutputStatusText => string.Empty;

    /// <summary>
    /// 出力方式の確定（DoP バイパス開始や排他モードからのフォールバック等）時に発生するイベント
    /// </summary>
    event Action<string>? OutputStatusChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// 排他モードや DoP 出力の初期化失敗等により段階的自動フォールバックが発生した際に発生するイベント（通知用メッセージ）
    /// </summary>
    event Action<string>? OutputFallbackOccurred
    {
        add { }
        remove { }
    }

    /// <summary>
    /// 最新の再生波形スナップショットからオンデマンドでFFT振幅を計算し、呼び出し側が事前確保したバッファへ書き込みます（オーディオスレッド非干渉・ゼロアロケーション）
    /// </summary>
    /// <param name="destination">FFT振幅値の書き込み先バッファ（長さはFFT長の半分、既定512）</param>
    /// <param name="sampleRate">算出対象のサンプリングレート（Hz）</param>
    /// <returns>最新サンプルから振幅を算出できた場合は <see langword="true"/>、未再生・サンプル不足・競合スキップ時は <see langword="false"/></returns>
    bool TryGetLatestFftMagnitudes(double[] destination, out int sampleRate)
    {
        sampleRate = 0;
        return false;
    }

    /// <summary>
    /// 最新の再生ステレオ波形（L/R）スナップショットをオンデマンドでコピーします（オーディオスレッド非干渉・ゼロアロケーション）
    /// </summary>
    /// <param name="leftDest">左チャネル波形の書き込み先バッファ（長さはFFT長以上、既定1024）</param>
    /// <param name="rightDest">右チャネル波形の書き込み先バッファ（長さはFFT長以上、既定1024）</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>コピーに成功した場合は <see langword="true"/>、未再生・サンプル不足時は <see langword="false"/></returns>
    bool TryGetLatestStereoSamples(Span<float> leftDest, Span<float> rightDest, out int sampleRate)
    {
        sampleRate = 0;
        return false;
    }

    /// <summary>
    /// 最新の再生ステレオ波形スナップショットからオンデマンドでMid/SideそれぞれのFFT振幅を計算し、事前確保バッファへ書き込みます（オーディオスレッド非干渉・ゼロアロケーション）
    /// </summary>
    /// <param name="midDest">Mid成分のFFT振幅書き込み先バッファ（長さはFFT長の半分以上、既定512）</param>
    /// <param name="sideDest">Side成分のFFT振幅書き込み先バッファ（長さはFFT長の半分以上、既定512）</param>
    /// <param name="sampleRate">算出対象のサンプリングレート（Hz）</param>
    /// <returns>算出に成功した場合は <see langword="true"/>、未再生・サンプル不足・競合スキップ時は <see langword="false"/></returns>
    bool TryGetLatestMidSideFftMagnitudes(Span<double> midDest, Span<double> sideDest, out int sampleRate)
    {
        sampleRate = 0;
        return false;
    }

    /// <summary>
    /// 現在の再生パイプラインのシグナルパス情報および最新のDSPテレメトリ（リミッターGR・クリップ回数）をロックフリーで取得します
    /// </summary>
    /// <returns>現在のシグナルパス＆DSPテレメトリ（未再生時は <see cref="AudioSignalPathInfo.Empty"/>）</returns>
    AudioSignalPathInfo GetCurrentSignalPathInfo() => AudioSignalPathInfo.Empty;

    /// <summary>
    /// 再生中のオーディオ出力における 0 dBFS 超過クリップカウンタを 0 にリセットします
    /// </summary>
    void ResetAudioClipCount()
    {
    }
}
