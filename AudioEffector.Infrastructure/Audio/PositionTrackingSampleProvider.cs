using System;
using System.Threading;
using NAudio.Wave;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// オーディオスレッドを通過するサンプルフレーム数を積算し、再生位置（ticks）をロックフリーかつゼロアロケーションで公開するDSPラッパー。
/// 上位16bitにシーク世代（epoch）、下位48bitに再生位置ticks（最大約325日分）をパックした単一64bit整数とCAS更新により、
/// UIスレッドからのシーク（<see cref="ResetPosition"/>）とオーディオスレッドの <see cref="Read"/> 間のTOCTOUおよび中間不整合を排除します。
/// </summary>
public sealed class PositionTrackingSampleProvider : ISampleProvider
{
    private const long TICKS_MASK = (1L << 48) - 1;
    private const long EPOCH_MASK = 0xFFFFL;

    private readonly ISampleProvider _source;
    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly long _totalTimeTicks;
    private readonly long _maxClampedTicks;

    private long _packedState;
    private long _localEpoch;
    private long _localBaseTicks;
    private long _localPlayedFrames;

    /// <summary>
    /// 出力音声フォーマット
    /// </summary>
    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>
    /// 現在の再生位置（ticks、ロックフリー参照）
    /// </summary>
    public long CurrentTimeTicks => Volatile.Read(ref _packedState) & TICKS_MASK;

    /// <summary>
    /// 現在の再生時間位置（ロックフリー参照）
    /// </summary>
    public TimeSpan CurrentTime => TimeSpan.FromTicks(CurrentTimeTicks);

    /// <summary>
    /// キャッシュされた総再生時間
    /// </summary>
    public TimeSpan TotalTime => TimeSpan.FromTicks(_totalTimeTicks);

    /// <summary>
    /// PositionTrackingSampleProviderを初期化します
    /// </summary>
    /// <param name="source">入力オーディオソース</param>
    /// <param name="totalTimeTicks">対象トラックの総再生時間（ticks、不明時は0）</param>
    public PositionTrackingSampleProvider(ISampleProvider source, long totalTimeTicks = 0)
    {
        ArgumentNullException.ThrowIfNull(source);

        _source = source;
        _sampleRate = source.WaveFormat.SampleRate;
        _channels = source.WaveFormat.Channels;
        _totalTimeTicks = Math.Max(0L, totalTimeTicks);
        _maxClampedTicks = _totalTimeTicks > 0 ? Math.Min(_totalTimeTicks, TICKS_MASK) : TICKS_MASK;
    }

    /// <summary>
    /// 音声サンプルを読み込み、通過フレーム数から現在再生位置をロックフリー・ゼロアロケーションで更新します
    /// </summary>
    /// <param name="buffer">出力バッファ</param>
    /// <param name="offset">オフセット</param>
    /// <param name="count">読み込みサンプル数</param>
    /// <returns>実際に読み込まれたサンプル数</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        long stateBefore = Volatile.Read(ref _packedState);
        int read = _source.Read(buffer, offset, count);

        if (read > 0 && _channels > 0 && _sampleRate > 0)
        {
            long epochBefore = (stateBefore >> 48) & EPOCH_MASK;
            if (_localEpoch != epochBefore)
            {
                _localEpoch = epochBefore;
                _localBaseTicks = stateBefore & TICKS_MASK;
                _localPlayedFrames = 0;
            }

            _localPlayedFrames += read / _channels;
            long elapsedTicks = (long)(((Int128)_localPlayedFrames * TimeSpan.TicksPerSecond) / _sampleRate);
            long newTicks = Math.Clamp(_localBaseTicks + elapsedTicks, 0L, _maxClampedTicks);
            long desiredPacked = (epochBefore << 48) | (newTicks & TICKS_MASK);

            // Read()実行中にResetPosition()が割り込んでいた場合、stateBeforeと一致せずCASが不成立となり旧位置上書きを防止する
            Interlocked.CompareExchange(ref _packedState, desiredPacked, stateBefore);
        }

        return read;
    }

    /// <summary>
    /// シーク・頭出し・停止時に再生位置の基準値を原子的（CAS）にリセットします
    /// </summary>
    /// <param name="positionTicks">新しい再生位置（ticks）</param>
    public void ResetPosition(long positionTicks)
    {
        long clampedTicks = Math.Clamp(positionTicks, 0L, _maxClampedTicks);

        while (true)
        {
            long oldPacked = Volatile.Read(ref _packedState);
            long nextEpoch = (((oldPacked >> 48) & EPOCH_MASK) + 1L) & EPOCH_MASK;
            long newPacked = (nextEpoch << 48) | (clampedTicks & TICKS_MASK);

            if (Interlocked.CompareExchange(ref _packedState, newPacked, oldPacked) == oldPacked)
            {
                return;
            }
        }
    }
}
