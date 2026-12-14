using System;
using System.Collections.Generic;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// ユーザー作成プレイリストを表すドメインエンティティ
/// </summary>
public class UserPlaylist : Entity<PlaylistId>
{
    /// <summary>
    /// プレイリスト名の最大文字数
    /// </summary>
    public const int MaxNameLength = 100;

    private readonly List<TrackId> _trackIds;

    /// <summary>
    /// プレイリスト名
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// プレイリストに含まれるトラックIDのコレクション（順序保持）
    /// </summary>
    public IReadOnlyList<TrackId> TrackIds => _trackIds.AsReadOnly();

    /// <summary>
    /// トラック数
    /// </summary>
    public int TrackCount => _trackIds.Count;

    /// <summary>
    /// 作成日時
    /// </summary>
    public DateTime CreatedAt { get; }

    /// <summary>
    /// 最終更新日時
    /// </summary>
    public DateTime UpdatedAt { get; private set; }

    /// <summary>
    /// デフォルトコンストラクタ（オブジェクト初期化子・JSONデシリアライズ用）
    /// </summary>
    public UserPlaylist() : this(PlaylistId.New(), "New Playlist")
    {
    }

    /// <summary>
    /// プレイリストエンティティを初期化します
    /// </summary>
    /// <param name="id">プレイリストID</param>
    /// <param name="name">プレイリスト名</param>
    /// <param name="trackIds">初期トラックIDコレクション</param>
    /// <param name="createdAt">作成日時（未指定時は現在日時）</param>
    /// <param name="updatedAt">更新日時（未指定時は現在日時）</param>
    public UserPlaylist(
        PlaylistId id,
        string name,
        IEnumerable<TrackId>? trackIds = null,
        DateTime? createdAt = null,
        DateTime? updatedAt = null)
        : base(id)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            Name = "New Playlist";
        }
        else
        {
            Name = ValidateAndNormalizeName(name, nameof(name));
        }

        _trackIds = trackIds != null ? new List<TrackId>(trackIds) : [];
        CreatedAt = createdAt ?? DateTime.UtcNow;
        UpdatedAt = updatedAt ?? DateTime.UtcNow;
    }

    /// <summary>
    /// プレイリスト名を変更します
    /// </summary>
    /// <param name="newName">新しいプレイリスト名</param>
    public void Rename(string newName)
    {
        Name = ValidateAndNormalizeName(newName, nameof(newName));
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// 最終更新日時を更新します
    /// </summary>
    /// <param name="updatedAt">設定する更新日時（未指定時は現在 UTC 時刻）</param>
    public void TouchUpdatedAt(DateTime? updatedAt = null)
    {
        UpdatedAt = updatedAt ?? DateTime.UtcNow;
    }

    /// <summary>
    /// 永続化失敗時のロールバック用にプレイリスト名と最終更新日時を復元します
    /// </summary>
    /// <param name="name">復元するプレイリスト名</param>
    /// <param name="updatedAt">復元する最終更新日時</param>
    public void RestoreMetadata(string name, DateTime updatedAt)
    {
        Name = ValidateAndNormalizeName(name, nameof(name));
        UpdatedAt = updatedAt;
    }

    private static string ValidateAndNormalizeName(string name, string paramName)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("プレイリスト名を空にすることはできません", paramName);
        }

        string trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new ArgumentException($"プレイリスト名は {MaxNameLength} 文字以内で指定してください", paramName);
        }

        return trimmed;
    }

    /// <summary>
    /// プレイリストの末尾にトラックIDを追加します
    /// </summary>
    /// <param name="trackId">追加対象のトラックID</param>
    public void AddTrack(TrackId trackId)
    {
        _trackIds.Add(trackId);
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// プレイリストの指定位置にトラックIDを挿入します
    /// </summary>
    /// <param name="index">挿入位置インデックス</param>
    /// <param name="trackId">挿入対象のトラックID</param>
    public void InsertTrack(int index, TrackId trackId)
    {
        var clampedIndex = Math.Clamp(index, 0, _trackIds.Count);
        _trackIds.Insert(clampedIndex, trackId);
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// プレイリストから指定されたトラックIDを削除します（最初に見つかった1件）
    /// </summary>
    /// <param name="trackId">削除対象のトラックID</param>
    /// <returns>削除された場合はtrue、見つからなかった場合はfalse</returns>
    public bool RemoveTrack(TrackId trackId)
    {
        var removed = _trackIds.Remove(trackId);
        if (removed)
        {
            UpdatedAt = DateTime.UtcNow;
        }

        return removed;
    }

    /// <summary>
    /// プレイリストの指定インデックスのトラックを削除します
    /// </summary>
    /// <param name="index">削除対象のインデックス</param>
    /// <returns>削除された場合はtrue</returns>
    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= _trackIds.Count) return false;

        _trackIds.RemoveAt(index);
        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// プレイリスト内のトラック順序を並び替えます
    /// </summary>
    /// <param name="oldIndex">移動元のインデックス</param>
    /// <param name="newIndex">移動先のインデックス</param>
    public void Reorder(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= _trackIds.Count ||
            newIndex < 0 || newIndex >= _trackIds.Count ||
            oldIndex == newIndex)
        {
            return;
        }

        var item = _trackIds[oldIndex];
        _trackIds.RemoveAt(oldIndex);
        _trackIds.Insert(newIndex, item);
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// プレイリスト内の全トラックをクリアします
    /// </summary>
    public void Clear()
    {
        _trackIds.Clear();
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// プレイリスト内の収録トラック ID 一覧を順序を保って一括置換します
    /// </summary>
    /// <param name="trackIds">新しいトラック ID 一覧</param>
    public void ReplaceTracks(IEnumerable<TrackId> trackIds)
    {
        ArgumentNullException.ThrowIfNull(trackIds);

        TrackId[] snapshot = trackIds as TrackId[] ?? trackIds.ToArray();
        _trackIds.Clear();
        _trackIds.AddRange(snapshot);

        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// 文字列形式に変換します
    /// </summary>
    /// <returns>プレイリスト情報の文字列</returns>
    public override string ToString() => $"{Name} ({TrackCount} tracks)";
}
