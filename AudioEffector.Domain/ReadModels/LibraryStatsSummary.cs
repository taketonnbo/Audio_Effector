using System;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// ライブラリ全体のリスニング統計 KPI サマリモデル
/// </summary>
public sealed record LibraryStatsSummary
{
    /// <summary>
    /// 空のサマリインスタンス
    /// </summary>
    public static LibraryStatsSummary Empty { get; } = new(0, TimeSpan.Zero, TimeSpan.Zero, 0, 0, 0, string.Empty, 0);

    /// <summary>
    /// 対象期間内の総再生回数
    /// </summary>
    public int TotalPlayCount { get; }

    /// <summary>
    /// 対象期間内の日平均再生時間
    /// </summary>
    public TimeSpan DailyAverageListeningDuration { get; }

    /// <summary>
    /// 対象期間内の累計再生時間
    /// </summary>
    public TimeSpan TotalListeningDuration { get; }

    /// <summary>
    /// 対象期間内に再生されたユニーク曲数
    /// </summary>
    public int UniqueTrackCount { get; }

    /// <summary>
    /// 対象期間内に再生されたユニークアーティスト数
    /// </summary>
    public int UniqueArtistCount { get; }

    /// <summary>
    /// 対象期間内に再生されたユニークアルバム数
    /// </summary>
    public int UniqueAlbumCount { get; }

    /// <summary>
    /// 対象期間内で最も再生回数が多いトップアーティスト名（データなし時は空文字）
    /// </summary>
    public string TopArtistName { get; }

    /// <summary>
    /// トップアーティストの再生回数
    /// </summary>
    public int TopArtistPlayCount { get; }

    /// <summary>
    /// <see cref="LibraryStatsSummary"/> を初期化します
    /// </summary>
    /// <param name="totalPlayCount">総再生回数</param>
    /// <param name="dailyAverageListeningDuration">日平均再生時間</param>
    /// <param name="totalListeningDuration">累計再生時間</param>
    /// <param name="uniqueTrackCount">ユニーク再生曲数</param>
    /// <param name="uniqueArtistCount">ユニーク再生アーティスト数</param>
    /// <param name="uniqueAlbumCount">ユニーク再生アルバム数</param>
    /// <param name="topArtistName">トップアーティスト名</param>
    /// <param name="topArtistPlayCount">トップアーティスト再生回数</param>
    public LibraryStatsSummary(
        int totalPlayCount,
        TimeSpan dailyAverageListeningDuration,
        TimeSpan totalListeningDuration,
        int uniqueTrackCount,
        int uniqueArtistCount,
        int uniqueAlbumCount,
        string topArtistName,
        int topArtistPlayCount)
    {
        TotalPlayCount = Math.Max(0, totalPlayCount);
        DailyAverageListeningDuration = dailyAverageListeningDuration < TimeSpan.Zero
            ? TimeSpan.Zero
            : dailyAverageListeningDuration;
        TotalListeningDuration = totalListeningDuration < TimeSpan.Zero ? TimeSpan.Zero : totalListeningDuration;
        UniqueTrackCount = Math.Max(0, uniqueTrackCount);
        UniqueArtistCount = Math.Max(0, uniqueArtistCount);
        UniqueAlbumCount = Math.Max(0, uniqueAlbumCount);
        TopArtistName = topArtistName ?? string.Empty;
        TopArtistPlayCount = Math.Max(0, topArtistPlayCount);
    }
}
