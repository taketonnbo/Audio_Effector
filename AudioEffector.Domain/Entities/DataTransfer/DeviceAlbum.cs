using System;
using System.Collections.Generic;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities.DataTransfer;

/// <summary>
/// ポータブルデバイス（MTP / USB）上のアルバムフォルダ情報を表すドメインエンティティ
/// </summary>
public class DeviceAlbum : Entity<DevicePath>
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
    /// デバイス上のアルバムフォルダパス（<see cref="Entity{TId}.Id"/> への委譲プロパティ）
    /// </summary>
    public DevicePath Path => Id;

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
    public DeviceAlbum(string title, string artist, DevicePath path, IEnumerable<DeviceTrack>? tracks = null)
        : base(path)
    {
        Title = string.IsNullOrWhiteSpace(title) ? "Unknown Album" : title.Trim();
        Artist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();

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
    /// デバイストラックを 1 件追加します（同一パスのトラックが既に含まれる場合は重複追加しません）
    /// </summary>
    /// <param name="track">追加するデバイストラック</param>
    public void AddTrack(DeviceTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (_tracks.Contains(track))
        {
            return;
        }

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
    /// アルバムに含まれるトラック一覧を指定された順序の新しい一覧で置き換えます（重複トラックは先勝ちで除外）
    /// </summary>
    /// <param name="tracks">置き換え後のトラック一覧</param>
    public void ReplaceTracks(IEnumerable<DeviceTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var nextTracks = new List<DeviceTrack>();
        var seenPaths = new HashSet<DevicePath>();
        foreach (var track in tracks)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (seenPaths.Add(track.Path))
            {
                nextTracks.Add(track);
            }
        }

        _tracks.Clear();
        _tracks.AddRange(nextTracks);
    }

    /// <summary>
    /// 文字列形式に変換します
    /// </summary>
    /// <returns>アルバム情報の文字列</returns>
    public override string ToString() => $"{Artist} - {Title} ({Path})";
}
