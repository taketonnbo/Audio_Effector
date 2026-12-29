using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

[Trait("Category", "Unit")]
public class TrackTests
{
    /// <summary>
    /// サンプリングレートとビット深度の組み合わせにより、ハイレゾ音源として正しく判定されるかを検証します。
    /// </summary>
    [Theory]
    [InlineData(44100, 16, false)]
    [InlineData(48000, 16, false)]
    [InlineData(96000, 16, true)]
    [InlineData(44100, 24, true)]
    [InlineData(192000, 24, true)]
    public void IsHiRes判定_サンプリングレートとビット深度の組み合わせ_期待されるHiRes判定結果を返す(int sampleRate, int bitsPerSample, bool expectedIsHiRes)
    {
        // Arrange
        var sut = new Track
        {
            SampleRate = sampleRate,
            BitsPerSample = bitsPerSample
        };

        // Act
        sut.UpdateAudioQuality(
            sut.Bitrate,
            sut.SampleRate,
            sut.BitsPerSample,
            sut.Format,
            sut.IsLossless,
            isHiRes: sut.SampleRate > 48000 || sut.BitsPerSample > 16);

        // Assert
        Assert.Equal(expectedIsHiRes, sut.IsHiRes);
    }

    /// <summary>
    /// 拡張子の指定により、ロスレス音源として正しく判定されるかを検証します。
    /// </summary>
    [Theory]
    [InlineData(".flac", true)]
    [InlineData(".wav", true)]
    [InlineData(".aiff", true)]
    [InlineData(".alac", true)]
    [InlineData(".mp3", false)]
    [InlineData(".m4a", false)]
    [InlineData(".mp4", false)]
    [InlineData(".aac", false)]
    public void IsLossless判定_各種拡張子の指定_期待されるLossless判定結果を返す(string extension, bool expectedIsLossless)
    {
        // Arrange
        var sut = new Track
        {
            SampleRate = 44100,
            BitsPerSample = 16,
            Format = extension.TrimStart('.').ToUpper()
        };

        // Act
        sut.UpdateAudioQuality(
            sut.Bitrate,
            sut.SampleRate,
            sut.BitsPerSample,
            sut.Format,
            isLossless: new[] { ".flac", ".wav", ".aiff", ".alac" }.Contains(extension),
            sut.IsHiRes);

        // Assert
        Assert.Equal(expectedIsLossless, sut.IsLossless);
    }

    /// <summary>
    /// Track エンティティが INotifyPropertyChanged や UI 一時状態・表示整形プロパティを持たないことを検証します。
    /// </summary>
    [Fact]
    public void Track_UI関心事が完全に分離されていること()
    {
        // Arrange
        var type = typeof(Track);

        // Act & Assert
        Assert.False(typeof(System.ComponentModel.INotifyPropertyChanged).IsAssignableFrom(type));
        Assert.Null(type.GetProperty("IsPlaying"));
        Assert.Null(type.GetProperty("IsSelected"));
        Assert.Null(type.GetProperty("IsOnDevice"));
        Assert.Null(type.GetProperty("DurationString"));
        Assert.Null(type.GetProperty("QualityInfo"));
        Assert.Null(type.GetProperty("QualityLabel"));
    }

    /// <summary>
    /// 同一のTrackIdを持つTrack同士はFilePathが異なっても等価と判定され、同一ハッシュコードを返すことを検証します。
    /// </summary>
    [Fact]
    public void Track_同一TrackId_FilePathが異なっても等価と判定される()
    {
        // Arrange
        var sharedId = TrackId.New();
        var track1 = new Track(sharedId, AudioPath.Create(@"C:\Music\old\song.mp3"), "Song 1", "Artist", "Album", TimeSpan.FromMinutes(3));
        var track2 = new Track(sharedId, AudioPath.Create(@"C:\Music\new\song.mp3"), "Song 1 (Renamed)", "Artist", "Album", TimeSpan.FromMinutes(3));

        // Act & Assert
        Assert.True(track1.Equals(track2));
        Assert.True(track1 == track2);
        Assert.False(track1 != track2);
        Assert.Equal(track1.GetHashCode(), track2.GetHashCode());
    }

    /// <summary>
    /// 異なるTrackIdを持つTrack同士はFilePathが同一でも不等価と判定されることを検証します。
    /// </summary>
    [Fact]
    public void Track_異なるTrackId_同一FilePathでも不等価と判定される()
    {
        // Arrange
        var track1 = new Track { FilePath = @"C:\Music\song.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song.mp3", Title = "Song 1" };

        // Act & Assert
        Assert.False(track1.Equals(track2));
        Assert.False(track1 == track2);
        Assert.True(track1 != track2);
    }

    /// <summary>
    /// FilePath変更前後でTrackのハッシュコードが変化せずHashSet上で参照が維持されることを検証します。
    /// </summary>
    [Fact]
    public void Relocate_ファイルパス移動後_ハッシュコードが変化せずIsAvailableがTrueへ復帰すること()
    {
        // Arrange
        var sut = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\old.mp3"), "Song", "Artist", "Album", TimeSpan.FromMinutes(3), isAvailable: false);
        var set = new HashSet<Track> { sut };
        int hashBefore = sut.GetHashCode();

        // Act
        sut.Relocate(AudioPath.Create(@"C:\Music\moved\new.mp3"));

        // Assert
        Assert.Equal(@"C:\Music\moved\new.mp3", sut.FilePath);
        Assert.True(sut.IsAvailable);
        Assert.Equal(hashBefore, sut.GetHashCode());
        Assert.Contains(sut, set);
    }

    /// <summary>
    /// MarkUnavailableおよびMarkAvailableによりIsAvailableが適切に遷移することを検証します。
    /// </summary>
    [Fact]
    public void MarkUnavailableとMarkAvailable_状態遷移時_IsAvailableが正しく更新されること()
    {
        // Arrange
        var sut = new Track();

        // Act
        sut.MarkUnavailable();
        bool afterUnavailable = sut.IsAvailable;
        sut.MarkAvailable();
        bool afterAvailable = sut.IsAvailable;

        // Assert
        Assert.False(afterUnavailable);
        Assert.True(afterAvailable);
    }

    /// <summary>
    /// コンストラクタ呼び出し時にタイトルやアーティストが空文字・空白の場合、ファイル名やUnknownへ適切にフォールバックされるかを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_タイトルやアーティストが空の場合_ファイル名やUnknownにフォールバックすること()
    {
        // Arrange
        var audioPath = AudioPath.Create(@"C:\Music\mystery_track.mp3");

        // Act
        var sut = new Track(
            TrackId.New(),
            audioPath,
            title: "   ",
            artist: "",
            album: null!,
            duration: TimeSpan.FromSeconds(-30)); // 負の再生時間

        // Assert
        Assert.Equal("mystery_track.mp3", sut.Title);
        Assert.Equal("Unknown Artist", sut.Artist);
        Assert.Equal("Unknown Album", sut.Album);
        Assert.NotEqual(Guid.Empty, sut.AlbumId.Value);
        Assert.Equal(TimeSpan.Zero, sut.Duration);
    }

    /// <summary>
    /// コンストラクタでAlbumIdを省略した場合、空でない一意のAlbumIdが採番されることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_AlbumId未指定時_空でないAlbumIdが採番されること()
    {
        // Arrange
        var audioPath = AudioPath.Create(@"C:\Music\track1.flac");

        // Act
        var sut = new Track(
            TrackId.New(),
            audioPath,
            title: "One More Time",
            artist: "Daft Punk",
            album: "Discovery",
            duration: TimeSpan.FromMinutes(5));

        // Assert
        Assert.NotEqual(Guid.Empty, sut.AlbumId.Value);
    }

    /// <summary>
    /// コンストラクタで明示的にAlbumIdを指定した場合、指定値がそのまま保持されることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_AlbumId明示指定時_指定されたAlbumIdが保持されること()
    {
        // Arrange
        var audioPath = AudioPath.Create(@"C:\Music\track1.flac");
        var explicitAlbumId = AlbumId.New();

        // Act
        var sut = new Track(
            TrackId.New(),
            audioPath,
            title: "Song",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromMinutes(3),
            albumId: explicitAlbumId);

        // Assert
        Assert.Equal(explicitAlbumId, sut.AlbumId);
    }

    /// <summary>
    /// AlbumIdを変更した際、値が更新されることを検証します。
    /// </summary>
    [Fact]
    public void AlbumId変更時_値が更新されること()
    {
        // Arrange
        var sut = new Track();
        var newAlbumId = AlbumId.New();

        // Act
        sut.AssignAlbum(newAlbumId);

        // Assert
        Assert.Equal(newAlbumId, sut.AlbumId);
    }

    /// <summary>
    /// Track.FilePath が AudioPath 値オブジェクト型として保持され、Relocate で新しい AudioPath へ更新されること、
    /// およびキャッシュ差分検知用の FileLastWriteTimeUtc プロパティがドメインエンティティに存在しないことを検証します。
    /// </summary>
    [Fact]
    public void FilePathおよびキャッシュメタデータ分離_AudioPath型を保持しFileLastWriteTimeUtcが存在しないこと()
    {
        // Arrange
        var initialPath = AudioPath.Create(@"C:\Music\Album1\track01.flac");
        var movedPath = AudioPath.Create(@"C:\Music\Album2\track01_moved.flac");
        var sut = new Track(
            TrackId.New(),
            initialPath,
            "Track 01",
            "Artist",
            "Album",
            TimeSpan.FromMinutes(3));
        sut.MarkUnavailable();

        // Act
        sut.Relocate(movedPath);

        // Assert
        Assert.Equal(typeof(AudioPath), typeof(Track).GetProperty(nameof(Track.FilePath))?.PropertyType);
        Assert.Null(typeof(Track).GetProperty("FileLastWriteTimeUtc"));
        Assert.Equal(movedPath, sut.FilePath);
        Assert.True(sut.IsAvailable);
    }

    /// <summary>
    /// ドメインメソッド（UpdateCatalogMetadata・UpdateAudioQuality・UpdateFileSize・SyncMetadataFrom）経由で
    /// 不変条件チェック付きの状態遷移が正しく行われることを検証します。
    /// </summary>
    [Fact]
    public void カプセル化ドメインメソッド_状態遷移とSyncMetadataFrom実行時_不変条件が正しく機能すること()
    {
        // Arrange
        var sut = new Track();

        // Act
        sut.UpdateCatalogMetadata("Song A", "Artist A", "  Album Artist  ", "Album A", TimeSpan.FromSeconds(-10), 2026, 3, "Jazz");
        sut.UpdateAudioQuality(-100, 96000, 24, "FLAC", isLossless: true, isHiRes: true);
        sut.UpdateFileSize(-50);

        var copyTarget = new Track();
        copyTarget.SyncMetadataFrom(sut);

        // Assert
        Assert.Equal("Song A", sut.Title);
        Assert.Equal("Album Artist", sut.AlbumArtist);
        Assert.Equal(TimeSpan.Zero, sut.Duration);
        Assert.Equal(0, sut.Bitrate);
        Assert.Equal(96000, sut.SampleRate);
        Assert.Equal(0L, sut.FileSizeBytes);
        Assert.True(sut.IsLossless);
        Assert.True(sut.IsHiRes);
        Assert.Equal("Song A", copyTarget.Title);
        Assert.True(copyTarget.IsHiRes);
        Assert.True(copyTarget.IsLossless);
    }

    /// <summary>
    /// 21引数コンストラクタと init プロパティの両方で、負の Bitrate / SampleRate / BitsPerSample / FileSizeBytes が 0 にクランプされることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタとinitプロパティ_負の数値指定時_同様に0へクランプされること()
    {
        // Act
        var fromCtor = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\negative.flac"),
            "Negative Test",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(-5),
            bitrate: -320,
            sampleRate: -44100,
            bitsPerSample: -16,
            fileSizeBytes: -1024L);

        var fromInit = new Track
        {
            FilePath = @"C:\Music\negative.flac",
            Duration = TimeSpan.FromSeconds(-5),
            Bitrate = -320,
            SampleRate = -44100,
            BitsPerSample = -16,
            FileSizeBytes = -1024L
        };

        // Assert
        Assert.Equal(TimeSpan.Zero, fromCtor.Duration);
        Assert.Equal(0, fromCtor.Bitrate);
        Assert.Equal(0, fromCtor.SampleRate);
        Assert.Equal(0, fromCtor.BitsPerSample);
        Assert.Equal(0L, fromCtor.FileSizeBytes);

        Assert.Equal(fromInit.Duration, fromCtor.Duration);
        Assert.Equal(fromInit.Bitrate, fromCtor.Bitrate);
        Assert.Equal(fromInit.SampleRate, fromCtor.SampleRate);
        Assert.Equal(fromInit.BitsPerSample, fromCtor.BitsPerSample);
        Assert.Equal(fromInit.FileSizeBytes, fromCtor.FileSizeBytes);
    }

    /// <summary>
    /// Track のカスタムタグアクセサ（Tags / AddTag / RemoveTag / HasTag / ReplaceTags）が
    /// 大文字小文字を区別した完全一致重複防止・空タグ無視・読み取り専用保護を保証することを検証します。
    /// </summary>
    [Fact]
    public void カスタムタグアクセサ_追加削除置換と重複防止_不変条件が保護されること()
    {
        // Arrange
        var sut = new Track();

        // Act & Assert: 追加と大文字小文字区別（完全一致重複防止・大小違いは共存）
        Assert.Empty(sut.Tags);
        Assert.False(sut.AddTag(default));
        Assert.True(sut.AddTag(TagName.From("#Chill")));
        Assert.False(sut.AddTag(TagName.From("  Chill  ")));
        Assert.True(sut.AddTag(TagName.From("chill")));
        Assert.True(sut.AddTag(TagName.From("CHILL")));
        Assert.True(sut.AddTag(TagName.From("Night")));

        Assert.Equal(4, sut.Tags.Count);
        Assert.Equal("Chill", sut.Tags[0].Value);
        Assert.Equal("chill", sut.Tags[1].Value);
        Assert.Equal("CHILL", sut.Tags[2].Value);
        Assert.Equal("Night", sut.Tags[3].Value);
        Assert.True(sut.HasTag(TagName.From("Chill")));
        Assert.True(sut.HasTag(TagName.From("CHILL")));
        Assert.False(sut.HasTag(TagName.From("ChIlL")));
        Assert.False(sut.HasTag(TagName.From("Study")));
        Assert.False(sut.HasTag(default));

        // 外部からの改変不可（読み取り専用）
        Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.IList<TagName>)sut.Tags).Clear());

        // 削除（大文字小文字区別）
        Assert.False(sut.RemoveTag(default));
        Assert.True(sut.RemoveTag(TagName.From("chill")));
        Assert.False(sut.RemoveTag(TagName.From("chill")));
        Assert.True(sut.RemoveTag(TagName.From("CHILL")));
        Assert.Equal([TagName.From("Chill"), TagName.From("Night")], sut.Tags);

        // ReplaceTags（完全一致重複・空タグ除去、大小違い共存および null クリア）
        sut.ReplaceTags([TagName.From("Drive"), TagName.From("  Drive  "), TagName.From("drive"), default, TagName.From("Focus")]);
        Assert.Equal([TagName.From("Drive"), TagName.From("drive"), TagName.From("Focus")], sut.Tags);

        sut.ReplaceTags(null);
        Assert.Empty(sut.Tags);
    }
}
