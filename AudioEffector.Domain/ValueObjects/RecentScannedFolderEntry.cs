using System;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// 最近スキャンしたフォルダの履歴エントリを表す不変の値オブジェクト
/// </summary>
public sealed record RecentScannedFolderEntry
{
    private readonly FolderPath _path = FolderPath.Empty;

    /// <summary>
    /// スキャンされたフォルダのパス
    /// </summary>
    public FolderPath Path
    {
        get => _path;
        init => _path = value;
    }

    /// <summary>
    /// 最後にスキャンされた日時（UTC）
    /// </summary>
    public DateTime LastScannedAtUtc { get; init; }

    /// <summary>
    /// 空の <see cref="RecentScannedFolderEntry"/> を初期化します
    /// </summary>
    public RecentScannedFolderEntry()
    {
    }

    /// <summary>
    /// フォルダパスと最終スキャン日時を指定して <see cref="RecentScannedFolderEntry"/> を初期化します
    /// </summary>
    /// <param name="path">スキャンされたフォルダのパス</param>
    /// <param name="lastScannedAtUtc">最後にスキャンされた日時（UTC）</param>
    public RecentScannedFolderEntry(FolderPath path, DateTime lastScannedAtUtc)
    {
        Path = path;
        LastScannedAtUtc = lastScannedAtUtc;
    }
}
