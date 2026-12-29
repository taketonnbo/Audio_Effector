using System;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 楽曲 1 件の UI 表示整形（再生時間・音質情報）および UI 一時状態（再生中・選択・デバイス転送済み）を担う ViewModel
/// </summary>
public sealed class TrackItemViewModel : ViewModelBase, IEquatable<TrackItemViewModel>
{
    private bool _isPlaying;
    private bool _isAudioPlaying;
    private bool _isSelected;
    private bool _isOnDevice;
    private int _playbackListNumber;

    /// <summary>
    /// ラップ対象の楽曲ドメインエンティティ
    /// </summary>
    public Track Model { get; }

    /// <summary>
    /// 一意のトラック ID
    /// </summary>
    public TrackId Id => Model.Id;

    /// <summary>
    /// 所属アルバム ID
    /// </summary>
    public AlbumId AlbumId => Model.AlbumId;

    /// <summary>
    /// 音声ファイルパス
    /// </summary>
    public AudioPath FilePath => Model.FilePath;

    /// <summary>
    /// 楽曲タイトル
    /// </summary>
    public string Title => Model.Title;

    /// <summary>
    /// アーティスト名
    /// </summary>
    public string Artist => Model.Artist;

    /// <summary>
    /// アルバムアーティスト名
    /// </summary>
    public string AlbumArtist => Model.AlbumArtist;

    /// <summary>
    /// アルバム名
    /// </summary>
    public string Album => Model.Album;

    /// <summary>
    /// 再生時間
    /// </summary>
    public TimeSpan Duration => Model.Duration;

    /// <summary>
    /// 再生時間のフォーマット済み文字列（例: <c>03:45</c> または <c>1:23:45</c>）
    /// </summary>
    public string DurationString => TrackDisplayFormatter.FormatDuration(Model.Duration);

    /// <summary>
    /// お気に入りに登録されているかどうか
    /// </summary>
    public bool IsFavorite => Model.IsFavorite;

    /// <summary>
    /// リリース年
    /// </summary>
    public uint Year => Model.Year;

    /// <summary>
    /// トラック番号
    /// </summary>
    public uint TrackNumber => Model.TrackNumber;

    /// <summary>
    /// ビットレート（kbps）
    /// </summary>
    public int Bitrate => Model.Bitrate;

    /// <summary>
    /// サンプリング周波数（Hz）
    /// </summary>
    public int SampleRate => Model.SampleRate;

    /// <summary>
    /// 量子化ビット数（bit）
    /// </summary>
    public int BitsPerSample => Model.BitsPerSample;

    /// <summary>
    /// 音声フォーマット名
    /// </summary>
    public string Format => Model.Format;

    /// <summary>
    /// ジャンル名
    /// </summary>
    public string Genre => Model.Genre;

    /// <summary>
    /// 可逆圧縮音源かどうか
    /// </summary>
    public bool IsLossless => Model.IsLossless;

    /// <summary>
    /// ハイレゾ音源かどうか
    /// </summary>
    public bool IsHiRes => Model.IsHiRes;

    /// <summary>
    /// 音声ファイルのサイズ（バイト、未取得時は null）
    /// </summary>
    public long? FileSizeBytes => Model.FileSizeBytes;

    /// <summary>
    /// 音声コンテンツハッシュ（未計算時は null）
    /// </summary>
    public AudioContentHash? ContentHash => Model.ContentHash;

    /// <summary>
    /// 現在ライブラリ上に実在し再生可能かどうか
    /// </summary>
    public bool IsAvailable => Model.IsAvailable;

    /// <summary>
    /// 音質情報のフォーマット済み文字列（例: <c>24bit/96.0kHz FLAC</c>）
    /// </summary>
    public string QualityInfo => TrackDisplayFormatter.FormatQualityInfo(Model);

    /// <summary>
    /// 音質バッジ表示ラベル（<c>Hi-Res</c> / <c>Lossless</c> / 空文字）
    /// </summary>
    public string QualityLabel => TrackDisplayFormatter.FormatQualityLabel(Model);

    /// <summary>
    /// 現在再生対象（再生中または一時停止中のカレントトラック）かどうか
    /// </summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (SetProperty(ref _isPlaying, value) && !value && _isAudioPlaying)
            {
                _isAudioPlaying = false;
                OnPropertyChanged(nameof(IsAudioPlaying));
            }
        }
    }

    /// <summary>
    /// 実際に音声が再生中かどうか（カレントトラックかつプレイヤーが再生状態なら true、一時停止・非再生なら false）
    /// </summary>
    public bool IsAudioPlaying
    {
        get => _isAudioPlaying;
        set => SetProperty(ref _isAudioPlaying, value);
    }

    /// <summary>
    /// UI 上で選択されているかどうか（転送済み曲の選択を禁止）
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

            SetProperty(ref _isSelected, value);
        }
    }

    /// <summary>
    /// 接続先デバイスの指定フォルダ配下に既に存在するかどうか（true になった場合は選択状態を自動解除）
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
    /// 右側再生リスト上での 1 始まり表示連番（未割当時は 0）
    /// </summary>
    public int PlaybackListNumber
    {
        get => _playbackListNumber;
        set
        {
            if (SetProperty(ref _playbackListNumber, value))
            {
                OnPropertyChanged(nameof(IsPlaybackListOddRow));
            }
        }
    }

    /// <summary>
    /// 右側再生リスト上で奇数行（0 始まり奇数＝表示連番 2, 4, ...）のゼブラ背景対象かどうか
    /// </summary>
    public bool IsPlaybackListOddRow => _playbackListNumber > 0 && (_playbackListNumber % 2 == 0);

    /// <summary>
    /// 右側再生リスト上の表示連番を更新します
    /// </summary>
    /// <param name="number">1 始まりの表示連番</param>
    public void SetPlaybackListNumber(int number)
    {
        PlaybackListNumber = number;
    }

    /// <summary>
    /// <see cref="TrackItemViewModel"/> を初期化します
    /// </summary>
    /// <param name="model">ラップ対象の <see cref="Track"/></param>
    public TrackItemViewModel(Track model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
    }

    /// <summary>
    /// 再生中状態を更新します（false に設定時は <see cref="IsAudioPlaying"/> も false へ戻します）
    /// </summary>
    /// <param name="isPlaying">再生対象であれば true</param>
    public void SetPlaying(bool isPlaying)
    {
        IsPlaying = isPlaying;
    }

    /// <summary>
    /// 音声の実際の再生状態（再生中／一時停止中）を更新します
    /// </summary>
    /// <param name="isAudioPlaying">実際に音声が再生中であれば true</param>
    public void SetAudioPlaying(bool isAudioPlaying)
    {
        IsAudioPlaying = isAudioPlaying;
    }

    /// <summary>
    /// 接続先デバイス上の存在状態を更新します（デバイス上に存在する場合は選択状態を解除します）
    /// </summary>
    /// <param name="isOnDevice">デバイス上に存在すれば true</param>
    public void SetOnDevice(bool isOnDevice)
    {
        IsOnDevice = isOnDevice;
    }

    /// <summary>
    /// ドメインエンティティのお気に入り状態を更新し、UI へ変更通知を発行します
    /// </summary>
    /// <param name="isFavorite">お気に入り状態</param>
    public void SetFavorite(bool isFavorite)
    {
        Model.SetFavorite(isFavorite);
        OnPropertyChanged(nameof(IsFavorite));
    }

    /// <summary>
    /// お気に入り状態の変更通知を UI へ発行します
    /// </summary>
    public void NotifyFavoriteChanged()
    {
        OnPropertyChanged(nameof(IsFavorite));
    }

    /// <summary>
    /// ドメインエンティティ側のメタデータ・品質・利用可能状態の変更を UI へ一括再通知します
    /// </summary>
    public void SyncFromModel()
    {
        OnPropertyChanged(nameof(AlbumId));
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(AlbumArtist));
        OnPropertyChanged(nameof(Album));
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(DurationString));
        OnPropertyChanged(nameof(IsFavorite));
        OnPropertyChanged(nameof(Year));
        OnPropertyChanged(nameof(TrackNumber));
        OnPropertyChanged(nameof(Bitrate));
        OnPropertyChanged(nameof(SampleRate));
        OnPropertyChanged(nameof(BitsPerSample));
        OnPropertyChanged(nameof(Format));
        OnPropertyChanged(nameof(Genre));
        OnPropertyChanged(nameof(IsLossless));
        OnPropertyChanged(nameof(IsHiRes));
        OnPropertyChanged(nameof(FileSizeBytes));
        OnPropertyChanged(nameof(ContentHash));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(QualityInfo));
        OnPropertyChanged(nameof(QualityLabel));
    }

    /// <summary>
    /// 同一の楽曲を表しているかを判定します（TrackId 基準）
    /// </summary>
    /// <param name="other">比較対象の <see cref="TrackItemViewModel"/></param>
    /// <returns>同一楽曲であれば true</returns>
    public bool Equals(TrackItemViewModel? other)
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
    public override bool Equals(object? obj) => Equals(obj as TrackItemViewModel);

    /// <summary>
    /// ハッシュコードを取得します
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode() => Model.GetHashCode();

    /// <summary>
    /// 文字列表現を返します
    /// </summary>
    /// <returns>アーティスト名・曲名・音質情報</returns>
    public override string ToString() => $"{Artist} - {Title} ({QualityInfo})";
}
