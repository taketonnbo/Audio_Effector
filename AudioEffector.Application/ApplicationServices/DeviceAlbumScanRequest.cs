using System.Collections.Generic;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 接続機器内アルバム・トラック一覧取得リクエストモデル
/// </summary>
/// <param name="DeviceClient">対象デバイスクライアント（省略時は既定ゲートウェイ経由で取得）</param>
/// <param name="BasePath">走査開始ディレクトリパス（<paramref name="DeviceClient"/> 指定時に使用）</param>
/// <param name="PcAlbums">トラック番号参照用の PC 側アルバム一覧（任意）</param>
public sealed record DeviceAlbumScanRequest(
    IDeviceStorageClient? DeviceClient = null,
    string? BasePath = null,
    IReadOnlyList<Album>? PcAlbums = null);
