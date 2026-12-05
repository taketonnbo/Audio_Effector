namespace AudioEffector.Application.Common;

/// <summary>
/// 接続された外部デバイスの接続方式を表します
/// </summary>
public enum ConnectedDeviceKind
{
    /// <summary>
    /// USB マスストレージなどのファイルシステムデバイス
    /// </summary>
    FileSystem,

    /// <summary>
    /// ポータブルオーディオプレーヤーなどの MTP デバイス
    /// </summary>
    Mtp
}
