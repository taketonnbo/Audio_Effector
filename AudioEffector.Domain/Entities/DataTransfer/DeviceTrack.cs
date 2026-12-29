using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities.DataTransfer;

/// <summary>
/// ポータブルデバイス（MTP / USB）上の楽曲ファイル情報を表す不変ドメインエンティティ
/// </summary>
public class DeviceTrack : Entity<DevicePath>
{
    /// <summary>
    /// 楽曲タイトル
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// アーティスト名
    /// </summary>
    public string Artist { get; }

    /// <summary>
    /// アルバム名
    /// </summary>
    public string Album { get; }

    /// <summary>
    /// デバイス上のファイルパス（<see cref="Entity{TId}.Id"/> への委譲プロパティ）
    /// </summary>
    public DevicePath Path => Id;

    /// <summary>
    /// ファイルサイズ（バイト）
    /// </summary>
    public long FileSizeBytes { get; }

    /// <summary>
    /// DeviceTrackを初期化します
    /// </summary>
    /// <param name="title">楽曲タイトル</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="album">アルバム名</param>
    /// <param name="path">デバイス上のファイルパス</param>
    /// <param name="fileSizeBytes">ファイルサイズ（バイト）</param>
    public DeviceTrack(string title, string artist, string album, DevicePath path, long fileSizeBytes = 0)
        : base(path)
    {
        Title = string.IsNullOrWhiteSpace(title) ? path.FileName : title.Trim();
        Artist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();
        Album = string.IsNullOrWhiteSpace(album) ? "Unknown Album" : album.Trim();
        FileSizeBytes = Math.Max(0, fileSizeBytes);
    }

    /// <summary>
    /// 文字列形式に変換します
    /// </summary>
    /// <returns>トラック情報の文字列</returns>
    public override string ToString() => $"{Artist} - {Title} ({Path})";
}
