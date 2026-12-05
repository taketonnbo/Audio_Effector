using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 最近スキャンしたフォルダの履歴エントリ
/// </summary>
public class RecentScannedFolderEntry
{
    /// <summary>
    /// スキャンされたフォルダのパス
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// 最後にスキャンされた日時（UTC）
    /// </summary>
    public DateTime LastScannedAtUtc { get; set; }

    /// <summary>
    /// 現在のインスタンスの複製を生成します
    /// </summary>
    /// <returns>複製された <see cref="RecentScannedFolderEntry"/></returns>
    public RecentScannedFolderEntry Clone() => new()
    {
        Path = FolderPath.Normalize(Path),
        LastScannedAtUtc = LastScannedAtUtc,
    };
}
