namespace AudioEffector.Application.Common;

/// <summary>
/// 外部デバイス内のディレクトリまたはファイルエントリを表します
/// </summary>
/// <param name="Name">表示名</param>
/// <param name="FullPath">デバイス上のフルパス</param>
/// <param name="IsFolder">フォルダである場合は <see langword="true"/></param>
public sealed record DeviceDirectoryEntry(string Name, string FullPath, bool IsFolder);
