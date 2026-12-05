using System.Collections.Generic;

namespace AudioEffector.Application.Common;

/// <summary>
/// 接続中の外部デバイス（リムーバブルドライブ・MTP 機器）の検出およびストレージクライアント解決を行うポートインターフェース
/// </summary>
public interface IDeviceStorageGateway
{
    /// <summary>
    /// 現在接続されているリムーバブルドライブおよび MTP デバイスの一覧を取得します
    /// </summary>
    /// <returns>検出された接続デバイス記述情報の一覧</returns>
    IReadOnlyList<ConnectedDeviceDescriptor> GetConnectedDevices();

    /// <summary>
    /// 指定された接続デバイスに対するストレージ操作クライアントを生成・解決します
    /// </summary>
    /// <param name="device">対象の接続デバイス記述情報</param>
    /// <returns>操作クライアント（解決できない場合は <see langword="null"/>）</returns>
    IDeviceStorageClient? CreateClient(ConnectedDeviceDescriptor device);
}
