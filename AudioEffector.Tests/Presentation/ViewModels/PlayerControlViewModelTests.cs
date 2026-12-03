using System;
using System.Collections.ObjectModel;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="PlayerControlViewModel"/> の再生制御コマンド、音量・ミュート制御、再生モードおよびイベント購読を検証するテストクラス。
/// </summary>
public sealed class PlayerControlViewModelTests
{
    private readonly Mock<IAudioService> _audioServiceMock = new();
    private readonly Mock<IAudioEngine> _audioEngineMock = new();
    private readonly AppSettings _persistedSettings = new();
    private readonly Mock<ISettingsService> _settingsServiceMock = new();
    private readonly InMemoryEventBus _eventBus = new();

    public PlayerControlViewModelTests()
    {
        _settingsServiceMock.Setup(s => s.UpdateSettings(It.IsAny<Action<AppSettings>>()))
            .Callback<Action<AppSettings>>(update => update(_persistedSettings));
        _settingsServiceMock.Setup(s => s.LoadSettings()).Returns(new AppSettings { Volume = 0.5f });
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
        Assert.True(Math.Abs(_persistedSettings.Volume - 0.75f) < 0.01f);
        _settingsServiceMock.Verify(s => s.UpdateSettings(It.IsAny<Action<AppSettings>>()), Times.Once);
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

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1", IsPlaying = true };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2", IsPlaying = true };
        var track3 = new Track { FilePath = @"C:\Music\song3.mp3", Title = "Song 3", IsPlaying = true };

        sut.PlaybackListTracks = new ObservableCollection<Track> { track1, track2, track3 };

        // Act - track2を再生中トラックに指定
        sut.CurrentTrack = track2;

        // Assert
        Assert.False(track1.IsPlaying);
        Assert.True(track2.IsPlaying);
        Assert.False(track3.IsPlaying);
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

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1", IsPlaying = false };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2", IsPlaying = false };
        var track1DifferentInstance = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1 Different Instance" };

        sut.PlaybackListTracks = new ObservableCollection<Track> { track1, track2 };

        // Act
        sut.CurrentTrack = track1DifferentInstance;

        // Assert
        Assert.True(track1.IsPlaying);
        Assert.False(track2.IsPlaying);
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

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1", IsPlaying = true };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2", IsPlaying = true };

        sut.PlaybackListTracks = new ObservableCollection<Track> { track1, track2 };

        // Act
        sut.CurrentTrack = null;

        // Assert
        Assert.False(track1.IsPlaying);
        Assert.False(track2.IsPlaying);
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

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1", IsPlaying = true };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2", IsPlaying = false };
        var track3 = new Track { FilePath = @"C:\Music\song3.mp3", Title = "Song 3", IsPlaying = true };

        sut.CurrentTrack = track2;

        // Act
        sut.SetPlaybackList(new[] { track1, track2, track3 }, "Test Album", "Test Artist");

        // Assert
        Assert.False(sut.PlaybackListTracks[0].IsPlaying);
        Assert.True(sut.PlaybackListTracks[1].IsPlaying);
        Assert.False(sut.PlaybackListTracks[2].IsPlaying);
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
    /// ClearQueue呼び出し時、確認ダイアログ承諾後にキューの全曲が削除されAudioServiceに空リストが渡されることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueue_キューに曲が存在する場合_全曲削除されAudioServiceに空リストが設定される()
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
        _audioServiceMock.Verify(a => a.SetPlaylist(It.Is<List<Track>>(l => l.Count == 0), It.IsAny<Track?>()), Times.Once);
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
        _audioServiceMock.Verify(a => a.Previous(), Times.Once);
    }

    /// <summary>
    /// ClearQueue実行時、AudioServiceのStopが呼ばれ、CurrentTrackおよび再生中表示がクリアされることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueue_実行時_再生が停止され再生中情報がクリアされる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track = new Track
        {
            FilePath = @"C:\Music\song1.mp3",
            Title = "Song 1",
            Duration = TimeSpan.FromMinutes(4)
        };
        sut.SetPlaybackList(new[] { track }, "Test Album", "Test Artist");
        sut.CurrentTrack = track;
        sut.Progress = 50.0;

        // Act
        sut.ClearQueue();

        // Assert
        Assert.Empty(sut.PlayQueue);
        Assert.Empty(sut.PlaybackListTracks);
        Assert.Equal("No Album Selected", sut.PlaybackListName);
        Assert.Equal(string.Empty, sut.PlaybackListSubtitle);
        Assert.Null(sut.CurrentTrack);
        Assert.Equal("00:00", sut.TotalTimeDisplay);
        Assert.Equal("00:00", sut.CurrentTimeDisplay);
        Assert.Equal(0.0, sut.Progress);
        Assert.Null(sut.NowPlayingImage);
        _audioServiceMock.Verify(a => a.Stop(false), Times.Once);
        _audioServiceMock.Verify(a => a.SetPlaylist(It.Is<List<Track>>(l => l.Count == 0), null), Times.Once);
    }

    /// <summary>
    /// RemoveFromQueueで最後の1曲を削除した際、ClearQueueが実行され再生停止・情報クリアが行われることを検証します。
    /// </summary>
    [Fact]
    public void RemoveFromQueue_最後の1曲を削除時_ClearQueueが実行され再生中情報がクリアされる()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        var track = new Track
        {
            FilePath = @"C:\Music\song1.mp3",
            Title = "Song 1",
            Duration = TimeSpan.FromMinutes(3)
        };
        sut.SetPlaybackList(new[] { track }, "Test Album", "Test Artist");
        _audioServiceMock.Raise(a => a.PlaylistChanged += null, new List<Track> { track });
        sut.CurrentTrack = track;

        // Act
        sut.RemoveFromQueue(track);

        // Assert
        Assert.Empty(sut.PlayQueue);
        Assert.Empty(sut.PlaybackListTracks);
        Assert.Equal("No Album Selected", sut.PlaybackListName);
        Assert.Null(sut.CurrentTrack);
        Assert.Equal("00:00", sut.TotalTimeDisplay);
        Assert.Equal("00:00", sut.CurrentTimeDisplay);
        _audioServiceMock.Verify(a => a.Stop(false), Times.Once);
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
        _audioServiceMock.Verify(a => a.PlayTrack(track2), Times.Once);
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

        // Assert - タブが 0（再生リスト）に自動切り替えされ、先頭追加で PlayTrack が呼ばれること
        Assert.Equal(0, sut.SelectedQueueTabIndex);
        _audioServiceMock.Verify(a => a.PlayTrack(track, true), Times.Once);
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

        var track1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1", IsPlaying = false };
        var track2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2", IsPlaying = false };
        sut.PlayQueue = new System.Collections.ObjectModel.ObservableCollection<Track> { track1, track2 };

        // Act
        sut.SyncTrackPlayingStates(track2);

        // Assert
        Assert.False(track1.IsPlaying);
        Assert.True(track2.IsPlaying);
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
    /// ClearCurrentTabCommand実行時、タブ0なら確認後にキューがクリアされ、タブ1なら確認なしで履歴がクリアされることを検証します。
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
        Assert.Empty(sut.PlayQueue);
        Assert.Single(sut.PlayHistory);

        // Act 2 - タブ1（履歴タブ）の状態で実行
        sut.PlayQueue.Add(new Track { FilePath = @"C:\Music\queue2.mp3", Title = "Queue Track 2" });
        sut.SelectedQueueTabIndex = 1;
        sut.ClearCurrentTabCommand.Execute(null);

        // Assert 2 - 確認ダイアログは増えず、履歴がクリアされキューは残る
        Assert.Single(dialogService.Calls);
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

        var current = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1" };
        sut.CurrentTrack = current;

        var newQueueTrack1 = new Track { FilePath = @"C:\Music\song1.mp3", Title = "Song 1", IsPlaying = false };
        var newQueueTrack2 = new Track { FilePath = @"C:\Music\song2.mp3", Title = "Song 2", IsPlaying = false };

        // Act - PlayQueue に新しいコレクションを設定
        sut.PlayQueue = new System.Collections.ObjectModel.ObservableCollection<Track> { newQueueTrack1, newQueueTrack2 };

        // Assert - setter 内で自動的に SyncTrackPlayingStates が実行され、newQueueTrack1.IsPlaying が true になること
        Assert.True(newQueueTrack1.IsPlaying);
        Assert.False(newQueueTrack2.IsPlaying);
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
        var album = new Album { Title = "Album X", Artist = "Artist X" };
        foreach (var t in albumTracks)
        {
            album.Tracks.Add(t);
        }
        sut.Albums.Add(album);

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
        Assert.True(albumTracks[6].IsPlaying);
        Assert.Equal(1, playerControl.PlaybackListTracks.Count(t => t.IsPlaying));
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
        _audioServiceMock.Verify(a => a.TogglePlayPause(), Times.Once);
        _audioServiceMock.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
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
    /// スペクトラム非表示時は PollSpectrumOnce が AudioService から FFT 振幅を取得せず計算をスキップすることを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_スペクトラム非表示時_FFT取得とバー更新をスキップする()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = true,
            IsSpectrumVisible = false
        };

        // Act
        bool updated = sut.PollSpectrumOnce();

        // Assert
        Assert.False(updated);
        Assert.Equal(0, stubAudio.PullCallCount);
        Assert.All(sut.SpectrumValues, bar => Assert.Equal(0.0, bar.Value));
    }

    /// <summary>
    /// 再生停止中は PollSpectrumOnce が AudioService から FFT 振幅を取得せず計算をスキップすることを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_停止中_FFT取得とバー更新をスキップする()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = false,
            IsSpectrumVisible = true
        };

        // Act
        bool updated = sut.PollSpectrumOnce();

        // Assert
        Assert.False(updated);
        Assert.Equal(0, stubAudio.PullCallCount);
    }

    /// <summary>
    /// スペクトラム表示中かつ再生中は PollSpectrumOnce が AudioService からプル取得した FFT 振幅でバーを更新することを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_スペクトラム表示かつ再生中_プル取得したFFTからバーが更新される()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = true,
            IsSpectrumVisible = true
        };

        // Act
        bool updated = sut.PollSpectrumOnce();

        // Assert
        Assert.True(updated);
        Assert.Equal(1, stubAudio.PullCallCount);
        Assert.Contains(sut.SpectrumValues, bar => bar.Value > 0.0);
        Assert.Equal("FFT 1024pt · Hamming · 44.1kHz", sut.FftSpecText);
        Assert.StartsWith("PEAK ", sut.PeakFrequencyText);
        Assert.NotEqual("PEAK --", sut.PeakFrequencyText);
        Assert.True(sut.SpectrumFrameRevision > 0);
        Assert.Equal(0, stubAudio.MidSidePullCallCount);
    }

    /// <summary>
    /// SetSpectrumDisplayModeCommand で Bars / MidSide / Spectrogram へ切り替えられ、MidSide モード時のみ Mid/Side FFT が取得されることを検証します。
    /// </summary>
    [Fact]
    public void SetSpectrumDisplayModeCommand_モード切替時_状態フラグとMidSide取得が正しく連動すること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = true,
            IsSpectrumVisible = true
        };

        // Act & Assert: 初期状態は Bars
        Assert.Equal(SpectrumDisplayMode.Bars, sut.SpectrumDisplayMode);
        Assert.True(sut.IsBarsMode);
        Assert.False(sut.IsMidSideMode);
        Assert.False(sut.IsSpectrogramMode);

        // MidSide へ切替
        sut.SetSpectrumDisplayModeCommand.Execute("MidSide");
        Assert.Equal(SpectrumDisplayMode.MidSide, sut.SpectrumDisplayMode);
        Assert.True(sut.IsMidSideMode);
        Assert.True(sut.PollSpectrumOnce());
        Assert.Equal(1, stubAudio.MidSidePullCallCount);
        Assert.Contains(sut.SpectrumMidBars, v => v > 0.0);

        // Spectrogram へ切替
        sut.SetSpectrumDisplayModeCommand.Execute("Spectrogram");
        Assert.Equal(SpectrumDisplayMode.Spectrogram, sut.SpectrumDisplayMode);
        Assert.True(sut.IsSpectrogramMode);
        Assert.True(sut.PollSpectrumOnce());
        Assert.Equal(1, stubAudio.MidSidePullCallCount);
    }

    /// <summary>
    /// 表示オプション（ShowPeakHold / ShowDbGrid / ShowPeakFrequency / ShowFftSpec）およびトグルコマンドが正しく切り替わることを検証します。
    /// </summary>
    [Fact]
    public void スペクトラム表示オプション_トグルコマンドとプロパティ設定でONOFFが切り替わること()
    {
        // Arrange
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object);

        // Act
        sut.TogglePeakHoldCommand.Execute(null);
        sut.ToggleDbGridCommand.Execute(null);
        sut.ShowPeakFrequency = false;
        sut.ShowFftSpec = false;

        // Assert
        Assert.False(sut.ShowPeakHold);
        Assert.False(sut.ShowDbGrid);
        Assert.False(sut.ShowPeakFrequency);
        Assert.False(sut.ShowFftSpec);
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
    /// 再生停止またはトラック切替に伴う ResetSpectrum 実行時、現在バー・ピーク・Mid/Side 配列および PeakFrequencyText が初期化され SpectrumResetRevision が更新されることを検証します。
    /// </summary>
    [Fact]
    public async Task ResetSpectrum_再生停止イベント受信時_バー配列とピークテキストがリセットされResetRevisionが更新されること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = true,
            IsSpectrumVisible = true,
            SpectrumDisplayMode = SpectrumDisplayMode.MidSide
        };

        Assert.True(sut.PollSpectrumOnce());
        int resetRevisionBefore = sut.SpectrumResetRevision;
        Assert.NotEqual("PEAK --", sut.PeakFrequencyText);
        Assert.Contains(sut.SpectrumCurrentBars, v => v > 0.0);

        // Act: トラック切替通知で ResetSpectrum を発火
        await sut.HandleAsync(new AudioEffector.Domain.Events.TrackChangedEvent(new Track { FilePath = @"C:\Music\next.flac" }, TimeSpan.Zero));

        // Assert
        Assert.Equal("PEAK --", sut.PeakFrequencyText);
        Assert.All(sut.SpectrumCurrentBars, v => Assert.Equal(0.0, v));
        Assert.All(sut.SpectrumMidBars, v => Assert.Equal(0.0, v));
        Assert.True(sut.SpectrumResetRevision > resetRevisionBefore);
        Assert.Equal("+0.00", sut.PhaseCorrelationText);
        Assert.Equal("-∞", sut.PeakDbText);
        Assert.Equal("-- dB", sut.CrestFactorText);
        Assert.Equal("--", sut.CrestFactorStatus);
        Assert.Equal("--.- LUFS", sut.MomentaryLufsText);
    }

    /// <summary>
    /// ClassifyCrestFactorStatus が WIDE / NORM / LOUD / -- を仕様境界通りに判定することを検証します。
    /// </summary>
    [Theory]
    [InlineData(12.2, true, "WIDE")]
    [InlineData(11.0, true, "WIDE")]
    [InlineData(10.9, true, "NORM")]
    [InlineData(8.0, true, "NORM")]
    [InlineData(7.9, true, "LOUD")]
    [InlineData(3.0, true, "LOUD")]
    [InlineData(12.0, false, "--")]
    [InlineData(0.0, true, "--")]
    public void ClassifyCrestFactorStatus_境界値入力時_期待する状態バッジを返すこと(double crestDb, bool isActive, string expected)
    {
        // Act
        string actual = PlayerControlViewModel.ClassifyCrestFactorStatus(crestDb, isActive);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// FormatPhaseCorrelation が符号付き小数 2 桁の等幅表示文字列へ整形されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0.78, "+0.78")]
    [InlineData(-0.42, "-0.42")]
    [InlineData(0.0, "+0.00")]
    [InlineData(1.5, "+1.00")]
    [InlineData(-1.5, "-1.00")]
    [InlineData(double.NaN, "+0.00")]
    public void FormatPhaseCorrelation_各種相関値入力時_期待する符号付き文字列を返すこと(double correlation, string expected)
    {
        // Act
        string actual = PlayerControlViewModel.FormatPhaseCorrelation(correlation);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// PollSpectrumOnce で左ペイン計測値および LUFS/CLIP が更新され、ResetAudioClipCountCommand で CLIP カウンタが 0 にリセットされることを検証します。
    /// </summary>
    [Fact]
    public void LeftPaneMetersAndClipReset_再生ポーリングとリセットコマンド実行時_計測値更新とCLIPリセットが動作すること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService { SimulatedClipCount = 4 };
        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = true,
            IsSpectrumVisible = true
        };

        // Act: 1 フレーム目（_telemetryTextThrottleCounter == 0 でテキスト即時更新）
        Assert.True(sut.PollSpectrumOnce());

        // Assert: 左ペイン計測値およびヘッダー LUFS / CLIP が反映されること
        Assert.True(sut.PeakLeftScale > 0.0);
        Assert.True(sut.PeakRightScale > 0.0);
        Assert.True(sut.RmsLeftScale > 0.0);
        Assert.True(sut.PhasePositiveScale > 0.0);
        Assert.NotEqual("-∞", sut.PeakDbText);
        Assert.NotEqual("--.- LUFS", sut.MomentaryLufsText);
        Assert.Equal(4L, sut.AudioClipCount);
        Assert.True(sut.HasAudioClip);
        Assert.Equal("CLIP 4", sut.ClipCountText);

        // Act: CLIP リセットコマンド実行
        sut.ResetAudioClipCountCommand.Execute(null);

        // Assert
        Assert.Equal(1, stubAudio.ResetClipCallCount);
        Assert.Equal(0L, sut.AudioClipCount);
        Assert.False(sut.HasAudioClip);
        Assert.Equal("CLIP 0", sut.ClipCountText);
    }

    /// <summary>
    /// 再生中から停止・一時停止（IsPlaying = false）へ遷移した際、TrackChanged を伴わなくても左ペインのメーター・数値・LUFS・ゴニオメーターが即座にリセットされることを検証します。
    /// </summary>
    [Fact]
    public void IsPlaying_Falseへ遷移時_左ペインメーターとLUFSとResetRevisionがリセットされること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = true,
            IsSpectrumVisible = true
        };

        Assert.True(sut.PollSpectrumOnce());
        int resetRevisionBefore = sut.SpectrumResetRevision;
        Assert.True(sut.PeakLeftScale > 0.0);
        Assert.True(sut.PeakHoldLeftOffsetY < 0.0);

        // Act: 一時停止・停止（PlaybackStateChanged(false) と同等）
        sut.IsPlaying = false;

        // Assert
        Assert.Equal(0.0, sut.PeakLeftScale);
        Assert.Equal(0.0, sut.PeakRightScale);
        Assert.Equal(0.0, sut.PeakHoldLeftOffsetY);
        Assert.Equal(0.0, sut.PeakHoldRightOffsetY);
        Assert.Equal("+0.00", sut.PhaseCorrelationText);
        Assert.Equal("-∞", sut.PeakDbText);
        Assert.Equal("--.- LUFS", sut.MomentaryLufsText);
        Assert.Equal("--", sut.SignalSourceLabel);
        Assert.Equal("0.0 dB", sut.LimiterGrText);
        Assert.Equal("-- Hz", sut.SpectralCentroidText);
        Assert.Equal("0%", sut.LowBandPercentText);
        Assert.True(sut.SpectrumResetRevision > resetRevisionBefore);
    }

    /// <summary>
    /// FormatSignalPathDisplay が BIT-EXACT / RESAMPLED / DSP / DoP / Empty の各状態を正しく整形することを検証します。
    /// </summary>
    [Fact]
    public void FormatSignalPathDisplay_各パイプライン状態入力時_期待するラベルとバッジを返すこと()
    {
        // Arrange
        var bitExactInfo = new AudioEffector.Domain.ValueObjects.AudioSignalPathInfo(
            sourceFormatLabel: "FLAC 96k/24b",
            sourceSampleRate: 96000,
            sourceBitDepth: 24,
            sourceChannels: 2,
            bitrateKbps: 2800,
            isResampled: false,
            dspSampleRate: 96000,
            isEqualizerActive: false,
            equalizerPreampDb: 0.0f,
            isLimiterEnabled: false,
            isPeakNormalizationActive: false,
            outputModeLabel: "WASAPI Exclusive",
            outputDeviceName: "USB DAC",
            outputSampleRate: 96000,
            outputLatencyMs: 50,
            isBitExact: true,
            limiterGainReductionDb: 0.0f,
            clipCount: 0L);

        var resampledInfo = bitExactInfo with
        {
            IsResampled = true,
            IsBitExact = false,
            IsEqualizerActive = true,
            EqualizerPreampDb = 1.5f,
            OutputModeLabel = "WASAPI Shared"
        };

        var limiterOnlyInfo = bitExactInfo with
        {
            IsBitExact = false,
            IsEqualizerActive = false,
            EqualizerPreampDb = 0.0f,
            IsLimiterEnabled = true,
            IsPeakNormalizationActive = false
        };

        var normOnlyInfo = bitExactInfo with
        {
            IsBitExact = false,
            IsEqualizerActive = false,
            EqualizerPreampDb = 0.0f,
            IsLimiterEnabled = false,
            IsPeakNormalizationActive = true
        };

        var limiterAndNormInfo = bitExactInfo with
        {
            IsBitExact = false,
            IsEqualizerActive = false,
            EqualizerPreampDb = 0.0f,
            IsLimiterEnabled = true,
            IsPeakNormalizationActive = true
        };

        var dopInfo = bitExactInfo with
        {
            OutputModeLabel = "WASAPI DoP"
        };

        // Act
        var resBitExact = PlayerControlViewModel.FormatSignalPathDisplay(bitExactInfo);
        var resResampled = PlayerControlViewModel.FormatSignalPathDisplay(resampledInfo);
        var resLimiterOnly = PlayerControlViewModel.FormatSignalPathDisplay(limiterOnlyInfo);
        var resNormOnly = PlayerControlViewModel.FormatSignalPathDisplay(normOnlyInfo);
        var resLimiterAndNorm = PlayerControlViewModel.FormatSignalPathDisplay(limiterAndNormInfo);
        var resDop = PlayerControlViewModel.FormatSignalPathDisplay(dopInfo);
        var resEmpty = PlayerControlViewModel.FormatSignalPathDisplay(AudioEffector.Domain.ValueObjects.AudioSignalPathInfo.Empty);

        // Assert
        Assert.Equal("FLAC 96k/24b", resBitExact.SourceLabel);
        Assert.Equal("EQ Bypass", resBitExact.DspLabel);
        Assert.Equal("WASAPI Ex", resBitExact.OutputLabel);
        Assert.Equal("BIT-EXACT", resBitExact.BadgeText);
        Assert.True(resBitExact.IsBitExact);
        Assert.False(resBitExact.IsResampled);
        Assert.Contains("USB DAC", resBitExact.ToolTip);

        Assert.Equal("EQ +1.5dB", resResampled.DspLabel);
        Assert.Equal("WASAPI Shared", resResampled.OutputLabel);
        Assert.Equal("RESAMPLED", resResampled.BadgeText);
        Assert.False(resResampled.IsBitExact);
        Assert.True(resResampled.IsResampled);

        Assert.Equal("Limiter", resLimiterOnly.DspLabel);
        Assert.Equal("DSP", resLimiterOnly.BadgeText);

        Assert.Equal("Norm", resNormOnly.DspLabel);
        Assert.Equal("DSP", resNormOnly.BadgeText);

        Assert.Equal("Lim+Norm", resLimiterAndNorm.DspLabel);
        Assert.Equal("DSP", resLimiterAndNorm.BadgeText);

        Assert.Equal("DoP Bypass", resDop.DspLabel);
        Assert.Equal("DoP", resDop.OutputLabel);

        Assert.Equal("--", resEmpty.SourceLabel);
        Assert.Equal(string.Empty, resEmpty.BadgeText);
    }

    /// <summary>
    /// リミッター GR の消費型 API が 10fps テキスト間引きフレーム中にピーク値を返した場合でも
    /// 次のテキスト更新フレームへ最大減衰量が取りこぼされず反映され、その後リセットされることを検証します。
    /// </summary>
    [Fact]
    public void PollSpectrumOnce_間引きフレーム中にGRピークが発生した場合_次回のテキスト更新へ取りこぼさず反映されること()
    {
        // Arrange
        using var stubAudio = new StubPullSpectrumAudioService();
        // フレーム0(テキスト更新): 0.0 -> フレーム1(間引き): -4.5 -> フレーム2(間引き): -1.2 -> フレーム3(テキスト更新): 0.0
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(-4.5f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(-1.2f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);
        stubAudio.SimulatedLimiterGrQueue.Enqueue(0.0f);

        using var sut = new PlayerControlViewModel(
            stubAudio,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object)
        {
            IsPlaying = true,
            IsSpectrumVisible = true
        };

        // Act & Assert
        Assert.True(sut.PollSpectrumOnce()); // Frame 0 (text update)
        Assert.Equal("0.0 dB", sut.LimiterGrText);

        Assert.True(sut.PollSpectrumOnce()); // Frame 1 (throttled: -4.5 dB accumulated)
        Assert.True(sut.PollSpectrumOnce()); // Frame 2 (throttled: -1.2 dB, min stays -4.5 dB)
        Assert.True(sut.PollSpectrumOnce()); // Frame 3 (text update: reports -4.5 dB and clears accumulator)
        Assert.Equal("-4.5 dB", sut.LimiterGrText);

        Assert.True(sut.PollSpectrumOnce()); // Frame 4
        Assert.True(sut.PollSpectrumOnce()); // Frame 5
        Assert.True(sut.PollSpectrumOnce()); // Frame 6 (text update: returns to 0.0 dB)
        Assert.Equal("0.0 dB", sut.LimiterGrText);
    }

    /// <summary>
    /// FormatSpectralCentroid が kHz / Hz / 無効値を仕様通り整形することを検証します。
    /// </summary>
    [Theory]
    [InlineData(1840.0, "1.84 kHz")]
    [InlineData(640.0, "640 Hz")]
    [InlineData(0.0, "-- Hz")]
    [InlineData(double.NaN, "-- Hz")]
    public void FormatSpectralCentroid_周波数入力時_期待する表示文字列を返すこと(double centroidHz, string expected)
    {
        // Act
        string actual = PlayerControlViewModel.FormatSpectralCentroid(centroidHz);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// スペクトラム表示カスタマイズ設定が LoadSettings から復元され、変更時に UpdateSettings へ永続化されることを検証します。
    /// </summary>
    [Fact]
    public void スペクトラム表示設定_起動時復元と変更時の永続化が正しく動作すること()
    {
        // Arrange
        var storedSettings = new AppSettings
        {
            SpectrumDisplayMode = "MidSide",
            ShowSpectrumPeakHold = false,
            ShowSpectrumDbGrid = false,
            ShowSpectrumHeaderTelemetry = false,
            ShowSpectrumLeftMeters = false,
            ShowSpectrumRightTelemetry = false
        };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettings()).Returns(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<AppSettings>>()))
            .Callback<Action<AppSettings>>(action => action(storedSettings));

        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            settingsMock.Object);

        // Assert: 起動時に保存済み設定が復元されること
        Assert.Equal(SpectrumDisplayMode.MidSide, sut.SpectrumDisplayMode);
        Assert.False(sut.ShowPeakHold);
        Assert.False(sut.ShowDbGrid);
        Assert.False(sut.ShowSpectrumHeaderTelemetry);
        Assert.False(sut.ShowSpectrumLeftMeters);
        Assert.False(sut.ShowSpectrumRightTelemetry);

        // Act: 表示設定を変更
        sut.SpectrumDisplayMode = SpectrumDisplayMode.Spectrogram;
        sut.ShowPeakHold = true;
        sut.ShowSpectrumRightTelemetry = true;

        // Assert: UpdateSettings 経由で永続化されること
        Assert.Equal("Spectrogram", storedSettings.SpectrumDisplayMode);
        Assert.True(storedSettings.ShowSpectrumPeakHold);
        Assert.True(storedSettings.ShowSpectrumRightTelemetry);
    }

    /// <summary>
    /// SpectrumBackgroundOpacity が起動時に復元され、変更時に 0.0〜1.0 へクランプ・オーバーレイ不透明度即時連動・
    /// 連続変更の非同期デバウンス集約保存（UpdateSettingsAsync）および Dispose 時フラッシュ（UpdateSettings）が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task SpectrumBackgroundOpacity_起動時復元とクランプおよびオーバーレイ不透明度算出とデバウンス永続化が正しく動作すること()
    {
        // Arrange
        var storedSettings = new AppSettings
        {
            SpectrumBackgroundOpacity = 0.6
        };
        int asyncSaveCount = 0;
        var asyncSaveCompleted = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettings()).Returns(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<AppSettings>>()))
            .Callback<Action<AppSettings>>(action => action(storedSettings));
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Action<AppSettings>>(), It.IsAny<CancellationToken>()))
            .Returns<Action<AppSettings>, CancellationToken>((action, _) =>
            {
                Interlocked.Increment(ref asyncSaveCount);
                action(storedSettings);
                asyncSaveCompleted.TrySetResult(storedSettings.SpectrumBackgroundOpacity);
                return Task.CompletedTask;
            });

        var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            settingsMock.Object);

        try
        {
            var notifiedProperties = new List<string?>();
            sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

            // Assert 1: 起動時復元とオーバーレイ不透明度
            Assert.Equal(0.6, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(0.4, sut.SpectrumBackgroundOverlayOpacity, precision: 6);

            // Act & Assert 2: 連続ドラッグ相当の更新で UI プロパティは即時反映・クランプされ、同期保存は発火せず非同期保存へ 1 回に集約されること
            sut.SpectrumBackgroundOpacity = -0.25;
            Assert.Equal(0.0, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(1.0, sut.SpectrumBackgroundOverlayOpacity, precision: 6);

            sut.SpectrumBackgroundOpacity = 0.45;
            sut.SpectrumBackgroundOpacity = 0.85;
            sut.SpectrumBackgroundOpacity = 1.5;
            Assert.Equal(1.0, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(0.0, sut.SpectrumBackgroundOverlayOpacity, precision: 6);
            Assert.Contains(nameof(PlayerControlViewModel.SpectrumBackgroundOpacity), notifiedProperties);
            Assert.Contains(nameof(PlayerControlViewModel.SpectrumBackgroundOverlayOpacity), notifiedProperties);
            settingsMock.Verify(s => s.UpdateSettings(It.IsAny<Action<AppSettings>>()), Times.Never);

            double persistedValue = await asyncSaveCompleted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1.0, persistedValue, precision: 6);
            Assert.Equal(1, Volatile.Read(ref asyncSaveCount));

            // Act & Assert 3: NaN 指定時は既定値へフォールバックし、デバウンス完了前に Dispose した場合は同期フラッシュで保存されること
            sut.SpectrumBackgroundOpacity = double.NaN;
            Assert.Equal(AppSettings.DefaultSpectrumBackgroundOpacity, sut.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(1.0 - AppSettings.DefaultSpectrumBackgroundOpacity, sut.SpectrumBackgroundOverlayOpacity, precision: 6);

            sut.Dispose();
            Assert.Equal(AppSettings.DefaultSpectrumBackgroundOpacity, storedSettings.SpectrumBackgroundOpacity, precision: 6);
            settingsMock.Verify(s => s.UpdateSettings(It.IsAny<Action<AppSettings>>()), Times.Once);
        }
        finally
        {
            sut.Dispose();
        }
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

    private sealed class StubPullSpectrumAudioService : IAudioService
    {
        public int PullCallCount { get; private set; }
        public int MidSidePullCallCount { get; private set; }
        public int ResetClipCallCount { get; private set; }
        public long SimulatedClipCount { get; set; }

        public event Action<Track?>? TrackChanged { add { } remove { } }
        public event Action<bool>? PlaybackStateChanged { add { } remove { } }
        public event Action? PlaybackStopped { add { } remove { } }
        public event EventHandler? PlaylistEnded { add { } remove { } }
        public event Action<Track>? TrackPlaybackEnded { add { } remove { } }
        public event EventHandler<FftEventArgs>? FftCalculated { add { } remove { } }
        public event Action<List<Track>>? PlaylistChanged { add { } remove { } }
        public event Action<float>? VolumeChanged { add { } remove { } }
        public event Action<bool>? ShuffleChanged { add { } remove { } }
        public event Action<bool>? RepeatChanged { add { } remove { } }
        public event Action<string>? QueueSourceNameChanged { add { } remove { } }

        public IReadOnlyList<Track> UserQueue => Array.Empty<Track>();
        public IReadOnlyList<Track> AlbumQueue => Array.Empty<Track>();
        public Track? CurrentTrack => null;
        public bool IsPlaying => true;
        public bool IsPaused => false;
        public bool IsShuffleEnabled { get; set; }
        public bool IsRepeatEnabled { get; set; }
        public TimeSpan CurrentTime => TimeSpan.Zero;
        public TimeSpan TotalTime => TimeSpan.Zero;
        public float Volume { get; set; } = 0.5f;
        public float[] Frequencies => Array.Empty<float>();

        public bool TryGetLatestFftMagnitudes(double[] destination, out int sampleRate)
        {
            PullCallCount++;
            sampleRate = 44100;
            Array.Clear(destination);
            if (destination.Length > 23)
            {
                destination[23] = 5.0; // 約 1kHz ピーク
            }

            return true;
        }

        public bool TryGetLatestMidSideFftMagnitudes(Span<double> midDest, Span<double> sideDest, out int sampleRate)
        {
            MidSidePullCallCount++;
            sampleRate = 44100;
            midDest.Clear();
            sideDest.Clear();
            if (midDest.Length > 23)
            {
                midDest[23] = 4.0;
                sideDest[23] = 1.5;
            }

            return true;
        }

        public bool TryGetLatestStereoSamples(Span<float> leftDest, Span<float> rightDest, out int sampleRate)
        {
            sampleRate = 44100;
            int len = Math.Min(leftDest.Length, rightDest.Length);
            for (int i = 0; i < len; i++)
            {
                float s = 0.8f * MathF.Sin(2.0f * MathF.PI * 1000.0f * i / sampleRate);
                leftDest[i] = s;
                rightDest[i] = s;
            }

            return true;
        }

        public Queue<float> SimulatedLimiterGrQueue { get; } = new();

        public AudioEffector.Domain.ValueObjects.AudioSignalPathInfo GetCurrentSignalPathInfo()
        {
            float grDb = SimulatedLimiterGrQueue.Count > 0 ? SimulatedLimiterGrQueue.Dequeue() : 0.0f;
            return AudioEffector.Domain.ValueObjects.AudioSignalPathInfo.Empty with
            {
                ClipCount = SimulatedClipCount,
                LimiterGainReductionDb = grDb
            };
        }

        public void ResetAudioClipCount()
        {
            ResetClipCallCount++;
            SimulatedClipCount = 0;
        }

        public void ClearUserQueue() { }
        public void MoveUserQueueItem(int fromIndex, int toIndex) { }
        public void MoveAlbumQueueItem(int fromIndex, int toIndex) { }
        public void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex) { }
        public void SetPlaylist(List<Track> tracks, Track? startTrack = null) { }
        public void EnqueueTracks(IReadOnlyList<Track> tracks, bool playNext) { }
        public void RemoveTrack(Track track) { }
        public void PlayTrack(Track track) { }
        public void PlayTrack(Track track, bool insertAtBeginning) { }
        public Task<bool> PlayTrackAsync(Track track, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<Track?> PlayPlaylistAsync(IReadOnlyList<Track> tracks, Track? startTrack = null, bool? shuffle = null, bool? repeat = null, string? sourceName = null, int? startTrackIndex = null, CancellationToken cancellationToken = default) => Task.FromResult<Track?>(null);
        public void TogglePlayPause() { }
        public bool Pause() => false;
        public Task<bool> ResumeAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public void Next() { }
        public Task<NextTrackResult> NextAsync(CancellationToken cancellationToken = default) => Task.FromResult(NextTrackResult.StoppedAtEnd);
        public void Previous() { }
        public Task<bool> PreviousAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public void Stop(bool internalStop = false) { }
        public void SeekTo(double percentage) { }
        public void PauseForSeek() { }
        public void ResumeAfterSeek() { }
        public void SetGain(int bandIndex, float gain) { }
        public void UpdateAudioProperties(int sampleRate, int bufferSizeMs) { }
        public void Dispose() { }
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
    /// PlayQueue が空でも CurrentTrack が存在する場合、ClearQueueCommand 実行時に確認ダイアログが表示され、承諾時のみクリアされることを検証します。
    /// </summary>
    [Fact]
    public void ClearQueueCommand_キュー空でも再生中トラックが存在する場合_確認ダイアログを表示し承諾時のみクリアする()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var sut = new PlayerControlViewModel(
            _audioServiceMock.Object,
            _audioEngineMock.Object,
            _eventBus,
            _settingsServiceMock.Object,
            dialogService: dialogService);

        sut.CurrentTrack = new Track { FilePath = @"C:\Music\playing.mp3", Title = "Playing" };

        // Act
        sut.ClearQueueCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.True(call.IsDestructive);
        Assert.Null(sut.CurrentTrack);
        _audioServiceMock.Verify(a => a.Stop(false), Times.Once);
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
}

