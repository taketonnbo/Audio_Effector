using System;
using System.Collections.ObjectModel;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="PlayerControlViewModel"/> の再生制御コマンド、音量・ミュート制御、再生モードおよびイベント購読を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlayerControlViewModelTests
{
    private readonly Mock<IAudioService> _audioServiceMock = new();
    private readonly Mock<IAudioEngine> _audioEngineMock = new();
    private AppSettings _persistedSettings = AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f));
    private readonly Mock<ISettingsService> _settingsServiceMock = new();
    private readonly InMemoryEventBus _eventBus = new();

    public PlayerControlViewModelTests()
    {
        _settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => _persistedSettings = update(_persistedSettings))
            .Returns(Task.CompletedTask);
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _persistedSettings);
    }

    /// <summary>
    /// StopCommand実行時、AudioServiceのStopが呼び出されることを検証します。
    /// </summary>
    [Fact]
    public void StopCommand_実行時_AudioServiceのStopが呼び出される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.StopCommand.Execute(null);

        // Assert
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Once);
    }

    /// <summary>
    /// Volumeプロパティ変更時、AudioServiceと設定に反映されVolumePercentが更新されることを検証します。
    /// </summary>
    [Fact]
    public void Volume_変更時_AudioServiceと設定に反映される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.Volume = 0.75f;

        // Assert
        Assert.Equal(0.75f, sut.Volume);
        Assert.Equal("75%", sut.VolumePercent);
        _audioServiceMock.VerifySet(a => a.Volume = 0.75f, Times.AtLeastOnce);
        Assert.True(Math.Abs(_persistedSettings.Playback.Volume.Value - 0.75f) < 0.01f);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// IsMutedをtrueに設定した際、音量が0になり、falseに戻した際に直前の音量が復元されることを検証します。
    /// </summary>
    [Fact]
    public void IsMuted_Trueに設定時_音量が0になり解除時に元の音量に戻る()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            Volume = 0.6f
        };

        // Act & Assert - Mute On
        sut.IsMuted = true;
        Assert.True(sut.IsMuted);
        Assert.Equal(0f, sut.Volume);

        // Act & Assert - Mute Off
        sut.IsMuted = false;
        Assert.False(sut.IsMuted);
        Assert.Equal(0.6f, sut.Volume);
    }

    /// <summary>
    /// IsShuffleEnabled変更時、AudioServiceに反映されることを検証します。
    /// </summary>
    [Fact]
    public void IsShuffleEnabled_変更時_AudioServiceに反映される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.IsShuffleEnabled = true;

        // Assert
        Assert.True(sut.IsShuffleEnabled);
        _audioServiceMock.VerifySet(a => a.IsShuffleEnabled = true, Times.Once);
    }

    /// <summary>
    /// RepeatMode変更時、IsAlbumRepeatプロパティと連動して更新されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0, false)] // なし
    [InlineData(1, true)]  // 全曲
    public void RepeatMode_変更時_IsAlbumRepeatと連動して更新される(int mode, bool expectedIsAlbumRepeat)
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.RepeatMode = mode;

        // Assert
        Assert.Equal(mode, sut.RepeatMode);
        Assert.Equal(expectedIsAlbumRepeat, sut.IsAlbumRepeat);
    }

    /// <summary>
    /// CurrentTrack変更時、PlaybackListTracks内の該当トラックのみIsPlayingがtrueになり他はfalseに排他同期されることを検証します。
    /// </summary>
    [Fact]
    public void CurrentTrack_変更時_PlaybackListTracks内の該当トラックのみIsPlayingがTrueになり他はFalseになる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        var track3 = new Track { FilePath = @"C:\Music\song3.mp3", Title = "Song 3" };

        sut.PlaybackListTracks = new ObservableCollection<Track> { track1, track2, track3 };
        foreach (var item in sut.PlaybackListTrackItems)
        {
            item.SetPlaying(true);
        }

        // Act - track2を再生中トラックに指定
        sut.CurrentTrack = track2;

        // Assert
        Assert.False(sut.PlaybackListTrackItems[0].IsPlaying);
        Assert.True(sut.PlaybackListTrackItems[1].IsPlaying);
        Assert.False(sut.PlaybackListTrackItems[2].IsPlaying);
    }

    /// <summary>
    /// 別インスタンスだが同一FilePathのトラックがCurrentTrackに設定された場合でも正しく排他同期されることを検証します。
    /// </summary>
    [Fact]
    public void CurrentTrack_別インスタンスだが同一FilePathの場合_正しく排他同期される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        var track1DifferentInstance = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1 Different Instance" };

        sut.PlaybackListTracks = new ObservableCollection<Track> { track1, track2 };

        // Act
        sut.CurrentTrack = track1DifferentInstance;

        // Assert
        Assert.True(sut.PlaybackListTrackItems[0].IsPlaying);
        Assert.False(sut.PlaybackListTrackItems[1].IsPlaying);
    }

    /// <summary>
    /// CurrentTrackがnullの場合、PlaybackListTracks内の全トラックのIsPlayingがfalseになることを検証します。
    /// </summary>
    [Fact]
    public void CurrentTrack_Null設定時_PlaybackListTracks内の全トラックのIsPlayingがFalseになる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };

        sut.PlaybackListTracks = new ObservableCollection<Track> { track1, track2 };
        sut.CurrentTrack = track1;
        foreach (var item in sut.PlaybackListTrackItems)
        {
            item.SetPlaying(true);
        }

        // Act
        sut.CurrentTrack = null;

        // Assert
        Assert.False(sut.PlaybackListTrackItems[0].IsPlaying);
        Assert.False(sut.PlaybackListTrackItems[1].IsPlaying);
    }

    /// <summary>
    /// SetPlaybackList呼び出し時、現在再生中のトラックが正しく反映されて排他同期されることを検証します。
    /// </summary>
    [Fact]
    public void SetPlaybackList_呼び出し時_CurrentTrackの状態が排他同期される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        var track3 = new Track { FilePath = @"C:\Music\song3.mp3", Title = "Song 3" };

        sut.CurrentTrack = track2;

        // Act
        sut.SetPlaybackList(new[] { track1, track2, track3 }, "Test Album", "Test Artist");

        // Assert
        Assert.False(sut.PlaybackListTrackItems[0].IsPlaying);
        Assert.True(sut.PlaybackListTrackItems[1].IsPlaying);
        Assert.False(sut.PlaybackListTrackItems[2].IsPlaying);
    }

    /// <summary>
    /// RemoveFromQueue呼び出し時、指定されたトラックがキューから削除されAudioServiceに反映されることを検証します。
    /// </summary>
    [Fact]
    public void RemoveFromQueue_指定トラックが存在する場合_キューから削除されAudioServiceに反映される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        sut.PlayQueue = new ObservableCollection<Track> { track1, track2 };

        // Act
        sut.RemoveFromQueueCommand.Execute(track1);

        // Assert
        Assert.Single(sut.PlayQueue);
        Assert.Equal("Song 2", sut.PlayQueue[0].Title);
        _audioServiceMock.Verify(a => a.RemoveTrack(track1), Times.Once);
    }

    /// <summary>
    /// ClearQueue呼び出し時、確認ダイアログ承諾後にキューの全曲が削除されAudioServiceのClearQueueが呼ばれることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueue_キューに曲が存在する場合_全曲削除されAudioServiceのClearQueueが呼ばれる()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        sut.PlayQueue = new ObservableCollection<Track> { track1, track2 };

        // Act
        sut.ClearQueueCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Empty(sut.PlayQueue);
        _audioServiceMock.Verify(a => a.ClearQueue(), Times.Once);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// AudioServiceのPlaylistChangedイベント発火時、PlayQueueの要素が更新されることを検証します。
    /// </summary>
    [Fact]
    public void PlaylistChanged_発火時_PlayQueueが更新される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        var newPlaylist = new List<Track> { track2, track1 };

        // Act - イベントを発火
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, newPlaylist);

        // Assert
        Assert.Equal(2, sut.PlayQueue.Count);
        Assert.Equal("Song 2", sut.PlayQueue[0].Title);
        Assert.Equal("Song 1", sut.PlayQueue[1].Title);
    }

    /// <summary>
    /// CurrentTrackに実体のないファイルパスを持つトラックを設定した際、画像読み込みで例外が発生せず安全にフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public void CurrentTrack_画像読み込み失敗時_例外が発生せず安全にフォールバックされる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track = new Track
        {
            FilePath = @"C:\NonExistent\non_existent_song.mp3",
            Title = "Non Existent Song",
            Duration = TimeSpan.FromMinutes(3)
        };

        // Act & Assert - 例外が発生しないこと
        var ex = Record.Exception(() => sut.CurrentTrack = track);
        Assert.Null(ex);
        Assert.Equal("03:00", sut.TotalTimeDisplay);
    }

    /// <summary>
    /// PreviousCommand実行時、例外が発生せずAudioServiceのPreviousが呼び出されることを検証します。
    /// </summary>
    [Fact]
    public void PreviousCommand_実行時_例外が発生せずAudioServiceのPreviousが呼び出される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        var ex = Record.Exception(() => sut.PreviousCommand.Execute(null));

        // Assert
        Assert.Null(ex);
        _audioServiceMock.Verify(a => a.PreviousAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// ClearQueue実行時、再生を停止せず現在再生中トラック・再生位置を維持したままキューのみがクリアされることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueue_実行時_再生状態と現在再生中楽曲を維持したままキューのみがクリアされる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var playingTrack = new Track
        {
            FilePath = @"C:\Music\song1.mp3",
            Title = "Song 1",
            Duration = TimeSpan.FromMinutes(4)
        };
        var queuedTrack = new Track
        {
            FilePath = @"C:\Music\song2.mp3",
            Title = "Song 2",
            Duration = TimeSpan.FromMinutes(3)
        };
        sut.SetPlaybackList(new[] { playingTrack, queuedTrack }, "Test Album", "Test Artist");
        sut.PlayQueue = new ObservableCollection<Track> { queuedTrack };
        sut.CurrentTrack = playingTrack;
        sut.TotalTimeDisplay = "04:00";
        sut.CurrentTimeDisplay = "02:00";
        sut.Progress = 50.0;
        _audioServiceMock.Invocations.Clear();

        // Act
        sut.ClearQueue();

        // Assert
        Assert.Empty(sut.PlayQueue);
        Assert.Empty(sut.UserQueue);
        Assert.Empty(sut.AlbumQueue);
        Assert.Empty(sut.PlaybackListTracks);
        Assert.Equal("No Album Selected", sut.PlaybackListName);
        Assert.Equal(string.Empty, sut.PlaybackListSubtitle);
        Assert.Same(playingTrack, sut.CurrentTrack);
        Assert.Equal("04:00", sut.TotalTimeDisplay);
        Assert.Equal("02:00", sut.CurrentTimeDisplay);
        Assert.Equal(50.0, sut.Progress);
        _audioServiceMock.Verify(a => a.ClearQueue(), Times.Once);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        _audioServiceMock.Verify(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()), Times.Never);
    }

    /// <summary>
    /// RemoveFromQueueでキュー内最後の1曲を削除した際、現在再生中楽曲を停止・初期化せずキューから削除されることを検証します。
    /// </summary>
    [Fact]
    public void RemoveFromQueue_最後の1曲を削除時_現在再生中楽曲を維持したままキューから削除される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var playingTrack = new Track
        {
            FilePath = @"C:\Music\song1.mp3",
            Title = "Song 1",
            Duration = TimeSpan.FromMinutes(3)
        };
        var queuedTrack = new Track
        {
            FilePath = @"C:\Music\song2.mp3",
            Title = "Song 2",
            Duration = TimeSpan.FromMinutes(4)
        };
        sut.SetPlaybackList(new[] { playingTrack, queuedTrack }, "Test Album", "Test Artist");
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, new List<Track> { queuedTrack });
        sut.CurrentTrack = playingTrack;
        sut.TotalTimeDisplay = "03:00";
        sut.CurrentTimeDisplay = "01:00";

        // Act
        sut.RemoveFromQueue(queuedTrack);

        // Assert
        Assert.Empty(sut.PlayQueue);
        Assert.Same(playingTrack, sut.CurrentTrack);
        Assert.Equal("03:00", sut.TotalTimeDisplay);
        Assert.Equal("01:00", sut.CurrentTimeDisplay);
        _audioServiceMock.Verify(a => a.RemoveTrack(queuedTrack), Times.Once);
        _audioServiceMock.Verify(a => a.ClearQueue(), Times.Never);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// RemoveFromQueueで複数曲ある状態で現在再生中の曲を削除した際、後続の曲へ再生が遷移することを検証します。
    /// </summary>
    [Fact]
    public void RemoveFromQueue_再生中の曲を削除時_後続曲へ遷移する()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        sut.PlayQueue.Add(track1);
        sut.PlayQueue.Add(track2);
        sut.CurrentTrack = track1;

        // Act - 現在再生中のtrack1を削除
        sut.RemoveFromQueue(track1);

        // Assert
        Assert.Single(sut.PlayQueue);
        Assert.Equal("Song 2", sut.PlayQueue[0].Title);
        _audioServiceMock.Verify(a => a.PlayTrackAsync(track2, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// TrackPlaybackEndedイベント発火時、PlayHistoryの先頭にトラックが追加されることを検証します。
    /// </summary>
    [Fact]
    public void TrackPlaybackEnded_発火時_PlayHistoryに先頭追加される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };

        // Act
        _audioServiceMock.Raise(a => a.TrackPlaybackEnded += null, track1);
        _audioServiceMock.Raise(a => a.TrackPlaybackEnded += null, track2);

        // Assert - 最新のtrack2が先頭(index 0)にあること
        Assert.Equal(2, sut.PlayHistory.Count);
        Assert.Equal("Song 2", sut.PlayHistory[0].Title);
        Assert.Equal("Song 1", sut.PlayHistory[1].Title);
    }

    /// <summary>
    /// 既に履歴に存在する曲が再度再生終了した際、重複せず先頭に移動することを検証します。
    /// </summary>
    [Fact]
    public void AddTrackToHistory_既存曲が再再生された場合_先頭に移動する()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        var track1Duplicate = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1 Duplicate" };

        sut.AddTrackToHistory(track1);
        sut.AddTrackToHistory(track2);

        // Act - track1の重複を再度追加
        sut.AddTrackToHistory(track1Duplicate);

        // Assert - 2件のままで、track1が先頭に移動していること
        Assert.Equal(2, sut.PlayHistory.Count);
        Assert.Equal("C:\\Music\\song1.mp3", sut.PlayHistory[0].FilePath);
        Assert.Equal("C:\\Music\\song2.mp3", sut.PlayHistory[1].FilePath);
    }

    /// <summary>
    /// 履歴が上限（100件）を超えた場合、古い末尾アイテムが自動破棄されることを検証します。
    /// </summary>
    [Fact]
    public void AddTrackToHistory_100件超過時_古い末尾アイテムが自動破棄される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act - 105曲追加
        for (int i = 0; i < 105; i++)
        {
            sut.AddTrackToHistory(new Track { FilePath = $@"C:\Music\song{i}.mp3", Title = $"Song {i}" });
        }

        // Assert - 最大100件に制限され、最新のSong 104が先頭、最も古い5〜104が保持されていること
        Assert.Equal(100, sut.PlayHistory.Count);
        Assert.Equal("Song 104", sut.PlayHistory[0].Title);
        Assert.Equal("Song 5", sut.PlayHistory[99].Title);
    }

    /// <summary>
    /// ClearHistoryCommand実行時、PlayHistoryが全クリアされることを検証します。
    /// </summary>
    [Fact]
    public void ClearHistoryCommand_実行時_PlayHistoryが全クリアされる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        sut.PlayHistory.Add(new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" });
        sut.PlayHistory.Add(new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" });

        // Act
        sut.ClearHistoryCommand.Execute(null);

        // Assert
        Assert.Empty(sut.PlayHistory);
    }

    /// <summary>
    /// RemoveFromHistoryCommand実行時、指定トラックがPlayHistoryから削除されることを検証します。
    /// </summary>
    [Fact]
    public void RemoveFromHistoryCommand_実行時_指定トラックがPlayHistoryから削除される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        sut.PlayHistory.Add(track1);
        sut.PlayHistory.Add(track2);

        // Act
        sut.RemoveFromHistoryCommand.Execute(track1);

        // Assert
        Assert.Single(sut.PlayHistory);
        Assert.Equal("Song 2", sut.PlayHistory[0].Title);
    }

    /// <summary>
    /// PlayFromHistoryCommand実行時、再生リストタブ（インデックス0）に切り替わり、キュー先頭挿入（insertAtBeginning: true）でPlayTrackが呼ばれることを検証します。
    /// </summary>
    [Fact]
    public void PlayFromHistoryCommand_実行時_再生リストタブへ自動切替されキュー先頭追加で再生が開始される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        sut.SelectedQueueTabIndex = 1; // 履歴タブを開いている状態
        var track = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };

        // Act
        sut.PlayFromHistoryCommand.Execute(track);

        // Assert - タブが 0（再生リスト）に自動切り替えされ、PlayTrackAsync が呼ばれること
        Assert.Equal(0, sut.SelectedQueueTabIndex);
        _audioServiceMock.Verify(a => a.PlayTrackAsync(track, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SyncTrackPlayingStates実行時、PlayQueue内の該当トラックのIsPlayingが更新されることを検証します。
    /// </summary>
    [Fact]
    public void SyncTrackPlayingStates_実行時_PlayQueue内のトラックのIsPlayingが同期更新される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var itemsById = new Dictionary<AudioEffector.Domain.ValueObjects.TrackId, TrackItemViewModel>();
        sut.TrackItemResolver = t => itemsById.TryGetValue(t.Id, out var existing) ? existing : (itemsById[t.Id] = new TrackItemViewModel(t));

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };
        sut.PlayQueue = new System.Collections.ObjectModel.ObservableCollection<Track> { track1, track2 };

        // Act
        sut.SyncTrackPlayingStates(track2);

        // Assert
        Assert.False(itemsById[track1.Id].IsPlaying);
        Assert.True(itemsById[track2.Id].IsPlaying);
    }

    /// <summary>
    /// IsPlaying切替時、カレントトラックのIsAudioPlayingのみ同期され、非カレントトラックはfalseを維持することを検証します。
    /// </summary>
    [Fact]
    public void IsPlaying_切替時_カレントトラックのIsAudioPlayingのみ同期される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var itemsById = new Dictionary<AudioEffector.Domain.ValueObjects.TrackId, TrackItemViewModel>();
        sut.TrackItemResolver = t => itemsById.TryGetValue(t.Id, out var existing) ? existing : (itemsById[t.Id] = new TrackItemViewModel(t));

        var track1 = new Track { FilePath = @"C:\Music\ind1.mp3", Title = "Track 1" };
        var track2 = new Track { FilePath = @"C:\Music\ind2.mp3", Title = "Track 2" };
        sut.SetPlaybackList(new[] { track1, track2 }, "Album", "Artist", updateAudioService: false);
        sut.CurrentTrack = track2;

        // Act & Assert 1: 初期（一時停止）状態
        Assert.False(itemsById[track1.Id].IsPlaying);
        Assert.False(itemsById[track1.Id].IsAudioPlaying);
        Assert.True(itemsById[track2.Id].IsPlaying);
        Assert.False(itemsById[track2.Id].IsAudioPlaying);

        // Act & Assert 2: 再生開始
        sut.IsPlaying = true;
        Assert.False(itemsById[track1.Id].IsAudioPlaying);
        Assert.True(itemsById[track2.Id].IsPlaying);
        Assert.True(itemsById[track2.Id].IsAudioPlaying);

        // Act & Assert 3: 一時停止
        sut.IsPlaying = false;
        Assert.False(itemsById[track1.Id].IsAudioPlaying);
        Assert.True(itemsById[track2.Id].IsPlaying);
        Assert.False(itemsById[track2.Id].IsAudioPlaying);
    }

    /// <summary>
    /// 再生中にCurrentTrackを切り替えた際、旧トラックはIsPlaying/IsAudioPlayingともにfalse、新トラックはともにtrueへ排他同期されることを検証します。
    /// </summary>
    [Fact]
    public void CurrentTrack_再生中に曲切替時_旧曲は両方False新曲は両方Trueになる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var itemsById = new Dictionary<AudioEffector.Domain.ValueObjects.TrackId, TrackItemViewModel>();
        sut.TrackItemResolver = t => itemsById.TryGetValue(t.Id, out var existing) ? existing : (itemsById[t.Id] = new TrackItemViewModel(t));

        var track1 = new Track { FilePath = @"C:\Music\switch1.mp3", Title = "Switch 1" };
        var track2 = new Track { FilePath = @"C:\Music\switch2.mp3", Title = "Switch 2" };
        sut.SetPlaybackList(new[] { track1, track2 }, "Album", "Artist", updateAudioService: false);
        sut.IsPlaying = true;
        sut.CurrentTrack = track1;

        Assert.True(itemsById[track1.Id].IsPlaying);
        Assert.True(itemsById[track1.Id].IsAudioPlaying);

        // Act
        sut.CurrentTrack = track2;

        // Assert
        Assert.False(itemsById[track1.Id].IsPlaying);
        Assert.False(itemsById[track1.Id].IsAudioPlaying);
        Assert.True(itemsById[track2.Id].IsPlaying);
        Assert.True(itemsById[track2.Id].IsAudioPlaying);
    }

    /// <summary>
    /// TrackItemViewModel.SetPlaying(false) 呼び出し時、IsAudioPlaying も false に自動リセットされ PropertyChanged が通知されることを検証します。
    /// </summary>
    [Fact]
    public void TrackItemViewModel_SetPlayingFalse時_IsAudioPlayingもFalseへ戻る()
    {
        // Arrange
        var track = new Track { FilePath = @"C:\Music\reset.mp3", Title = "Reset" };
        var sut = new TrackItemViewModel(track);
        sut.SetPlaying(true);
        sut.SetAudioPlaying(true);
        var changedProps = new List<string?>();
        sut.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        // Act
        sut.SetPlaying(false);

        // Assert
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsAudioPlaying);
        Assert.Contains(nameof(TrackItemViewModel.IsPlaying), changedProps);
        Assert.Contains(nameof(TrackItemViewModel.IsAudioPlaying), changedProps);
    }

    /// <summary>
    /// SelectQueueTabCommand実行時、SelectedQueueTabIndexが更新されることを検証します。
    /// </summary>
    [Fact]
    public void SelectQueueTabCommand_実行時_SelectedQueueTabIndexが更新される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        Assert.Equal(0, sut.SelectedQueueTabIndex);

        // Act & Assert
        sut.SelectQueueTabCommand.Execute("1");
        Assert.Equal(1, sut.SelectedQueueTabIndex);

        sut.SelectQueueTabCommand.Execute(0);
        Assert.Equal(0, sut.SelectedQueueTabIndex);
    }

    /// <summary>
    /// ClearCurrentTabCommand実行時、タブ0／タブ1ともに確認ダイアログ経由で選択中タブのみがクリアされることを検証します。
    /// </summary>
    [Fact]
    public void ClearCurrentTabCommand_選択中タブに応じて適切なクリアが実行される()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        sut.PlayQueue.Add(new Track { FilePath = @"C:\Music\queue.mp3", Title = "Queue Track" });
        sut.PlayHistory.Add(new Track { FilePath = @"C:\Music\history.mp3", Title = "History Track" });

        // Act 1 - タブ0（キュータブ）の状態で実行
        sut.SelectedQueueTabIndex = 0;
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert 1 - 確認ダイアログ後にキューのみクリアされ、履歴は残る
        Assert.Single(dialogService.Calls);
        Assert.Equal("再生キューのクリア", dialogService.Calls[0].Title);
        Assert.Empty(sut.PlayQueue);
        Assert.Single(sut.PlayHistory);

        // Act 2 - タブ1（履歴タブ）の状態で実行
        sut.PlayQueue.Add(new Track { FilePath = @"C:\Music\queue2.mp3", Title = "Queue Track 2" });
        sut.SelectedQueueTabIndex = 1;
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert 2 - 確認ダイアログ後に履歴のみクリアされ、キューは残る
        Assert.Equal(2, dialogService.Calls.Count);
        Assert.Equal("再生履歴のクリア", dialogService.Calls[1].Title);
        Assert.Empty(sut.PlayHistory);
        Assert.Single(sut.PlayQueue);
    }

    /// <summary>
    /// PlayQueueプロパティに新しいコレクションが代入された際、CurrentTrackと一致する曲のIsPlayingが自動的に同期されることを検証します。
    /// </summary>
    [Fact]
    public void PlayQueue_新しいコレクション代入時_CurrentTrackと一致する曲のIsPlayingが自動的にtrueに同期される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var itemsById = new Dictionary<AudioEffector.Domain.ValueObjects.TrackId, TrackItemViewModel>();
        sut.TrackItemResolver = t => itemsById.TryGetValue(t.Id, out var existing) ? existing : (itemsById[t.Id] = new TrackItemViewModel(t));

        var current = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        sut.CurrentTrack = current;

        var newQueueTrack1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        var newQueueTrack2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2" };

        // Act - PlayQueue に新しいコレクションを設定
        sut.PlayQueue = new System.Collections.ObjectModel.ObservableCollection<Track> { newQueueTrack1, newQueueTrack2 };

        // Assert - setter 内で自動的に SyncTrackPlayingStates が実行され、newQueueTrack1 の TrackItemViewModel.IsPlaying が true になること
        Assert.True(itemsById[newQueueTrack1.Id].IsPlaying);
        Assert.False(itemsById[newQueueTrack2.Id].IsPlaying);
    }

    /// <summary>
    /// MoveUserQueueItem 呼び出し時、AudioService の MoveUserQueueItem に委譲されることを検証します。
    /// </summary>
    [Fact]
    public void MoveUserQueueItem_呼び出し時_AudioServiceへ委譲される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.MoveUserQueueItem(0, 2);

        // Assert
        _audioServiceMock.Verify(a => a.MoveUserQueueItem(0, 2), Times.Once);
    }

    /// <summary>
    /// MoveAlbumQueueItem 呼び出し時、AudioService の MoveAlbumQueueItem に委譲されることを検証します。
    /// </summary>
    [Fact]
    public void MoveAlbumQueueItem_呼び出し時_AudioServiceへ委譲される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.MoveAlbumQueueItem(2, 0);

        // Assert
        _audioServiceMock.Verify(a => a.MoveAlbumQueueItem(2, 0), Times.Once);
    }

    /// <summary>
    /// MoveAlbumQueueItemToUserQueue 呼び出し時、AudioService の MoveAlbumQueueItemToUserQueue に委譲されることを検証します。
    /// </summary>
    [Fact]
    public void MoveAlbumQueueItemToUserQueue_呼び出し時_AudioServiceへ委譲される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.MoveAlbumQueueItemToUserQueue(1, 0);

        // Assert
        _audioServiceMock.Verify(a => a.MoveAlbumQueueItemToUserQueue(1, 0), Times.Once);
    }

    /// <summary>
    /// SetPlaybackList に startTrack を渡した場合、IAudioService.SetPlaylist へ開始トラックが正しく伝播されることを検証します。
    /// </summary>
    [Fact]
    public void SetPlaybackList_startTrack指定時_AudioServiceのSetPlaylistに開始トラックが渡される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var tracks = Enumerable.Range(1, 9)
            .Select(i => new Track { FilePath = $@"C:\Music\track{i}.mp3", Title = $"Track {i}", TrackNumber = (uint)i })
            .ToList();
        var startTrack = tracks[6]; // 7曲目

        // Act
        sut.SetPlaybackList(tracks, "Album A", "Artist A", updateAudioService: true, startTrack: startTrack);

        // Assert
        _audioServiceMock.Verify(
            a => a.SetPlaylist(
                It.Is<List<Track>>(l => l.Count == 9),
                It.Is<Track?>(t => ReferenceEquals(t, startTrack))),
            Times.Once);
        Assert.Equal(9, sut.PlaybackListTracks.Count);
        Assert.Empty(sut.PlayQueue);
    }

    /// <summary>
    /// SetPlaybackList で updateAudioService に false を指定した際、既存の PlayQueue（未再生キュー）が全曲リストで上書きされないことを検証します。
    /// </summary>
    [Fact]
    public void SetPlaybackList_updateAudioServiceがFalseの場合_PlayQueueが全曲で上書きされない()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var tracks = Enumerable.Range(1, 5)
            .Select(i => new Track { FilePath = $@"C:\Music\track{i}.mp3", Title = $"Track {i}", TrackNumber = (uint)i })
            .ToList();
        sut.PlayQueue = new ObservableCollection<Track> { tracks[3], tracks[4] }; // 4〜5曲目のみ未再生

        // Act
        sut.SetPlaybackList(tracks, "Album A", "Artist A", updateAudioService: false);

        // Assert
        _audioServiceMock.Verify(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()), Times.Never);
        Assert.Equal(5, sut.PlaybackListTracks.Count);
        Assert.Equal(new[] { "Track 4", "Track 5" }, sut.PlayQueue.Select(t => t.Title).ToArray());
    }

    /// <summary>
    /// アルバム（9曲）の途中曲・先頭曲・最終曲を PlayTrackCommand および TrackPlayHandler 経由で再生した際、
    /// AlbumQueue および PlayQueue に選択曲の後続トラックのみが格納され、選択曲より前と選択曲自身が含まれないことを検証します。
    /// </summary>
    [Theory]
    [InlineData(6, new[] { "Track 8", "Track 9" })]
    [InlineData(8, new string[0])]
    [InlineData(0, new[] { "Track 2", "Track 3", "Track 4", "Track 5", "Track 6", "Track 7", "Track 8", "Track 9" })]
    public void PlayTrackCommand_TrackPlayHandler経由でアルバム途中曲を再生時_後続トラックのみがキューに格納される(
        int startIndex,
        string[] expectedQueueTitles)
    {
        // Arrange
        using var audioService = new AudioEffector.Infrastructure.Audio.AudioService();
        using var sut = new PlayerControlViewModel(
            audioService,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var albumTracks = Enumerable.Range(1, 9)
            .Select(i => new Track { FilePath = $@"C:\Music\album_{i}.mp3", Title = $"Track {i}", TrackNumber = (uint)i })
            .ToList();

        sut.TrackPlayHandler = track =>
        {
            sut.SetPlaybackList(albumTracks, "Test Album", "Test Artist", startTrack: track);
            return false;
        };

        var targetTrack = albumTracks[startIndex];

        // Act
        sut.PlayTrackCommand.Execute(targetTrack);

        // Assert
        Assert.Equal(targetTrack.Title, sut.CurrentTrack?.Title);
        Assert.Equal(expectedQueueTitles, sut.AlbumQueue.Select(t => t.Title).ToArray());
        Assert.Equal(expectedQueueTitles, sut.PlayQueue.Select(t => t.Title).ToArray());
        Assert.DoesNotContain(sut.AlbumQueue, t => t.Title == targetTrack.Title);
    }

    /// <summary>
    /// LibraryViewModel 経由でアルバムの途中曲を再生し、PlaybackRequested ハンドラで SetPlaybackList(updateAudioService: false) を呼んだ際、
    /// AudioService.SetPlaylist が二重呼び出しされず後続曲のみがキューに残ることを検証します。
    /// </summary>
    [Fact]
    public void LibraryViewModel経由の途中曲再生_updateAudioServiceFalse連携時_SetPlaylistが二重呼び出しされず後続曲のみが残る()
    {
        // Arrange
        var trackRepoMock = new Mock<AudioEffector.Domain.Repositories.ITrackRepository>();
        var favoriteRepoMock = new Mock<AudioEffector.Domain.Repositories.IFavoriteRepository>();
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new AudioEffector.Infrastructure.Library.TagLibMetadataExtractor(),
            _eventBus);

        using var audioService = new AudioEffector.Infrastructure.Audio.AudioService();
        int setPlaylistCallCount = 0;
        var countingAudioServiceMock = new Mock<IAudioService>();
        countingAudioServiceMock
            .Setup(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()))
            .Callback<List<Track>, Track?>((tracks, start) =>
            {
                setPlaylistCallCount++;
                audioService.SetPlaylist(tracks, start);
            });
        countingAudioServiceMock
            .Setup(a => a.PlayTrack(It.IsAny<Track>()))
            .Callback<Track>(t => audioService.PlayTrack(t));
        countingAudioServiceMock
            .Setup(a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                It.IsAny<Track?>(),
                It.IsAny<bool?>(),
                It.IsAny<bool?>(),
                It.IsAny<string?>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()))
            .Returns<IReadOnlyList<Track>, Track?, bool?, bool?, string?, int?, CancellationToken>((tracks, start, _, _, _, _, _) =>
            {
                var list = tracks.ToList();
                setPlaylistCallCount++;
                audioService.SetPlaylist(list, start);
                Track? target = start ?? list.FirstOrDefault();
                if (target != null)
                {
                    audioService.PlayTrack(target);
                }

                return Task.FromResult(target);
            });
        countingAudioServiceMock.SetupGet(a => a.UserQueue).Returns(() => audioService.UserQueue);
        countingAudioServiceMock.SetupGet(a => a.AlbumQueue).Returns(() => audioService.AlbumQueue);
        audioService.PlaylistChanged += list => countingAudioServiceMock.Raise(a => a.PlaylistChanged += null, list);
        audioService.TrackChanged += t =>
        {
            if (t != null)
            {
                countingAudioServiceMock.Raise(a => a.TrackChanged += null, t);
            }
        };

        using var playerControl = new PlayerControlViewModel(
            countingAudioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        using var sut = new LibraryViewModel(libraryService, countingAudioServiceMock.Object, _settingsServiceMock.Object);

        var albumTracks = Enumerable.Range(1, 9)
            .Select(i => new Track { FilePath = $@"C:\Music\lib_{i}.mp3", Title = $"Track {i}", Album = "Album X", Artist = "Artist X", TrackNumber = (uint)i })
            .ToList();
        var album = new Album("Album X", "Artist X");
        foreach (var t in albumTracks)
        {
            album.AddTrack(t);
        }
        sut.Albums.Add(album);
        playerControl.TrackItemResolver = sut.GetOrCreateTrackItem;

        sut.PlaybackRequested += (tracks, _, name, subtitle) =>
        {
            playerControl.SetPlaybackList(tracks, name, subtitle, updateAudioService: false);
        };

        // Act - 7曲目から再生開始
        sut.PlayTrackCommand.Execute(albumTracks[6]);

        // Assert - SetPlaylist は 1 回のみ呼ばれ、右側パネルには全9曲が表示されつつ、8〜9曲目のみがキューに残ること
        Assert.Equal(1, setPlaylistCallCount);
        Assert.Equal(9, playerControl.PlaybackListTracks.Count);
        Assert.Equal(albumTracks.Select(t => t.Title).ToArray(), playerControl.PlaybackListTracks.Select(t => t.Title).ToArray());
        Assert.True(sut.GetOrCreateTrackItem(albumTracks[6]).IsPlaying);
        Assert.Equal(1, playerControl.PlaybackListTrackItems.Count(t => t.IsPlaying));
        Assert.Equal(new[] { "Track 8", "Track 9" }, playerControl.AlbumQueue.Select(t => t.Title).ToArray());
        Assert.Equal(new[] { "Track 8", "Track 9" }, playerControl.PlayQueue.Select(t => t.Title).ToArray());
    }

    /// <summary>
    /// 既に再生中の同一トラックを PlayTrackCommand で指定した際、TrackPlayHandler でキューを再構築せず TogglePlayPause のみを呼ぶことを検証します。
    /// </summary>
    [Fact]
    public void PlayTrackCommand_現在再生中と同一トラック指定時_キューを再構築せずTogglePlayPauseが呼ばれる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track = new Track { FilePath = @"C:\Music\same.mp3", Title = "Same Track" };
        sut.CurrentTrack = track;
        bool handlerCalled = false;
        sut.TrackPlayHandler = _ =>
        {
            handlerCalled = true;
            return false;
        };

        // Act
        sut.PlayTrackCommand.Execute(track);

        // Assert
        Assert.False(handlerCalled);
        _audioServiceMock.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
        _audioServiceMock.Verify(a => a.PlayTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 予約キュー再生に伴う右ペイン自動追従で PlaybackListName が別アルバムへ変化した状態で、
    /// アルバム残り曲から予約キューへ D&amp;D 移動（PlaylistChanged 発火）しても AlbumQueueTitle が元のアルバム名のまま維持されることを検証します。
    /// </summary>
    [Fact]
    public void AlbumQueueTitle_予約キュー再生でPlaybackListName変更後に移動しても_元のアルバム名が維持される()
    {
        // Arrange
        var albumATracks = new List<Track>
        {
            new() { FilePath = @"C:\Music\albumA_1.mp3", Title = "Album A Track 1", Album = "Album A" },
            new() { FilePath = @"C:\Music\albumA_2.mp3", Title = "Album A Track 2", Album = "Album A" },
            new() { FilePath = @"C:\Music\albumA_3.mp3", Title = "Album A Track 3", Album = "Album A" }
        };
        var userQueueTracks = new List<Track> { albumATracks[1] };
        var remainingAlbumATracks = new List<Track> { albumATracks[2] };

        _audioServiceMock.SetupGet(a => a.UserQueue).Returns(userQueueTracks);
        _audioServiceMock.SetupGet(a => a.AlbumQueue).Returns(remainingAlbumATracks);
        _audioServiceMock
            .Setup(a => a.MoveAlbumQueueItemToUserQueue(0, 0))
            .Callback(() => _audioServiceMock.Raise(a => a.PlaylistChanged += null, new List<Track> { albumATracks[1], albumATracks[2] }));

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        sut.SetPlaybackList(albumATracks, "Album A", "Artist A");

        // Act - 予約キュー再生の右ペイン自動追従を模擬して PlaybackListName を別アルバム B へ書き換えた後に D&D 移動を実行
        sut.PlaybackListName = "Album B";
        sut.MoveAlbumQueueItemToUserQueue(0, 0);

        // Assert
        Assert.Equal("Album B", sut.PlaybackListName);
        Assert.Equal("Album A", sut.AlbumQueueSourceName);
        Assert.Equal("次のアルバムから: Album A", sut.AlbumQueueTitle);
    }

    /// <summary>
    /// SetPlaybackList で別の新しいアルバムを再生開始した場合、AlbumQueueTitle が新しいアルバム名へ正しく更新され PropertyChanged が通知されることを検証します。
    /// </summary>
    [Fact]
    public void AlbumQueueTitle_SetPlaybackListで別アルバム再生開始時_新しいアルバム名へ更新される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var albumATracks = new[] { new Track { FilePath = @"C:\Music\a1.mp3", Title = "A1", Album = "Album A" } };
        var albumBTracks = new[] { new Track { FilePath = @"C:\Music\b1.mp3", Title = "B1", Album = "Album B" } };
        sut.SetPlaybackList(albumATracks, "Album A", "Artist A");

        var notifiedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

        // Act
        sut.SetPlaybackList(albumBTracks, "Album B", "Artist B");

        // Assert
        Assert.Equal("Album B", sut.AlbumQueueSourceName);
        Assert.Equal("次のアルバムから: Album B", sut.AlbumQueueTitle);
        Assert.Contains(nameof(PlayerControlViewModel.AlbumQueueTitle), notifiedProperties);
    }

    /// <summary>
    /// ClearQueue 実行時、AlbumQueueSourceName がリセットされ AlbumQueueTitle がデフォルト見出しへ戻ることを検証します。
    /// </summary>
    [Fact]
    public void AlbumQueueTitle_ClearQueue実行時_デフォルトタイトルへ戻る()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var tracks = new[] { new Track { FilePath = @"C:\Music\a1.mp3", Title = "A1", Album = "Album A" } };
        sut.SetPlaybackList(tracks, "Album A", "Artist A");

        // Act
        sut.ClearQueue();

        // Assert
        Assert.Equal(string.Empty, sut.AlbumQueueSourceName);
        Assert.Equal("アルバムの残り曲", sut.AlbumQueueTitle);
    }

    /// <summary>
    /// AudioService.TrackChanged で null を受信した際（再生終了時）、AlbumQueueSourceName がリセットされ AlbumQueueTitle がデフォルト見出しへ戻ることを検証します。
    /// </summary>
    [Fact]
    public void AlbumQueueTitle_TrackChangedでNull受信時_デフォルトタイトルへ戻る()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var tracks = new[] { new Track { FilePath = @"C:\Music\a1.mp3", Title = "A1", Album = "Album A" } };
        sut.SetPlaybackList(tracks, "Album A", "Artist A");

        // Act
        _audioServiceMock.Raise(a => a.TrackChanged += null, (Track?)null!);

        // Assert
        Assert.Equal(string.Empty, sut.AlbumQueueSourceName);
        Assert.Equal("アルバムの残り曲", sut.AlbumQueueTitle);
    }

    /// <summary>
    /// AlbumQueueSourceName が空であっても AlbumQueue にトラックが存在する場合、先頭トラックの Album 名へフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public void AlbumQueueTitle_AlbumQueueSourceNameが空でAlbumQueueに曲がある場合_先頭曲のアルバム名へフォールバックする()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track = new Track { FilePath = @"C:\Music\f1.mp3", Title = "F1", Album = "Fallback Album" };

        // Act
        sut.AlbumQueue = new ObservableCollection<Track> { track };

        // Assert
        Assert.Equal(string.Empty, sut.AlbumQueueSourceName);
        Assert.Equal("次のアルバムから: Fallback Album", sut.AlbumQueueTitle);
    }

    /// <summary>
    /// ToggleMiniPlayerQueueCommand および CloseMiniPlayerQueueCommand の実行により、IsMiniPlayerQueueOpen が期待通り切り替わり通知されることを検証します。
    /// </summary>
    [Fact]
    public void MiniPlayerQueueCommands_開閉コマンド実行時_IsMiniPlayerQueueOpenが切り替わり変更通知が発火する()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var notifiedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

        // Act & Assert (初期状態)
        Assert.False(sut.IsMiniPlayerQueueOpen);

        // Act & Assert (トグルで展開)
        sut.ToggleMiniPlayerQueueCommand.Execute(null);
        Assert.True(sut.IsMiniPlayerQueueOpen);
        Assert.Contains(nameof(PlayerControlViewModel.IsMiniPlayerQueueOpen), notifiedProperties);

        // Act & Assert (クローズで格納)
        sut.CloseMiniPlayerQueueCommand.Execute(null);
        Assert.False(sut.IsMiniPlayerQueueOpen);

        // Act & Assert (再度トグルで展開→再度トグルで格納)
        sut.ToggleMiniPlayerQueueCommand.Execute(null);
        Assert.True(sut.IsMiniPlayerQueueOpen);
        sut.ToggleMiniPlayerQueueCommand.Execute(null);
        Assert.False(sut.IsMiniPlayerQueueOpen);
    }

    /// <summary>
    /// AudioService の ShuffleChanged / RepeatChanged イベント発火時、IsShuffleEnabled / IsAlbumRepeat / RepeatMode が再入なしで UI 同期されることを検証します。
    /// </summary>
    [Fact]
    public void AudioServiceイベント_ShuffleChangedとRepeatChanged発火時_UIプロパティが同期される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var notifiedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

        // Act
        _audioServiceMock.Raise(a => a.ShuffleChanged += null, true);
        _audioServiceMock.Raise(a => a.RepeatChanged += null, true);

        // Assert
        Assert.True(sut.IsShuffleEnabled);
        Assert.True(sut.IsShuffle);
        Assert.True(sut.IsAlbumRepeat);
        Assert.Equal(1, sut.RepeatMode);
        Assert.Contains(nameof(PlayerControlViewModel.IsShuffleEnabled), notifiedProperties);
        Assert.Contains(nameof(PlayerControlViewModel.IsAlbumRepeat), notifiedProperties);
        Assert.Contains(nameof(PlayerControlViewModel.RepeatMode), notifiedProperties);
        _audioServiceMock.VerifySet(a => a.IsShuffleEnabled = It.IsAny<bool>(), Times.Never);
        _audioServiceMock.VerifySet(a => a.IsRepeatEnabled = It.IsAny<bool>(), Times.Never);
    }

    /// <summary>
    /// 画面でアルバム A を再生した後に AudioService の QueueSourceNameChanged でプレイリスト B が通知された場合、AlbumQueueSourceName と AlbumQueueTitle が B へ更新されることを検証します。
    /// </summary>
    [Fact]
    public void AudioServiceイベント_QueueSourceNameChanged発火時_AlbumQueueSourceNameとAlbumQueueTitleが更新される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var trackA = new Track { FilePath = @"C:\Music\a.flac", Title = "Song A", Album = "Album A" };
        sut.SetPlaybackList([trackA], "Album A", "Artist A");
        Assert.Equal("Album A", sut.AlbumQueueSourceName);
        Assert.Equal("次のアルバムから: Album A", sut.AlbumQueueTitle);

        var notifiedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

        // Act
        _audioServiceMock.Raise(a => a.QueueSourceNameChanged += null, "Playlist B");

        // Assert
        Assert.Equal("Playlist B", sut.AlbumQueueSourceName);
        Assert.Equal("次のアルバムから: Playlist B", sut.AlbumQueueTitle);
        Assert.Contains(nameof(PlayerControlViewModel.AlbumQueueSourceName), notifiedProperties);
        Assert.Contains(nameof(PlayerControlViewModel.AlbumQueueTitle), notifiedProperties);
    }

    /// <summary>
    /// 実 AudioService と PlayerControlViewModel 間で音量変更・ミュート切替・ミュート解除時音量復元・ミュート中の音量変更が双方向リアルタイム同期され、無限ループが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void 実AudioService連携_音量変更とミュート切替_双方向リアルタイム同期され無限ループしない()
    {
        // Arrange
        using var audioService = new AudioEffector.Infrastructure.Audio.AudioService();
        using var sut = new PlayerControlViewModel(
            audioService,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        int volumeChangedNotifications = 0;
        int mutedChangedNotifications = 0;
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayerControlViewModel.Volume))
            {
                volumeChangedNotifications++;
            }
            else if (e.PropertyName == nameof(PlayerControlViewModel.IsMuted))
            {
                mutedChangedNotifications++;
            }
        };

        // Act & Assert 1: 外部（IPC 相当）からの音量変更が ViewModel へ即時同期される
        audioService.Volume = 0.3f;
        Assert.Equal(0.3f, sut.Volume, 3);
        Assert.Equal("30%", sut.VolumePercent);
        Assert.False(sut.IsMuted);
        Assert.Equal(1, volumeChangedNotifications);

        // Act & Assert 2: 外部からのミュート ON（冪等呼び出し含む）が ViewModel へ同期される
        audioService.SetMuted(true);
        Assert.True(sut.IsMuted);
        Assert.Equal(0.0f, sut.Volume, 3);
        Assert.Equal("0%", sut.VolumePercent);
        Assert.Equal(1, mutedChangedNotifications);

        audioService.SetMuted(true);
        Assert.Equal(1, mutedChangedNotifications);

        // Act & Assert 3: 外部からのミュート解除でミュート前音量が復元される
        audioService.SetMuted(false);
        Assert.False(sut.IsMuted);
        Assert.Equal(0.3f, sut.Volume, 3);
        Assert.Equal("30%", sut.VolumePercent);
        Assert.Equal(2, mutedChangedNotifications);

        // Act & Assert 4: 外部からの ToggleMute → ミュート中に 0 超の音量設定で自動ミュート解除
        bool toggled = audioService.ToggleMute();
        Assert.True(toggled);
        Assert.True(sut.IsMuted);
        Assert.Equal(0.0f, sut.Volume, 3);

        audioService.Volume = 0.7f;
        Assert.False(sut.IsMuted);
        Assert.Equal(0.7f, sut.Volume, 3);
        Assert.Equal("70%", sut.VolumePercent);

        // Act & Assert 5: 逆に ViewModel 側からのミュート操作も AudioService へ同期される
        sut.IsMuted = true;
        Assert.True(audioService.IsMuted);
        Assert.Equal(0.0f, audioService.Volume, 3);

        sut.IsMuted = false;
        Assert.False(audioService.IsMuted);
        Assert.Equal(0.7f, audioService.Volume, 3);
    }

    /// <summary>
    /// AudioService の PositionChanged イベント発火時、逆シークを発火せずに再生バー（Progress）と時間表示がリアルタイム同期されることを検証します。
    /// </summary>
    [Fact]
    public void AudioServiceイベント_PositionChanged発火時_逆シークなしでProgressと時間表示が同期される()
    {
        // Arrange
        _audioServiceMock.SetupGet(a => a.TotalTime).Returns(TimeSpan.FromSeconds(200));
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        _audioServiceMock.Raise(a => a.PositionChanged += null, TimeSpan.FromSeconds(80));

        // Assert
        Assert.Equal("01:20", sut.CurrentTimeDisplay);
        Assert.Equal("03:20", sut.TotalTimeDisplay);
        Assert.Equal(40.0, sut.Progress, 3);
        _audioServiceMock.Verify(a => a.SeekTo(It.IsAny<double>()), Times.Never);

        // Act & Assert: ドラッグ操作中は外部イベントで上書きされない
        sut.IsDraggingProgress = true;
        _audioServiceMock.Raise(a => a.PositionChanged += null, TimeSpan.FromSeconds(10));
        Assert.Equal("01:20", sut.CurrentTimeDisplay);
        Assert.Equal(40.0, sut.Progress, 3);
    }

    /// <summary>
    /// Seek 呼び出し時に 0〜100 のパーセンテージ値が Progress へクランプ保持され、
    /// AudioService.SeekTo には 0.0〜1.0 の正規化比率が渡されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(50.0, 50.0, 0.5)]
    [InlineData(100.0, 100.0, 1.0)]
    [InlineData(-10.0, 0.0, 0.0)]
    [InlineData(150.0, 100.0, 1.0)]
    public void Seek_パーセンテージ指定時_0から1の正規化比率でAudioServiceのSeekToが呼ばれる(
        double inputPercentage,
        double expectedProgress,
        double expectedRatio)
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.Seek(inputPercentage);

        // Assert
        Assert.Equal(expectedProgress, sut.Progress, precision: 6);
        _audioServiceMock.Verify(
            a => a.SeekTo(It.Is<double>(r => Math.Abs(r - expectedRatio) < 1e-6)),
            Times.Once);
    }

    /// <summary>
    /// StartDragging 後に Progress を複数回変更しても、ドラッグ中は AudioService.SeekTo が連打されず、
    /// CurrentTimeDisplay が TotalTime に基づきリアルタイムプレビュー更新されることを検証します。
    /// </summary>
    [Fact]
    public void StartDragging_ドラッグ中のProgress連続更新時_SeekToは呼ばれず経過時間がリアルタイムプレビュー更新される()
    {
        // Arrange
        _audioServiceMock.Setup(a => a.TotalTime).Returns(TimeSpan.FromSeconds(200));
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act & Assert
        sut.StartDragging();
        _audioServiceMock.Verify(a => a.PauseForSeek(), Times.Once);

        sut.Progress = 25.0;
        Assert.Equal("00:50", sut.CurrentTimeDisplay);

        sut.Progress = 75.0;
        Assert.Equal("02:30", sut.CurrentTimeDisplay);

        sut.Progress = 120.0;
        Assert.Equal("03:20", sut.CurrentTimeDisplay);

        sut.Progress = -5.0;
        Assert.Equal("00:00", sut.CurrentTimeDisplay);

        _audioServiceMock.Verify(a => a.SeekTo(It.IsAny<double>()), Times.Never);
    }

    /// <summary>
    /// StopDragging 実行時に最終位置の 0.0〜1.0 正規化比率で AudioService.SeekTo が 1 回だけ呼ばれ、
    /// IsDraggingProgress が false となり ResumeAfterSeek が呼ばれることを検証します。
    /// </summary>
    [Theory]
    [InlineData(25.0, 25.0, 0.25)]
    [InlineData(75.0, 75.0, 0.75)]
    [InlineData(100.0, 100.0, 1.0)]
    [InlineData(-5.0, 0.0, 0.0)]
    [InlineData(120.0, 100.0, 1.0)]
    public void StopDragging_ドラッグ完了時_最終位置の正規化比率で1回だけSeekToしResumeAfterSeekが呼ばれる(
        double finalProgress,
        double expectedProgress,
        double expectedRatio)
    {
        // Arrange
        _audioServiceMock.Setup(a => a.TotalTime).Returns(TimeSpan.FromSeconds(200));
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);
        sut.StartDragging();
        sut.Progress = 10.0;
        sut.Progress = 40.0;

        // Act
        sut.StopDragging(finalProgress);

        // Assert
        Assert.False(sut.IsDraggingProgress);
        Assert.Equal(expectedProgress, sut.Progress, precision: 6);
        _audioServiceMock.Verify(
            a => a.SeekTo(It.Is<double>(r => Math.Abs(r - expectedRatio) < 1e-6)),
            Times.Once);
        _audioServiceMock.Verify(a => a.SeekTo(It.IsAny<double>()), Times.Once);
        _audioServiceMock.Verify(a => a.ResumeAfterSeek(), Times.Once);
    }

    /// <summary>
    /// CancelDragging 実行時は AudioService.SeekTo を呼ばずに IsDraggingProgress を解除し、
    /// Progress と CurrentTimeDisplay を実再生位置へ復元したうえで ResumeAfterSeek のみ呼ばれることを検証します。
    /// </summary>
    [Fact]
    public void CancelDragging_キャンセル時_SeekToを呼ばず実位置復元とドラッグ解除およびResumeAfterSeekのみ実行される()
    {
        // Arrange
        _audioServiceMock.Setup(a => a.TotalTime).Returns(TimeSpan.FromSeconds(200));
        _audioServiceMock.Setup(a => a.CurrentTime).Returns(TimeSpan.FromSeconds(40));
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);
        sut.StartDragging();
        sut.Progress = 60.0;
        Assert.Equal("02:00", sut.CurrentTimeDisplay);

        // Act
        sut.CancelDragging();

        // Assert
        Assert.False(sut.IsDraggingProgress);
        Assert.Equal(20.0, sut.Progress, precision: 6);
        Assert.Equal("00:40", sut.CurrentTimeDisplay);
        _audioServiceMock.Verify(a => a.SeekTo(It.IsAny<double>()), Times.Never);
        _audioServiceMock.Verify(a => a.ResumeAfterSeek(), Times.Once);
    }

    /// <summary>
    /// Seek およびドラッグ中の Progress 更新に double.NaN を渡した場合、
    /// Progress が汚染されず AudioService.SeekTo も呼ばれないことを検証します。
    /// </summary>
    [Fact]
    public void SeekおよびProgress_NaN入力時_状態を変更せずSeekToを呼ばない()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);
        sut.Progress = 40.0;
        sut.IsDraggingProgress = true;

        // Act
        sut.Seek(double.NaN);
        sut.Progress = double.NaN;

        // Assert
        Assert.Equal(40.0, sut.Progress, precision: 6);
        _audioServiceMock.Verify(a => a.SeekTo(It.IsAny<double>()), Times.Never);
    }

    /// <summary>
    /// PlayNext および EnqueueTrack 実行時に、IToastService.ShowInfo でキュー追加フィードバックが発行されることを検証します。
    /// </summary>
    [Fact]
    public void PlayNextおよびEnqueueTrack_トラック指定時_IToastServiceでInfoトーストが発行されること()
    {
        // Arrange
        using var toastService = new FakeToastService();
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            toastService: toastService);
        var track = new Track { Title = "Next Song", FilePath = @"C:\Music\next.flac" };

        // Act
        sut.PlayNext(track);
        sut.EnqueueTrack(track);

        // Assert
        Assert.Equal(2, toastService.Calls.Count);
        Assert.Equal(ToastType.Info, toastService.Calls[0].Type);
        Assert.Contains("Next Song", toastService.Calls[0].Message);
        Assert.Contains("次に再生", toastService.Calls[0].Message);
        Assert.Equal(ToastType.Info, toastService.Calls[1].Type);
        Assert.Contains("Next Song", toastService.Calls[1].Message);
        Assert.Contains("再生キュー", toastService.Calls[1].Message);
    }

    /// <summary>
    /// キューが空かつ再生中トラックも存在しない場合、ClearQueueCommand 実行時に確認ダイアログを表示せずスキップすることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueueCommand_キューが空かつ再生中トラックなしの場合_確認ダイアログを表示せずスキップする()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        // Act
        sut.ClearQueueCommand.Execute(null);

        // Assert
        Assert.Empty(dialogService.Calls);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        _audioServiceMock.Verify(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()), Times.Never);
    }

    /// <summary>
    /// 再生キュー全クリアの確認ダイアログでキャンセル（いいえ）を選択した場合、キューおよび再生中トラックが保持されることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueueCommand_確認ダイアログでキャンセル時_キューと再生状態が保持される()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var track1 = new Track { FilePath = @"C:\Music\keep1.mp3", Title = "Keep 1" };
        var track2 = new Track { FilePath = @"C:\Music\keep2.mp3", Title = "Keep 2" };
        sut.PlayQueue = new ObservableCollection<Track> { track1, track2 };
        sut.CurrentTrack = track1;

        // Act
        sut.ClearQueueCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("再生キューをすべてクリアしますか？", call.Message);
        Assert.Equal("再生キューのクリア", call.Title);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Equal(2, sut.PlayQueue.Count);
        Assert.Same(track1, sut.CurrentTrack);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        _audioServiceMock.Verify(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()), Times.Never);
    }

    /// <summary>
    /// PlayQueue が空の状態で CurrentTrack が存在する場合（再生中）でも、ClearQueueCommand 実行時に確認ダイアログを表示せず無操作となることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueueCommand_キュー空かつ再生中トラックが存在する場合_確認ダイアログを表示せずスキップする()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var playingTrack = new Track { FilePath = @"C:\Music\playing.mp3", Title = "Playing" };
        sut.CurrentTrack = playingTrack;

        // Act
        sut.ClearQueueCommand.Execute(null);

        // Assert
        Assert.Empty(dialogService.Calls);
        Assert.Same(playingTrack, sut.CurrentTrack);
        _audioServiceMock.Verify(a => a.ClearQueue(), Times.Never);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        _audioServiceMock.Verify(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()), Times.Never);
    }

    /// <summary>
    /// 再生キュータブ選択中に ClearCurrentTabCommand を実行し確認ダイアログでキャンセルした場合、キューが保持されることを検証します。
    /// </summary>
    [Fact]
    public void ClearCurrentTabCommand_再生キュータブで確認ダイアログキャンセル時_キューが保持される()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        sut.SelectedQueueTabIndex = 0;
        sut.PlayQueue.Add(new Track { FilePath = @"C:\Music\tab0.mp3", Title = "Tab0 Track" });

        // Act
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal("再生キューのクリア", call.Title);
        Assert.True(call.IsDestructive);
        Assert.Single(sut.PlayQueue);
    }

    /// <summary>
    /// 再生キュータブ選択中に楽曲再生中かつ再生キューが空の状態で ClearCurrentTabCommand を実行した場合、
    /// 確認ダイアログを表示せず現在再生中楽曲・再生状態を維持したまま無操作となることを検証します。
    /// </summary>
    [Fact]
    public void ClearCurrentTabCommand_再生キュータブでキュー空かつ再生中の場合_確認ダイアログを表示せず無操作となる()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var playingTrack = new Track { FilePath = @"C:\Music\playing_tab0.mp3", Title = "Playing Tab0" };
        sut.SelectedQueueTabIndex = 0;
        sut.CurrentTrack = playingTrack;
        sut.IsPlaying = true;

        // Act
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert
        Assert.Empty(dialogService.Calls);
        Assert.Same(playingTrack, sut.CurrentTrack);
        Assert.True(sut.IsPlaying);
        Assert.Equal(0, sut.TotalPlayQueueCount);
        _audioServiceMock.Verify(a => a.ClearQueue(), Times.Never);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// 再生キュータブ選択中にキューへ 1 曲以上ある状態で ClearCurrentTabCommand を実行し承諾した場合、
    /// 安全側既定の確認ダイアログが表示され、現在再生中楽曲を維持したままキューのみがクリアされることを検証します。
    /// </summary>
    [Fact]
    public void ClearCurrentTabCommand_再生キュータブでキューに曲がある場合_確認ダイアログ承諾後にキューのみクリアし現在曲を維持する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var playingTrack = new Track { FilePath = @"C:\Music\playing_keep.mp3", Title = "Playing Keep" };
        var queuedTrack = new Track { FilePath = @"C:\Music\queued_clear.mp3", Title = "Queued Clear" };
        sut.SelectedQueueTabIndex = 0;
        sut.CurrentTrack = playingTrack;
        sut.IsPlaying = true;
        sut.PlayQueue.Add(queuedTrack);

        // Act
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("再生キューのクリア", call.Title);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Empty(sut.PlayQueue);
        Assert.Equal(0, sut.TotalPlayQueueCount);
        Assert.Same(playingTrack, sut.CurrentTrack);
        Assert.True(sut.IsPlaying);
        _audioServiceMock.Verify(a => a.ClearQueue(), Times.Once);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// 履歴タブ選択中に履歴へ 1 件以上ある状態で ClearCurrentTabCommand を実行し確認ダイアログでキャンセルした場合、
    /// 安全側既定の確認ダイアログが表示され、履歴および再生キューが保持されることを検証します。
    /// </summary>
    [Fact]
    public void ClearCurrentTabCommand_履歴タブで確認ダイアログキャンセル時_履歴が保持される()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        sut.SelectedQueueTabIndex = 1;
        sut.PlayQueue.Add(new Track { FilePath = @"C:\Music\queue_keep.mp3", Title = "Queue Keep" });
        sut.PlayHistory.Add(new Track { FilePath = @"C:\Music\history_keep.mp3", Title = "History Keep" });

        // Act
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("再生履歴のクリア", call.Title);
        Assert.Equal("再生履歴をすべてクリアしますか？", call.Message);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Single(sut.PlayHistory);
        Assert.Single(sut.PlayQueue);
    }

    /// <summary>
    /// 履歴タブ選択中に履歴が空の状態で ClearCurrentTabCommand を実行した場合、
    /// 確認ダイアログを表示せず無操作となることを検証します。
    /// </summary>
    [Fact]
    public void ClearCurrentTabCommand_履歴タブで履歴が空の場合_確認ダイアログを表示せず無操作となる()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        sut.SelectedQueueTabIndex = 1;
        sut.PlayQueue.Add(new Track { FilePath = @"C:\Music\queue_untouched.mp3", Title = "Queue Untouched" });

        // Act
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert
        Assert.Empty(dialogService.Calls);
        Assert.Empty(sut.PlayHistory);
        Assert.Single(sut.PlayQueue);
    }

    /// <summary>
    /// 履歴タブ選択中に履歴へ 1 件以上ある状態で ClearCurrentTabCommand を実行し承諾した場合、
    /// 安全側既定の確認ダイアログが表示され、再生キューに影響せず履歴のみが全クリアされることを検証します。
    /// </summary>
    [Fact]
    public void ClearCurrentTabCommand_履歴タブで履歴がある場合_確認ダイアログ承諾後に履歴のみクリアしキューを維持する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var queuedTrack = new Track { FilePath = @"C:\Music\queue_keep2.mp3", Title = "Queue Keep 2" };
        sut.SelectedQueueTabIndex = 1;
        sut.PlayQueue.Add(queuedTrack);
        sut.PlayHistory.Add(new Track { FilePath = @"C:\Music\history_clear1.mp3", Title = "History Clear 1" });
        sut.PlayHistory.Add(new Track { FilePath = @"C:\Music\history_clear2.mp3", Title = "History Clear 2" });

        // Act
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("再生履歴のクリア", call.Title);
        Assert.Equal("再生履歴をすべてクリアしますか？", call.Message);
        Assert.Equal(DialogIcon.Warning, call.Icon);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Empty(sut.PlayHistory);
        Assert.Same(queuedTrack, Assert.Single(sut.PlayQueue));
    }

    /// <summary>
    /// PlayQueue が空でも未補充アルバム残り曲（RemainingAlbumQueueCount > 0）が存在する場合、
    /// ClearQueueCommand 実行時に確認ダイアログが表示され、承諾時のみキューをクリアし現在再生中楽曲を維持することを検証します。
    /// </summary>
    [Fact]
    public void ClearQueueCommand_未補充アルバム残り曲のみ存在する場合_確認ダイアログ承諾後にキューのみクリアし現在曲を維持する()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        _audioServiceMock.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        _audioServiceMock.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        _audioServiceMock.SetupGet(a => a.RemainingAlbumQueueCount).Returns(3);

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var playingTrack = new Track { FilePath = @"C:\Music\playing_backlog.mp3", Title = "Playing Backlog" };
        sut.CurrentTrack = playingTrack;
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, new List<Track>());
        Assert.Empty(sut.PlayQueue);
        Assert.Equal(3, sut.RemainingAlbumQueueCount);
        Assert.Equal(3, sut.TotalPlayQueueCount);

        // Act
        sut.ClearQueueCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("再生キューのクリア", call.Title);
        Assert.Equal(DialogButtons.YesNo, call.Buttons);
        Assert.True(call.IsDestructive);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
        Assert.Equal(0, sut.TotalPlayQueueCount);
        Assert.Same(playingTrack, sut.CurrentTrack);
        _audioServiceMock.Verify(a => a.ClearQueue(), Times.Once);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// 予約キューが空かつ楽曲再生中の状態で ClearUserQueueCommand を実行した場合、
    /// 確認ダイアログを表示せず現在再生中楽曲とアルバム残り曲を維持したまま無操作となることを検証します。
    /// </summary>
    [Fact]
    public void ClearUserQueueCommand_予約キューが空かつ再生中の場合_確認ダイアログを表示せず無操作となる()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        var playingTrack = new Track { FilePath = @"C:\Music\playing_user_empty.mp3", Title = "Playing" };
        var albumTrack = new Track { FilePath = @"C:\Music\album_keep.mp3", Title = "Album Keep" };
        sut.CurrentTrack = playingTrack;
        sut.AlbumQueue = new ObservableCollection<Track> { albumTrack };

        // Act
        sut.ClearUserQueueCommand.Execute(null);

        // Assert
        Assert.Empty(dialogService.Calls);
        Assert.Same(playingTrack, sut.CurrentTrack);
        Assert.Single(sut.AlbumQueue);
        _audioServiceMock.Verify(a => a.ClearUserQueue(), Times.Never);
        _audioServiceMock.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// 再生状態変化（IsPlaying）およびトラック切替イベント受信時に、委譲先の SpectrumAnalyzer へ状態同期とリセットが疎結合に通知されることを検証します。
    /// </summary>
    [Fact]
    public async Task SpectrumAnalyzer連携_再生状態変化とトラック切替時_状態同期とリセットが通知されること()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        int resetBeforeStop = sut.SpectrumAnalyzer.SpectrumResetRevision;

        // Act 1: 再生開始 -> 停止
        sut.IsPlaying = true;
        Assert.True(sut.SpectrumAnalyzer.IsPlaying);

        sut.IsPlaying = false;

        // Assert 1: 停止時にリセットが発火すること
        Assert.False(sut.SpectrumAnalyzer.IsPlaying);
        Assert.True(sut.SpectrumAnalyzer.SpectrumResetRevision > resetBeforeStop);

        // Act 2: トラック切替イベント受信
        int resetBeforeTrackChange = sut.SpectrumAnalyzer.SpectrumResetRevision;
        await sut.HandleAsync(new AudioEffector.Application.Events.TrackChangedEvent(
            new Track { FilePath = @"C:\Music\next.flac", Title = "Next" },
            TimeSpan.Zero));

        // Assert 2: トラック切替時にもリセットが発火すること
        Assert.True(sut.SpectrumAnalyzer.SpectrumResetRevision > resetBeforeTrackChange);
    }

    /// <summary>
    /// 外部から DI 注入された SpectrumAnalyzerViewModel を保持している場合、PlayerControlViewModel.Dispose で外部インスタンスを破棄しないことを検証します。
    /// </summary>
    [Fact]
    public void Dispose_外部注入SpectrumAnalyzer使用時_外部インスタンスは破棄されないこと()
    {
        // Arrange
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());
        using var externalSpectrum = new SpectrumAnalyzerViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            uiSettingsMock.Object);
        var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            spectrumAnalyzer: externalSpectrum);

        // Act
        sut.Dispose();
        externalSpectrum.SetPlayingState(true);

        // Assert: 外部注入インスタンスはまだ稼働可能であること
        Assert.Same(externalSpectrum, sut.SpectrumAnalyzer);
        Assert.True(externalSpectrum.IsSpectrumTimerRunning);
    }

    /// <summary>
    /// AudioApplicationService 経由で音量・ミュートを変更した際、VolumeChangedEvent 受信で無限再帰せず UI 状態が正しく同期されることを検証します。
    /// </summary>
    [Fact]
    public void VolumeおよびIsMuted変更_AudioApplicationService経由でVolumeChangedEvent発行時_無限再帰せず同期されること()
    {
        // Arrange
        var appAudioService = AudioApplicationServiceFactory.CreateForAudioService(_audioServiceMock.Object, _eventBus);
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            appAudioService: appAudioService);

        // Act
        sut.Volume = 0.72f;
        sut.IsMuted = true;
        sut.IsMuted = false;

        // Assert
        Assert.False(sut.IsMuted);
        Assert.Equal(0.72f, sut.Volume, precision: 3);
        _audioServiceMock.VerifySet(a => a.Volume = 0.72f, Times.Once);
        _audioServiceMock.Verify(a => a.SetMuted(true), Times.Once);
        _audioServiceMock.Verify(a => a.SetMuted(false), Times.Once);
    }

    /// <summary>
    /// 明示注入された AudioApplicationService を使用して再生・キュー・モード切替コマンドを実行した際、低レベルサービスへ正しく委譲されることを検証します。
    /// </summary>
    [Fact]
    public void コマンド実行_明示注入AudioApplicationService使用時_再生とキューとモード切替が委譲されること()
    {
        // Arrange
        var track = new Track { FilePath = @"C:\Music\injected.mp3", Title = "Injected Track" };
        var appAudioService = AudioApplicationServiceFactory.CreateForAudioService(_audioServiceMock.Object, _eventBus);
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            appAudioService: appAudioService);

        // Act
        sut.PlayNext(track);
        sut.EnqueueTrack(track);
        sut.ToggleShuffle();
        sut.ToggleRepeat();
        sut.TogglePlayPause();
        sut.Next();
        sut.Previous();
        sut.Stop();

        // Assert
        _audioServiceMock.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(l => l.Count == 1 && l[0] == track), true), Times.Once);
        _audioServiceMock.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(l => l.Count == 1 && l[0] == track), false), Times.Once);
        _audioServiceMock.VerifySet(a => a.IsShuffleEnabled = true, Times.Once);
        _audioServiceMock.VerifySet(a => a.IsRepeatEnabled = true, Times.Once);
        _audioServiceMock.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
        _audioServiceMock.Verify(a => a.NextAsync(It.IsAny<CancellationToken>()), Times.Once);
        _audioServiceMock.Verify(a => a.PreviousAsync(It.IsAny<CancellationToken>()), Times.Once);
        _audioServiceMock.Verify(a => a.Stop(false), Times.Once);
    }

    /// <summary>
    /// 1曲進行（シフト）・1曲削除（＋末尾補充）・D&D 移動時に CollectionChanged が Reset ではなく
    /// Remove / Add / Move の差分通知として発行され、コレクションインスタンス参照が維持されることを検証します。
    /// </summary>
    [Fact]
    public void OnAudioServicePlaylistChanged_進行削除移動時_コレクション参照を維持し差分通知が発行されること()
    {
        // Arrange
        var tracks = Enumerable.Range(1, 6)
            .Select(i => new Track { FilePath = $@"C:\Music\q{i}.mp3", Title = $"Q{i}" })
            .ToList();

        IReadOnlyList<Track> userQueue = Array.Empty<Track>();
        IReadOnlyList<Track> albumQueue = tracks.Take(4).ToList();
        int remainingAlbumCount = 6;
        _audioServiceMock.SetupGet(a => a.UserQueue).Returns(() => userQueue);
        _audioServiceMock.SetupGet(a => a.AlbumQueue).Returns(() => albumQueue);
        _audioServiceMock.SetupGet(a => a.RemainingAlbumQueueCount).Returns(() => remainingAlbumCount);

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var initialPlayQueueRef = sut.PlayQueue;
        var initialUserQueueRef = sut.UserQueue;
        var initialAlbumQueueRef = sut.AlbumQueue;
        var initialAlbumQueueItemsRef = sut.AlbumQueueItems;

        // 初期投入
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, albumQueue.ToList());

        var albumActions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        var albumItemActions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        sut.AlbumQueue.CollectionChanged += (_, e) => albumActions.Add(e.Action);
        sut.AlbumQueueItems.CollectionChanged += (_, e) => albumItemActions.Add(e.Action);

        // Act 1: 1曲進行（先頭消費＋末尾補充: Q1..Q4 -> Q2..Q5）
        albumQueue = [tracks[1], tracks[2], tracks[3], tracks[4]];
        remainingAlbumCount = 5;
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, albumQueue.ToList());

        // Assert 1
        Assert.Same(initialPlayQueueRef, sut.PlayQueue);
        Assert.Same(initialUserQueueRef, sut.UserQueue);
        Assert.Same(initialAlbumQueueRef, sut.AlbumQueue);
        Assert.Same(initialAlbumQueueItemsRef, sut.AlbumQueueItems);
        Assert.Equal(
            [System.Collections.Specialized.NotifyCollectionChangedAction.Remove, System.Collections.Specialized.NotifyCollectionChangedAction.Add],
            albumActions);
        Assert.Equal(
            [System.Collections.Specialized.NotifyCollectionChangedAction.Remove, System.Collections.Specialized.NotifyCollectionChangedAction.Add],
            albumItemActions);
        Assert.Equal(5, sut.RemainingAlbumQueueCount);
        Assert.Equal(5, sut.TotalPlayQueueCount);

        // Act 2: 任意1曲削除＋末尾補充（Q3 削除・Q6 補充: Q2,Q3,Q4,Q5 -> Q2,Q4,Q5,Q6）
        albumActions.Clear();
        albumItemActions.Clear();
        albumQueue = [tracks[1], tracks[3], tracks[4], tracks[5]];
        remainingAlbumCount = 4;
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, albumQueue.ToList());

        // Assert 2
        Assert.Equal(
            [System.Collections.Specialized.NotifyCollectionChangedAction.Remove, System.Collections.Specialized.NotifyCollectionChangedAction.Add],
            albumActions);
        Assert.Equal(
            [System.Collections.Specialized.NotifyCollectionChangedAction.Remove, System.Collections.Specialized.NotifyCollectionChangedAction.Add],
            albumItemActions);

        // Act 3: D&D 移動（Q4 を先頭へ: Q2,Q4,Q5,Q6 -> Q4,Q2,Q5,Q6）
        albumActions.Clear();
        albumItemActions.Clear();
        albumQueue = [tracks[3], tracks[1], tracks[4], tracks[5]];
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, albumQueue.ToList());

        // Assert 3
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Move], albumActions);
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Move], albumItemActions);
        Assert.Same(initialAlbumQueueRef, sut.AlbumQueue);
        Assert.Same(initialAlbumQueueItemsRef, sut.AlbumQueueItems);
    }

    /// <summary>
    /// 新規リスト再生・シャッフル切替・全クリア時に ReplaceAll（単一 Reset 通知）へフォールバックし、
    /// コレクションインスタンス参照を維持したままスナップショットと完全一致することを検証します。
    /// </summary>
    [Fact]
    public void OnAudioServicePlaylistChanged_全体変更や全クリア時_ReplaceAllへフォールバックし完全一致すること()
    {
        // Arrange
        var listA = Enumerable.Range(1, 5)
            .Select(i => new Track { FilePath = $@"C:\Music\a{i}.mp3", Title = $"A{i}" })
            .ToList();
        var listB = Enumerable.Range(1, 5)
            .Select(i => new Track { FilePath = $@"C:\Music\b{i}.mp3", Title = $"B{i}" })
            .ToList();

        IReadOnlyList<Track> userQueue = Array.Empty<Track>();
        IReadOnlyList<Track> albumQueue = listA;
        _audioServiceMock.SetupGet(a => a.UserQueue).Returns(() => userQueue);
        _audioServiceMock.SetupGet(a => a.AlbumQueue).Returns(() => albumQueue);
        _audioServiceMock.SetupGet(a => a.RemainingAlbumQueueCount).Returns(() => albumQueue.Count);

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var albumRef = sut.AlbumQueue;
        var albumItemsRef = sut.AlbumQueueItems;
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, listA);

        var actions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        sut.AlbumQueue.CollectionChanged += (_, e) => actions.Add(e.Action);

        // Act 1: 別リストへ切替
        albumQueue = listB;
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, listB);

        // Assert 1
        Assert.Same(albumRef, sut.AlbumQueue);
        Assert.Same(albumItemsRef, sut.AlbumQueueItems);
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Reset], actions);
        Assert.Equal(listB.Select(t => t.Title), sut.AlbumQueue.Select(t => t.Title));
        Assert.Equal(listB.Select(t => t.Title), sut.AlbumQueueItems.Select(t => t.Title));

        // Act 2: シャッフル切替（複数要素の順序入替）
        actions.Clear();
        albumQueue = [listB[4], listB[2], listB[0], listB[3], listB[1]];
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, albumQueue.ToList());

        // Assert 2
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Reset], actions);
        Assert.Equal(albumQueue.Select(t => t.Title), sut.AlbumQueue.Select(t => t.Title));

        // Act 3: 全クリア
        actions.Clear();
        albumQueue = Array.Empty<Track>();
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, new List<Track>());

        // Assert 3
        Assert.Same(albumRef, sut.AlbumQueue);
        Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Reset], actions);
        Assert.Empty(sut.AlbumQueue);
        Assert.Empty(sut.AlbumQueueItems);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
    }

    /// <summary>
    /// 予約キューに未補充バックログが存在する場合（RemainingUserQueueCount &gt; UserQueue.Count）、
    /// RemainingUserQueueCount・UserQueueCountText・TotalPlayQueueCount がバックログを含む総曲数を返し、
    /// ClearUserQueueCommand で予約キューと残数が 0 へクリアされることを検証します。
    /// </summary>
    [Fact]
    public void OnAudioServicePlaylistChanged_予約キューバックログ存在時_残数と表示テキストが総曲数を返しクリアで0になる()
    {
        // Arrange
        List<Track> visibleUserQueue = Enumerable.Range(1, 100)
            .Select(i => new Track { FilePath = $@"C:\Music\uq_{i}.mp3", Title = $"UQ {i}" })
            .ToList();
        int remainingUserCount = 250;
        int remainingAlbumCount = 40;
        _audioServiceMock.SetupGet(a => a.UserQueue).Returns(() => visibleUserQueue);
        _audioServiceMock.SetupGet(a => a.RemainingUserQueueCount).Returns(() => remainingUserCount);
        _audioServiceMock.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        _audioServiceMock.SetupGet(a => a.RemainingAlbumQueueCount).Returns(() => remainingAlbumCount);

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act 1: ウィンドウ 100 件・バックログ込み 250 件 + アルバム残り 40 件を同期
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, visibleUserQueue);

        // Assert 1
        Assert.Equal(100, sut.UserQueue.Count);
        Assert.Equal(250, sut.RemainingUserQueueCount);
        Assert.Equal("250 tracks", sut.UserQueueCountText);
        Assert.Equal(290, sut.TotalPlayQueueCount);

        // Act 2: 予約キューをクリア
        visibleUserQueue = new List<Track>();
        remainingUserCount = 0;
        sut.ClearUserQueueCommand.Execute(null);

        // Assert 2
        Assert.Empty(sut.UserQueue);
        Assert.Equal(0, sut.RemainingUserQueueCount);
        Assert.Equal("0 tracks", sut.UserQueueCountText);
        Assert.Equal(40, sut.TotalPlayQueueCount);
        _audioServiceMock.Verify(a => a.ClearUserQueue(), Times.Once);
    }

    /// <summary>
    /// 100曲超の再生リストを設定した際、表示コレクションが最大100件に保たれ、
    /// TotalPlaybackListCount が実際の残り総曲数を返し、再生進行や削除で末尾へ自動補充＋差分更新されることを検証します。
    /// </summary>
    [Fact]
    public void SetPlaybackList_100曲超リスト設定時_最大100件保持と残り総曲数と自動補充および連番整合が成立すること()
    {
        // Arrange
        var tracks = Enumerable.Range(1, 150)
            .Select(i => new Track { FilePath = $@"C:\Music\long_{i:D3}.mp3", Title = $"Track {i:D3}" })
            .ToList();

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var listRef = sut.PlaybackListTracks;
        var itemsRef = sut.PlaybackListTrackItems;

        // Act 1: 150曲リストを設定
        sut.SetPlaybackList(tracks, "All Songs", "150 songs", updateAudioService: false);

        // Assert 1: ウィンドウ上限 100 件・残り総曲数 150・連番とゼブラ整合
        Assert.Same(listRef, sut.PlaybackListTracks);
        Assert.Same(itemsRef, sut.PlaybackListTrackItems);
        Assert.Equal(PlayerControlViewModel.MaxPlaybackListWindowSize, sut.PlaybackListTracks.Count);
        Assert.Equal(PlayerControlViewModel.MaxPlaybackListWindowSize, sut.PlaybackListTrackItems.Count);
        Assert.Equal(150, sut.TotalPlaybackListCount);
        Assert.Equal("Tracklist (150 tracks)", sut.PlaybackListTracksCountText);
        Assert.Equal(1, sut.PlaybackListTrackItems[0].PlaybackListNumber);
        Assert.False(sut.PlaybackListTrackItems[0].IsPlaybackListOddRow);
        Assert.Equal(2, sut.PlaybackListTrackItems[1].PlaybackListNumber);
        Assert.True(sut.PlaybackListTrackItems[1].IsPlaybackListOddRow);
        Assert.Equal(100, sut.PlaybackListTrackItems[99].PlaybackListNumber);
        Assert.True(sut.ContainsInPlaybackList(tracks[140]));

        // Act 2: 再生が 1曲目 → 2曲目 へ進行（先頭消費＋末尾 101曲目自動補充）
        var itemActions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        sut.PlaybackListTrackItems.CollectionChanged += (_, e) => itemActions.Add(e.Action);
        sut.CurrentTrack = tracks[1];

        // Assert 2
        Assert.Equal(
            [System.Collections.Specialized.NotifyCollectionChangedAction.Remove, System.Collections.Specialized.NotifyCollectionChangedAction.Add],
            itemActions);
        Assert.Equal(100, sut.PlaybackListTracks.Count);
        Assert.Equal(149, sut.TotalPlaybackListCount);
        Assert.Equal("Track 002", sut.PlaybackListTrackItems[0].Title);
        Assert.Equal("Track 101", sut.PlaybackListTrackItems[99].Title);
        Assert.Equal(2, sut.PlaybackListTrackItems[0].PlaybackListNumber);
        Assert.Equal(101, sut.PlaybackListTrackItems[99].PlaybackListNumber);

        // Act 3: ウィンドウ内の 1曲（tracks[5]）を削除 → 末尾へ 102曲目が自動補充
        itemActions.Clear();
        sut.RemoveTrackFromPlaybackList(tracks[5]);

        // Assert 3
        Assert.Equal(
            [System.Collections.Specialized.NotifyCollectionChangedAction.Remove, System.Collections.Specialized.NotifyCollectionChangedAction.Add],
            itemActions);
        Assert.Equal(100, sut.PlaybackListTracks.Count);
        Assert.Equal(148, sut.TotalPlaybackListCount);
        Assert.Equal("Track 102", sut.PlaybackListTrackItems[99].Title);
        Assert.Same(listRef, sut.PlaybackListTracks);
        Assert.Same(itemsRef, sut.PlaybackListTrackItems);
    }

    /// <summary>
    /// TrackItemResolver による共有 TrackItemViewModel を使用した 100 曲超スライディングウィンドウ進行時、
    /// ウィンドウ外へ押し出された前曲の IsPlaying が確実に false へ解除され、現在再生中の 1 曲のみ true になることを検証します。
    /// </summary>
    [Fact]
    public void CurrentTrack_TrackItemResolver付き100曲超進行時_ウィンドウ外へ押し出された前曲のIsPlayingが確実に解除されること()
    {
        // Arrange
        var tracks = Enumerable.Range(1, 150)
            .Select(i => new Track { FilePath = $@"C:\Music\shared_{i:D3}.mp3", Title = $"Shared {i:D3}" })
            .ToList();
        var sharedItems = new Dictionary<string, TrackItemViewModel>(StringComparer.OrdinalIgnoreCase);
        TrackItemViewModel ResolveSharedItem(Track track)
        {
            if (!sharedItems.TryGetValue(track.FilePath.Value, out var item))
            {
                item = new TrackItemViewModel(track);
                sharedItems[track.FilePath.Value] = item;
            }

            return item;
        }

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            TrackItemResolver = ResolveSharedItem
        };

        sut.SetPlaybackList(tracks, "All Songs", "150 songs", updateAudioService: false, startTrack: tracks[0]);
        sut.CurrentTrack = tracks[0];
        Assert.True(ResolveSharedItem(tracks[0]).IsPlaying);

        // Act: 1曲目 → 2曲目 → 3曲目へ進行（1曲目・2曲目はスライディングウィンドウ外へ押し出される）
        sut.CurrentTrack = tracks[1];
        sut.CurrentTrack = tracks[2];

        // Assert: 前曲群の共有 TrackItemViewModel.IsPlaying は確実に false、現在曲のみ true
        Assert.False(ResolveSharedItem(tracks[0]).IsPlaying);
        Assert.False(ResolveSharedItem(tracks[1]).IsPlaying);
        Assert.True(ResolveSharedItem(tracks[2]).IsPlaying);
        Assert.Equal(1, sharedItems.Values.Count(item => item.IsPlaying));
    }

    /// <summary>
    /// オフライン楽曲（IsAvailable=false）に対して PlayTrackCommand / PlayNextCommand / EnqueueTrackCommand / PlayLastCommand の
    /// CanExecute が false かつ実行時も再生・キュー追加・トースト通知が抑止される一方、利用可能楽曲の再生・同一曲トグル・キュー追加・トースト通知は維持されることを検証します（CN-LIB-INV-004）。
    /// </summary>
    [Fact]
    public void OfflineTrackGuards_オフライン楽曲指定時_再生およびキュー追加が抑止され利用可能楽曲は正常動作すること()
    {
        // Arrange
        var availableTrack = new Track(
            id: AudioEffector.Domain.ValueObjects.TrackId.New(),
            filePath: AudioEffector.Domain.ValueObjects.AudioPath.Create(@"C:\Music\online.flac"),
            title: "Online Track",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromMinutes(3),
            isAvailable: true);
        var offlineTrack = new Track(
            id: AudioEffector.Domain.ValueObjects.TrackId.New(),
            filePath: AudioEffector.Domain.ValueObjects.AudioPath.Create(@"D:\Offline\offline.flac"),
            title: "Offline Track",
            artist: "Artist B",
            album: "Album B",
            duration: TimeSpan.FromMinutes(4),
            isAvailable: false);

        using var toastService = new FakeToastService();
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            toastService: toastService);

        int handlerCalls = 0;
        sut.TrackPlayHandler = _ =>
        {
            handlerCalls++;
            return true;
        };

        _audioServiceMock.SetupGet(a => a.IsPlaying).Returns(true);
        _audioServiceMock.Setup(a => a.Pause()).Returns(true);

        // Assert & Act 1: オフライン楽曲はすべて CanExecute=false かつ実行しても抑止されること
        Assert.False(sut.PlayTrackCommand.CanExecute(offlineTrack));
        Assert.False(sut.PlayNextCommand.CanExecute(offlineTrack));
        Assert.False(sut.EnqueueTrackCommand.CanExecute(offlineTrack));
        Assert.False(sut.PlayLastCommand.CanExecute(offlineTrack));

        sut.PlayTrack(offlineTrack);
        sut.PlayNext(offlineTrack);
        sut.EnqueueTrack(offlineTrack);
        sut.PlayTrackCommand.Execute(offlineTrack);
        sut.PlayNextCommand.Execute(offlineTrack);
        sut.EnqueueTrackCommand.Execute(offlineTrack);
        sut.PlayLastCommand.Execute(offlineTrack);

        Assert.Equal(0, handlerCalls);
        _audioServiceMock.Verify(a => a.PlayTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
        _audioServiceMock.Verify(a => a.Pause(), Times.Never);
        _audioServiceMock.Verify(a => a.EnqueueTracks(It.IsAny<IReadOnlyList<Track>>(), It.IsAny<bool>()), Times.Never);
        Assert.Empty(toastService.Calls);

        // Assert & Act 2: 利用可能楽曲は再生・同一曲トグル・キュー追加・トースト通知が正常動作すること
        Assert.True(sut.PlayTrackCommand.CanExecute(availableTrack));
        Assert.True(sut.PlayNextCommand.CanExecute(availableTrack));
        Assert.True(sut.EnqueueTrackCommand.CanExecute(availableTrack));
        Assert.True(sut.PlayLastCommand.CanExecute(availableTrack));

        sut.PlayTrackCommand.Execute(availableTrack);
        Assert.Equal(1, handlerCalls);

        sut.CurrentTrack = availableTrack;
        sut.PlayTrackCommand.Execute(availableTrack);
        _audioServiceMock.Verify(a => a.Pause(), Times.Once);

        sut.PlayNextCommand.Execute(availableTrack);
        sut.EnqueueTrackCommand.Execute(availableTrack);
        _audioServiceMock.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(t => t.Count == 1 && t[0].Id == availableTrack.Id), true), Times.Once);
        _audioServiceMock.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(t => t.Count == 1 && t[0].Id == availableTrack.Id), false), Times.Once);
        Assert.Equal(2, toastService.Calls.Count);
    }

    /// <summary>
    /// 確率抽選モード＋シャッフル ON 時に IsAlbumRepeat が自動 ON へ同期され、
    /// ToggleRepeat / IsAlbumRepeat = false / RepeatMode = 0 でも ON が維持されること、
    /// ならびに一巡保証復帰・シャッフル OFF 後は OFF 切替できることを検証します（CN-PQ-010）。
    /// </summary>
    [Fact]
    public void 確率抽選シャッフル有効中_IsAlbumRepeatが強制ON同期されOFF切替が抑止されること()
    {
        // Arrange
        var currentSettings = new AudioEffector.Domain.ValueObjects.ShuffleSettings { Mode = ShuffleMode.Probabilistic };
        _audioServiceMock.SetupProperty(a => a.IsShuffleEnabled, false);
        _audioServiceMock.SetupProperty(a => a.IsRepeatEnabled, false);
        _audioServiceMock.SetupGet(a => a.ShuffleSettings).Returns(() => currentSettings);

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act 1: 確率抽選モードでシャッフル ON
        sut.IsShuffleEnabled = true;

        // Assert 1: 全曲リピートが自動的に ON 同期されること
        Assert.True(sut.IsAlbumRepeat);
        Assert.Equal(1, sut.RepeatMode);

        // Act 2: ToggleRepeat / IsAlbumRepeat = false / RepeatMode = 0 を試行
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        sut.ToggleRepeat();
        sut.IsAlbumRepeat = false;
        sut.RepeatMode = 0;

        // Assert 2: ON が維持され、UI 再同期通知が発行されること
        Assert.True(sut.IsAlbumRepeat);
        Assert.Equal(1, sut.RepeatMode);
        Assert.Contains(nameof(PlayerControlViewModel.IsAlbumRepeat), notified);
        Assert.Contains(nameof(PlayerControlViewModel.RepeatMode), notified);

        // Act 3: 一巡保証モードへ戻して ToggleRepeat
        currentSettings = new AudioEffector.Domain.ValueObjects.ShuffleSettings { Mode = ShuffleMode.FullCycle };
        sut.ToggleRepeat();

        // Assert 3: 従来どおり OFF へ切り替えられること
        Assert.False(sut.IsAlbumRepeat);
        Assert.Equal(0, sut.RepeatMode);
    }

    /// <summary>
    /// 実 AudioService 連携でリピート OFF・次アルバム移行なしの末尾終了停止が発生した際、
    /// IsPlaying が false・各再生キューが空となりつつ CurrentTrack が最後の楽曲のまま保持されることを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async Task AudioService実体連携_リピートOFF末尾終了停止時_再生状態停止かつキュー空でCurrentTrackが最後の楽曲のまま維持されること()
    {
        // Arrange
        using var realAudioService = new AudioEffector.Infrastructure.Audio.AudioService();
        var appAudioService = AudioApplicationServiceFactory.CreateForAudioService(realAudioService, _eventBus);
        using var sut = new PlayerControlViewModel(
            realAudioService,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            appAudioService: appAudioService);

        var t1 = new Track { FilePath = @"C:\Music\album\01.mp3", Title = "Song 1", Artist = "Artist", Album = "Album" };
        var t2 = new Track { FilePath = @"C:\Music\album\02.mp3", Title = "Song 2", Artist = "Artist", Album = "Album" };
        realAudioService.IsRepeatEnabled = false;
        realAudioService.SetPlaylist([t1, t2], t1);

        // 2曲目（最終曲）へ進める
        await realAudioService.NextAsync();
        Assert.Equal(t2.FilePath, sut.CurrentTrack?.FilePath);

        // Act: 最終曲から末尾終了停止させる
        var result = await realAudioService.NextAsync();

        // Assert: 停止状態・キュー空・CurrentTrack は最後の楽曲のまま保持されること
        Assert.Equal(NextTrackResult.StoppedAtEnd, result);
        Assert.False(sut.IsPlaying);
        Assert.Empty(sut.PlayQueue);
        Assert.Empty(sut.UserQueue);
        Assert.Empty(sut.AlbumQueue);
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(t2.FilePath, sut.CurrentTrack!.FilePath);
    }

    /// <summary>
    /// 再生位置が進んだ状態からリピート OFF 末尾終了停止が発生した際、
    /// CurrentTrack と総時間表示を維持しつつ Progress が 0.0・CurrentTimeDisplay が "00:00" へリセットされること、
    /// また Duration 未設定曲（0 秒）でも 0 リセットされ、シークバードラッグ中は誤上書きされないことを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async Task AudioService実体連携_再生位置進行後のリピートOFF末尾停止時_Progressと経過時間が0へ戻りCurrentTrackが保持されること()
    {
        // Arrange 1: Duration あり（3分）の最終曲で途中位置（50% / 01:30）まで進んだ状態
        using var realAudioService = new AudioEffector.Infrastructure.Audio.AudioService();
        var appAudioService = AudioApplicationServiceFactory.CreateForAudioService(realAudioService, _eventBus);
        using var sut = new PlayerControlViewModel(
            realAudioService,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            appAudioService: appAudioService);

        var t1 = new Track { FilePath = @"C:\Music\pos\01.mp3", Title = "Song 1", Artist = "Artist", Album = "Album", Duration = TimeSpan.FromMinutes(3) };
        var t2 = new Track { FilePath = @"C:\Music\pos\02.mp3", Title = "Song 2", Artist = "Artist", Album = "Album", Duration = TimeSpan.FromMinutes(3) };
        realAudioService.IsRepeatEnabled = false;
        realAudioService.SetPlaylist([t1, t2], t2);

        sut.Progress = 50.0;
        sut.CurrentTimeDisplay = "01:30";
        sut.TotalTimeDisplay = "03:00";

        // Act 1: 最終曲から末尾終了停止させる
        var result = await realAudioService.NextAsync();

        // Assert 1: 停止・キュー空・CurrentTrack & 総時間保持・再生位置 0 リセット
        Assert.Equal(NextTrackResult.StoppedAtEnd, result);
        Assert.False(sut.IsPlaying);
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(t2.FilePath, sut.CurrentTrack!.FilePath);
        Assert.Equal(0.0, sut.Progress, precision: 3);
        Assert.Equal("00:00", sut.CurrentTimeDisplay);
        Assert.Equal("03:00", sut.TotalTimeDisplay);

        // Arrange 2: Duration == TimeSpan.Zero の楽曲でも Progress が 0.0 へリセットされること
        var zeroDurationTrack = new Track { FilePath = @"C:\Music\pos\03.mp3", Title = "Zero Duration", Artist = "Artist", Album = "Album", Duration = TimeSpan.Zero };
        realAudioService.SetPlaylist([zeroDurationTrack], zeroDurationTrack);
        sut.Progress = 42.0;
        sut.CurrentTimeDisplay = "00:42";

        // Act 2
        await realAudioService.NextAsync();

        // Assert 2
        Assert.Equal(zeroDurationTrack.FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(0.0, sut.Progress, precision: 3);
        Assert.Equal("00:00", sut.CurrentTimeDisplay);

        // Arrange 3: ドラッグ中は PositionChanged(TimeSpan.Zero) で誤上書きされないこと
        sut.Progress = 65.0;
        sut.CurrentTimeDisplay = "01:57";
        sut.StartDragging();

        // Act 3
        await realAudioService.NextAsync();

        // Assert 3
        Assert.Equal(65.0, sut.Progress, precision: 3);
        Assert.Equal("01:57", sut.CurrentTimeDisplay);
    }

    /// <summary>
    /// AudioService.OutputFallbackOccurred が発火したとき、IToastService.ShowWarning へ非ブロッキング通知が出力され、
    /// 空白メッセージは無視されることを検証します（CN-PLY-009）。
    /// </summary>
    [Fact]
    public void OutputFallbackOccurred_フォールバック通知発火時_ToastServiceのShowWarningが呼ばれる()
    {
        // Arrange
        using var fakeToast = new FakeToastService();
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            toastService: fakeToast);

        const string fallbackMessage = "DoP 非対応のため PCM 変換へフォールバックしました";

        // Act
        _audioServiceMock.Raise(a => a.OutputFallbackOccurred += null, fallbackMessage);
        _audioServiceMock.Raise(a => a.OutputFallbackOccurred += null, "   ");

        // Assert
        Assert.Single(fakeToast.Calls);
        Assert.Equal(nameof(IToastService.ShowWarning), fakeToast.Calls[0].MethodName);
        Assert.Equal(ToastType.Warning, fakeToast.Calls[0].Type);
        Assert.Equal(fallbackMessage, fakeToast.Calls[0].Message);
    }

    /// <summary>
    /// 通常再生開始時（OutputStatusChanged のみ発火し OutputFallbackOccurred が発火しない場合）には
    /// 不要なトースト通知が発火しないことを検証します（CN-PLY-009）。
    /// </summary>
    [Fact]
    public void OutputFallbackOccurred_通常再生開始でフォールバック非発生時_不要なトースト通知は発火しない()
    {
        // Arrange
        using var fakeToast = new FakeToastService();
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            toastService: fakeToast);

        // Act
        _audioServiceMock.Raise(a => a.OutputStatusChanged += null, "WASAPI 共有モード");

        // Assert
        Assert.Empty(fakeToast.Calls);
    }

    /// <summary>
    /// PlayerControlViewModel の Dispose 後は OutputFallbackOccurred の購読が解除され、
    /// 後続のフォールバック通知がトーストへ出力されないことを検証します（CN-PLY-009）。
    /// </summary>
    [Fact]
    public void Dispose_呼び出し後_OutputFallbackOccurredが発火してもトースト通知されない()
    {
        // Arrange
        using var fakeToast = new FakeToastService();
        var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            toastService: fakeToast);

        // Act
        sut.Dispose();
        _audioServiceMock.Raise(a => a.OutputFallbackOccurred += null, "フォールバック出力中 (WASAPI 共有モード): 排他失敗");

        // Assert
        Assert.Empty(fakeToast.Calls);
    }

    /// <summary>
    /// 連続曲切替等で同一のフォールバック通知が短時間に連打された場合、ToastService の既存デバウンス制御により
    /// 1 件の警告トーストへ集約されることを検証します（CN-PLY-009）。
    /// </summary>
    [Fact]
    public void OutputFallbackOccurred_同一メッセージが短時間連打された場合_ToastServiceのデバウンスで1件に集約される()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        using var toastService = new ToastService(
            dispatcherProvider: () => null,
            maxVisibleCount: ToastService.DefaultMaxVisibleCount,
            defaultDuration: TimeSpan.FromMinutes(1),
            debounceWindow: ToastService.DefaultDebounceWindow,
            fadeOutDuration: TimeSpan.Zero,
            clock: () => now);
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            toastService: toastService);

        const string message = "フォールバック出力中 (WASAPI 共有モード): 排他モード初期化に失敗";

        // Act
        _audioServiceMock.Raise(a => a.OutputFallbackOccurred += null, message);
        now = now.AddMilliseconds(200);
        _audioServiceMock.Raise(a => a.OutputFallbackOccurred += null, message);

        // Assert
        Assert.Single(toastService.Notifications);
        Assert.Equal(ToastType.Warning, toastService.Notifications[0].Type);
        Assert.Equal(message, toastService.Notifications[0].Message);
    }

    /// <summary>
    /// AudioService の PlaybackLoadingStateChanged イベント発火時、IsPlaybackLoading が更新され PropertyChanged および PlaybackLoadingStateChanged が通知されることを検証します。
    /// </summary>
    [Fact]
    public void AudioServiceイベント_PlaybackLoadingStateChanged発火時_IsPlaybackLoadingが更新され通知される()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var notifiedProperties = new List<string?>();
        var loadingEvents = new List<bool>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);
        sut.PlaybackLoadingStateChanged += isLoading => loadingEvents.Add(isLoading);

        // Act
        _audioServiceMock.Raise(a => a.PlaybackLoadingStateChanged += null, true);
        bool afterTrue = sut.IsPlaybackLoading;
        _audioServiceMock.Raise(a => a.PlaybackLoadingStateChanged += null, false);
        bool afterFalse = sut.IsPlaybackLoading;

        // Assert
        Assert.True(afterTrue);
        Assert.False(afterFalse);
        Assert.Equal([true, false], loadingEvents);
        Assert.Equal(2, notifiedProperties.Count(p => p == nameof(PlayerControlViewModel.IsPlaybackLoading)));
    }

    /// <summary>
    /// PlayerControlViewModel の Dispose 後は PlaybackLoadingStateChanged の購読が解除され、
    /// 後続イベントで IsPlaybackLoading が更新されないことを検証します。
    /// </summary>
    [Fact]
    public void Dispose_呼び出し後_PlaybackLoadingStateChangedが発火してもIsPlaybackLoadingが更新されない()
    {
        // Arrange
        var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.Dispose();
        _audioServiceMock.Raise(a => a.PlaybackLoadingStateChanged += null, true);

        // Assert
        Assert.False(sut.IsPlaybackLoading);
    }
}

