using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// ライブラリ参照パス・クイックアクセス・最近のスキャン履歴に関する不変の設定値オブジェクト
/// </summary>
public sealed record LibrarySettings
{
    /// <summary>
    /// 最近スキャンしたフォルダ履歴の最大保持件数
    /// </summary>
    public const int MaxRecentScannedFolders = 10;

    /// <summary>
    /// 既定値で構成された共有インスタンス
    /// </summary>
    public static LibrarySettings Default { get; } = new();

    private readonly FolderPath? _lastLibraryPath;
    private readonly IReadOnlyList<QuickAccessFolderEntry> _quickAccessFolders = Array.Empty<QuickAccessFolderEntry>();
    private readonly IReadOnlyList<RecentScannedFolderEntry> _recentScannedFolders = Array.Empty<RecentScannedFolderEntry>();

    /// <summary>
    /// 最後に開いていたライブラリのフォルダパス（未設定時は null）
    /// </summary>
    public FolderPath? LastLibraryPath
    {
        get => _lastLibraryPath;
        init => _lastLibraryPath = value is { IsEmpty: false } path ? path : null;
    }

    /// <summary>
    /// フォルダ管理画面に登録されたクイックアクセスフォルダの読み取り専用一覧
    /// </summary>
    public IReadOnlyList<QuickAccessFolderEntry> QuickAccessFolders
    {
        get => _quickAccessFolders;
        init => _quickAccessFolders = NormalizeQuickAccessFolders(value);
    }

    /// <summary>
    /// 最近スキャンしたフォルダの読み取り専用履歴一覧（新しい順、最大 <see cref="MaxRecentScannedFolders"/> 件）
    /// </summary>
    public IReadOnlyList<RecentScannedFolderEntry> RecentScannedFolders
    {
        get => _recentScannedFolders;
        init => _recentScannedFolders = NormalizeRecentScannedFolders(value);
    }

    /// <summary>
    /// 再スキャン時に更新日時が変更された既存ファイルのメタデータを再解析するかどうか
    /// </summary>
    public bool DetectMetadataChangesOnRescan { get; init; }

    /// <summary>
    /// 最後に開いたライブラリパスを更新した新しい <see cref="LibrarySettings"/> を返します
    /// </summary>
    /// <param name="lastLibraryPath">新しいライブラリフォルダパス</param>
    /// <returns>更新された <see cref="LibrarySettings"/></returns>
    public LibrarySettings WithLastLibraryPath(FolderPath? lastLibraryPath) =>
        this with { LastLibraryPath = lastLibraryPath };

    /// <summary>
    /// パス文字列から最後に開いたライブラリパスを更新した新しい <see cref="LibrarySettings"/> を返します
    /// </summary>
    /// <param name="lastLibraryPath">新しいライブラリフォルダパス文字列</param>
    /// <returns>更新された <see cref="LibrarySettings"/></returns>
    public LibrarySettings WithLastLibraryPath(string? lastLibraryPath) =>
        this with { LastLibraryPath = FolderPath.TryCreate(lastLibraryPath) };

    /// <summary>
    /// クイックアクセスフォルダ一覧を更新した新しい <see cref="LibrarySettings"/> を返します
    /// </summary>
    /// <param name="folders">新しいクイックアクセスフォルダ一覧</param>
    /// <returns>更新された <see cref="LibrarySettings"/></returns>
    public LibrarySettings WithQuickAccessFolders(IEnumerable<QuickAccessFolderEntry>? folders) =>
        this with { QuickAccessFolders = NormalizeQuickAccessFolders(folders) };

    /// <summary>
    /// 最近スキャンしたフォルダ履歴一覧を更新した新しい <see cref="LibrarySettings"/> を返します
    /// </summary>
    /// <param name="folders">新しいスキャン履歴一覧</param>
    /// <returns>更新された <see cref="LibrarySettings"/></returns>
    public LibrarySettings WithRecentScannedFolders(IEnumerable<RecentScannedFolderEntry>? folders) =>
        this with { RecentScannedFolders = NormalizeRecentScannedFolders(folders) };

    /// <summary>
    /// 再スキャン時のメタデータ変更検知設定を更新した新しい <see cref="LibrarySettings"/> を返します
    /// </summary>
    /// <param name="detect">有効にする場合は true</param>
    /// <returns>更新された <see cref="LibrarySettings"/></returns>
    public LibrarySettings WithDetectMetadataChangesOnRescan(bool detect) =>
        this with { DetectMetadataChangesOnRescan = detect };

    /// <inheritdoc />
    public bool Equals(LibrarySettings? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null)
        {
            return false;
        }

        return LastLibraryPath == other.LastLibraryPath
            && DetectMetadataChangesOnRescan == other.DetectMetadataChangesOnRescan
            && QuickAccessFolders.SequenceEqual(other.QuickAccessFolders)
            && RecentScannedFolders.SequenceEqual(other.RecentScannedFolders);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(LastLibraryPath);
        hash.Add(DetectMetadataChangesOnRescan);
        foreach (var entry in QuickAccessFolders)
        {
            hash.Add(entry);
        }

        foreach (var entry in RecentScannedFolders)
        {
            hash.Add(entry);
        }

        return hash.ToHashCode();
    }

    private static IReadOnlyList<QuickAccessFolderEntry> NormalizeQuickAccessFolders(
        IEnumerable<QuickAccessFolderEntry>? source)
    {
        if (source is null)
        {
            return Array.Empty<QuickAccessFolderEntry>();
        }

        var result = new List<QuickAccessFolderEntry>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in source)
        {
            if (entry is null || entry.Path.IsEmpty || !seenPaths.Add(entry.Path.Value))
            {
                continue;
            }

            string trimmedName = entry.Name?.Trim() ?? string.Empty;
            result.Add(new QuickAccessFolderEntry(
                string.IsNullOrEmpty(trimmedName)
                    ? entry.Path.FolderName
                    : trimmedName,
                entry.Path));
        }

        return result.Count == 0
            ? Array.Empty<QuickAccessFolderEntry>()
            : new ReadOnlyCollection<QuickAccessFolderEntry>(result);
    }

    private static IReadOnlyList<RecentScannedFolderEntry> NormalizeRecentScannedFolders(
        IEnumerable<RecentScannedFolderEntry>? source)
    {
        if (source is null)
        {
            return Array.Empty<RecentScannedFolderEntry>();
        }

        var result = new List<RecentScannedFolderEntry>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in source)
        {
            if (entry is null || entry.Path.IsEmpty || !seenPaths.Add(entry.Path.Value))
            {
                continue;
            }

            result.Add(new RecentScannedFolderEntry(entry.Path, entry.LastScannedAtUtc));

            if (result.Count >= MaxRecentScannedFolders)
            {
                break;
            }
        }

        return result.Count == 0
            ? Array.Empty<RecentScannedFolderEntry>()
            : new ReadOnlyCollection<RecentScannedFolderEntry>(result);
    }
}
