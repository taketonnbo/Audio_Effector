using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="DeviceAlbumItemViewModel"/>・<see cref="DeviceTrackItemViewModel"/>・<see cref="DeviceSyncViewModel"/> の UI ラッパー動作を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class DeviceItemViewModelTests
{
    /// <summary>
    /// DeviceTrackItemViewModel がモデル属性を委譲し、IsSelected の変更通知を発行することを検証します。
    /// </summary>
    [Fact]
    public void DeviceTrackItemViewModel_プロパティ委譲と選択状態変更通知_正しく動作すること()
    {
        // Arrange
        var model = new DeviceTrack("01.mp3", "Artist A", "Album A", @"E:\Music\Artist A\Album A\01.mp3", 2048);
        var sut = new DeviceTrackItemViewModel(model);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.IsSelected = true;
        sut.IsSelected = true; // 同一値では再通知しない

        // Assert
        Assert.Same(model, sut.Model);
        Assert.Equal("01.mp3", sut.Title);
        Assert.Equal("Artist A", sut.Artist);
        Assert.Equal("Album A", sut.Album);
        Assert.Equal(@"E:\Music\Artist A\Album A\01.mp3", sut.Path);
        Assert.Equal(2048L, sut.FileSizeBytes);
        Assert.True(sut.IsSelected);
        Assert.Equal(new[] { nameof(DeviceTrackItemViewModel.IsSelected) }, notified);
    }

    /// <summary>
    /// DeviceAlbumItemViewModel が Tracks を ObservableCollection として公開し、RemoveTrack・SyncFromModel・UI 状態通知が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public void DeviceAlbumItemViewModel_トラック管理とUI状態変更通知_ドメインモデルと同期すること()
    {
        // Arrange
        var track1 = new DeviceTrack("01.mp3", "Artist A", "Album A", @"E:\Music\01.mp3");
        var track2 = new DeviceTrack("02.mp3", "Artist A", "Album A", @"E:\Music\02.mp3");
        var model = new DeviceAlbum("Album A", "Artist A", @"E:\Music\Album A", new[] { track1, track2 });
        var sut = new DeviceAlbumItemViewModel(model);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act & Assert: 初期ラップ
        Assert.Equal(2, sut.Tracks.Count);
        Assert.Equal("01.mp3", sut.Tracks[0].Title);
        Assert.Equal("02.mp3", sut.Tracks[1].Title);

        // Act & Assert: UI 状態通知
        sut.IsSelected = true;
        sut.IsExpanded = true;
        Assert.True(sut.IsSelected);
        Assert.True(sut.IsExpanded);
        Assert.Contains(nameof(DeviceAlbumItemViewModel.IsSelected), notified);
        Assert.Contains(nameof(DeviceAlbumItemViewModel.IsExpanded), notified);

        // Act & Assert: RemoveTrack は UI コレクションとドメインモデルの両方から削除する
        bool removed = sut.RemoveTrack(sut.Tracks[0]);
        Assert.True(removed);
        Assert.Single(sut.Tracks);
        Assert.Single(model.Tracks);
        Assert.Equal("02.mp3", sut.Tracks[0].Title);

        // Act & Assert: SyncFromModel はドメインモデルの変更を UI へ反映する
        model.UpdateArtist("Various Artists");
        model.AddTrack(track1);
        notified.Clear();
        sut.SyncFromModel();

        Assert.Equal("Various Artists", sut.Artist);
        Assert.Equal(2, sut.Tracks.Count);
        Assert.Contains(nameof(DeviceAlbumItemViewModel.Artist), notified);
    }

    /// <summary>
    /// 未読み込み状態の DeviceAlbumItemViewModel について、初期は曲数非表示、IsExpanded=true でオンデマンド読込が1回起動され、
    /// 読込完了後の空フォルダ・曲あり表示および再展開キャッシュ再利用が正しく機能することを検証します。
    /// </summary>
    [Fact]
    public async Task DeviceAlbumItemViewModel_未読み込み状態から展開時_オンデマンド読込が1回起動され表示状態が遷移すること()
    {
        // Arrange
        var model = new DeviceAlbum("Lazy Album", "Artist L", @"\Music\Artist L\Lazy Album", areTracksLoaded: false);
        int expandCallCount = 0;
        var sut = new DeviceAlbumItemViewModel(model, item =>
        {
            expandCallCount++;
            item.Model.ReplaceTracks(Array.Empty<DeviceTrack>());
            item.SyncFromModel();
            return Task.CompletedTask;
        });

        // Assert 1: 初期（未読み込み）
        Assert.False(sut.IsTracksLoaded);
        Assert.False(sut.IsTracksLoading);
        Assert.False(sut.ShowTrackCount);
        Assert.Equal(string.Empty, sut.TrackCountText);
        Assert.False(sut.IsTracksEmpty);

        // Act 1: 展開トリガー
        sut.IsExpanded = true;
        Assert.NotNull(sut.ActiveTrackLoadTask);
        await sut.ActiveTrackLoadTask!;

        // Assert 2: 空フォルダとして 0 曲確定
        Assert.Equal(1, expandCallCount);
        Assert.True(sut.IsTracksLoaded);
        Assert.True(sut.ShowTrackCount);
        Assert.Equal("0 tracks", sut.TrackCountText);
        Assert.True(sut.IsTracksEmpty);

        // Act 2: 一度閉じて再展開しても再読み込みされない（キャッシュ再利用）
        sut.IsExpanded = false;
        sut.IsExpanded = true;

        // Assert 3
        Assert.Equal(1, expandCallCount);
    }

    /// <summary>
    /// DeviceSyncViewModel がドメインエンティティを ItemViewModel でラップして保持し、削除時に UI コレクションから除去することを検証します。
    /// </summary>
    [Fact]
    public async Task DeviceSyncViewModel_読み込みと削除_ItemViewModel経由で正しく反映されること()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var track = new DeviceTrack("01.mp3", "Artist A", "Album A", @"E:\Music\01.mp3", 1024);
        var album = new DeviceAlbum("Album A", "Artist A", @"E:\Music\Album A", new[] { track });

        mockRepo.Setup(r => r.IsDeviceConnectedAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        mockRepo.Setup(r => r.GetDeviceTracksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DeviceTrack> { track });
        mockRepo.Setup(r => r.GetDeviceAlbumsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DeviceAlbum> { album });
        mockRepo.Setup(r => r.DeleteDeviceTrackAsync(track.Path, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var service = new DataTransferApplicationService(mockRepo.Object);
        var sut = new DeviceSyncViewModel(service);

        // Act: コンストラクタの初回読み込み完了を待機したうえで再読込を検証
        await sut.InitialLoadTask;
        await sut.CheckAndLoadDeviceAsync();

        // Assert: ItemViewModel として保持されている
        Assert.True(sut.IsDeviceConnected);
        var trackVm = Assert.Single(sut.DeviceTracks);
        var albumVm = Assert.Single(sut.DeviceAlbums);
        Assert.Equal(track.Path, trackVm.Path);
        Assert.Equal(album.Path, albumVm.Path);
        Assert.Single(albumVm.Tracks);

        // Act: 削除実行
        await sut.DeleteDeviceTrackAsync(trackVm);

        // Assert
        Assert.Empty(sut.DeviceTracks);
        mockRepo.Verify(r => r.DeleteDeviceTrackAsync(track.Path, It.IsAny<CancellationToken>()), Times.Once);
    }
}
