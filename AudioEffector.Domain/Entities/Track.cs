using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 楽曲（音楽トラック）を表すドメインエンティティ
/// </summary>
public class Track : Entity<TrackId>
{
    private readonly List<TagName> _tags = new();
    private readonly ReadOnlyCollection<TagName> _readOnlyTags;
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
    private long? _fileSizeBytes;
    private AudioContentHash? _contentHash;
    private bool _isAvailable = true;

    /// <summary>
    /// 楽曲に付与されているカスタムタグ一覧（読み取り専用）
    /// </summary>
    public IReadOnlyList<TagName> Tags => _readOnlyTags;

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
    /// お気に入りに登録されているかどうか
    /// </summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        init => _isFavorite = value;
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
    /// デフォルトコンストラクタ（既定値初期化・テスト用オブジェクト初期化子向け。
    /// プロダクションコードでは正規化付きコンストラクタを使用してください）
    /// </summary>
    public Track()
        : base(TrackId.New())
    {
        _albumId = AlbumId.New();
        _readOnlyTags = _tags.AsReadOnly();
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
        : base(id)
    {
        _filePath = filePath;
        _title = string.IsNullOrWhiteSpace(title) ? filePath.FileName : title.Trim();
        _artist = string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist.Trim();
        _albumArtist = albumArtist?.Trim() ?? string.Empty;
        _album = string.IsNullOrWhiteSpace(album) ? "Unknown Album" : album.Trim();
        _albumId = albumId ?? AlbumId.New();
        _duration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        _year = year;
        _trackNumber = trackNumber;
        _bitrate = Math.Max(0, bitrate);
        _sampleRate = Math.Max(0, sampleRate);
        _bitsPerSample = Math.Max(0, bitsPerSample);
        _format = string.IsNullOrWhiteSpace(format) ? "Unknown" : format.Trim();
        _genre = genre?.Trim() ?? string.Empty;
        _isFavorite = isFavorite;
        _isLossless = isLossless;
        _isHiRes = isHiRes;
        _fileSizeBytes = fileSizeBytes.HasValue ? Math.Max(0L, fileSizeBytes.Value) : null;
        _contentHash = contentHash;
        _isAvailable = isAvailable;
        _readOnlyTags = _tags.AsReadOnly();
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
        }

        MarkAvailable();
    }

    /// <summary>
    /// 楽曲を利用可能状態（ライブラリ上に実在）へ遷移させます
    /// </summary>
    public void MarkAvailable()
    {
        _isAvailable = true;
    }

    /// <summary>
    /// 楽曲を利用不可状態（オフライン・一時消失）へ遷移させます
    /// </summary>
    public void MarkUnavailable()
    {
        _isAvailable = false;
    }

    /// <summary>
    /// お気に入り登録状態を更新します
    /// </summary>
    /// <param name="isFavorite">お気に入り状態</param>
    public void SetFavorite(bool isFavorite)
    {
        _isFavorite = isFavorite;
    }

    /// <summary>
    /// カスタムタグを追加します（空タグおよび大文字・小文字を区別した完全一致での重複を防止します）
    /// </summary>
    /// <param name="tag">追加するタグ名</param>
    /// <returns>新規に追加された場合は true、空または既に付与済みの場合は false</returns>
    public bool AddTag(TagName tag)
    {
        if (tag.IsEmpty || _tags.Contains(tag))
        {
            return false;
        }

        _tags.Add(tag);
        return true;
    }

    /// <summary>
    /// カスタムタグを削除します（大文字・小文字を区別して一致するタグを削除します）
    /// </summary>
    /// <param name="tag">削除するタグ名</param>
    /// <returns>削除された場合は true、該当タグが存在しない場合は false</returns>
    public bool RemoveTag(TagName tag)
    {
        if (tag.IsEmpty)
        {
            return false;
        }

        return _tags.Remove(tag);
    }

    /// <summary>
    /// 指定されたカスタムタグが付与されているかどうかを判定します（大文字・小文字を区別）
    /// </summary>
    /// <param name="tag">判定するタグ名</param>
    /// <returns>付与されている場合は true</returns>
    public bool HasTag(TagName tag)
    {
        return !tag.IsEmpty && _tags.Contains(tag);
    }

    /// <summary>
    /// 楽曲のカスタムタグ一覧を指定されたタグ集合で置き換えます（空タグ・重複は自動排除します）
    /// </summary>
    /// <param name="tags">反映するタグ一覧（null の場合は全タグをクリア）</param>
    public void ReplaceTags(IEnumerable<TagName>? tags)
    {
        _tags.Clear();
        if (tags == null)
        {
            return;
        }

        foreach (TagName tag in tags)
        {
            AddTag(tag);
        }
    }

    /// <summary>
    /// 所属アルバム ID を割り当てます
    /// </summary>
    /// <param name="albumId">割り当てるアルバム ID</param>
    public void AssignAlbum(AlbumId albumId)
    {
        _albumId = albumId;
    }

    /// <summary>
    /// 音声ファイルサイズ（バイト）を更新します
    /// </summary>
    /// <param name="fileSizeBytes">ファイルサイズ（未取得時は null）</param>
    public void UpdateFileSize(long? fileSizeBytes)
    {
        _fileSizeBytes = fileSizeBytes.HasValue ? Math.Max(0L, fileSizeBytes.Value) : null;
    }

    /// <summary>
    /// 音声コンテンツハッシュを更新します
    /// </summary>
    /// <param name="contentHash">計算済みコンテンツハッシュ（未計算時は null）</param>
    public void UpdateContentHash(AudioContentHash? contentHash)
    {
        _contentHash = contentHash;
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
            _title = title.Trim();
        }

        if (!string.IsNullOrWhiteSpace(artist))
        {
            _artist = artist.Trim();
        }

        if (!string.IsNullOrWhiteSpace(album))
        {
            _album = album.Trim();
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
        _title = title ?? string.Empty;
        _artist = artist ?? string.Empty;
        _albumArtist = albumArtist?.Trim() ?? string.Empty;
        _album = album ?? string.Empty;
        _duration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        _year = year;
        _trackNumber = trackNumber;
        _genre = genre ?? string.Empty;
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
        _bitrate = Math.Max(0, bitrate);
        _sampleRate = Math.Max(0, sampleRate);
        _bitsPerSample = Math.Max(0, bitsPerSample);
        _format = format ?? string.Empty;
        _isLossless = isLossless;
        _isHiRes = isHiRes;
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
    /// トラックの文字列表現を取得します
    /// </summary>
    /// <returns>アーティスト名と曲名およびフォーマット</returns>
    public override string ToString() => $"{Artist} - {Title} ({Format})";
}
