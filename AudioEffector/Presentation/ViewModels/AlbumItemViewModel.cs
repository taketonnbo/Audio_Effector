using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// アルバム 1 件の UI 表示（代表アートワークパス・収録トラック一覧）および UI 一時状態（選択・デバイス転送済み・トレイ展開）を担う ViewModel
/// </summary>
public sealed class AlbumItemViewModel : ViewModelBase, IEquatable<AlbumItemViewModel>
{
    private readonly Dictionary<TrackItemViewModel, WeakTrackOnDeviceSubscription> _trackSubscriptions = new();
    private readonly ObservableCollection<TrackItemViewModel> _tracks = new();
    private bool _isSelected;
    private bool _isOnDevice;
    private bool _isTracksExpanded;
    private bool _isTrayFlippedUp;
    private bool _suppressIsOnDeviceSync;

    /// <summary>
    /// ラップ対象のアルバムドメインエンティティ
    /// </summary>
    public Album Model { get; }

    /// <summary>
    /// アルバムを一意に識別する ID
    /// </summary>
    public AlbumId Id => Model.Id;

    /// <summary>
    /// アルバム名（Title プロパティの別名）
    /// </summary>
    public string Name => Model.Name;

    /// <summary>
    /// アルバムタイトル
    /// </summary>
    public string Title => Model.Title;

    /// <summary>
    /// アルバムアーティスト名
    /// </summary>
    public string Artist => Model.Artist;

    /// <summary>
    /// リリース年
    /// </summary>
    public uint Year => Model.Year;

    /// <summary>
    /// 収録トラックの ViewModel コレクション
    /// </summary>
    public ObservableCollection<TrackItemViewModel> Tracks => _tracks;

    /// <summary>
    /// カバーアート読み込み用の代表トラックファイルパス（トラックが空の場合は空文字）
    /// </summary>
    public string RepresentativeTrackFilePath => TrackDisplayFormatter.GetRepresentativeTrackFilePath(Model.Tracks);

    /// <summary>
    /// トラック数
    /// </summary>
    public int TrackCount => Model.TrackCount;

    /// <summary>
    /// アルバムの総再生時間
    /// </summary>
    public TimeSpan TotalDuration => Model.TotalDuration;

    /// <summary>
    /// アルバムに含まれる全トラックのファイルサイズ合計（バイト）
    /// </summary>
    public long TotalFileSizeBytes => Model.TotalFileSizeBytes;

    /// <summary>
    /// ハイレゾ楽曲が含まれているかどうか
    /// </summary>
    public bool ContainsHiRes => Model.ContainsHiRes;

    /// <summary>
    /// 可逆圧縮楽曲が含まれているかどうか
    /// </summary>
    public bool ContainsLossless => Model.ContainsLossless;

    /// <summary>
    /// アルバムが選択されているかどうか（選択変更時は所属する未転送トラックへ連動反映）
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && _isOnDevice)
            {
                return;
            }

            if (SetProperty(ref _isSelected, value))
            {
                foreach (var track in _tracks)
                {
                    if (value)
                    {
                        if (!track.IsOnDevice)
                        {
                            track.IsSelected = true;
                        }
                    }
                    else
                    {
                        track.IsSelected = false;
                    }
                }
            }
        }
    }

    /// <summary>
    /// アルバムがデバイス上に存在するかどうか（所属トラック全曲が転送済みの場合に true）
    /// </summary>
    public bool IsOnDevice
    {
        get => _isOnDevice;
        set
        {
            if (SetProperty(ref _isOnDevice, value) && _isOnDevice && _isSelected)
            {
                _isSelected = false;
                OnPropertyChanged(nameof(IsSelected));
            }
        }
    }

    /// <summary>
    /// アルバム収録曲トレイ（ソケット）が展開されているかどうか
    /// </summary>
    public bool IsTracksExpanded
    {
        get => _isTracksExpanded;
        set => SetProperty(ref _isTracksExpanded, value);
    }

    /// <summary>
    /// アルバム収録曲トレイ（ソケット）を上方向へ反転展開するかどうか
    /// </summary>
    public bool IsTrayFlippedUp
    {
        get => _isTrayFlippedUp;
        set => SetProperty(ref _isTrayFlippedUp, value);
    }

    /// <summary>
    /// <see cref="AlbumItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="model">ラップ対象の <see cref="Album"/></param>
    /// <param name="trackItemResolver">各 <see cref="Track"/> を共有 <see cref="TrackItemViewModel"/> へ解決するリゾルバ（未指定時は新規生成）</param>
    public AlbumItemViewModel(Album model, Func<Track, TrackItemViewModel>? trackItemResolver = null)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        var resolver = trackItemResolver ?? (static t => new TrackItemViewModel(t));
        foreach (var track in model.Tracks)
        {
            var item = resolver(track);
            _tracks.Add(item);
            SubscribeTrack(item);
        }

        UpdateIsOnDeviceState();
    }

    /// <summary>
    /// 所属トラックの ViewModel コレクションを最新のドメインエンティティ構成へ同期し、関連プロパティを再通知します
    /// </summary>
    /// <param name="trackItemResolver">各 <see cref="Track"/> を共有 <see cref="TrackItemViewModel"/> へ解決するリゾルバ（未指定時は新規生成）</param>
    public void SyncFromModel(Func<Track, TrackItemViewModel>? trackItemResolver = null)
    {
        var resolver = trackItemResolver ?? (static t => new TrackItemViewModel(t));
        var nextItems = Model.Tracks.Select(resolver).ToList();

        UnsubscribeAllTracks();
        _tracks.Clear();
        foreach (var item in nextItems)
        {
            _tracks.Add(item);
            SubscribeTrack(item);
        }

        UpdateIsOnDeviceState();
        NotifyModelPropertiesChanged();
    }

    /// <summary>
    /// トラック ViewModel を追加します（ドメインエンティティ側への追加済みを前提とせず、必要に応じて呼び出し元と整合させます）
    /// </summary>
    /// <param name="trackItem">追加するトラック ViewModel</param>
    public void AddTrackItem(TrackItemViewModel trackItem)
    {
        ArgumentNullException.ThrowIfNull(trackItem);
        if (!_tracks.Contains(trackItem))
        {
            _tracks.Add(trackItem);
        }

        SubscribeTrack(trackItem);
        UpdateIsOnDeviceState();
        NotifyModelPropertiesChanged();
    }

    /// <summary>
    /// トラック ViewModel を削除します
    /// </summary>
    /// <param name="trackItem">削除するトラック ViewModel</param>
    /// <returns>削除できた場合は true</returns>
    public bool RemoveTrackItem(TrackItemViewModel trackItem)
    {
        if (trackItem is null)
        {
            return false;
        }

        bool removed = _tracks.Remove(trackItem);
        if (removed)
        {
            UnsubscribeTrack(trackItem);
            UpdateIsOnDeviceState();
            NotifyModelPropertiesChanged();
        }

        return removed;
    }

    /// <summary>
    /// 所属トラックの IsOnDevice 状態を一括更新し、最後に 1 回だけアルバム全体の IsOnDevice 状態を再評価します
    /// </summary>
    /// <param name="isOnDeviceEvaluator">各トラックがデバイス上に存在するかを返す判定関数</param>
    public void ApplyTracksOnDeviceState(Func<Track, bool> isOnDeviceEvaluator)
    {
        ArgumentNullException.ThrowIfNull(isOnDeviceEvaluator);

        _suppressIsOnDeviceSync = true;
        try
        {
            foreach (var trackItem in _tracks)
            {
                trackItem.SetOnDevice(isOnDeviceEvaluator(trackItem.Model));
            }
        }
        finally
        {
            _suppressIsOnDeviceSync = false;
        }

        UpdateIsOnDeviceState();
    }

    /// <summary>
    /// 所属トラックの IsOnDevice 状態に基づき、アルバム全体の IsOnDevice 状態を更新します
    /// </summary>
    public void UpdateIsOnDeviceState()
    {
        IsOnDevice = _tracks.Count > 0 && _tracks.All(t => t.IsOnDevice);
    }

    /// <summary>
    /// アルバムのメタデータ関連プロパティ（Name/Title/Artist/Year）のみの変更を通知します
    /// </summary>
    public void NotifyMetadataPropertiesChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(Year));
    }

    /// <summary>
    /// 所属トラックへの PropertyChanged 購読をすべて解除します（レジストリ剪定・Dispose 用）
    /// </summary>
    internal void DetachTrackSubscriptions()
    {
        UnsubscribeAllTracks();
    }

    private void NotifyModelPropertiesChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(Year));
        OnPropertyChanged(nameof(Tracks));
        OnPropertyChanged(nameof(TrackCount));
        OnPropertyChanged(nameof(TotalDuration));
        OnPropertyChanged(nameof(TotalFileSizeBytes));
        OnPropertyChanged(nameof(RepresentativeTrackFilePath));
        OnPropertyChanged(nameof(ContainsHiRes));
        OnPropertyChanged(nameof(ContainsLossless));
    }

    private void SubscribeTrack(TrackItemViewModel track)
    {
        if (_trackSubscriptions.ContainsKey(track))
        {
            return;
        }

        _trackSubscriptions[track] = new WeakTrackOnDeviceSubscription(this, track);
    }

    private void UnsubscribeTrack(TrackItemViewModel track)
    {
        if (_trackSubscriptions.Remove(track, out var subscription))
        {
            subscription.Detach();
        }
    }

    private void UnsubscribeAllTracks()
    {
        foreach (var subscription in _trackSubscriptions.Values)
        {
            subscription.Detach();
        }

        _trackSubscriptions.Clear();
    }

    private void OnTrackIsOnDeviceChanged()
    {
        if (_suppressIsOnDeviceSync)
        {
            return;
        }

        UpdateIsOnDeviceState();
    }

    /// <summary>
    /// AlbumItemViewModel が GC 回収された後に TrackItemViewModel.PropertyChanged からの強参照リークを防ぐ弱イベントブリッジ
    /// </summary>
    private sealed class WeakTrackOnDeviceSubscription
    {
        private readonly WeakReference<AlbumItemViewModel> _albumRef;
        private readonly TrackItemViewModel _track;

        public WeakTrackOnDeviceSubscription(AlbumItemViewModel album, TrackItemViewModel track)
        {
            _albumRef = new WeakReference<AlbumItemViewModel>(album);
            _track = track;
            _track.PropertyChanged += OnPropertyChanged;
        }

        public void Detach()
        {
            _track.PropertyChanged -= OnPropertyChanged;
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(TrackItemViewModel.IsOnDevice))
            {
                return;
            }

            if (_albumRef.TryGetTarget(out var album))
            {
                album.OnTrackIsOnDeviceChanged();
            }
            else
            {
                _track.PropertyChanged -= OnPropertyChanged;
            }
        }
    }

    /// <summary>
    /// 同一のアルバムを表しているかを判定します（AlbumId 基準）
    /// </summary>
    /// <param name="other">比較対象の <see cref="AlbumItemViewModel"/></param>
    /// <returns>同一アルバムであれば true</returns>
    public bool Equals(AlbumItemViewModel? other)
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
    public override bool Equals(object? obj) => Equals(obj as AlbumItemViewModel);

    /// <summary>
    /// ハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => Model.GetHashCode();

    /// <summary>
    /// 文字列表現を返します
    /// </summary>
    /// <returns>アーティスト名・アルバム名・トラック数</returns>
    public override string ToString() => Model.ToString();
}
