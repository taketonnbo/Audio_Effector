namespace AudioEffector.Application.Common;

/// <summary>
/// 検出された接続デバイスの記述情報を表します
/// </summary>
public sealed class ConnectedDeviceDescriptor
{
    /// <summary>
    /// 既定転送先フォルダ記憶用の機器識別子を取得します
    /// </summary>
    public string DeviceKey { get; }

    /// <summary>
    /// 表示用のデバイス名を取得します
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// デバイスの接続方式を取得します
    /// </summary>
    public ConnectedDeviceKind Kind { get; }

    /// <summary>
    /// デバイスのルートパスを取得します
    /// </summary>
    public string RootPath { get; }

    /// <summary>
    /// 初期検出時に取得できたストレージ容量情報を取得します
    /// </summary>
    public DeviceStorageSpace StorageSpace { get; }

    /// <summary>
    /// インフラ層固有のデバイスハンドル参照を取得します（任意・互換維持用）
    /// </summary>
    public object? NativeHandle { get; }

    /// <summary>
    /// <see cref="ConnectedDeviceDescriptor"/> のインスタンスを初期化します
    /// </summary>
    /// <param name="deviceKey">機器識別子</param>
    /// <param name="name">表示用デバイス名</param>
    /// <param name="kind">デバイス接続方式</param>
    /// <param name="rootPath">ルートパス</param>
    /// <param name="storageSpace">ストレージ容量情報</param>
    /// <param name="nativeHandle">インフラ層固有のハンドル（任意）</param>
    public ConnectedDeviceDescriptor(
        string deviceKey,
        string name,
        ConnectedDeviceKind kind,
        string rootPath,
        DeviceStorageSpace storageSpace = default,
        object? nativeHandle = null)
    {
        DeviceKey = deviceKey ?? string.Empty;
        Name = name ?? string.Empty;
        Kind = kind;
        RootPath = rootPath ?? string.Empty;
        StorageSpace = storageSpace;
        NativeHandle = nativeHandle;
    }
}
