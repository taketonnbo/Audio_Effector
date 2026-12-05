using System;
using System.Collections.Generic;

namespace AudioEffector.Domain.Entities.DataTransfer;

/// <summary>
/// ポータブルデバイス（MTP）上のアルバムフォルダ情報を表すドメインエンティティ
/// </summary>
public class DeviceAlbum : IEquatable<DeviceAlbum>
{
    private readonly List<DeviceTrack> _tracks = new();

    /// <summary>
    /// アルバムタイトル
    /// </summary>
    public string Title { get; private set; }

    /// <summary>
    /// アーティスト名
    /// </summary>
    public string Artist { get; private set; }

    /// <summary>
    /// デバイス上のアルバムフォルダパス
    /// </summary>
    public string Path { get; private set; }

    /// <summary>
    /// アルバムに含まれるデバイストラック一覧（読み取り専用）
    /// </summary>
    public IReadOnlyList<DeviceTrack> Tracks => _tracks;

    /// <summary>
    /// DeviceAlbumを初期化します
    /// </summary>
    /// <param name="title">アルバムタイトル</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="path">デバイス上のフォルダパス</param>
    /// <param name="tracks">初期収録トラック一覧（任意）</param>
    public DeviceAlbum(string title, string artist, string path, IEnumerable<DeviceTrack>? tracks = null)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "Unknown Album" : title.Trim();
        Artist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();
        Path = path ?? string.Empty;

        if (tracks != null)
        {
            AddTracks(tracks);
        }
    }

    /// <summary>
    /// アルバムのアーティスト名を更新します（複数フォルダ結合時の Various Artists 化等）
    /// </summary>
    /// <param name="artist">新しいアーティスト名</param>
    public void UpdateArtist(string artist)
    {
        Artist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();
    }

    /// <summary>
    /// デバイストラックを 1 件追加します
    /// </summary>
    /// <param name="track">追加するデバイストラック</param>
    public void AddTrack(DeviceTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        _tracks.Add(track);
    }

    /// <summary>
    /// デバイストラックを複数件追加します
    /// </summary>
    /// <param name="tracks">追加するデバイストラック一覧</param>
    public void AddTracks(IEnumerable<DeviceTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        foreach (var track in tracks)
        {
            AddTrack(track);
        }
    }

    /// <summary>
    /// 指定されたデバイストラックをアルバムから削除します
    /// </summary>
    /// <param name="track">削除対象のデバイストラック</param>
    /// <returns>削除できた場合は true、見つからない場合は false</returns>
    public bool RemoveTrack(DeviceTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        return _tracks.Remove(track);
    }

    /// <summary>
    /// アルバムに含まれるトラック一覧を指定された順序の新しい一覧で置き換えます
    /// </summary>
    /// <param name="tracks">置き換え後のトラック一覧</param>
    public void ReplaceTracks(IEnumerable<DeviceTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var nextTracks = new List<DeviceTrack>();
        foreach (var track in tracks)
        {
            ArgumentNullException.ThrowIfNull(track);
            nextTracks.Add(track);
        }

        _tracks.Clear();
        _tracks.AddRange(nextTracks);
    }

    /// <summary>
    /// 同一性判定（フォルダパスで比較）
    /// </summary>
    /// <param name="other">比較対象のDeviceAlbum</param>
    /// <returns>同一の場合はtrue、それ以外はfalse</returns>
    public bool Equals(DeviceAlbum? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// オブジェクト等価性判定
    /// </summary>
    /// <param name="obj">比較対象オブジェクト</param>
    /// <returns>等価な場合はtrue</returns>
    public override bool Equals(object? obj) => Equals(obj as DeviceAlbum);

    /// <summary>
    /// ハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Path);

    /// <summary>
    /// 文字列形式に変換します
    /// </summary>
    /// <returns>アルバム情報の文字列</returns>
    public override string ToString() => $"{Artist} - {Title} ({Path})";
}
