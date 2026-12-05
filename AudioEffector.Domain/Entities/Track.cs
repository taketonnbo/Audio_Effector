using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 楽曲（音楽トラック）を表すドメインエンティティ
/// </summary>
public class Track : INotifyPropertyChanged, IEquatable<Track>
{
    private AlbumId _albumId;
    private AudioPath _filePath;
    private string _title = string.Empty;
    private string _artist = string.Empty;
    private string _albumArtist = string.Empty;
    private string _album = string.Empty;
    private TimeSpan _duration;
    private uint _year;
    private uint _trackNumber;
    private int _bitrate;
    private int _sampleRate = 44100;
    private int _bitsPerSample = 16;
    private string _format = "MP3";
    private string _genre = string.Empty;
    private bool _isFavorite;
    private bool _isLossless;
    private bool _isHiRes;
    private bool _isPlaying;
    private bool _isSelected;
    private bool _isOnDevice;
    private long? _fileSizeBytes;
    private AudioContentHash? _contentHash;
    private bool _isAvailable = true;

    /// <summary>
    /// 音声コンテンツの高速パーシャルハッシュ（未計算時はnull）
    /// </summary>
    public AudioContentHash? ContentHash
    {
        get => _contentHash;
        init => _contentHash = value;
    }

    /// <summary>
    /// 現在ライブラリ上に実在し再生可能かどうか
    /// </summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        init => _isAvailable = value;
    }

    /// <summary>
    /// 音声ファイルのサイズ（バイト、未取得時はnull）
    /// </summary>
    public long? FileSizeBytes
    {
        get => _fileSizeBytes;
        init => _fileSizeBytes = value < 0 ? 0 : value;
    }

    /// <summary>
    /// 一意のトラックID
    /// </summary>
    public TrackId Id { get; }

    /// <summary>
    /// 所属アルバムを一意に識別するID
    /// </summary>
    public AlbumId AlbumId
    {
        get => _albumId;
        init => _albumId = value;
    }

    /// <summary>
    /// 音声ファイルのパス
    /// </summary>
    public AudioPath FilePath
    {
        get => _filePath;
        init => _filePath = value;
    }

    /// <summary>
    /// 楽曲タイトル
    /// </summary>
    public string Title
    {
        get => _title;
        init => _title = value ?? string.Empty;
    }

    /// <summary>
    /// アーティスト名（楽曲の演奏者）
    /// </summary>
    public string Artist
    {
        get => _artist;
        init => _artist = value ?? string.Empty;
    }

    /// <summary>
    /// アルバムアーティスト名（作品単位の代表アーティスト。未設定時は空文字）
    /// </summary>
    public string AlbumArtist
    {
        get => _albumArtist;
        init => _albumArtist = value?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// アルバム名
    /// </summary>
    public string Album
    {
        get => _album;
        init => _album = value ?? string.Empty;
    }

    /// <summary>
    /// 再生時間
    /// </summary>
    public TimeSpan Duration
    {
        get => _duration;
        init => _duration = value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }

    /// <summary>
    /// 再生時間のフォーマット文字列（例: 03:45 または 1:23:45）
    /// </summary>
    public string DurationString => Duration.TotalHours >= 1
        ? Duration.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
        : Duration.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// お気に入りに登録されているかどうか
    /// </summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        init => _isFavorite = value;
    }

    /// <summary>
    /// 現在再生中かどうか
    /// </summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        init => _isPlaying = value;
    }

    /// <summary>
    /// リリース年
    /// </summary>
    public uint Year
    {
        get => _year;
        init => _year = value;
    }

    /// <summary>
    /// トラック番号
    /// </summary>
    public uint TrackNumber
    {
        get => _trackNumber;
        init => _trackNumber = value;
    }

    /// <summary>
    /// ビットレート（kbps）
    /// </summary>
    public int Bitrate
    {
        get => _bitrate;
        init => _bitrate = Math.Max(0, value);
    }

    /// <summary>
    /// サンプリング周波数（Hz）
    /// </summary>
    public int SampleRate
    {
        get => _sampleRate;
        init => _sampleRate = Math.Max(0, value);
    }

    /// <summary>
    /// 量子化ビット数（bit）
    /// </summary>
    public int BitsPerSample
    {
        get => _bitsPerSample;
        init => _bitsPerSample = Math.Max(0, value);
    }

    /// <summary>
    /// 音声フォーマット名（例: "FLAC", "MP3"）
    /// </summary>
    public string Format
    {
        get => _format;
        init => _format = value ?? string.Empty;
    }

    /// <summary>
    /// ジャンル名
    /// </summary>
    public string Genre
    {
        get => _genre;
        init => _genre = value ?? string.Empty;
    }

    /// <summary>
    /// 可逆圧縮音源かどうか
    /// </summary>
    public bool IsLossless
    {
        get => _isLossless;
        init => _isLossless = value;
    }

    /// <summary>
    /// ハイレゾ音源かどうか（96kHz以上または24bit以上）
    /// </summary>
    public bool IsHiRes
    {
        get => _isHiRes;
        init => _isHiRes = value;
    }

    /// <summary>
    /// UI上で選択されているかどうか（WPF TwoWay バインディング対応・転送済み曲の選択を禁止）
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

            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// 接続先デバイスの指定フォルダ配下に既に存在するかどうか
    /// </summary>
    public bool IsOnDevice
    {
        get => _isOnDevice;
        init
        {
            _isOnDevice = value;
            if (_isOnDevice)
            {
                _isSelected = false;
            }
        }
    }

    /// <summary>
    /// 音質情報のフォーマット済み文字列（例: 24bit/96.0kHz FLAC、320kbps/44.1kHz MP3、1bit/2.8MHz DSF (DSD64)）
    /// </summary>
    public string QualityInfo
    {
        get
        {
            if (IsDsdFormat())
            {
                string mhz = (SampleRate / 1_000_000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
                string dsdRateLabel = ResolveDsdRateLabel(SampleRate);
                return string.IsNullOrEmpty(dsdRateLabel)
                    ? $"1bit/{mhz}MHz {Format}"
                    : $"1bit/{mhz}MHz {Format} ({dsdRateLabel})";
            }

            if (BitsPerSample > 0)
            {
                return $"{BitsPerSample}bit/{SampleRate / 1000.0:F1}kHz {Format}";
            }
            if (Bitrate > 0)
            {
                return $"{Bitrate}kbps/{SampleRate / 1000.0:F1}kHz {Format}";
            }
            return $"{SampleRate / 1000.0:F1}kHz {Format}";
        }
    }

    private bool IsDsdFormat()
    {
        if (SampleRate < 1_000_000)
        {
            return false;
        }

        if (BitsPerSample == 1)
        {
            return true;
        }

        return string.Equals(Format, "DSF", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Format, "DFF", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Format, "DSD", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveDsdRateLabel(int sampleRateHz)
    {
        return sampleRateHz switch
        {
            >= 36_000_000 => "DSD1024",
            >= 18_000_000 => "DSD512",
            >= 9_000_000 => "DSD256",
            >= 4_500_000 => "DSD128",
            >= 2_000_000 => "DSD64",
            _ => string.Empty
        };
    }

    /// <summary>
    /// 音質ラベル（"Hi-Res" または "Lossless"、それ以外は空文字）
    /// </summary>
    public string QualityLabel => IsHiRes ? "Hi-Res" : (IsLossless ? "Lossless" : string.Empty);

    /// <summary>
    /// デフォルトコンストラクタ
    /// </summary>
    public Track()
    {
        Id = TrackId.New();
        _albumId = AlbumId.New();
    }

    /// <summary>
    /// トラックエンティティを初期化します
    /// </summary>
    /// <param name="id">トラックID</param>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="title">曲名</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="album">アルバム名</param>
    /// <param name="duration">再生時間</param>
    /// <param name="year">リリース年</param>
    /// <param name="trackNumber">トラック番号</param>
    /// <param name="bitrate">ビットレート（kbps）</param>
    /// <param name="sampleRate">サンプリング周波数（Hz）</param>
    /// <param name="bitsPerSample">量子化ビット数</param>
    /// <param name="format">フォーマット形式</param>
    /// <param name="genre">ジャンル</param>
    /// <param name="isFavorite">お気に入り状態</param>
    /// <param name="isLossless">可逆圧縮かどうか</param>
    /// <param name="isHiRes">ハイレゾ音源かどうか</param>
    /// <param name="albumId">所属アルバムID（未指定時は新規GUIDを採番）</param>
    /// <param name="albumArtist">アルバムアーティスト名（未設定時は空文字）</param>
    /// <param name="fileSizeBytes">音声ファイルのサイズ（バイト・未記録時はnull）</param>
    /// <param name="contentHash">音声コンテンツの高速パーシャルハッシュ（未計算時はnull）</param>
    /// <param name="isAvailable">現在ライブラリ上に実在するかどうか（既定値: true）</param>
    public Track(
        TrackId id,
        AudioPath filePath,
        string title,
        string artist,
        string album,
        TimeSpan duration,
        uint year = 0,
        uint trackNumber = 0,
        int bitrate = 0,
        int sampleRate = 44100,
        int bitsPerSample = 16,
        string format = "MP3",
        string genre = "",
        bool isFavorite = false,
        bool isLossless = false,
        bool isHiRes = false,
        AlbumId? albumId = null,
        string albumArtist = "",
        long? fileSizeBytes = null,
        AudioContentHash? contentHash = null,
        bool isAvailable = true)
    {
        Id = id;
        _filePath = filePath;
        _title = string.IsNullOrWhiteSpace(title) ? filePath.FileName : title.Trim();
        _artist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();
        _albumArtist = albumArtist?.Trim() ?? string.Empty;
        _album = string.IsNullOrWhiteSpace(album) ? "Unknown Album" : album.Trim();
        _albumId = albumId ?? AlbumId.New();
        _duration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        _year = year;
        _trackNumber = trackNumber;
        _bitrate = bitrate;
        _sampleRate = sampleRate;
        _bitsPerSample = bitsPerSample;
        _format = string.IsNullOrWhiteSpace(format) ? "Unknown" : format.Trim();
        _genre = genre?.Trim() ?? string.Empty;
        _isFavorite = isFavorite;
        _isLossless = isLossless;
        _isHiRes = isHiRes;
        _fileSizeBytes = fileSizeBytes;
        _contentHash = contentHash;
        _isAvailable = isAvailable;
    }

    /// <summary>
    /// 楽曲ファイルが別パスへ移動・リネームされた際にファイルパスを更新し、利用可能状態へ復帰させます
    /// </summary>
    /// <param name="newPath">移動先の音声ファイルパス</param>
    public void Relocate(AudioPath newPath)
    {
        if (_filePath != newPath)
        {
            _filePath = newPath;
            OnPropertyChanged(nameof(FilePath));
        }

        MarkAvailable();
    }

    /// <summary>
    /// 楽曲を利用可能状態（ライブラリ上に実在）へ遷移させます
    /// </summary>
    public void MarkAvailable()
    {
        if (!_isAvailable)
        {
            _isAvailable = true;
            OnPropertyChanged(nameof(IsAvailable));
        }
    }

    /// <summary>
    /// 楽曲を利用不可状態（オフライン・一時消失）へ遷移させます
    /// </summary>
    public void MarkUnavailable()
    {
        if (_isAvailable)
        {
            _isAvailable = false;
            OnPropertyChanged(nameof(IsAvailable));
        }
    }

    /// <summary>
    /// お気に入り登録状態を更新します
    /// </summary>
    /// <param name="isFavorite">お気に入り状態</param>
    public void SetFavorite(bool isFavorite)
    {
        if (_isFavorite != isFavorite)
        {
            _isFavorite = isFavorite;
            OnPropertyChanged(nameof(IsFavorite));
        }
    }

    /// <summary>
    /// 再生中状態を更新します
    /// </summary>
    /// <param name="isPlaying">再生中であれば true</param>
    public void SetPlaying(bool isPlaying)
    {
        if (_isPlaying != isPlaying)
        {
            _isPlaying = isPlaying;
            OnPropertyChanged(nameof(IsPlaying));
        }
    }

    /// <summary>
    /// 接続先デバイス上の存在状態を更新します（デバイス上に存在する場合は選択状態を解除します）
    /// </summary>
    /// <param name="isOnDevice">デバイス上に存在すれば true</param>
    public void SetOnDevice(bool isOnDevice)
    {
        if (_isOnDevice != isOnDevice)
        {
            _isOnDevice = isOnDevice;
            OnPropertyChanged(nameof(IsOnDevice));

            if (_isOnDevice && _isSelected)
            {
                _isSelected = false;
                OnPropertyChanged(nameof(IsSelected));
            }
        }
    }

    /// <summary>
    /// 所属アルバム ID を割り当てます
    /// </summary>
    /// <param name="albumId">割り当てるアルバム ID</param>
    public void AssignAlbum(AlbumId albumId)
    {
        if (_albumId != albumId)
        {
            _albumId = albumId;
            OnPropertyChanged(nameof(AlbumId));
        }
    }

    /// <summary>
    /// 音声ファイルサイズ（バイト）を更新します
    /// </summary>
    /// <param name="fileSizeBytes">ファイルサイズ（未取得時は null）</param>
    public void UpdateFileSize(long? fileSizeBytes)
    {
        long? normalized = fileSizeBytes.HasValue ? Math.Max(0L, fileSizeBytes.Value) : null;
        if (_fileSizeBytes != normalized)
        {
            _fileSizeBytes = normalized;
            OnPropertyChanged(nameof(FileSizeBytes));
        }
    }

    /// <summary>
    /// 音声コンテンツハッシュを更新します
    /// </summary>
    /// <param name="contentHash">計算済みコンテンツハッシュ（未計算時は null）</param>
    public void UpdateContentHash(AudioContentHash? contentHash)
    {
        if (_contentHash != contentHash)
        {
            _contentHash = contentHash;
            OnPropertyChanged(nameof(ContentHash));
        }
    }

    /// <summary>
    /// タイトルおよびアーティスト情報を更新します
    /// </summary>
    /// <param name="title">曲名</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="album">アルバム名</param>
    public void UpdateMetadata(string title, string artist, string album)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            string normalizedTitle = title.Trim();
            if (_title != normalizedTitle)
            {
                _title = normalizedTitle;
                OnPropertyChanged(nameof(Title));
            }
        }

        if (!string.IsNullOrWhiteSpace(artist))
        {
            string normalizedArtist = artist.Trim();
            if (_artist != normalizedArtist)
            {
                _artist = normalizedArtist;
                OnPropertyChanged(nameof(Artist));
            }
        }

        if (!string.IsNullOrWhiteSpace(album))
        {
            string normalizedAlbum = album.Trim();
            if (_album != normalizedAlbum)
            {
                _album = normalizedAlbum;
                OnPropertyChanged(nameof(Album));
            }
        }
    }

    /// <summary>
    /// メタデータ抽出結果から楽曲のカタログ情報一式を更新します
    /// </summary>
    /// <param name="title">曲名</param>
    /// <param name="artist">アーティスト名</param>
    /// <param name="albumArtist">アルバムアーティスト名</param>
    /// <param name="album">アルバム名</param>
    /// <param name="duration">再生時間</param>
    /// <param name="year">リリース年</param>
    /// <param name="trackNumber">トラック番号</param>
    /// <param name="genre">ジャンル名</param>
    public void UpdateCatalogMetadata(
        string title,
        string artist,
        string albumArtist,
        string album,
        TimeSpan duration,
        uint year,
        uint trackNumber,
        string genre)
    {
        string normalizedTitle = title ?? string.Empty;
        if (_title != normalizedTitle)
        {
            _title = normalizedTitle;
            OnPropertyChanged(nameof(Title));
        }

        string normalizedArtist = artist ?? string.Empty;
        if (_artist != normalizedArtist)
        {
            _artist = normalizedArtist;
            OnPropertyChanged(nameof(Artist));
        }

        string normalizedAlbumArtist = albumArtist?.Trim() ?? string.Empty;
        if (_albumArtist != normalizedAlbumArtist)
        {
            _albumArtist = normalizedAlbumArtist;
            OnPropertyChanged(nameof(AlbumArtist));
        }

        string normalizedAlbum = album ?? string.Empty;
        if (_album != normalizedAlbum)
        {
            _album = normalizedAlbum;
            OnPropertyChanged(nameof(Album));
        }

        TimeSpan normalizedDuration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        if (_duration != normalizedDuration)
        {
            _duration = normalizedDuration;
            OnPropertyChanged(nameof(Duration));
            OnPropertyChanged(nameof(DurationString));
        }

        if (_year != year)
        {
            _year = year;
            OnPropertyChanged(nameof(Year));
        }

        if (_trackNumber != trackNumber)
        {
            _trackNumber = trackNumber;
            OnPropertyChanged(nameof(TrackNumber));
        }

        string normalizedGenre = genre ?? string.Empty;
        if (_genre != normalizedGenre)
        {
            _genre = normalizedGenre;
            OnPropertyChanged(nameof(Genre));
        }
    }

    /// <summary>
    /// 音声品質およびフォーマット属性を一括更新します
    /// </summary>
    /// <param name="bitrate">ビットレート（kbps）</param>
    /// <param name="sampleRate">サンプリング周波数（Hz）</param>
    /// <param name="bitsPerSample">量子化ビット数（bit）</param>
    /// <param name="format">フォーマット名</param>
    /// <param name="isLossless">可逆圧縮かどうか</param>
    /// <param name="isHiRes">ハイレゾ音源かどうか</param>
    public void UpdateAudioQuality(
        int bitrate,
        int sampleRate,
        int bitsPerSample,
        string format,
        bool isLossless,
        bool isHiRes)
    {
        bool qualityInfoChanged = false;
        bool qualityLabelChanged = false;

        int normalizedBitrate = Math.Max(0, bitrate);
        if (_bitrate != normalizedBitrate)
        {
            _bitrate = normalizedBitrate;
            OnPropertyChanged(nameof(Bitrate));
            qualityInfoChanged = true;
        }

        int normalizedSampleRate = Math.Max(0, sampleRate);
        if (_sampleRate != normalizedSampleRate)
        {
            _sampleRate = normalizedSampleRate;
            OnPropertyChanged(nameof(SampleRate));
            qualityInfoChanged = true;
        }

        int normalizedBits = Math.Max(0, bitsPerSample);
        if (_bitsPerSample != normalizedBits)
        {
            _bitsPerSample = normalizedBits;
            OnPropertyChanged(nameof(BitsPerSample));
            qualityInfoChanged = true;
        }

        string normalizedFormat = format ?? string.Empty;
        if (_format != normalizedFormat)
        {
            _format = normalizedFormat;
            OnPropertyChanged(nameof(Format));
            qualityInfoChanged = true;
        }

        if (_isLossless != isLossless)
        {
            _isLossless = isLossless;
            OnPropertyChanged(nameof(IsLossless));
            qualityLabelChanged = true;
        }

        if (_isHiRes != isHiRes)
        {
            _isHiRes = isHiRes;
            OnPropertyChanged(nameof(IsHiRes));
            qualityLabelChanged = true;
        }

        if (qualityInfoChanged)
        {
            OnPropertyChanged(nameof(QualityInfo));
        }

        if (qualityLabelChanged)
        {
            OnPropertyChanged(nameof(QualityLabel));
        }
    }

    /// <summary>
    /// 別インスタンスの楽曲メタデータ・音質・ファイル属性を本インスタンスへ同期します
    /// </summary>
    /// <param name="source">同期元の楽曲エンティティ</param>
    public void SyncMetadataFrom(Track source)
    {
        ArgumentNullException.ThrowIfNull(source);

        UpdateCatalogMetadata(
            source.Title,
            source.Artist,
            source.AlbumArtist,
            source.Album,
            source.Duration,
            source.Year,
            source.TrackNumber,
            source.Genre);

        UpdateAudioQuality(
            source.Bitrate,
            source.SampleRate,
            source.BitsPerSample,
            source.Format,
            source.IsLossless,
            source.IsHiRes);

        UpdateFileSize(source.FileSizeBytes);
        UpdateContentHash(source.ContentHash);

        if (source.IsAvailable)
        {
            MarkAvailable();
        }
        else
        {
            MarkUnavailable();
        }
    }

    /// <summary>
    /// プロパティ値変更時に発生するイベント
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// プロパティ変更通知を発行します
    /// </summary>
    /// <param name="propertyName">プロパティ名</param>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    #region Equality Members
    /// <summary>
    /// 指定されたトラックと等価であるかを判定します（TrackId のみによるエンティティ同一性判定）
    /// </summary>
    /// <param name="other">比較対象のトラック</param>
    /// <returns>等価な場合はtrue、それ以外はfalse</returns>
    public bool Equals(Track? other)
    {
        if (ReferenceEquals(null, other)) return false;
        if (ReferenceEquals(this, other)) return true;
        return Id.Equals(other.Id);
    }

    /// <summary>
    /// 指定されたオブジェクトと等価であるかを判定します
    /// </summary>
    /// <param name="obj">比較対象のオブジェクト</param>
    /// <returns>等価な場合はtrue、それ以外はfalse</returns>
    public override bool Equals(object? obj) => Equals(obj as Track);

    /// <summary>
    /// トラックのハッシュコードを取得します（TrackId 基準）
    /// </summary>
    /// <returns>ハッシュコード</returns>
    public override int GetHashCode()
    {
        return Id.GetHashCode();
    }

    /// <summary>
    /// 2つのトラックが等価であるかを判定します
    /// </summary>
    /// <param name="left">左辺のトラック</param>
    /// <param name="right">右辺のトラック</param>
    /// <returns>等価な場合はtrue、それ以外はfalse</returns>
    public static bool operator ==(Track? left, Track? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        return left.Equals(right);
    }

    /// <summary>
    /// 2つのトラックが異なるかを判定します
    /// </summary>
    /// <param name="left">左辺のトラック</param>
    /// <param name="right">右辺のトラック</param>
    /// <returns>異なる場合はtrue、それ以外はfalse</returns>
    public static bool operator !=(Track? left, Track? right)
    {
        return !(left == right);
    }
    #endregion

    /// <summary>
    /// トラックの文字列表現を取得します
    /// </summary>
    /// <returns>アーティスト名と曲名および品質情報</returns>
    public override string ToString() => $"{Artist} - {Title} ({QualityInfo})";
}
