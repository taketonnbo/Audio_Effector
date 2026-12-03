using System;
using System.Globalization;
using System.Text.Json.Serialization;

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
    /// 画面表示用のフォルダ名（フォルダ末尾名）を取得します
    /// </summary>
    [JsonIgnore]
    public string DisplayName => QuickAccessFolderEntry.GetFallbackFolderName(Path);

    /// <summary>
    /// ローカル時刻へ変換した最終スキャン日時文字列（未設定時は空文字）を取得します
    /// </summary>
    [JsonIgnore]
    public string FormattedLastScannedAt => LastScannedAtUtc == default
        ? string.Empty
        : LastScannedAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// 現在のインスタンスの複製を生成します
    /// </summary>
    /// <returns>複製された <see cref="RecentScannedFolderEntry"/></returns>
    public RecentScannedFolderEntry Clone() => new()
    {
        Path = QuickAccessFolderEntry.NormalizeFolderPath(Path),
        LastScannedAtUtc = LastScannedAtUtc,
    };
}
