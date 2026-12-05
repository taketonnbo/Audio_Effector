using System;
using System.Collections.ObjectModel;
using AudioEffector.Domain.Entities.DataTransfer;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// ポータブルデバイス上のアルバム 1 件の表示・選択／展開状態・収録トラック一覧の UI バインディングを担う ViewModel
/// </summary>
public sealed class DeviceAlbumItemViewModel : ViewModelBase, IEquatable<DeviceAlbumItemViewModel>
{
    private bool _isSelected;
    private bool _isExpanded;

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
    public ObservableCollection<DeviceTrackItemViewModel> Tracks { get; }

    /// <summary>
    /// UI 上で選択されているかどうかを取得または設定します
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// UI 上でアルバムが展開されているかどうかを取得または設定します
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>
    /// <see cref="DeviceAlbumItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="model">ラップ対象の <see cref="DeviceAlbum"/></param>
    public DeviceAlbumItemViewModel(DeviceAlbum model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        Tracks = new ObservableCollection<DeviceTrackItemViewModel>();
        foreach (var track in model.Tracks)
        {
            Tracks.Add(new DeviceTrackItemViewModel(track));
        }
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
        return removedFromUi || removedFromModel;
    }

    /// <summary>
    /// ドメインエンティティの最新状態へ UI プロパティおよび収録トラックコレクションを同期します
    /// </summary>
    public void SyncFromModel()
    {
        Tracks.Clear();
        foreach (var track in Model.Tracks)
        {
            Tracks.Add(new DeviceTrackItemViewModel(track));
        }

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(Path));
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
