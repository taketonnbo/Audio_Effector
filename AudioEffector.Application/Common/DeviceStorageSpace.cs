namespace AudioEffector.Application.Common;

/// <summary>
/// 外部デバイスの総容量および空き容量情報を表します
/// </summary>
/// <param name="HasInfo">容量情報を正常に取得できた場合は <see langword="true"/></param>
/// <param name="TotalBytes">総容量（バイト）</param>
/// <param name="FreeBytes">空き容量（バイト）</param>
public readonly record struct DeviceStorageSpace(bool HasInfo, long TotalBytes, long FreeBytes)
{
    /// <summary>
    /// 容量情報が未取得であることを表す既定インスタンス
    /// </summary>
    public static DeviceStorageSpace Empty => new(false, 0L, 0L);
}
