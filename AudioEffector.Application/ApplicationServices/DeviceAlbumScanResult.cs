using System.Collections.Generic;
using AudioEffector.Domain.Entities.DataTransfer;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 接続機器内アルバム・トラック一覧取得結果モデル
/// </summary>
/// <param name="Albums">取得されたデバイスアルバム一覧</param>
/// <param name="Tracks">取得されたデバイストラック一覧</param>
public sealed record DeviceAlbumScanResult(
    IReadOnlyList<DeviceAlbum> Albums,
    IReadOnlyList<DeviceTrack> Tracks);
