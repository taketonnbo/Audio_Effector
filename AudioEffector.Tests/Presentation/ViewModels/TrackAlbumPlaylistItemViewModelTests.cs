using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="TrackItemViewModel"/>、<see cref="AlbumItemViewModel"/>、<see cref="PlaylistItemViewModel"/>
/// および <see cref="TrackDisplayFormatter"/> の UI 状態管理・表示整形・アルバム⇔トラック連動を検証する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public sealed class TrackAlbumPlaylistItemViewModelTests
{
    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(225, "03:45")]
    [InlineData(5025, "1:23:45")]
    [InlineData(-10, "00:00")]
    public void TrackItemViewModel_DurationString_再生時間に応じたフォーマット文字列を返す(int seconds, string expected)
    {
        // Arrange
        var track = new Track { Duration = TimeSpan.FromSeconds(seconds) };
        var sut = new TrackItemViewModel(track);

        // Act & Assert
        Assert.Equal(expected, sut.DurationString);
    }

    [Theory]
    [InlineData(16, 44100, 0, "FLAC", "16bit/44.1kHz FLAC")]
    [InlineData(24, 96000, 0, "WAV", "24bit/96.0kHz WAV")]
    [InlineData(0, 44100, 320, "MP3", "320kbps/44.1kHz MP3")]
    [InlineData(0, 48000, 256, "AAC", "256kbps/48.0kHz AAC")]
    [InlineData(0, 44100, 0, "MP4", "44.1kHz MP4")]
    [InlineData(1, 2822400, 5644, "DSF", "1bit/2.8MHz DSF (DSD64)")]
    [InlineData(1, 5644800, 11289, "DFF", "1bit/5.6MHz DFF (DSD128)")]
    [InlineData(1, 11289600, 22579, "DSF", "1bit/11.3MHz DSF (DSD256)")]
    public void TrackItemViewModel_QualityInfo_音質属性に応じたフォーマット文字列を返す(
        int bits, int sampleRate, int bitrate, string format, string expected)
    {
        // Arrange
        var track = new Track
        {
            BitsPerSample = bits,
            SampleRate = sampleRate,
            Bitrate = bitrate,
            Format = format,
        };
        var sut = new TrackItemViewModel(track);

        // Act & Assert
        Assert.Equal(expected, sut.QualityInfo);
    }

    [Theory]
    [InlineData(true, true, "Hi-Res")]
    [InlineData(true, false, "Hi-Res")]
    [InlineData(false, true, "Lossless")]
    [InlineData(false, false, "")]
    public void TrackItemViewModel_QualityLabel_音質フラグに応じたラベルを返す(bool isHiRes, bool isLossless, string expected)
    {
        // Arrange
        var track = new Track { IsHiRes = isHiRes, IsLossless = isLossless };
        var sut = new TrackItemViewModel(track);

        // Act & Assert
        Assert.Equal(expected, sut.QualityLabel);
    }

    [Fact]
    public void TrackItemViewModel_IsOnDeviceをTrueに設定した場合_PropertyChanged通知とIsSelected自動解除が行われること()
    {
        // Arrange
        var sut = new TrackItemViewModel(new Track()) { IsSelected = true };
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.SetOnDevice(true);

        // Assert
        Assert.True(sut.IsOnDevice);
        Assert.False(sut.IsSelected);
        Assert.Contains(nameof(TrackItemViewModel.IsOnDevice), notified);
        Assert.Contains(nameof(TrackItemViewModel.IsSelected), notified);
    }

    [Fact]
    public void TrackItemViewModel_IsOnDeviceがTrueの場合_IsSelectedへTrueを設定してもFalseを維持すること()
    {
        // Arrange
        var sut = new TrackItemViewModel(new Track()) { IsOnDevice = true };

        // Act
        sut.IsSelected = true;

        // Assert
        Assert.False(sut.IsSelected);
    }

    [Fact]
    public void AlbumItemViewModel_RepresentativeTrackFilePath_空なら空文字で有効トラックがあれば先頭有効パスを返す()
    {
        // Arrange
        var emptySut = new AlbumItemViewModel(new Album("Empty", "Artist"));
        var populatedSut = new AlbumItemViewModel(new Album("Populated", "Artist", 2024, new[]
        {
            new Track { Title = "No Path", FilePath = string.Empty },
            new Track { Title = "Valid Path", FilePath = @"C:\music\track1.flac" },
            new Track { Title = "Second Path", FilePath = @"C:\music\track2.flac" },
        }));

        // Act & Assert
        Assert.Equal(string.Empty, emptySut.RepresentativeTrackFilePath);
        Assert.Equal(@"C:\music\track1.flac", populatedSut.RepresentativeTrackFilePath);
    }

    [Fact]
    public void AlbumItemViewModel_IsSelected_一部トラックのみIsOnDeviceの場合_未転送トラックのみ選択されること()
    {
        // Arrange
        var transferredTrack = new Track { Title = "Track 1", FilePath = @"C:\music\01.flac" };
        var pendingTrack = new Track { Title = "Track 2", FilePath = @"C:\music\02.flac" };
        var transferredVm = new TrackItemViewModel(transferredTrack) { IsOnDevice = true };
        var pendingVm = new TrackItemViewModel(pendingTrack) { IsOnDevice = false };
        var map = new Dictionary<TrackId, TrackItemViewModel>
        {
            [transferredTrack.Id] = transferredVm,
            [pendingTrack.Id] = pendingVm,
        };
        var sut = new AlbumItemViewModel(
            new Album("Discovery", "Daft Punk", 2001, new[] { transferredTrack, pendingTrack }),
            t => map[t.Id]);

        // Act
        sut.IsSelected = true;

        // Assert
        Assert.False(sut.IsOnDevice);
        Assert.True(sut.IsSelected);
        Assert.False(transferredVm.IsSelected);
        Assert.True(pendingVm.IsSelected);
    }

    [Fact]
    public void AlbumItemViewModel_全トラックがIsOnDeviceになった場合_アルバムも自動でIsOnDeviceとなり選択解除されること()
    {
        // Arrange
        var track1 = new Track { Title = "Track 1", FilePath = @"C:\music\01.flac" };
        var track2 = new Track { Title = "Track 2", FilePath = @"C:\music\02.flac" };
        var sut = new AlbumItemViewModel(new Album("Discovery", "Daft Punk", 2001, new[] { track1, track2 }));
        sut.IsSelected = true;

        // Act
        sut.Tracks[0].SetOnDevice(true);
        bool isOnDeviceAfterFirst = sut.IsOnDevice;
        sut.Tracks[1].SetOnDevice(true);

        // Assert
        Assert.False(isOnDeviceAfterFirst);
        Assert.True(sut.IsOnDevice);
        Assert.False(sut.IsSelected);
        Assert.False(sut.Tracks[0].IsSelected);
        Assert.False(sut.Tracks[1].IsSelected);
    }

    [Fact]
    public void AlbumItemViewModel_IsOnDeviceがTrueの場合_IsSelectedへTrueを設定してもFalseを維持しトラックも選択されないこと()
    {
        // Arrange
        var track = new Track { Title = "Track 1", FilePath = @"C:\music\01.flac" };
        var sut = new AlbumItemViewModel(new Album("Discovery", "Daft Punk", 2001, new[] { track }));
        sut.Tracks[0].SetOnDevice(true);

        // Act
        sut.IsSelected = true;

        // Assert
        Assert.True(sut.IsOnDevice);
        Assert.False(sut.IsSelected);
        Assert.False(sut.Tracks[0].IsSelected);
    }

    [Fact]
    public void AlbumItemViewModel_トラックがIsOnDevice解除された場合_アルバムのIsOnDeviceもFalseへ自動復帰すること()
    {
        // Arrange
        var track1 = new Track { Title = "Track 1", FilePath = @"C:\music\01.flac" };
        var track2 = new Track { Title = "Track 2", FilePath = @"C:\music\02.flac" };
        var sut = new AlbumItemViewModel(new Album("Discovery", "Daft Punk", 2001, new[] { track1, track2 }));
        sut.ApplyTracksOnDeviceState(_ => true);
        Assert.True(sut.IsOnDevice);

        // Act
        sut.Tracks[1].SetOnDevice(false);

        // Assert
        Assert.False(sut.IsOnDevice);
    }

    [Fact]
    public void AlbumItemViewModel_ApplyTracksOnDeviceState_一括更新時にIsOnDevice通知が1回のみ発行されること()
    {
        // Arrange
        var track1 = new Track { Title = "Track 1", FilePath = @"C:\music\01.flac" };
        var track2 = new Track { Title = "Track 2", FilePath = @"C:\music\02.flac" };
        var sut = new AlbumItemViewModel(new Album("Discovery", "Daft Punk", 2001, new[] { track1, track2 }));
        int notifyCount = 0;
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AlbumItemViewModel.IsOnDevice))
            {
                notifyCount++;
            }
        };

        // Act
        sut.ApplyTracksOnDeviceState(_ => true);

        // Assert
        Assert.True(sut.Tracks[0].IsOnDevice);
        Assert.True(sut.Tracks[1].IsOnDevice);
        Assert.True(sut.IsOnDevice);
        Assert.Equal(1, notifyCount);
    }

    [Fact]
    public void AlbumItemViewModel_RemoveTrackItemおよびSyncFromModel後_旧トラック変更がアルバムへ影響しないこと()
    {
        // Arrange
        var removedTrack = new Track { Title = "Removed", FilePath = @"C:\music\01.flac" };
        var keptTrack = new Track { Title = "Kept", FilePath = @"C:\music\02.flac" };
        var album = new Album("Discovery", "Daft Punk", 2001, new[] { removedTrack, keptTrack });
        var sut = new AlbumItemViewModel(album);
        var removedVm = sut.Tracks[0];
        var keptVm = sut.Tracks[1];
        keptVm.SetOnDevice(true);

        // Act
        album.RemoveTrack(removedTrack);
        sut.RemoveTrackItem(removedVm);
        bool isOnDeviceAfterRemove = sut.IsOnDevice;

        int notifyCount = 0;
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AlbumItemViewModel.IsOnDevice))
            {
                notifyCount++;
            }
        };

        removedVm.SetOnDevice(true);
        removedVm.SetOnDevice(false);

        var newTrack = new Track { Title = "New", FilePath = @"C:\music\03.flac" };
        album.ReplaceTracks([newTrack]);
        sut.SyncFromModel();
        int countBeforeOldKeptChange = notifyCount;
        keptVm.SetOnDevice(false);

        // Assert
        Assert.True(isOnDeviceAfterRemove);
        Assert.False(sut.IsOnDevice);
        Assert.Equal(countBeforeOldKeptChange, notifyCount);
    }

    [Fact]
    public void PlaylistItemViewModel_Thumbnail1から4_要素数に応じてパスまたはnullを返し変更通知を発行すること()
    {
        // Arrange
        var sut = new PlaylistItemViewModel(new UserPlaylist());
        Assert.Null(sut.Thumbnail1);
        Assert.Null(sut.Thumbnail2);
        Assert.Null(sut.Thumbnail3);
        Assert.Null(sut.Thumbnail4);

        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.UpdateThumbnailTrackPaths([@"C:\music\track1.mp3", @"C:\music\track2.mp3"]);

        // Assert
        Assert.Equal(@"C:\music\track1.mp3", sut.Thumbnail1);
        Assert.Equal(@"C:\music\track2.mp3", sut.Thumbnail2);
        Assert.Null(sut.Thumbnail3);
        Assert.Null(sut.Thumbnail4);
        Assert.Contains(nameof(PlaylistItemViewModel.Thumbnail1), notified);
        Assert.Contains(nameof(PlaylistItemViewModel.Thumbnail2), notified);
        Assert.Contains(nameof(PlaylistItemViewModel.Thumbnail3), notified);
        Assert.Contains(nameof(PlaylistItemViewModel.Thumbnail4), notified);
    }

    [Fact]
    public void TrackDisplayFormatter_FormatQualityInfo_小数点カンマ文化圏でもピリオド表記で整形されること()
    {
        // Arrange
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var frCulture = CultureInfo.GetCultureInfo("fr-FR");
            CultureInfo.CurrentCulture = frCulture;
            CultureInfo.CurrentUICulture = frCulture;

            // Act & Assert
            Assert.Equal("24bit/96.0kHz FLAC", TrackDisplayFormatter.FormatQualityInfo(0, 96000, 24, "FLAC"));
            Assert.Equal("320kbps/44.1kHz MP3", TrackDisplayFormatter.FormatQualityInfo(320, 44100, 0, "MP3"));
            Assert.Equal("44.1kHz WAV", TrackDisplayFormatter.FormatQualityInfo(0, 44100, 0, "WAV"));
            Assert.Equal("1bit/2.8MHz DSF (DSD64)", TrackDisplayFormatter.FormatQualityInfo(0, 2_822_400, 1, "DSF"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public void AlbumItemViewModel_NotifyMetadataPropertiesChanged_メタデータのみ通知しTracksは変更通知しないこと()
    {
        // Arrange
        var track = new Track { Title = "Track 1", FilePath = @"C:\music\01.flac" };
        var album = new Album("Old Title", "Old Artist", 2020, new[] { track });
        var sut = new AlbumItemViewModel(album);
        var notified = new List<string?>();
        int tracksCollectionChangedCount = 0;
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        sut.Tracks.CollectionChanged += (_, _) => tracksCollectionChangedCount++;

        // Act
        album.UpdateMetadata("New Title", "New Artist", 2026);
        sut.NotifyMetadataPropertiesChanged();

        // Assert
        Assert.Equal(0, tracksCollectionChangedCount);
        Assert.Contains(nameof(AlbumItemViewModel.Name), notified);
        Assert.Contains(nameof(AlbumItemViewModel.Title), notified);
        Assert.Contains(nameof(AlbumItemViewModel.Artist), notified);
        Assert.Contains(nameof(AlbumItemViewModel.Year), notified);
        Assert.DoesNotContain(nameof(AlbumItemViewModel.Tracks), notified);
    }

    /// <summary>
    /// <see cref="TrackDisplayFormatter.FormatTotalDuration"/> が負値・0 秒・1 分未満・1 分以上・1 時間以上の境界値を正しく整形し、
    /// 小数点カンマ文化圏でもピリオド表記を維持することを検証します（#1201）。
    /// </summary>
    [Theory]
    [InlineData(-1, "0 分")]
    [InlineData(0, "0 分")]
    [InlineData(0.001, "1分未満")]
    [InlineData(1, "1分未満")]
    [InlineData(11, "1分未満")]
    [InlineData(59, "1分未満")]
    [InlineData(59.9, "1分未満")]
    [InlineData(60, "1 分")]
    [InlineData(90, "2 分")]
    [InlineData(3600, "1.0 時間")]
    [InlineData(5400, "1.5 時間")]
    public void TrackDisplayFormatter_FormatTotalDuration_境界値と文化圏に応じた表記を返すこと(double seconds, string expected)
    {
        // Arrange
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var frCulture = CultureInfo.GetCultureInfo("fr-FR");
            CultureInfo.CurrentCulture = frCulture;
            CultureInfo.CurrentUICulture = frCulture;

            // Act
            string actual = TrackDisplayFormatter.FormatTotalDuration(TimeSpan.FromSeconds(seconds));

            // Assert
            Assert.Equal(expected, actual);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public void PlayerControlViewModel_QueueおよびHistoryItems_共有TrackItemViewModelとコレクション変更に同期すること()
    {
        // Arrange
        var audioServiceMock = new Mock<IAudioService>();
        var audioEngineMock = new Mock<IAudioEngine>();
        var eventBusMock = new Mock<IEventBus>();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var sharedItems = new Dictionary<TrackId, TrackItemViewModel>();
        TrackItemViewModel Resolve(Track t)
        {
            if (!sharedItems.TryGetValue(t.Id, out var item))
            {
                item = new TrackItemViewModel(t);
                sharedItems[t.Id] = item;
            }

            return item;
        }

        using var sut = new PlayerControlViewModel(
            audioServiceMock.Object,
            audioEngineMock.Object,
            eventBusMock.Object,
            settingsMock.Object,
            uiSettingsService: new InMemoryUiSettingsService());
        sut.TrackItemResolver = Resolve;

        var track1 = new Track { Title = "Q1", FilePath = @"C:\music\q1.flac" };
        var track2 = new Track { Title = "Q2", FilePath = @"C:\music\q2.flac" };
        var historyTrack = new Track { Title = "H1", FilePath = @"C:\music\h1.flac" };

        // Act 1: コレクション差し替えおよび in-place 変更
        sut.UserQueue = new ObservableCollection<Track> { track1 };
        sut.AlbumQueue.Add(track2);
        sut.PlayHistory.Insert(0, historyTrack);

        // Assert 1: すべて共有 TrackItemViewModel に同期される
        var userItem = Assert.Single(sut.UserQueueItems);
        var albumItem = Assert.Single(sut.AlbumQueueItems);
        var historyItem = Assert.Single(sut.PlayHistoryItems);
        Assert.Same(Resolve(track1), userItem);
        Assert.Same(Resolve(track2), albumItem);
        Assert.Same(Resolve(historyTrack), historyItem);

        // Act 2: 共有インスタンスの IsFavorite 更新がそのまま反映され、クリアにも追従する
        Resolve(track1).SetFavorite(true);
        Assert.True(userItem.IsFavorite);

        sut.UserQueue.Clear();
        sut.AlbumQueue.Clear();
        sut.PlayHistory.Clear();
        Assert.Empty(sut.UserQueueItems);
        Assert.Empty(sut.AlbumQueueItems);
        Assert.Empty(sut.PlayHistoryItems);
    }
}
