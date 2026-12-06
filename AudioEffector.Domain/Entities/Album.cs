using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// アルバム（同一作品に属する楽曲群のまとめ）を表すドメインエンティティ。
/// 独立した永続化リポジトリは持たず、<see cref="Track"/> 群から
/// <see cref="Services.AlbumGroupingResolver"/> によって導出される読み取り寄りのドメインモデルです。
/// </summary>
public class Album : Entity<AlbumId>
{
    private readonly List<Track> _tracks = new();
    private string _title;
    private string _artist;
    private uint _year;

    /// <summary>
    /// アルバム名（<see cref="Title"/> プロパティの別名）
    /// </summary>
    public string Name => _title;

    /// <summary>
    /// アルバムのタイトル
    /// </summary>
    public string Title => _title;

    /// <summary>
    /// アルバムアーティスト名
    /// </summary>
    public string Artist => _artist;

    /// <summary>
    /// リリース年
    /// </summary>
    public uint Year => _year;

    /// <summary>
    /// アルバムに含まれるトラックの読み取り専用コレクション
    /// </summary>
    public IReadOnlyList<Track> Tracks => _tracks.AsReadOnly();

    /// <summary>
    /// トラック数
    /// </summary>
    public int TrackCount => _tracks.Count;

    /// <summary>
    /// アルバムの総再生時間
    /// </summary>
    public TimeSpan TotalDuration => _tracks.Aggregate(TimeSpan.Zero, (sum, track) => sum + track.Duration);

    /// <summary>
    /// アルバムに含まれる全トラックのファイルサイズ合計（バイト）
    /// </summary>
    public long TotalFileSizeBytes => _tracks.Sum(t => t.FileSizeBytes ?? 0L);

    /// <summary>
    /// ハイレゾ楽曲が含まれているかどうか
    /// </summary>
    public bool ContainsHiRes => _tracks.Any(t => t.IsHiRes);

    /// <summary>
    /// 可逆圧縮楽曲が含まれているかどうか
    /// </summary>
    public bool ContainsLossless => _tracks.Any(t => t.IsLossless);

    /// <summary>
    /// アルバムエンティティを初期化します
    /// </summary>
    /// <param name="name">アルバム名</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="year">リリース年</param>
    /// <param name="tracks">トラックコレクション（重複トラックは先勝ちで除外）</param>
    /// <param name="id">アルバムID（未指定時は新規GUIDを採番）</param>
    public Album(string name, string artist, uint year = 0, IEnumerable<Track>? tracks = null, AlbumId? id = null)
        : base(id ?? AlbumId.New())
    {
        _title = NormalizeTitle(name);
        _artist = NormalizeArtist(artist);
        _year = year;
        if (tracks is not null)
        {
            foreach (var track in tracks)
            {
                if (track is not null && !_tracks.Contains(track))
                {
                    _tracks.Add(track);
                }
            }
        }
    }

    /// <summary>
    /// アルバムのメタデータ（タイトル・アーティスト・リリース年）を正規化して更新します
    /// </summary>
    /// <param name="title">新しいアルバムタイトル</param>
    /// <param name="artist">新しいアルバムアーティスト名</param>
    /// <param name="year">新しいリリース年</param>
    public void UpdateMetadata(string title, string artist, uint year)
    {
        _title = NormalizeTitle(title);
        _artist = NormalizeArtist(artist);
        _year = year;
    }

    /// <summary>
    /// トラックを追加します（同一 TrackId のトラックが既に含まれる場合は重複追加しません）
    /// </summary>
    /// <param name="track">追加対象のトラック</param>
    public void AddTrack(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (_tracks.Contains(track))
        {
            return;
        }

        _tracks.Add(track);
    }

    /// <summary>
    /// トラックを削除します
    /// </summary>
    /// <param name="track">削除対象のトラック</param>
    /// <returns>削除に成功した場合はtrue、それ以外はfalse</returns>
    public bool RemoveTrack(Track track)
    {
        if (track is null) return false;
        return _tracks.Remove(track);
    }

    /// <summary>
    /// 収録トラック一覧を指定されたコレクションで一括置換します（重複トラックは先勝ちで除外）
    /// </summary>
    /// <param name="tracks">新しい収録トラック一覧</param>
    public void ReplaceTracks(IEnumerable<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var nextTracks = new List<Track>();
        var seenIds = new HashSet<TrackId>();
        foreach (var track in tracks)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (seenIds.Add(track.Id))
            {
                nextTracks.Add(track);
            }
        }

        _tracks.Clear();
        _tracks.AddRange(nextTracks);
    }

    /// <summary>
    /// 収録トラックをすべて削除します
    /// </summary>
    public void ClearTracks()
    {
        _tracks.Clear();
    }

    private static string NormalizeTitle(string? title) =>
        string.IsNullOrWhiteSpace(title) ? "Unknown Album" : title.Trim();

    private static string NormalizeArtist(string? artist) =>
        string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();

    /// <summary>
    /// アルバムの文字列表現を取得します
    /// </summary>
    /// <returns>アーティスト名とアルバム名およびトラック数</returns>
    public override string ToString() => $"{Artist} - {Name} ({TrackCount} tracks)";
}
