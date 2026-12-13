using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Presentation.Collections;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// ポータブルデバイス上のアルバム 1 件の表示・選択／展開状態・収録トラック一覧の UI バインディングを担う ViewModel
/// </summary>
public sealed class DeviceAlbumItemViewModel : ViewModelBase, IEquatable<DeviceAlbumItemViewModel>
{
    private readonly Func<DeviceAlbumItemViewModel, Task>? _onExpandRequested;
    private bool _isSelected;
    private bool _isExpanded;
    private bool _isTracksLoaded;
    private bool _isTracksLoading;
    private Task? _activeTrackLoadTask;

    /// <summary>
    /// ラップ対象のデバイスアルバムドメインエンティティ
    /// </summary>
    public DeviceAlbum Model { get; }

    /// <summary>
    /// アルバムタイトル
    /// </summary>
    public string Title => Model.Title;

    /// <summary>
    /// アーティスト名
    /// </summary>
    public string Artist => Model.Artist;

    /// <summary>
    /// デバイス上のアルバムフォルダパス
    /// </summary>
    public string Path => Model.Path;

    /// <summary>
    /// アルバムに含まれるデバイストラックの ViewModel コレクション
    /// </summary>
    public BulkObservableCollection<DeviceTrackItemViewModel> Tracks { get; }

    /// <summary>
    /// UI 上で選択されているかどうかを取得または設定します
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// UI 上でアルバムが展開されているかどうかを取得または設定します。
    /// 未読み込み状態で展開された場合、登録されたオンデマンド読み込みコールバックを起動します。
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value && !IsTracksLoaded && !IsTracksLoading && _onExpandRequested != null)
            {
                _activeTrackLoadTask = InvokeExpandLoadSafelyAsync();
            }
        }
    }

    /// <summary>
    /// 収録楽曲がデバイスから読み込み済みかどうかを取得します
    /// </summary>
    public bool IsTracksLoaded
    {
        get => _isTracksLoaded;
        private set
        {
            if (SetProperty(ref _isTracksLoaded, value))
            {
                NotifyTrackDisplayStateChanged();
            }
        }
    }

    /// <summary>
    /// 収録楽曲をデバイスからオンデマンド読み込み中かどうかを取得または設定します
    /// </summary>
    public bool IsTracksLoading
    {
        get => _isTracksLoading;
        internal set
        {
            if (SetProperty(ref _isTracksLoading, value))
            {
                NotifyTrackDisplayStateChanged();
            }
        }
    }

    /// <summary>
    /// 収録曲数をヘッダーに表示すべきかどうかを取得します（読み込み完了済みかつ読み込み中でない場合のみ true）
    /// </summary>
    public bool ShowTrackCount => IsTracksLoaded && !IsTracksLoading;

    /// <summary>
    /// 収録曲数の表示テキストを取得します（未読み込み時は空文字、読み込み中は読み込み案内、完了後は件数）
    /// </summary>
    public string TrackCountText
    {
        get
        {
            if (IsTracksLoading)
            {
                return "読み込み中...";
            }

            return IsTracksLoaded ? $"{Tracks.Count} tracks" : string.Empty;
        }
    }

    /// <summary>
    /// 読み込み完了後に収録楽曲が 0 曲であるかどうかを取得します
    /// </summary>
    public bool IsTracksEmpty => IsTracksLoaded && !IsTracksLoading && Tracks.Count == 0;

    /// <summary>
    /// 展開トリガーによって開始されたオンデマンド読み込みタスクを取得します（未開始時は null）
    /// </summary>
    internal Task? ActiveTrackLoadTask => _activeTrackLoadTask;

    /// <summary>
    /// <see cref="DeviceAlbumItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="model">ラップ対象の <see cref="DeviceAlbum"/></param>
    /// <param name="onExpandRequested">未読み込みアルバム展開時に実行するオンデマンド読み込みコールバック（任意）</param>
    public DeviceAlbumItemViewModel(DeviceAlbum model, Func<DeviceAlbumItemViewModel, Task>? onExpandRequested = null)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        _onExpandRequested = onExpandRequested;
        _isTracksLoaded = model.AreTracksLoaded;
        Tracks = new BulkObservableCollection<DeviceTrackItemViewModel>(
            model.Tracks.Select(t => new DeviceTrackItemViewModel(t)));
    }

    /// <summary>
    /// 指定されたトラック ViewModel をドメインエンティティおよび UI コレクションから削除します
    /// </summary>
    /// <param name="trackItem">削除対象のトラック ViewModel</param>
    /// <returns>削除できた場合は true</returns>
    public bool RemoveTrack(DeviceTrackItemViewModel trackItem)
    {
        ArgumentNullException.ThrowIfNull(trackItem);
        bool removedFromUi = Tracks.Remove(trackItem);
        bool removedFromModel = Model.RemoveTrack(trackItem.Model);
        if (removedFromUi || removedFromModel)
        {
            NotifyTrackDisplayStateChanged();
        }

        return removedFromUi || removedFromModel;
    }

    /// <summary>
    /// ドメインエンティティの最新状態へ UI プロパティおよび収録トラックコレクションを同期します
    /// </summary>
    public void SyncFromModel()
    {
        Tracks.ReplaceAll(Model.Tracks.Select(t => new DeviceTrackItemViewModel(t)));
        IsTracksLoaded = Model.AreTracksLoaded;

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(Path));
        NotifyTrackDisplayStateChanged();
    }

    private async Task InvokeExpandLoadSafelyAsync()
    {
        if (_onExpandRequested == null)
        {
            return;
        }

        try
        {
            await _onExpandRequested(this);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void NotifyTrackDisplayStateChanged()
    {
        OnPropertyChanged(nameof(ShowTrackCount));
        OnPropertyChanged(nameof(TrackCountText));
        OnPropertyChanged(nameof(IsTracksEmpty));
    }

    /// <summary>
    /// 同一のデバイスアルバムを表しているかを判定します
    /// </summary>
    /// <param name="other">比較対象の <see cref="DeviceAlbumItemViewModel"/></param>
    /// <returns>同一のアルバムであれば true</returns>
    public bool Equals(DeviceAlbumItemViewModel? other)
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
    public override bool Equals(object? obj) => Equals(obj as DeviceAlbumItemViewModel);

    /// <summary>
    /// ハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => Model.GetHashCode();

    /// <summary>
    /// 文字列表現を返します
    /// </summary>
    /// <returns>アルバム情報の文字列</returns>
    public override string ToString() => Model.ToString();
}
