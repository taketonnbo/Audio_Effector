using System;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 「すべての曲」・お気に入り・プレイリスト一覧における表示行（1始まりの連番と楽曲アイテム ViewModel の組）を表すレコード
/// </summary>
public record AllSongsTrackItem
{
    /// <summary>
    /// 現在の表示順における1始まりの連番
    /// </summary>
    public int DisplayNumber { get; }

    /// <summary>
    /// 対象楽曲の表示用 ViewModel
    /// </summary>
    public TrackItemViewModel Track { get; }

    /// <summary>
    /// 対象楽曲のドメインエンティティ
    /// </summary>
    public Track Model => Track.Model;

    /// <summary>
    /// AllSongsTrackItemを初期化します
    /// </summary>
    /// <param name="displayNumber">現在の表示順における1始まりの連番</param>
    /// <param name="track">対象楽曲の表示用 ViewModel</param>
    public AllSongsTrackItem(int displayNumber, TrackItemViewModel track)
    {
        DisplayNumber = displayNumber;
        Track = track ?? throw new ArgumentNullException(nameof(track));
    }

    /// <summary>
    /// ドメインエンティティから AllSongsTrackItem を初期化します
    /// </summary>
    /// <param name="displayNumber">現在の表示順における1始まりの連番</param>
    /// <param name="track">対象楽曲エンティティ</param>
    public AllSongsTrackItem(int displayNumber, Track track)
        : this(displayNumber, new TrackItemViewModel(track ?? throw new ArgumentNullException(nameof(track))))
    {
    }
}
