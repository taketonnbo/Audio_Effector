using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace AudioEffector.McpServer.Dtos;

/// <summary>
/// <c>get_listening_stats</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="Scope">取得スコープ（<c>overall</c>: 全体サマリ / <c>track</c>: 特定トラック統計）。</param>
/// <param name="Summary">全体リスニング統計サマリ（<paramref name="Scope"/> が <c>overall</c> の場合のみ出力）。</param>
/// <param name="Track">対象トラックのリスニング統計（<paramref name="Scope"/> が <c>track</c> の場合のみ出力）。</param>
[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1649:File name should match first type name", Justification = "カテゴリ単位の DTO 集約ファイル規約（MCPサーバ詳細設計書 5.1 準拠）")]
public sealed record GetListeningStatsResponse(
    string Scope,
    OverallListeningStatsSummaryDto? Summary = null,
    TrackListeningStatDto? Track = null);

/// <summary>
/// 全体のリスニング統計サマリを表す DTO です。
/// </summary>
/// <param name="TotalPlayCount">全楽曲の累計再生回数合計。</param>
/// <param name="TotalListeningSeconds">全楽曲の累計再生時間合計（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列（例: <c>12:34:56</c> または <c>42:15</c>）。</param>
/// <param name="RecordedTrackCount">再生履歴（再生回数 1 回以上）が記録されている楽曲数。</param>
/// <param name="PlayEventCount">日時毎の再生履歴イベント総件数。</param>
/// <param name="LastPlayedAt">直近の最終再生日時（未記録時は省略）。</param>
/// <param name="RecentTracks">直近再生された楽曲の概要一覧（最終再生日時降順、最大 10 件）。</param>
public sealed record OverallListeningStatsSummaryDto(
    int TotalPlayCount,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    int RecordedTrackCount,
    int PlayEventCount,
    DateTime? LastPlayedAt,
    IReadOnlyList<TrackListeningStatDto> RecentTracks);

/// <summary>
/// 楽曲単位のリスニング統計を表す DTO です。
/// </summary>
/// <param name="TrackId">ライブラリ照合済みの一意トラック ID（GUID、ライブラリ未登録時は省略）。</param>
/// <param name="Title">楽曲タイトル。</param>
/// <param name="Artist">アーティスト名。</param>
/// <param name="Album">アルバム名。</param>
/// <param name="FilePath">音声ファイルの絶対パス。</param>
/// <param name="PlayCount">累計再生回数。</param>
/// <param name="TotalListeningSeconds">累計再生時間（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列。</param>
/// <param name="LastPlayedAt">最終再生日時（未再生時は省略）。</param>
public sealed record TrackListeningStatDto(
    Guid? TrackId,
    string Title,
    string Artist,
    string Album,
    string FilePath,
    int PlayCount,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    DateTime? LastPlayedAt);

/// <summary>
/// <c>get_top_played_tracks</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="Scope">ランキング対象スコープ（<c>overall</c>: ライブラリ全体 / <c>album</c>: 指定アルバム内）。</param>
/// <param name="AlbumId">絞り込み対象のアルバム ID（<c>album</c> スコープ時のみ出力）。</param>
/// <param name="AlbumName">絞り込み対象のアルバム名（<c>album</c> スコープ時のみ出力）。</param>
/// <param name="Limit">適用された取得件数上限。</param>
/// <param name="Count">今回返却されたランキング件数。</param>
/// <param name="Tracks">累計再生回数降順のよく聴く曲ランキング一覧。</param>
public sealed record GetTopPlayedTracksResponse(
    string Scope,
    Guid? AlbumId,
    string? AlbumName,
    int Limit,
    int Count,
    IReadOnlyList<TopPlayedTrackDto> Tracks);

/// <summary>
/// よく聴く曲ランキングの 1 件分の DTO です。
/// </summary>
/// <param name="Rank">順位（1 始まり）。</param>
/// <param name="TrackId">ライブラリ照合済みの一意トラック ID（GUID、後続の再生・プレイリスト作成ツールへそのまま連携可能。ライブラリ未登録時は省略）。</param>
/// <param name="Title">楽曲タイトル。</param>
/// <param name="Artist">アーティスト名。</param>
/// <param name="Album">アルバム名。</param>
/// <param name="FilePath">音声ファイルの絶対パス。</param>
/// <param name="PlayCount">累計再生回数。</param>
/// <param name="TotalListeningSeconds">累計再生時間（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列。</param>
/// <param name="LastPlayedAt">最終再生日時（未記録時は省略）。</param>
public sealed record TopPlayedTrackDto(
    int Rank,
    Guid? TrackId,
    string Title,
    string Artist,
    string Album,
    string FilePath,
    int PlayCount,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    DateTime? LastPlayedAt);

/// <summary>
/// <c>get_library_stats</c> ツールの応答データ DTO です。
/// </summary>
/// <param name="Range">適用された期間プリセット名（例: <c>all</c>, <c>7d</c>, <c>30d</c>, <c>90d</c>, <c>365d</c>）。</param>
/// <param name="StartInclusive">集計期間の開始日時（含む、全期間時は省略）。</param>
/// <param name="EndExclusive">集計期間の終了日時（含まない、全期間時は省略）。</param>
/// <param name="Library">ライブラリ全体の構成・ジャンル分布・音質分布サマリ。</param>
/// <param name="Listening">指定期間内のリスニング統計サマリ・ランキング・傾向。</param>
public sealed record GetLibraryStatsResponse(
    string Range,
    DateTime? StartInclusive,
    DateTime? EndExclusive,
    LibraryCompositionDto Library,
    PeriodListeningStatsDto Listening);

/// <summary>
/// ライブラリ全体の楽曲構成・ジャンル分布・音質分布を表す DTO です。
/// </summary>
/// <param name="TotalTrackCount">ライブラリに登録されている総曲数。</param>
/// <param name="TotalAlbumCount">ライブラリ内の総アルバム数。</param>
/// <param name="TotalArtistCount">ライブラリ内のユニークアーティスト数。</param>
/// <param name="FavoriteTrackCount">お気に入り登録済みの曲数。</param>
/// <param name="TotalDurationSeconds">ライブラリ全曲の総再生時間（秒）。</param>
/// <param name="TotalDurationString">フォーマット済み総再生時間文字列。</param>
/// <param name="QualityDistribution">ハイレゾ・ロスレス・非可逆の音質分布集計。</param>
/// <param name="GenreDistribution">ジャンル別の曲数・構成比分布（曲数降順）。</param>
/// <param name="FormatDistribution">音声フォーマット別の曲数・構成比分布（曲数降順）。</param>
public sealed record LibraryCompositionDto(
    int TotalTrackCount,
    int TotalAlbumCount,
    int TotalArtistCount,
    int FavoriteTrackCount,
    double TotalDurationSeconds,
    string TotalDurationString,
    AudioQualityDistributionDto QualityDistribution,
    IReadOnlyList<GenreDistributionItemDto> GenreDistribution,
    IReadOnlyList<FormatDistributionItemDto> FormatDistribution);

/// <summary>
/// ライブラリの音質分布（ハイレゾ／標準ロスレス／その他）を表す DTO です。
/// </summary>
/// <param name="HiResTrackCount">ハイレゾ音源（<c>IsHiRes == true</c>）の曲数。</param>
/// <param name="LosslessTrackCount">標準ロスレス音源（<c>IsLossless == true</c> かつ <c>IsHiRes == false</c>）の曲数。</param>
/// <param name="StandardTrackCount">非可逆圧縮等の通常音源（<c>IsHiRes == false</c> かつ <c>IsLossless == false</c>）の曲数。</param>
/// <param name="HiResRatioPercent">全曲に対するハイレゾ音源の比率（0.0〜100.0）。</param>
/// <param name="LosslessOrHigherRatioPercent">全曲に対するロスレス以上（ハイレゾ＋標準ロスレス）の比率（0.0〜100.0）。</param>
public sealed record AudioQualityDistributionDto(
    int HiResTrackCount,
    int LosslessTrackCount,
    int StandardTrackCount,
    double HiResRatioPercent,
    double LosslessOrHigherRatioPercent);

/// <summary>
/// ジャンル分布の 1 項目を表す DTO です。
/// </summary>
/// <param name="Genre">ジャンル名（未設定時は <c>Unknown Genre</c>）。</param>
/// <param name="TrackCount">該当ジャンルの曲数。</param>
/// <param name="RatioPercent">全曲に対する構成比（0.0〜100.0）。</param>
public sealed record GenreDistributionItemDto(
    string Genre,
    int TrackCount,
    double RatioPercent);

/// <summary>
/// 音声フォーマット分布の 1 項目を表す DTO です。
/// </summary>
/// <param name="Format">音声フォーマット名（例: <c>FLAC</c>, <c>MP3</c>）。</param>
/// <param name="TrackCount">該当フォーマットの曲数。</param>
/// <param name="RatioPercent">全曲に対する構成比（0.0〜100.0）。</param>
public sealed record FormatDistributionItemDto(
    string Format,
    int TrackCount,
    double RatioPercent);

/// <summary>
/// 指定期間内のリスニング統計サマリ・ランキング・傾向を表す DTO です。
/// </summary>
/// <param name="HasData">対象期間内に 1 件以上の再生データが存在するかどうか。</param>
/// <param name="TotalPlayCount">対象期間内の総再生回数。</param>
/// <param name="DailyAverageListeningSeconds">対象期間内の日平均再生時間（秒）。</param>
/// <param name="DailyAverageListeningDurationString">フォーマット済み日平均再生時間文字列。</param>
/// <param name="TotalListeningSeconds">対象期間内の累計再生時間（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列。</param>
/// <param name="UniqueTrackCount">対象期間内に再生されたユニーク曲数。</param>
/// <param name="UniqueArtistCount">対象期間内に再生されたユニークアーティスト数。</param>
/// <param name="UniqueAlbumCount">対象期間内に再生されたユニークアルバム数。</param>
/// <param name="TopArtistName">対象期間内のトップアーティスト名（累計再生時間降順 → 再生回数降順で 1 位、データなし時は空文字）。</param>
/// <param name="TopArtistPlayCount">トップアーティストの再生回数。</param>
/// <param name="PeakHour">最も再生回数が多いピーク時間帯（0〜23、データなし時は省略）。</param>
/// <param name="PeakHourPlayCount">ピーク時間帯の再生回数。</param>
/// <param name="PeakDayOfWeek">最も再生回数が多いピーク曜日名（英語名、データなし時は省略）。</param>
/// <param name="PeakDayOfWeekPlayCount">ピーク曜日の再生回数。</param>
/// <param name="TopTracks">対象期間内のよく聴く曲ランキング（上位最大 10 件）。</param>
/// <param name="TopArtists">対象期間内のよく聴くアーティストランキング（上位最大 10 件）。</param>
/// <param name="TopAlbums">対象期間内のよく聴くアルバムランキング（上位最大 10 件）。</param>
public sealed record PeriodListeningStatsDto(
    bool HasData,
    int TotalPlayCount,
    double DailyAverageListeningSeconds,
    string DailyAverageListeningDurationString,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    int UniqueTrackCount,
    int UniqueArtistCount,
    int UniqueAlbumCount,
    string TopArtistName,
    int TopArtistPlayCount,
    int? PeakHour,
    int PeakHourPlayCount,
    string? PeakDayOfWeek,
    int PeakDayOfWeekPlayCount,
    IReadOnlyList<RankedTrackStatDto> TopTracks,
    IReadOnlyList<RankedArtistStatDto> TopArtists,
    IReadOnlyList<RankedAlbumStatDto> TopAlbums);

/// <summary>
/// 期間別よく聴く曲ランキングの 1 項目を表す DTO です。
/// </summary>
/// <param name="Rank">順位（1 始まり）。</param>
/// <param name="TrackId">ライブラリ照合済みの一意トラック ID（GUID、ライブラリ未登録時は省略）。</param>
/// <param name="Title">楽曲タイトル。</param>
/// <param name="Artist">アーティスト名。</param>
/// <param name="Album">アルバム名。</param>
/// <param name="FilePath">音声ファイルの絶対パス。</param>
/// <param name="PlayCount">期間内の再生回数。</param>
/// <param name="TotalListeningSeconds">期間内の累計再生時間（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列。</param>
/// <param name="LastPlayedAt">期間内の最終再生日時（未記録時は省略）。</param>
/// <param name="RatioPercent">1 位対比の比率（0.0〜100.0、累計再生時間基準・0 時間時は再生回数基準）。</param>
public sealed record RankedTrackStatDto(
    int Rank,
    Guid? TrackId,
    string Title,
    string Artist,
    string Album,
    string FilePath,
    int PlayCount,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    DateTime? LastPlayedAt,
    double RatioPercent);

/// <summary>
/// 期間別よく聴くアーティストランキングの 1 項目を表す DTO です。
/// </summary>
/// <param name="Rank">順位（1 始まり）。</param>
/// <param name="ArtistName">アーティスト名。</param>
/// <param name="PlayCount">期間内の再生回数。</param>
/// <param name="TotalListeningSeconds">期間内の累計再生時間（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列。</param>
/// <param name="UniqueTrackCount">再生されたユニーク曲数。</param>
/// <param name="RatioPercent">1 位対比の比率（0.0〜100.0、累計再生時間基準・0 時間時は再生回数基準）。</param>
public sealed record RankedArtistStatDto(
    int Rank,
    string ArtistName,
    int PlayCount,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    int UniqueTrackCount,
    double RatioPercent);

/// <summary>
/// 期間別よく聴くアルバムランキングの 1 項目を表す DTO です。
/// </summary>
/// <param name="Rank">順位（1 始まり）。</param>
/// <param name="AlbumTitle">アルバム名。</param>
/// <param name="ArtistName">アーティスト名。</param>
/// <param name="PlayCount">期間内の再生回数。</param>
/// <param name="TotalListeningSeconds">期間内の累計再生時間（秒）。</param>
/// <param name="TotalListeningDurationString">フォーマット済み累計再生時間文字列。</param>
/// <param name="UniqueTrackCount">再生されたユニーク曲数。</param>
/// <param name="RatioPercent">1 位対比の比率（0.0〜100.0、累計再生時間基準・0 時間時は再生回数基準）。</param>
public sealed record RankedAlbumStatDto(
    int Rank,
    string AlbumTitle,
    string ArtistName,
    int PlayCount,
    double TotalListeningSeconds,
    string TotalListeningDurationString,
    int UniqueTrackCount,
    double RatioPercent);

/// <summary>
/// 統計 DTO 共通のフォーマット補助メソッドを提供します。
/// </summary>
internal static class StatsDtoFormatting
{
    /// <summary>
    /// <see cref="TimeSpan"/> を <c>h:mm:ss</c>（1 時間以上）または <c>mm:ss</c>（1 時間未満）文字列へ整形します。
    /// </summary>
    /// <param name="duration">整形対象の再生時間。</param>
    /// <returns>整形済み再生時間文字列。</returns>
    public static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return "00:00";
        }

        if (duration.TotalHours >= 1)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{(int)duration.TotalHours}:{duration.Minutes:D2}:{duration.Seconds:D2}");
        }

        return duration.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// <see cref="DateTime.MinValue"/> を <see langword="null"/> へ正規化します。
    /// </summary>
    /// <param name="timestamp">正規化対象の日時。</param>
    /// <returns>有効日時または <see langword="null"/>。</returns>
    public static DateTime? NormalizeTimestamp(DateTime timestamp) =>
        timestamp == DateTime.MinValue ? null : timestamp;
}
