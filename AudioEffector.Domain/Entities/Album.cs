using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// アルバム（所属する楽曲の集約）を表すドメインエンティティ
/// </summary>
public class Album : IEquatable<Album>
{
    private readonly List<Track> _tracks = new();
    private string _title = string.Empty;
    private string _artist = string.Empty;
    private uint _year;

    /// <summary>
    /// アルバムを一意に識別するID
    /// </summary>
    public AlbumId Id { get; }

    /// <summary>
    /// アルバム名（Titleプロパティの別名）
    /// </summary>
    public string Name
    {
        get => _title;
        set => Title = value;
    }

    /// <summary>
    /// アルバムのタイトル
    /// </summary>
    public string Title
    {
        get => _title;
        set => _title = value ?? string.Empty;
    }

    /// <summary>
    /// アルバムアーティスト名
    /// </summary>
    public string Artist
    {
        get => _artist;
        set => _artist = value ?? string.Empty;
    }

    /// <summary>
    /// リリース年
    /// </summary>
    public uint Year
    {
        get => _year;
        set => _year = value;
    }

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
    /// デフォルトコンストラクタ
    /// </summary>
    public Album()
    {
        Id = AlbumId.New();
    }

    /// <summary>
    /// アルバムエンティティを初期化します
    /// </summary>
    /// <param name="name">アルバム名</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="year">リリース年</param>
    /// <param name="tracks">トラックコレクション</param>
    /// <param name="id">アルバムID（未指定時は新規GUIDを採番）</param>
    public Album(string name, string artist, uint year = 0, IEnumerable<Track>? tracks = null, AlbumId? id = null)
    {
        Id = id ?? AlbumId.New();
        _title = string.IsNullOrWhiteSpace(name) ? "Unknown Album" : name.Trim();
        _artist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();
        _year = year;
        if (tracks is not null)
        {
            foreach (var track in tracks)
            {
                if (track is not null)
                {
                    _tracks.Add(track);
                }
            }
        }
    }

    /// <summary>
    /// トラックを追加します
    /// </summary>
    /// <param name="track">追加対象のトラック</param>
    public void AddTrack(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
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
    /// 収録トラック一覧を指定されたコレクションで一括置換します
    /// </summary>
    /// <param name="tracks">新しい収録トラック一覧</param>
    public void ReplaceTracks(IEnumerable<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        _tracks.Clear();
        foreach (var track in tracks)
        {
            ArgumentNullException.ThrowIfNull(track);
            _tracks.Add(track);
        }
    }

    /// <summary>
    /// 収録トラックをすべて削除します
    /// </summary>
    public void ClearTracks()
    {
        _tracks.Clear();
    }

    #region Equality Members
    /// <summary>
    /// 指定されたアルバムと等価であるかを判定します
    /// </summary>
    /// <param name="other">比較対象のアルバム</param>
    /// <returns>等価な場合はtrue、それ以外はfalse</returns>
    public bool Equals(Album? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Id.Equals(other.Id);
    }

    /// <summary>
    /// 指定されたオブジェクトと等価であるかを判定します
    /// </summary>
    /// <param name="obj">比較対象のオブジェクト</param>
    /// <returns>等価な場合はtrue、それ以外はfalse</returns>
    public override bool Equals(object? obj) => Equals(obj as Album);

    /// <summary>
    /// アルバムのハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => Id.GetHashCode();

    /// <summary>
    /// アルバムの文字列表現を取得します
    /// </summary>
    /// <returns>アーティスト名とアルバム名およびトラック数</returns>
    public override string ToString() => $"{Artist} - {Name} ({TrackCount} tracks)";
    #endregion
}
