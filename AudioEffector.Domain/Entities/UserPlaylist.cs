using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// ユーザー作成プレイリストを表すドメインエンティティ
/// </summary>
public class UserPlaylist : INotifyPropertyChanged, IEquatable<UserPlaylist>
{
    private readonly List<TrackId> _trackIds;
    private ObservableCollection<string> _thumbnailTrackPaths = [];

    /// <summary>
    /// プロパティ変更時に発生するイベント
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 一意のプレイリストID
    /// </summary>
    public PlaylistId Id { get; }

    /// <summary>
    /// プレイリスト名
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// サムネイル表示用のトラックパスリスト（UIバインディング用）
    /// </summary>
    public ObservableCollection<string> ThumbnailTrackPaths
    {
        get => _thumbnailTrackPaths;
        set
        {
            if (_thumbnailTrackPaths != null)
            {
                _thumbnailTrackPaths.CollectionChanged -= OnThumbnailTrackPathsChanged;
            }
            _thumbnailTrackPaths = value ?? [];
            _thumbnailTrackPaths.CollectionChanged += OnThumbnailTrackPathsChanged;
            OnThumbnailTrackPathsChanged(this, EventArgs.Empty);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// サムネイル1曲目のファイルパス（存在しない場合はnull）
    /// </summary>
    public string? Thumbnail1 => _thumbnailTrackPaths.Count > 0 ? _thumbnailTrackPaths[0] : null;

    /// <summary>
    /// サムネイル2曲目のファイルパス（存在しない場合はnull）
    /// </summary>
    public string? Thumbnail2 => _thumbnailTrackPaths.Count > 1 ? _thumbnailTrackPaths[1] : null;

    /// <summary>
    /// サムネイル3曲目のファイルパス（存在しない場合はnull）
    /// </summary>
    public string? Thumbnail3 => _thumbnailTrackPaths.Count > 2 ? _thumbnailTrackPaths[2] : null;

    /// <summary>
    /// サムネイル4曲目のファイルパス（存在しない場合はnull）
    /// </summary>
    public string? Thumbnail4 => _thumbnailTrackPaths.Count > 3 ? _thumbnailTrackPaths[3] : null;

    private void OnThumbnailTrackPathsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Thumbnail1));
        OnPropertyChanged(nameof(Thumbnail2));
        OnPropertyChanged(nameof(Thumbnail3));
        OnPropertyChanged(nameof(Thumbnail4));
    }

    /// <summary>
    /// プロパティ変更通知を発行します
    /// </summary>
    /// <param name="propertyName">プロパティ名</param>
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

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
    {
        Id = id;
        Name = string.IsNullOrWhiteSpace(name) ? "New Playlist" : name.Trim();
        _trackIds = trackIds != null ? new List<TrackId>(trackIds) : [];
        CreatedAt = createdAt ?? DateTime.UtcNow;
        UpdatedAt = updatedAt ?? DateTime.UtcNow;
        _thumbnailTrackPaths.CollectionChanged += OnThumbnailTrackPathsChanged;
    }

    /// <summary>
    /// プレイリスト名を変更します
    /// </summary>
    /// <param name="newName">新しいプレイリスト名</param>
    public void Rename(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new ArgumentException("プレイリスト名を空にすることはできません", nameof(newName));
        }

        Name = newName.Trim();
        UpdatedAt = DateTime.UtcNow;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(UpdatedAt));
    }

    /// <summary>
    /// 最終更新日時を更新します
    /// </summary>
    /// <param name="updatedAt">設定する更新日時（未指定時は現在 UTC 時刻）</param>
    public void TouchUpdatedAt(DateTime? updatedAt = null)
    {
        UpdatedAt = updatedAt ?? DateTime.UtcNow;
        OnPropertyChanged(nameof(UpdatedAt));
    }

    /// <summary>
    /// 永続化失敗時のロールバック用にプレイリスト名と最終更新日時を復元します
    /// </summary>
    /// <param name="name">復元するプレイリスト名</param>
    /// <param name="updatedAt">復元する最終更新日時</param>
    public void RestoreMetadata(string name, DateTime updatedAt)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("プレイリスト名を空にすることはできません", nameof(name));
        }

        Name = name.Trim();
        UpdatedAt = updatedAt;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(UpdatedAt));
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

        _trackIds.Clear();
        _trackIds.AddRange(trackIds);

        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// 同一性判定（PlaylistIdで判定）
    /// </summary>
    /// <param name="other">比較対象のUserPlaylist</param>
    /// <returns>同一の場合はtrue、それ以外はfalse</returns>
    public bool Equals(UserPlaylist? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Id.Equals(other.Id);
    }

    /// <summary>
    /// オブジェクト等価性判定
    /// </summary>
    /// <param name="obj">比較対象オブジェクト</param>
    /// <returns>等価な場合はtrue</returns>
    public override bool Equals(object? obj) => Equals(obj as UserPlaylist);

    /// <summary>
    /// ハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => Id.GetHashCode();

    /// <summary>
    /// 文字列形式に変換します
    /// </summary>
    /// <returns>プレイリスト情報の文字列</returns>
    public override string ToString() => $"{Name} ({TrackCount} tracks)";
}
