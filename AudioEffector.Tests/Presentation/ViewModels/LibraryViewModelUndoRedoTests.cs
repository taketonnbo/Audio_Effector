using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="LibraryViewModel.ToggleFavorite"/> の Undo / Redo 動作・冪等非記録・全画面同期・オフライン整合・再生キュー非破壊を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class LibraryViewModelUndoRedoTests
{
    /// <summary>
    /// お気に入り登録の Undo / Redo で永続ストア・共有 TrackItem・別インスタンス Track・PropertyChanged・イベント通知が往復し、再生キューへ副作用がないことを検証します
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_登録のUndoとRedoが往復し全画面同期されること()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, audioMock, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\fav.mp3", Title = "Fav" };
        var duplicateTrack = new Track(track.Id, track.FilePath, track.Title, "Unknown Artist", "Unknown Album", TimeSpan.Zero);
        sut.Tracks.Add(track);
        sut.Tracks.Add(duplicateTrack);
        var sharedItem = sut.GetOrCreateTrackItem(track);
        int toggledCount = 0;
        int itemPropChangedCount = 0;
        sut.FavoriteToggled += _ => toggledCount++;
        sharedItem.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TrackItemViewModel.IsFavorite))
            {
                itemPropChangedCount++;
            }
        };

        // Act: 登録 → Undo → Redo
        sut.ToggleFavorite(sharedItem);
        Assert.True(track.IsFavorite);
        Assert.True(duplicateTrack.IsFavorite);
        Assert.True(favoriteStore.ContainsKey(track.Id));
        Assert.Equal(1, undoRedo.UndoCount);

        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.False(track.IsFavorite);
        Assert.False(duplicateTrack.IsFavorite);
        Assert.False(favoriteStore.ContainsKey(track.Id));
        Assert.False(sharedItem.IsFavorite);

        UndoRedoExecutionResult redoResult = await undoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.True(track.IsFavorite);
        Assert.True(duplicateTrack.IsFavorite);
        Assert.True(favoriteStore.ContainsKey(track.Id));
        Assert.True(sharedItem.IsFavorite);

        Assert.Equal(3, toggledCount);
        Assert.True(itemPropChangedCount >= 3);
        audioMock.VerifyNoOtherCalls();
    }

    /// <summary>
    /// お気に入り解除操作の Undo / Redo が永続ストアと UI 表示を正確に往復することを検証します
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_解除のUndoとRedoが往復すること()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, _, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\unfav.mp3", Title = "Unfav" };
        track.SetFavorite(true);
        favoriteStore[track.Id] = FavoriteTrackEntry.FromTrack(track);
        sut.Tracks.Add(track);

        // Act: 解除 → Undo → Redo
        sut.ToggleFavorite(track);
        Assert.False(track.IsFavorite);
        Assert.False(favoriteStore.ContainsKey(track.Id));
        Assert.Equal(1, undoRedo.UndoCount);

        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.True(track.IsFavorite);
        Assert.True(favoriteStore.ContainsKey(track.Id));

        UndoRedoExecutionResult redoResult = await undoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.False(track.IsFavorite);
        Assert.False(favoriteStore.ContainsKey(track.Id));
    }

    /// <summary>
    /// ライブラリ除外済みまたはオフライン曲のお気に入り解除を Undo した際、オフラインキャッシュと GetFavoriteTracks へ正しく復元されることを検証します
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_除外済み曲のお気に入り解除Undoで一覧キャッシュへ復元されること()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, _, _, trackRepoMock) = CreateSut();
        var removedTrack = new Track { FilePath = @"C:\Music\removed.mp3", Title = "Removed" };
        // DeleteTrack 等で Tracks から除外されたが tracks.json 上に永続保持（IsAvailable がメモリ上 true のまま）されている状態を模擬
        removedTrack.SetFavorite(true);
        favoriteStore[removedTrack.Id] = FavoriteTrackEntry.FromTrack(removedTrack);
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { removedTrack });

        // Act: 解除 → Undo
        sut.ToggleFavorite(removedTrack);
        Assert.False(removedTrack.IsFavorite);
        Assert.DoesNotContain(sut.GetFavoriteTracks(), t => t.Id == removedTrack.Id);

        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.True(removedTrack.IsFavorite);
        Assert.Contains(sut.GetFavoriteTracks(), t => t.Id == removedTrack.Id);
    }

    /// <summary>
    /// 永続化で状態変化が発生しなかった場合（SetFavoriteStateAsync が false 返却）、メモリ再同期は行われつつ Undo 履歴へ記録されないことを検証します
    /// </summary>
    [Fact]
    public void ToggleFavorite_状態変化がない場合はUndo履歴に記録されないこと()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, _, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\dup.mp3", Title = "Dup" };
        // 既に永続ストア上でお気に入り済みの状態を模擬（UI だけ false でズレているケース）
        favoriteStore[track.Id] = FavoriteTrackEntry.FromTrack(track);
        sut.Tracks.Add(track);

        // Act
        sut.ToggleFavorite(track);

        // Assert: UI は永続ストアに合わせて同期され、履歴は未登録
        Assert.True(track.IsFavorite);
        Assert.Equal(0, undoRedo.UndoCount);
    }

    /// <summary>
    /// 永続化で例外が発生した場合、メモリ・UI 状態が変更されず Undo 履歴にも記録されないことを検証します
    /// </summary>
    [Fact]
    public void ToggleFavorite_永続化失敗時は状態を変更せずUndo履歴に記録されないこと()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, _, favRepoMock, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\fail.mp3", Title = "Fail" };
        sut.Tracks.Add(track);
        int toggledCount = 0;
        sut.FavoriteToggled += _ => toggledCount++;
        favRepoMock.Setup(r => r.AddAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));

        // Act
        sut.ToggleFavorite(track);

        // Assert
        Assert.False(track.IsFavorite);
        Assert.False(favoriteStore.ContainsKey(track.Id));
        Assert.Equal(0, toggledCount);
        Assert.Equal(0, undoRedo.UndoCount);
    }

    /// <summary>
    /// 無効な TrackId（空 GUID）の楽曲はお気に入り切替・Undo 記録されないことを検証します
    /// </summary>
    [Fact]
    public void ToggleFavorite_無効なTrackIdの場合は記録されないこと()
    {
        // Arrange
        var (sut, undoRedo, _, _, _, _) = CreateSut();
        var invalidTrack = new Track(default, @"C:\Music\invalid.mp3", "Invalid", "Unknown Artist", "Unknown Album", TimeSpan.Zero);

        // Act
        sut.ToggleFavorite(invalidTrack);

        // Assert
        Assert.False(invalidTrack.IsFavorite);
        Assert.Equal(0, undoRedo.UndoCount);
    }

    /// <summary>
    /// タイトルが空または空白の楽曲でも操作説明文にフォールバック文言が入ることを検証します
    /// </summary>
    [Fact]
    public void ToggleFavorite_空タイトル時はフォールバック文言で履歴記録されること()
    {
        // Arrange
        var (sut, undoRedo, _, _, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\untitled.mp3", Title = "   " };
        sut.Tracks.Add(track);

        // Act
        sut.ToggleFavorite(track);

        // Assert
        Assert.Equal(1, undoRedo.UndoCount);
        Assert.Contains("無題の楽曲", undoRedo.NextUndoDescription);
    }

    /// <summary>
    /// 外部変更により既に目標状態となっている場合でも Undo 実行が冪等に成功して UI 状態を揃えることを検証します
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_外部変更後のUndoが冪等に成功しUI状態を揃えること()
    {
        // Arrange
        var (sut, undoRedo, favoriteStore, _, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\external.mp3", Title = "External" };
        sut.Tracks.Add(track);

        sut.ToggleFavorite(track);
        Assert.True(track.IsFavorite);
        Assert.True(favoriteStore.ContainsKey(track.Id));

        // 外部経路で既に解除された状態を模擬
        favoriteStore.Remove(track.Id);

        // Act
        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();

        // Assert
        Assert.True(undoResult.Succeeded);
        Assert.False(track.IsFavorite);
        Assert.False(favoriteStore.ContainsKey(track.Id));
    }

    private static (
        LibraryViewModel Sut,
        UndoRedoService UndoRedo,
        Dictionary<TrackId, FavoriteTrackEntry> FavoriteStore,
        Mock<IAudioService> AudioMock,
        Mock<IFavoriteRepository> FavRepoMock,
        Mock<ITrackRepository> TrackRepoMock) CreateSut()
    {
        var favoriteStore = new Dictionary<TrackId, FavoriteTrackEntry>();
        var trackRepo = new Mock<ITrackRepository>();
        trackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());

        var favRepo = new Mock<IFavoriteRepository>();
        favRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => favoriteStore.Values.ToList());
        favRepo.Setup(r => r.ContainsAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Returns<TrackId, CancellationToken>((id, _) => Task.FromResult(favoriteStore.ContainsKey(id)));
        favRepo.Setup(r => r.AddAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => favoriteStore[id] = new FavoriteTrackEntry(id, DateTime.Now))
            .Returns(Task.CompletedTask);
        favRepo.Setup(r => r.RemoveAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => favoriteStore.Remove(id))
            .Returns(Task.CompletedTask);

        var metadata = new Mock<IMetadataExtractor>();
        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(trackRepo.Object, favRepo.Object, metadata.Object, eventBus);
        var audioMock = new Mock<IAudioService>();
        var settingsMock = new Mock<ISettingsService>();
        var undoRedo = new UndoRedoService();

        var sut = new LibraryViewModel(
            libraryService,
            audioMock.Object,
            settingsMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: null,
            undoRedoService: undoRedo);

        return (sut, undoRedo, favoriteStore, audioMock, favRepo, trackRepo);
    }
}
