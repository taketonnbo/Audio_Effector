using System;
using System.Globalization;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 「最近再生した曲」画面の 1 行分の表示用 ViewModel（解決済み <see cref="Track"/> と再生日時を保持）
/// </summary>
public sealed class RecentTrackItemViewModel
{
    /// <summary>
    /// 再生された楽曲の一意ID
    /// </summary>
    public TrackId TrackId => Track.Id;

    /// <summary>
    /// ライブラリまたはトラックリポジトリから解決された最新の楽曲エンティティ
    /// </summary>
    public Track Track { get; }

    /// <summary>
    /// 音声ファイルパス
    /// </summary>
    public string FilePath => Track.FilePath;

    /// <summary>
    /// 楽曲タイトル
    /// </summary>
    public string Title => Track.Title;

    /// <summary>
    /// アーティスト名
    /// </summary>
    public string Artist => Track.Artist;

    /// <summary>
    /// アルバム名
    /// </summary>
    public string Album => Track.Album;

    /// <summary>
    /// 再生時間
    /// </summary>
    public TimeSpan Duration => Track.Duration;

    /// <summary>
    /// 再生時間のフォーマット済み文字列
    /// </summary>
    public string DurationString => TrackDisplayFormatter.FormatDuration(Track.Duration);

    /// <summary>
    /// 再生日時（ローカル時刻）
    /// </summary>
    public DateTime PlayedAt { get; }

    /// <summary>
    /// 事前整形済みの再生日時表示文字列（yyyy/MM/dd HH:mm）
    /// </summary>
    public string PlayedAtDisplay { get; }

    /// <summary>
    /// <see cref="RecentTrackItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="track">解決済みの楽曲エンティティ</param>
    /// <param name="playedAt">再生日時</param>
    public RecentTrackItemViewModel(Track track, DateTime playedAt)
    {
        Track = track ?? throw new ArgumentNullException(nameof(track));
        PlayedAt = playedAt;
        PlayedAtDisplay = playedAt.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// ライブラリ上の最新トラックインスタンスへ差し替えた新しい表示アイテムを生成します
    /// </summary>
    /// <param name="libraryTrack">ライブラリ上の最新トラック</param>
    /// <returns>トラック参照を差し替えた新しい <see cref="RecentTrackItemViewModel"/></returns>
    public RecentTrackItemViewModel WithTrack(Track libraryTrack)
    {
        ArgumentNullException.ThrowIfNull(libraryTrack);
        return new RecentTrackItemViewModel(libraryTrack, PlayedAt);
    }
}
