using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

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
        var label = sut.QualityLabel;

        // Assert
        Assert.Equal(expectedIsHiRes, sut.IsHiRes);
        if (expectedIsHiRes)
        {
            Assert.Equal("Hi-Res", label);
        }
    }

    /// <summary>
    /// 拡張子の指定により、ロスレス音源として正しく判定され、適切な品質ラベルが設定されるかを検証します。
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
    public void IsLossless判定_各種拡張子の指定_期待されるLossless判定結果とラベルを返す(string extension, bool expectedIsLossless)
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
        var label = sut.QualityLabel;

        // Assert
        Assert.Equal(expectedIsLossless, sut.IsLossless);
        if (expectedIsLossless)
        {
            Assert.Equal("Lossless", label);
        }
        else
        {
            Assert.Equal("", label);
        }
    }

    /// <summary>
    /// サンプリングレート、ビット深度、ビットレートの組み合わせに応じた音質情報フォーマット文字列が正しく生成されるかを検証します。
    /// </summary>
    [Theory]
    [InlineData(16, 44100, 0, "FLAC", "16bit/44.1kHz FLAC")]
    [InlineData(24, 96000, 0, "WAV", "24bit/96.0kHz WAV")]
    [InlineData(0, 44100, 320, "MP3", "320kbps/44.1kHz MP3")]
    [InlineData(0, 48000, 256, "AAC", "256kbps/48.0kHz AAC")]
    [InlineData(0, 44100, 0, "MP4", "44.1kHz MP4")]
    [InlineData(1, 2822400, 5644, "DSF", "1bit/2.8MHz DSF (DSD64)")]
    [InlineData(1, 5644800, 11289, "DFF", "1bit/5.6MHz DFF (DSD128)")]
    [InlineData(1, 11289600, 22579, "DSF", "1bit/11.3MHz DSF (DSD256)")]
    public void QualityInfo_各種音質情報の組み合わせ_期待されるフォーマット文字列を返す(int bits, int sampleRate, int bitrate, string format, string expected)
    {
        // Arrange
        var sut = new Track
        {
            BitsPerSample = bits,
            SampleRate = sampleRate,
            Bitrate = bitrate,
            Format = format
        };

        // Act
        var actual = sut.QualityInfo;

        // Assert
        Assert.Equal(expected, actual);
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
    /// MarkUnavailableおよびMarkAvailableによりIsAvailableが適切に遷移しPropertyChangedが通知されることを検証します。
    /// </summary>
    [Fact]
    public void MarkUnavailableとMarkAvailable_状態遷移時_IsAvailableとPropertyChangedが正しく更新されること()
    {
        // Arrange
        var sut = new Track();
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.MarkUnavailable();
        bool afterUnavailable = sut.IsAvailable;
        sut.MarkAvailable();
        bool afterAvailable = sut.IsAvailable;

        // Assert
        Assert.False(afterUnavailable);
        Assert.True(afterAvailable);
        Assert.Contains(nameof(Track.IsAvailable), notified);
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
    /// AlbumIdを変更した際、PropertyChangedが通知され値が更新されることを検証します。
    /// </summary>
    [Fact]
    public void AlbumId変更時_値が更新されPropertyChangedが通知されること()
    {
        // Arrange
        var sut = new Track();
        var newAlbumId = AlbumId.New();
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.AssignAlbum(newAlbumId);

        // Assert
        Assert.Equal(newAlbumId, sut.AlbumId);
        Assert.Contains(nameof(Track.AlbumId), notified);
    }

    /// <summary>
    /// IsOnDeviceをtrueに設定した際、PropertyChangedが通知され、選択状態が自動解除されることを検証します。
    /// </summary>
    [Fact]
    public void IsOnDevice_Trueを設定した場合_PropertyChanged通知とIsSelected自動解除が行われること()
    {
        // Arrange
        var sut = new Track { IsSelected = true };
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.SetOnDevice(true);

        // Assert
        Assert.True(sut.IsOnDevice);
        Assert.False(sut.IsSelected);
        Assert.Contains(nameof(Track.IsOnDevice), notified);
        Assert.Contains(nameof(Track.IsSelected), notified);
    }

    /// <summary>
    /// IsOnDeviceがtrueのトラックに対してIsSelectedをtrueに設定しても選択されないことを検証します。
    /// </summary>
    [Fact]
    public void IsSelected_IsOnDeviceがTrueの場合_Trueを設定してもFalseを維持すること()
    {
        // Arrange
        var sut = new Track { IsOnDevice = true };

        // Act
        sut.IsSelected = true;

        // Assert
        Assert.False(sut.IsSelected);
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
    /// ドメインメソッド（UpdateCatalogMetadata・UpdateAudioQuality・UpdateFileSize・SetPlaying・SyncMetadataFrom）経由で
    /// 不変条件チェック付きの状態遷移と PropertyChanged 通知が正しく行われることを検証します。
    /// </summary>
    [Fact]
    public void カプセル化ドメインメソッド_状態遷移とSyncMetadataFrom実行時_不変条件と変更通知が正しく機能すること()
    {
        // Arrange
        var sut = new Track();
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.UpdateCatalogMetadata("Song A", "Artist A", "  Album Artist  ", "Album A", TimeSpan.FromSeconds(-10), 2026, 3, "Jazz");
        sut.UpdateAudioQuality(-100, 96000, 24, "FLAC", isLossless: true, isHiRes: true);
        sut.UpdateFileSize(-50);
        sut.SetPlaying(true);

        var copyTarget = new Track();
        copyTarget.SyncMetadataFrom(sut);

        // Assert
        Assert.Equal("Song A", sut.Title);
        Assert.Equal("Album Artist", sut.AlbumArtist);
        Assert.Equal(TimeSpan.Zero, sut.Duration);
        Assert.Equal(0, sut.Bitrate);
        Assert.Equal(96000, sut.SampleRate);
        Assert.Equal(0L, sut.FileSizeBytes);
        Assert.True(sut.IsPlaying);
        Assert.Contains(nameof(Track.QualityInfo), notified);
        Assert.Contains(nameof(Track.QualityLabel), notified);
        Assert.Equal("Song A", copyTarget.Title);
        Assert.Equal("Hi-Res", copyTarget.QualityLabel);
    }
}
