using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities.DataTransfer;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 接続機器内の楽曲またはアルバム削除リクエストモデル
/// </summary>
/// <param name="DeviceClient">対象デバイスクライアント（省略時は既定ゲートウェイ経由で削除）</param>
/// <param name="DeviceFilePath">削除対象のトラックファイルパス（トラック削除時に指定）</param>
/// <param name="Album">削除対象のデバイスアルバム（アルバム単位削除時に指定）</param>
/// <param name="DeviceRootPath">境界検証用のデバイスルートパス（指定時はルート配下以外への削除を拒否）</param>
public sealed record DeviceContentDeleteRequest(
    IDeviceStorageClient? DeviceClient = null,
    string? DeviceFilePath = null,
    DeviceAlbum? Album = null,
    string? DeviceRootPath = null);
