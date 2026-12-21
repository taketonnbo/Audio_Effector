using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// アーティスト単位で集約されたアルバムおよび楽曲情報を保持する表示用グループモデル
/// </summary>
public sealed class ArtistGroup
{
    /// <summary>
    /// アーティスト名
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// 所属アルバム一覧
    /// </summary>
    public IReadOnlyList<AlbumItemViewModel> Albums { get; }

    /// <summary>
    /// 所属全楽曲一覧
    /// </summary>
    public IReadOnlyList<TrackItemViewModel> Tracks { get; }

    /// <summary>
    /// 1始まりの表示連番を付与した所属全楽曲一覧（UI仮想化リサイクリング時の連番不整合防止用）
    /// </summary>
    public IReadOnlyList<AllSongsTrackItem> DisplayTracks { get; }

    /// <summary>
    /// 所属アルバム数
    /// </summary>
    public int AlbumCount => Albums.Count;

    /// <summary>
    /// 所属楽曲数
    /// </summary>
    public int TrackCount => Tracks.Count;

    /// <summary>
    /// アバター／代表ジャケット読み込み用の楽曲ファイルパス
    /// </summary>
    public string RepresentativeTrackFilePath { get; }

    /// <summary>
    /// アルバム数・楽曲数のサマリー表示文字列（例: "4 アルバム • 68 曲"）
    /// </summary>
    public string SummaryText { get; }

    /// <summary>
    /// ArtistGroupを初期化します
    /// </summary>
    /// <param name="name">アーティスト名</param>
    /// <param name="albums">所属アルバム一覧</param>
    /// <param name="tracks">所属楽曲一覧</param>
    public ArtistGroup(string name, IReadOnlyList<AlbumItemViewModel> albums, IReadOnlyList<TrackItemViewModel> tracks)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "Unknown Artist" : name.Trim();
        Albums = albums ?? Array.Empty<AlbumItemViewModel>();
        Tracks = tracks ?? Array.Empty<TrackItemViewModel>();
        DisplayTracks = Tracks.Count == 0
            ? Array.Empty<AllSongsTrackItem>()
            : Tracks.Select((track, index) => new AllSongsTrackItem(index + 1, track)).ToArray();
        RepresentativeTrackFilePath = Tracks.FirstOrDefault(t => !t.FilePath.IsEmpty)?.FilePath.Value ?? string.Empty;
        SummaryText = string.Format(CultureInfo.InvariantCulture, "{0} アルバム • {1} 曲", AlbumCount, TrackCount);
    }
}
