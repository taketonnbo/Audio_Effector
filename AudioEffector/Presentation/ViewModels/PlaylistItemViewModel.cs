using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// ユーザー作成プレイリスト 1 件の UI 表示（4 分割サムネイルパスおよびメタデータ変更通知）を担う ViewModel
/// </summary>
public sealed class PlaylistItemViewModel : ViewModelBase, IEquatable<PlaylistItemViewModel>
{
    private ObservableCollection<string> _thumbnailTrackPaths = [];
    private bool _isPinned;

    /// <summary>
    /// ラップ対象のプレイリストドメインエンティティ
    /// </summary>
    public UserPlaylist Model { get; }

    /// <summary>
    /// 一意のプレイリスト ID
    /// </summary>
    public PlaylistId Id => Model.Id;

    /// <summary>
    /// プレイリスト名
    /// </summary>
    public string Name => Model.Name;

    /// <summary>
    /// プレイリストに含まれるトラック ID のコレクション（順序保持）
    /// </summary>
    public IReadOnlyList<TrackId> TrackIds => Model.TrackIds;

    /// <summary>
    /// トラック数
    /// </summary>
    public int TrackCount => Model.TrackCount;

    /// <summary>
    /// 作成日時
    /// </summary>
    public DateTime CreatedAt => Model.CreatedAt;

    /// <summary>
    /// 最終更新日時
    /// </summary>
    public DateTime UpdatedAt => Model.UpdatedAt;

    /// <summary>
    /// 左サイドバーへピン留めされているかどうか
    /// </summary>
    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                OnPropertyChanged(nameof(PinMenuHeader));
                OnPropertyChanged(nameof(PinButtonToolTip));
                OnPropertyChanged(nameof(PinButtonAutomationName));
            }
        }
    }

    /// <summary>
    /// コンテキストメニュー用のピン留め操作文言
    /// </summary>
    public string PinMenuHeader => IsPinned ? "サイドバーのピン留めを解除" : "サイドバーにピン留め";

    /// <summary>
    /// ピン留めボタンのツールチップ文言
    /// </summary>
    public string PinButtonToolTip => IsPinned ? "サイドバーのピン留めを解除" : "サイドバーにピン留め";

    /// <summary>
    /// ピン留めボタンの UI オートメーション識別名
    /// </summary>
    public string PinButtonAutomationName => IsPinned
        ? $"{Name} のサイドバーピン留めを解除"
        : $"{Name} をサイドバーにピン留め";

    /// <summary>
    /// サムネイル表示用のトラックパスリスト（UI バインディング用）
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
            NotifyThumbnailsChanged();
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// サムネイル 1 曲目のファイルパス（存在しない場合は null）
    /// </summary>
    public string? Thumbnail1 => _thumbnailTrackPaths.Count > 0 ? _thumbnailTrackPaths[0] : null;

    /// <summary>
    /// サムネイル 2 曲目のファイルパス（存在しない場合は null）
    /// </summary>
    public string? Thumbnail2 => _thumbnailTrackPaths.Count > 1 ? _thumbnailTrackPaths[1] : null;

    /// <summary>
    /// サムネイル 3 曲目のファイルパス（存在しない場合は null）
    /// </summary>
    public string? Thumbnail3 => _thumbnailTrackPaths.Count > 2 ? _thumbnailTrackPaths[2] : null;

    /// <summary>
    /// サムネイル 4 曲目のファイルパス（存在しない場合は null）
    /// </summary>
    public string? Thumbnail4 => _thumbnailTrackPaths.Count > 3 ? _thumbnailTrackPaths[3] : null;

    /// <summary>
    /// <see cref="PlaylistItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="model">ラップ対象の <see cref="UserPlaylist"/></param>
    public PlaylistItemViewModel(UserPlaylist model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        _thumbnailTrackPaths.CollectionChanged += OnThumbnailTrackPathsChanged;
    }

    /// <summary>
    /// 4 分割サムネイル表示用のファイルパス一覧を一括更新します
    /// </summary>
    /// <param name="paths">先頭最大 4 件のファイルパス一覧</param>
    public void UpdateThumbnailTrackPaths(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _thumbnailTrackPaths.CollectionChanged -= OnThumbnailTrackPathsChanged;
        try
        {
            _thumbnailTrackPaths.Clear();
            foreach (var path in paths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    _thumbnailTrackPaths.Add(path);
                }
            }
        }
        finally
        {
            _thumbnailTrackPaths.CollectionChanged += OnThumbnailTrackPathsChanged;
        }

        NotifyThumbnailsChanged();
    }

    /// <summary>
    /// ドメインエンティティの最新状態（プレイリスト名・トラック数・更新日時）を UI へ再通知します
    /// </summary>
    public void SyncFromModel()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(TrackIds));
        OnPropertyChanged(nameof(TrackCount));
        OnPropertyChanged(nameof(UpdatedAt));
    }

    private void OnThumbnailTrackPathsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        NotifyThumbnailsChanged();
    }

    private void NotifyThumbnailsChanged()
    {
        OnPropertyChanged(nameof(Thumbnail1));
        OnPropertyChanged(nameof(Thumbnail2));
        OnPropertyChanged(nameof(Thumbnail3));
        OnPropertyChanged(nameof(Thumbnail4));
    }

    /// <summary>
    /// 同一のプレイリストを表しているかを判定します（PlaylistId 基準）
    /// </summary>
    /// <param name="other">比較対象の <see cref="PlaylistItemViewModel"/></param>
    /// <returns>同一プレイリストであれば true</returns>
    public bool Equals(PlaylistItemViewModel? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Model.Equals(other.Model);
    }

    /// <summary>
    /// オブジェクト等価性判定を行います
    /// </summary>
    /// <param name="obj">比較対象オブジェクト</param>
    /// <returns>等価な場合は true</returns>
    public override bool Equals(object? obj) => Equals(obj as PlaylistItemViewModel);

    /// <summary>
    /// ハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => Model.GetHashCode();

    /// <summary>
    /// 文字列表現を返します
    /// </summary>
    /// <returns>プレイリスト情報の文字列</returns>
    public override string ToString() => Model.ToString();
}
