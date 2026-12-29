using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 楽曲の再生完了イベントを購読して累計統計・日時毎再生履歴を <see cref="TrackId"/> ベースで永続化し、
/// 楽曲別統計および全体・アルバム別のよく聴く曲 TOP N を提供するアプリケーションサービスです。
/// </summary>
public sealed class ListeningStatsApplicationService : IDisposable
{
    /// <summary>
    /// よく聴く曲ランキングの既定表示件数
    /// </summary>
    public const int DefaultTopCount = 5;

    /// <summary>
    /// 最近再生した曲の既定最大保持件数
    /// </summary>
    public const int DefaultRecentHistoryCount = 100;

    private readonly IListeningStatsRepository _repository;
    private readonly IRecentTrackRepository? _recentTrackRepository;
    private readonly IAudioService _audioService;
    private readonly Func<DateTime> _clock;
    private bool _disposed;

    /// <summary>
    /// リスニング統計が更新された際に発火するイベント（更新対象の曲別統計を通知）
    /// </summary>
    public event Action<TrackListeningStat>? StatsUpdated;

    /// <summary>
    /// すべての再生履歴およびリスニング統計データが全件リセットされた際に発火するイベント
    /// </summary>
    public event Action? StatsReset;

    /// <summary>
    /// <see cref="ListeningStatsApplicationService"/> を初期化します
    /// </summary>
    /// <param name="repository">リスニング統計リポジトリ</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="clock">現在時刻プロバイダ（省略時は <see cref="DateTime.Now"/>）</param>
    /// <param name="recentTrackRepository">最近再生した曲リポジトリ（省略時は <paramref name="repository"/> が <see cref="IRecentTrackRepository"/> を実装していれば自動利用）</param>
    public ListeningStatsApplicationService(
        IListeningStatsRepository repository,
        IAudioService audioService,
        Func<DateTime>? clock = null,
        IRecentTrackRepository? recentTrackRepository = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _recentTrackRepository = recentTrackRepository ?? (repository as IRecentTrackRepository);
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _clock = clock ?? (() => DateTime.Now);

        _audioService.TrackPlaybackEnded += OnTrackPlaybackEnded;
    }

    /// <summary>
    /// 再生完了した楽曲の累計再生回数・累計再生時間・最終再生日時および日時毎再生履歴を記録・永続化します
    /// </summary>
    /// <param name="track">再生完了した楽曲</param>
    /// <returns>更新後の楽曲統計（対象外または永続化不可時は null）</returns>
    public TrackListeningStat? RecordPlaybackCompleted(Track? track)
    {
        if (_disposed || track == null || track.Id.Value == Guid.Empty)
        {
            return null;
        }

        DateTime playedAt = _clock();
        TimeSpan playedDuration = track.Duration > TimeSpan.Zero ? track.Duration : TimeSpan.Zero;
        TrackListeningStat? updatedStat = null;

        try
        {
            updatedStat = _repository.RecordPlaybackAsync(track.Id, playedAt, playedDuration).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"リスニング統計の保存に失敗しました: {ex.Message}");
            return null;
        }

        if (updatedStat != null)
        {
            StatsUpdated?.Invoke(updatedStat);
        }

        return updatedStat;
    }

    /// <summary>
    /// 指定されたトラックIDに紐づく楽曲の累計統計を取得します
    /// </summary>
    /// <param name="trackId">検索対象のトラックID</param>
    /// <returns>該当楽曲の累計統計（未記録またはファイル読込失敗時は null）</returns>
    public TrackListeningStat? GetTrackStat(TrackId trackId)
    {
        if (trackId.Value == Guid.Empty)
        {
            return null;
        }

        try
        {
            return _repository.GetTrackStatAsync(trackId).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"リスニング統計の読み込みに失敗しました: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 累計再生回数降順でよく聴く曲 TOP N を取得します（ライブラリ全体対象）
    /// </summary>
    /// <param name="count">取得件数上限（1 以上、既定 5 件）</param>
    /// <returns>再生回数降順に並んだ楽曲統計一覧</returns>
    public IReadOnlyList<TrackListeningStat> GetTopPlayedTracks(int count = DefaultTopCount)
    {
        if (count <= 0)
        {
            return Array.Empty<TrackListeningStat>();
        }

        try
        {
            IReadOnlyList<TrackListeningStat> stats = _repository.GetAllTrackStatsAsync().GetAwaiter().GetResult();
            return SelectTopPlayed(stats, count);
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"よく聴く曲ランキングの取得に失敗しました: {ex.Message}");
            return Array.Empty<TrackListeningStat>();
        }
    }

    /// <summary>
    /// 指定されたアルバムに属する楽曲ID一覧を対象として、累計再生回数降順でよく聴く曲 TOP N を取得します
    /// </summary>
    /// <param name="albumTrackIds">対象アルバムに属する全楽曲のトラックID一覧</param>
    /// <param name="count">取得件数上限（1 以上、既定 5 件）</param>
    /// <returns>対象アルバム内で再生回数降順に並んだ楽曲統計一覧</returns>
    public IReadOnlyList<TrackListeningStat> GetTopPlayedTracksForAlbum(
        IReadOnlyCollection<TrackId>? albumTrackIds,
        int count = DefaultTopCount)
    {
        if (count <= 0 || albumTrackIds == null || albumTrackIds.Count == 0)
        {
            return Array.Empty<TrackListeningStat>();
        }

        var idSet = new HashSet<TrackId>(albumTrackIds.Count);
        foreach (TrackId id in albumTrackIds)
        {
            if (id.Value != Guid.Empty)
            {
                idSet.Add(id);
            }
        }

        if (idSet.Count == 0)
        {
            return Array.Empty<TrackListeningStat>();
        }

        try
        {
            IReadOnlyList<TrackListeningStat> stats = _repository.GetAllTrackStatsAsync().GetAwaiter().GetResult();
            return SelectTopPlayed(
                stats.Where(stat => idSet.Contains(stat.TrackId)),
                count);
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"アルバム内よく聴く曲ランキングの取得に失敗しました: {ex.Message}");
            return Array.Empty<TrackListeningStat>();
        }
    }

    private static List<TrackListeningStat> SelectTopPlayed(
        IEnumerable<TrackListeningStat> source,
        int count)
    {
        return source
            .Where(stat => stat.PlayCount > 0)
            .OrderByDescending(stat => stat.PlayCount)
            .ThenByDescending(stat => stat.TotalListeningDuration)
            .ThenByDescending(stat => stat.LastPlayedAt)
            .ThenBy(stat => stat.TrackId.Value)
            .Take(count)
            .ToList();
    }

    /// <summary>
    /// リスニング統計データ全体の読み取り専用スナップショットを取得します
    /// </summary>
    /// <returns>リスニング統計スナップショット（取得失敗時は空スナップショット）</returns>
    public ListeningStatsSnapshot GetAllStatsSnapshot()
    {
        try
        {
            IReadOnlyList<TrackListeningStat> trackStats = _repository.GetAllTrackStatsAsync().GetAwaiter().GetResult();
            IReadOnlyList<TrackPlayRecord> playRecords = _repository.GetPlayRecordsAsync().GetAwaiter().GetResult();
            return new ListeningStatsSnapshot(trackStats, playRecords);
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"リスニング統計スナップショットの取得に失敗しました: {ex.Message}");
            return ListeningStatsSnapshot.Empty;
        }
    }

    /// <summary>
    /// 永続化されているすべての再生履歴・曲別統計・日時毎再生イベントを全件初期化し、購読側へリセットを通知します
    /// </summary>
    /// <returns>初期化に成功した場合は true、破棄済みまたはストレージ障害時は false</returns>
    public bool ResetAllStats()
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            _repository.ClearAllAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"リスニング統計の全件リセットに失敗しました: {ex.Message}");
            return false;
        }

        StatsReset?.Invoke();
        return true;
    }

    /// <summary>
    /// 最近再生した曲の履歴一覧（新しい順）を取得します
    /// </summary>
    /// <param name="maxCount">取得する最大件数（既定 100 件）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>再生履歴エントリ一覧（新しい順）</returns>
    public async Task<IReadOnlyList<RecentTrackEntry>> GetRecentTracksAsync(
        int maxCount = DefaultRecentHistoryCount,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || _recentTrackRepository == null || maxCount <= 0)
        {
            return Array.Empty<RecentTrackEntry>();
        }

        return await _recentTrackRepository
            .GetRecentAsync(maxCount, cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<RecentTrackEntry>();
    }

    /// <summary>
    /// 指定された楽曲を最近再生した曲の履歴先頭へ記録し、更新後の履歴一覧（新しい順）を返します
    /// </summary>
    /// <param name="trackId">再生された楽曲ID</param>
    /// <param name="playedAt">再生日時</param>
    /// <param name="maxCount">保持・返却する最大件数（既定 100 件）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新後の再生履歴エントリ一覧（新しい順）</returns>
    public async Task<IReadOnlyList<RecentTrackEntry>> RecordRecentTrackAsync(
        TrackId trackId,
        DateTime playedAt,
        int maxCount = DefaultRecentHistoryCount,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || _recentTrackRepository == null || trackId.Value == Guid.Empty || maxCount <= 0)
        {
            return Array.Empty<RecentTrackEntry>();
        }

        return await _recentTrackRepository
            .RecordPlayedAsync(trackId, playedAt, maxCount, cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<RecentTrackEntry>();
    }

    /// <summary>
    /// 指定された楽曲を最近再生した曲の履歴から 1 件削除し、更新後の履歴一覧（新しい順）を返します
    /// </summary>
    /// <param name="trackId">削除対象の楽曲ID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新後の再生履歴エントリ一覧（新しい順）</returns>
    public async Task<IReadOnlyList<RecentTrackEntry>> RemoveRecentTrackAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || _recentTrackRepository == null || trackId.Value == Guid.Empty)
        {
            return Array.Empty<RecentTrackEntry>();
        }

        return await _recentTrackRepository
            .RemoveAsync(trackId, cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<RecentTrackEntry>();
    }

    /// <summary>
    /// 最近再生した曲の履歴をすべてクリアします（累計リスニング統計本体は保持されます）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task ClearRecentTracksAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _recentTrackRepository == null)
        {
            return;
        }

        await _recentTrackRepository.ClearAsync(cancellationToken).ConfigureAwait(false);
    }

    private void OnTrackPlaybackEnded(Track track)
    {
        RecordPlaybackCompleted(track);
    }

    private static bool IsStorageUnavailable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or TimeoutException or JsonException or OverflowException;

    /// <summary>
    /// イベント購読を解除してリソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _audioService.TrackPlaybackEnded -= OnTrackPlaybackEnded;
        }
    }
}
