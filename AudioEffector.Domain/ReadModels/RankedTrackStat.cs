using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// よく聴く曲ランキングの 1 項目を表す集計読み取りモデル
/// </summary>
public sealed record RankedTrackStat
{
    /// <summary>順位（1 始まり）</summary>
    public int Rank { get; }

    /// <summary>楽曲の一意識別ID</summary>
    public TrackId TrackId { get; }

    /// <summary>音声ファイルパス</summary>
    public AudioPath FilePath { get; }

    /// <summary>楽曲タイトル</summary>
    public string Title { get; }

    /// <summary>アーティスト名</summary>
    public string Artist { get; }

    /// <summary>アルバム名</summary>
    public string Album { get; }

    /// <summary>再生回数</summary>
    public int PlayCount { get; }

    /// <summary>累計再生時間</summary>
    public TimeSpan TotalListeningDuration { get; }

    /// <summary>対象期間内の最終再生日時</summary>
    public DateTime LastPlayedAt { get; }

    /// <summary>
    /// <see cref="RankedTrackStat"/> を初期化します
    /// </summary>
    /// <param name="rank">順位（1 始まり）</param>
    /// <param name="trackId">楽曲の一意識別ID</param>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="title">楽曲タイトル</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="album">アルバム名</param>
    /// <param name="playCount">再生回数</param>
    /// <param name="totalListeningDuration">累計再生時間</param>
    /// <param name="lastPlayedAt">最終再生日時</param>
    public RankedTrackStat(
        int rank,
        TrackId trackId,
        AudioPath filePath,
        string title,
        string artist,
        string album,
        int playCount,
        TimeSpan totalListeningDuration,
        DateTime lastPlayedAt)
    {
        Rank = Math.Max(1, rank);
        TrackId = trackId;
        FilePath = filePath;
        Title = title ?? string.Empty;
        Artist = artist ?? string.Empty;
        Album = album ?? string.Empty;
        PlayCount = Math.Max(0, playCount);
        TotalListeningDuration = totalListeningDuration < TimeSpan.Zero ? TimeSpan.Zero : totalListeningDuration;
        LastPlayedAt = lastPlayedAt;
    }
}
