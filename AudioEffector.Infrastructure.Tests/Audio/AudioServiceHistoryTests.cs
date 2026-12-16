using System;
using System.Collections.Generic;
using System.Reflection;
using AudioEffector.Domain.Entities;
using AudioEffector.Infrastructure.Audio;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// <see cref="AudioService"/> の再生終了検知、履歴イベント発火、および再生キューからの削除挙動を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public sealed class AudioServiceHistoryTests
{
    private sealed class FakeTimeProvider : TimeProvider
    {
        private long _timestampTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestampTicks;

        public void Advance(TimeSpan delta)
        {
            _timestampTicks += delta.Ticks;
        }
    }

    private static Track CreateTrack(string id = "1", string title = "Test Song", TimeSpan? duration = null)
    {
        return new Track
        {
            FilePath = $@"C:\Music\{id}.mp3",
            Title = title,
            Artist = "Artist",
            Album = "Album",
            Duration = duration ?? TimeSpan.FromMinutes(3)
        };
    }

    private static void SetPrivateField<T>(AudioService sut, string fieldName, T value)
    {
        var field = typeof(AudioService).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        field.SetValue(sut, value);
    }

    private static void InvokePrivateMethod(AudioService sut, string methodName, params object?[] args)
    {
        var method = typeof(AudioService).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);
        method.Invoke(sut, args);
    }

    [Fact]
    public void OnTrackEnded_トラック完奏時_TrackPlaybackEndedイベントが発火されキューから削除される()
    {
        // Arrange
        using var sut = new AudioService();
        var track1 = CreateTrack("1", "Track 1");
        var track2 = CreateTrack("2", "Track 2");
        var track3 = CreateTrack("3", "Track 3");
        sut.SetPlaylist(new List<Track> { track1, track2, track3 });

        // リフレクションで _lastPlayingTrack を設定
        var lastPlayingTrackField = typeof(AudioService).GetField("_lastPlayingTrack", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(lastPlayingTrackField);
        lastPlayingTrackField.SetValue(sut, track1);

        Track? endedTrack = null;
        int eventCount = 0;
        sut.TrackPlaybackEnded += t =>
        {
            endedTrack = t;
            eventCount++;
        };

        List<Track>? updatedPlaylist = null;
        sut.PlaylistChanged += p => updatedPlaylist = p;

        // Act - private メソッド OnTrackEnded を呼び出し
        var onTrackEndedMethod = typeof(AudioService).GetMethod("OnTrackEnded", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(onTrackEndedMethod);
        onTrackEndedMethod.Invoke(sut, null);

        // Assert
        Assert.Equal(1, eventCount);
        Assert.NotNull(endedTrack);
        Assert.Equal(track1.FilePath, endedTrack.FilePath);

        // 再生キューから終了曲および新再生曲(track2)が除外され、後続のtrack3のみ残ること
        Assert.NotNull(updatedPlaylist);
        Assert.Single(updatedPlaylist);
        Assert.Equal(track3.FilePath, updatedPlaylist[0].FilePath);
    }

    [Fact]
    public void Next_次へスキップ時_1分以上再生済みなら再生キューから直前曲が削除され履歴イベントが発火される()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var track1 = CreateTrack("1", "Track 1", TimeSpan.FromMinutes(3));
        var track2 = CreateTrack("2", "Track 2", TimeSpan.FromMinutes(3));
        var track3 = CreateTrack("3", "Track 3", TimeSpan.FromMinutes(3));
        sut.SetPlaylist(new List<Track> { track1, track2, track3 });

        SetPrivateField(sut, "_lastPlayingTrack", track1);
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(60));

        Track? endedTrack = null;
        sut.TrackPlaybackEnded += t => endedTrack = t;

        List<Track>? updatedPlaylist = null;
        sut.PlaylistChanged += p => updatedPlaylist = p;

        // Act
        sut.Next();

        // Assert
        Assert.NotNull(endedTrack);
        Assert.Equal(track1.FilePath, endedTrack.FilePath);

        // 再生キューから track1 および新再生曲 track2 が除外され track3 のみが残る
        Assert.NotNull(updatedPlaylist);
        Assert.Single(updatedPlaylist);
        Assert.Equal(track3.FilePath, updatedPlaylist[0].FilePath);
    }

    [Fact]
    public void OnTrackEnded_同一トラックで複数回呼ばれても二重発火しない()
    {
        // Arrange
        using var sut = new AudioService();
        var track = CreateTrack("1", "Track 1");

        var lastPlayingTrackField = typeof(AudioService).GetField("_lastPlayingTrack", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(lastPlayingTrackField);
        lastPlayingTrackField.SetValue(sut, track);

        int eventCount = 0;
        sut.TrackPlaybackEnded += _ => eventCount++;

        var onTrackEndedMethod = typeof(AudioService).GetMethod("OnTrackEnded", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(onTrackEndedMethod);

        // Act
        onTrackEndedMethod.Invoke(sut, null);
        onTrackEndedMethod.Invoke(sut, null); // 2回目の呼び出し

        // Assert - 二重発火防止フラグにより1回のみ発火
        Assert.Equal(1, eventCount);
    }

    [Fact]
    public void CheckAndPreparePlaybackEnded_1分以上楽曲を1分未満で途中終了した場合_報告されない()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var track = CreateTrack("1", "Long Track", TimeSpan.FromMinutes(3));

        SetPrivateField(sut, "_lastPlayingTrack", track);
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(59));

        var checkMethod = typeof(AudioService).GetMethod("CheckAndPreparePlaybackEnded", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(checkMethod);

        // Act - forceEnded: false (1分未満での途中終了)
        var result = checkMethod.Invoke(sut, new object[] { false }) as Track;

        // Assert - 1分未満のため履歴・統計計上対象にならないこと
        Assert.Null(result);
    }

    [Fact]
    public void SetPlaylist_キュー変更時に報告済みフラグがリセットされる()
    {
        // Arrange
        using var sut = new AudioService();
        var track1 = CreateTrack("1", "Track 1");
        var track2 = CreateTrack("2", "Track 2");

        var lastPlayingTrackField = typeof(AudioService).GetField("_lastPlayingTrack", BindingFlags.NonPublic | BindingFlags.Instance);
        var reportedField = typeof(AudioService).GetField("_currentTrackReportedAsEnded", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(lastPlayingTrackField);
        Assert.NotNull(reportedField);

        reportedField.SetValue(sut, true);

        // Act
        sut.SetPlaylist(new List<Track> { track1, track2 });

        // Assert
        var isReported = (bool)(reportedField.GetValue(sut) ?? true);
        Assert.False(isReported);
    }

    [Fact]
    public void OnTrackEnded_キューに未再生曲が残っていてもキュー最終曲の再生終了時_次アルバムへ移行するためPlaylistEndedが発火する()
    {
        // Arrange
        using var sut = new AudioService();
        var track1 = CreateTrack("1", "Track 1");
        var track2 = CreateTrack("2", "Track 2");
        sut.SetPlaylist(new List<Track> { track1, track2 }); // 最終曲は track2

        // track2 を直前曲として設定
        var lastPlayingTrackField = typeof(AudioService).GetField("_lastPlayingTrack", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(lastPlayingTrackField);
        lastPlayingTrackField.SetValue(sut, track2);

        bool playlistEndedFired = false;
        sut.PlaylistEnded += (s, e) => playlistEndedFired = true;

        var onTrackEndedMethod = typeof(AudioService).GetMethod("OnTrackEnded", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(onTrackEndedMethod);

        // Act - 最終曲 track2 の終了
        onTrackEndedMethod.Invoke(sut, null);

        // Assert - キューに曲が残っていても最終曲が終了したので PlaylistEnded が発火すること
        Assert.True(playlistEndedFired);
    }

    [Fact]
    public void OnTrackEnded_PlaylistEndedハンドラで次のアルバム再生が開始された場合_停止イベントやTrackChanged_nullが発火せず新アルバムの再生状態が維持される()
    {
        // Arrange
        using var sut = new AudioService();
        var track1 = CreateTrack("1", "Track 1");
        var nextAlbumTrack = CreateTrack("2", "Next Album Track");
        sut.SetPlaylist(new List<Track> { track1 });

        // track1 を直前曲として設定
        var lastPlayingTrackField = typeof(AudioService).GetField("_lastPlayingTrack", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(lastPlayingTrackField);
        lastPlayingTrackField.SetValue(sut, track1);

        Track? lastTrackChanged = null;
        sut.TrackChanged += t => lastTrackChanged = t;

        bool stoppedFired = false;
        sut.PlaybackStopped += () => stoppedFired = true;

        // PlaylistEnded のハンドラ内で次のアルバム再生を開始する（MainViewModel.OnPlaylistEnded と同様の動作）
        sut.PlaylistEnded += (s, e) =>
        {
            sut.SetPlaylist(new List<Track> { nextAlbumTrack });
            sut.PlayTrack(nextAlbumTrack);
        };

        var onTrackEndedMethod = typeof(AudioService).GetMethod("OnTrackEnded", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(onTrackEndedMethod);

        // Act - 最終曲 track1 の終了
        onTrackEndedMethod.Invoke(sut, null);

        // Assert - PlaylistEnded 内で開始された nextAlbumTrack の再生が null で上書きされず維持され、PlaybackStopped も発火しないこと
        Assert.NotNull(lastTrackChanged);
        Assert.Equal(nextAlbumTrack.FilePath, lastTrackChanged.FilePath);
        Assert.False(stoppedFired);
    }

    /// <summary>
    /// 古い再生世代ID（_currentPlaybackId と不一致）で OnTrackEndedCore が遅延実行された場合、現在の再生状態やイベント発火に影響せず無視されることを検証します。
    /// </summary>
    [Fact]
    public void OnTrackEndedCore_古い再生世代IDが渡された場合_終了処理を実行せず無視すること()
    {
        // Arrange
        using var sut = new AudioService();
        var currentTrack = CreateTrack("1", "Current Track");
        var queuedTrack = CreateTrack("2", "Queued Track");
        sut.SetPlaylist(new List<Track> { currentTrack, queuedTrack });

        var currentPlaybackIdField = typeof(AudioService).GetField("_currentPlaybackId", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(currentPlaybackIdField);
        var activePlaybackId = Guid.NewGuid();
        var stalePlaybackId = Guid.NewGuid();
        currentPlaybackIdField.SetValue(sut, activePlaybackId);

        var lastPlayingTrackField = typeof(AudioService).GetField("_lastPlayingTrack", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(lastPlayingTrackField);
        lastPlayingTrackField.SetValue(sut, currentTrack);

        bool trackEndedFired = false;
        bool playlistEndedFired = false;
        sut.TrackPlaybackEnded += _ => trackEndedFired = true;
        sut.PlaylistEnded += (_, _) => playlistEndedFired = true;

        var onTrackEndedCoreMethod = typeof(AudioService).GetMethod("OnTrackEndedCore", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(onTrackEndedCoreMethod);

        // Act
        onTrackEndedCoreMethod.Invoke(sut, new object?[] { stalePlaybackId });

        // Assert
        Assert.False(trackEndedFired);
        Assert.False(playlistEndedFired);
    }

    [Theory]
    [InlineData(180, 59, false, false, false)] // 3分曲: 59秒途中終了は未計上
    [InlineData(180, 60, false, false, true)]  // 3分曲: 60秒途中終了は計上
    [InlineData(180, 5, true, false, true)]    // 3分曲: シークなし自然完奏は計上
    [InlineData(180, 5, true, true, false)]    // 3分曲: シークのみで末尾飛び完奏（実再生1分未満）は未計上
    [InlineData(180, 60, true, true, true)]    // 3分曲: 1分以上実再生＋シーク後完奏は計上
    [InlineData(60, 59, false, false, false)]  // ちょうど1分曲: 59秒途中終了は未計上
    [InlineData(60, 60, false, false, true)]   // ちょうど1分曲: 60秒途中終了は計上
    [InlineData(45, 44, false, false, false)]  // 1分未満曲: 途中終了は未計上
    [InlineData(45, 45, false, false, false)]  // 1分未満曲: 完奏でない途中終了は未計上
    [InlineData(45, 0, true, false, true)]     // 1分未満曲: シークなし自然完奏は計上
    [InlineData(45, 5, true, true, false)]     // 1分未満曲: シークのみで末尾飛び完奏は未計上
    [InlineData(45, 45, true, true, true)]     // 1分未満曲: 楽曲長以上実再生＋シーク後完奏は計上
    [InlineData(0, 59, false, false, false)]   // 楽曲長不明: 59秒途中終了は未計上
    [InlineData(0, 60, false, false, true)]    // 楽曲長不明: 60秒途中終了は計上
    [InlineData(0, 0, true, false, true)]      // 楽曲長不明: シークなし自然完奏は計上
    public void MeetsPlaybackCompletionCriteria_楽曲長と実再生時間および完奏シーク条件の境界値判定が仕様通りであること(
        int trackDurationSeconds,
        int actualPlayedSeconds,
        bool isNaturalCompletion,
        bool hasSeeked,
        bool expected)
    {
        bool actual = AudioService.MeetsPlaybackCompletionCriteria(
            TimeSpan.FromSeconds(trackDurationSeconds),
            TimeSpan.FromSeconds(actualPlayedSeconds),
            isNaturalCompletion,
            hasSeeked);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Next_1分以上楽曲を1分未満でスキップ時_キューは進むがTrackPlaybackEndedは発火されない()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var track1 = CreateTrack("1", "Track 1", TimeSpan.FromMinutes(3));
        var track2 = CreateTrack("2", "Track 2", TimeSpan.FromMinutes(3));
        var track3 = CreateTrack("3", "Track 3", TimeSpan.FromMinutes(3));
        sut.SetPlaylist(new List<Track> { track1, track2, track3 });

        SetPrivateField(sut, "_lastPlayingTrack", track1);
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(5));

        int eventCount = 0;
        sut.TrackPlaybackEnded += _ => eventCount++;

        List<Track>? updatedPlaylist = null;
        sut.PlaylistChanged += p => updatedPlaylist = p;

        // Act
        sut.Next();

        // Assert
        Assert.Equal(0, eventCount);
        Assert.NotNull(updatedPlaylist);
        Assert.Single(updatedPlaylist);
        Assert.Equal(track3.FilePath, updatedPlaylist[0].FilePath);
    }

    [Fact]
    public void Stop_1分以上楽曲を一時停止挟み実再生1分未満で停止時_一時停止時間は除外されTrackPlaybackEndedは発火されない()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var track = CreateTrack("1", "Long Track", TimeSpan.FromMinutes(3));
        SetPrivateField(sut, "_lastPlayingTrack", track);

        int eventCount = 0;
        sut.TrackPlaybackEnded += _ => eventCount++;

        // 30秒再生 → 120秒一時停止 → 29秒再生（実再生計59秒）
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(30));
        InvokePrivateMethod(sut, "PausePlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(120));
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(29));

        // Act
        sut.Stop();

        // Assert
        Assert.Equal(0, eventCount);
    }

    [Fact]
    public void Stop_1分以上楽曲を一時停止挟み実再生1分以上で停止時_TrackPlaybackEndedが1回のみ発火し二重計上されない()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var track = CreateTrack("1", "Long Track", TimeSpan.FromMinutes(3));
        SetPrivateField(sut, "_lastPlayingTrack", track);

        int eventCount = 0;
        Track? endedTrack = null;
        sut.TrackPlaybackEnded += t =>
        {
            endedTrack = t;
            eventCount++;
        };

        // 30秒再生 → 120秒一時停止 → 30秒再生（実再生計60秒）
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(30));
        InvokePrivateMethod(sut, "PausePlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(120));
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(30));

        // Act
        sut.Stop();
        sut.Stop(); // 2回目の停止で二重発火しないこと

        // Assert
        Assert.Equal(1, eventCount);
        Assert.NotNull(endedTrack);
        Assert.Equal(track.FilePath, endedTrack.FilePath);
    }

    [Fact]
    public void Stop_1分未満楽曲を途中停止またはスキップ時_TrackPlaybackEndedは発火されない()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var shortTrack = CreateTrack("short", "Short Track", TimeSpan.FromSeconds(45));
        var nextTrack = CreateTrack("next", "Next Track", TimeSpan.FromMinutes(3));
        sut.SetPlaylist(new List<Track> { shortTrack, nextTrack });

        SetPrivateField(sut, "_lastPlayingTrack", shortTrack);
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(40));

        int eventCount = 0;
        sut.TrackPlaybackEnded += _ => eventCount++;

        // Act
        sut.Next();
        sut.Stop();

        // Assert
        Assert.Equal(0, eventCount);
    }

    [Fact]
    public void OnTrackEnded_1分未満楽曲を完奏時_TrackPlaybackEndedが1回のみ発火される()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var shortTrack = CreateTrack("short", "Short Track", TimeSpan.FromSeconds(45));
        SetPrivateField(sut, "_lastPlayingTrack", shortTrack);
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(45));

        int eventCount = 0;
        Track? endedTrack = null;
        sut.TrackPlaybackEnded += t =>
        {
            endedTrack = t;
            eventCount++;
        };

        // Act
        InvokePrivateMethod(sut, "OnTrackEnded");
        InvokePrivateMethod(sut, "OnTrackEnded"); // 二重計上防止確認

        // Assert
        Assert.Equal(1, eventCount);
        Assert.NotNull(endedTrack);
        Assert.Equal(shortTrack.FilePath, endedTrack.FilePath);
    }

    [Fact]
    public void OnTrackEnded_シーク後に実再生1分未満で完奏時_TrackPlaybackEndedは発火されない()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var longTrack = CreateTrack("long", "Long Track", TimeSpan.FromMinutes(3));
        SetPrivateField(sut, "_lastPlayingTrack", longTrack);
        SetPrivateField(sut, "_hasSeekedCurrentTrack", true);
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(6));

        int eventCount = 0;
        sut.TrackPlaybackEnded += _ => eventCount++;

        // Act
        InvokePrivateMethod(sut, "OnTrackEnded");

        // Assert
        Assert.Equal(0, eventCount);
    }

    [Fact]
    public void StopInternal_出力解放後に時間が経過しても実再生時間へ誤算入されずTrackPlaybackEndedは発火されない()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var track = CreateTrack("1", "Long Track", TimeSpan.FromMinutes(3));
        SetPrivateField(sut, "_lastPlayingTrack", track);

        int eventCount = 0;
        sut.TrackPlaybackEnded += _ => eventCount++;

        // 5秒再生後に旧出力を先行解放（切替失敗・キャンセル後の停止状態を再現）し、その後120秒放置
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        InvokePrivateMethod(sut, "StopInternal");
        timeProvider.Advance(TimeSpan.FromSeconds(120));

        // Act
        sut.Stop();

        // Assert - 停止中経過時間は加算されず実再生5秒のままなので未計上であること
        Assert.Equal(0, eventCount);
    }

    [Fact]
    public void Next_最終曲を1分未満でスキップ時_TrackPlaybackEndedは未発火でPlaylistEndedが発火し停止状態へ遷移する()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        using var sut = new AudioService(timeProvider: timeProvider);
        var track1 = CreateTrack("1", "Track 1", TimeSpan.FromMinutes(3));
        var track2 = CreateTrack("2", "Track 2", TimeSpan.FromMinutes(3));
        sut.IsRepeatEnabled = false;
        sut.SetPlaylist(new List<Track> { track1, track2 }); // 最終曲は track2

        SetPrivateField(sut, "_currentlyPlayingTrack", track2);
        SetPrivateField(sut, "_lastPlayingTrack", track2);
        SetPrivateField(sut, "_isCurrentlyPlayingFinalTrack", true);
        InvokePrivateMethod(sut, "StartPlaybackDurationSegmentLocked");
        timeProvider.Advance(TimeSpan.FromSeconds(5));

        int trackEndedCount = 0;
        bool playlistEndedFired = false;
        bool playbackStoppedFired = false;
        sut.TrackPlaybackEnded += _ => trackEndedCount++;
        sut.PlaylistEnded += (_, _) => playlistEndedFired = true;
        sut.PlaybackStopped += () => playbackStoppedFired = true;

        // Act
        sut.Next();

        // Assert - 1分未満スキップのため統計は未計上だが、最終曲終了として PlaylistEnded・停止遷移は行われ、現在曲は最後の楽曲のまま保持されること（CN-PQ-012）
        Assert.Equal(0, trackEndedCount);
        Assert.True(playlistEndedFired);
        Assert.True(playbackStoppedFired);
        Assert.False(sut.IsPlaying);
        Assert.Equal(track2.FilePath, sut.CurrentTrack?.FilePath);
    }
}
