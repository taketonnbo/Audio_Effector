using System;
using AudioEffector.Domain.Entities.DataTransfer;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// ポータブルデバイス上の楽曲 1 件の表示・選択状態および UI 変更通知を担う ViewModel
/// </summary>
public sealed class DeviceTrackItemViewModel : ViewModelBase, IEquatable<DeviceTrackItemViewModel>
{
    private bool _isSelected;

    /// <summary>
    /// ラップ対象のデバイストラックドメインエンティティ
    /// </summary>
    public DeviceTrack Model { get; }

    /// <summary>
    /// 楽曲タイトル
    /// </summary>
    public string Title => Model.Title;

    /// <summary>
    /// アーティスト名
    /// </summary>
    public string Artist => Model.Artist;

    /// <summary>
    /// アルバム名
    /// </summary>
    public string Album => Model.Album;

    /// <summary>
    /// デバイス上のファイルパス
    /// </summary>
    public string Path => Model.Path;

    /// <summary>
    /// ファイルサイズ（バイト）
    /// </summary>
    public long FileSizeBytes => Model.FileSizeBytes;

    /// <summary>
    /// UI 上で選択されているかどうかを取得または設定します
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// <see cref="DeviceTrackItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="model">ラップ対象の <see cref="DeviceTrack"/></param>
    public DeviceTrackItemViewModel(DeviceTrack model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
    }

    /// <summary>
    /// 同一のデバイストラックを表しているかを判定します
    /// </summary>
    /// <param name="other">比較対象の <see cref="DeviceTrackItemViewModel"/></param>
    /// <returns>同一のトラックであれば true</returns>
    public bool Equals(DeviceTrackItemViewModel? other)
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
    public override bool Equals(object? obj) => Equals(obj as DeviceTrackItemViewModel);

    /// <summary>
    /// ハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => Model.GetHashCode();

    /// <summary>
    /// 文字列表現を返します
    /// </summary>
    /// <returns>トラック情報の文字列</returns>
    public override string ToString() => Model.ToString();
}
