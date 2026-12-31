using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="SmartTagsViewModel"/> のタグ付与・削除における Undo / Redo（差分復元・0 件消滅タグ復活・大小文字区別・無変化非記録）を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class SmartTagsViewModelUndoRedoTests
{
    private sealed class ImmediateUiDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();
        public void BeginInvoke(Action action) => action();
    }

    private sealed class InMemoryTagRepository : ITagRepository
    {
        private readonly Dictionary<TrackId, List<TagName>> _data = new();

        public bool ThrowOnWrite { get; set; }

        public Task<IReadOnlyList<TagName>> GetTagsByTrackIdAsync(TrackId trackId, CancellationToken cancellationToken = default)
        {
            if (_data.TryGetValue(trackId, out List<TagName>? tags) && tags.Count > 0)
            {
                return Task.FromResult<IReadOnlyList<TagName>>(tags.ToArray());
            }

            return Task.FromResult<IReadOnlyList<TagName>>(Array.Empty<TagName>());
        }

        public Task<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>> GetAllTagAssignmentsAsync(CancellationToken cancellationToken = default)
        {
            var snapshot = _data.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<TagName>)kvp.Value.ToArray());
            return Task.FromResult<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>>(snapshot);
        }

        public Task<bool> AddTagAsync(TrackId trackId, TagName tag, CancellationToken cancellationToken = default)
            => Task.FromResult(AddTagToTracksInternal([trackId], tag) > 0);

        public Task<int> AddTagToTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, CancellationToken cancellationToken = default)
        {
            if (ThrowOnWrite)
            {
                throw new InvalidOperationException("write failed");
            }

            return Task.FromResult(AddTagToTracksInternal(trackIds, tag));
        }

        public Task<bool> RemoveTagAsync(TrackId trackId, TagName tag, CancellationToken cancellationToken = default)
            => Task.FromResult(RemoveTagFromTracksInternal([trackId], tag) > 0);

        public Task<int> RemoveTagFromTracksAsync(IEnumerable<TrackId> trackIds, TagName tag, CancellationToken cancellationToken = default)
        {
            if (ThrowOnWrite)
            {
                throw new InvalidOperationException("write failed");
            }

            return Task.FromResult(RemoveTagFromTracksInternal(trackIds, tag));
        }

        private int AddTagToTracksInternal(IEnumerable<TrackId> trackIds, TagName tag)
        {
            if (tag.IsEmpty)
            {
                return 0;
            }

            int added = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (!_data.TryGetValue(id, out List<TagName>? tags))
                {
                    tags = new List<TagName>();
                    _data[id] = tags;
                }

                if (!tags.Contains(tag))
                {
                    tags.Add(tag);
                    added++;
                }
            }

            return added;
        }

        private int RemoveTagFromTracksInternal(IEnumerable<TrackId> trackIds, TagName tag)
        {
            if (tag.IsEmpty)
            {
                return 0;
            }

            int removed = 0;
            foreach (TrackId id in trackIds.Where(x => x.Value != Guid.Empty).Distinct())
            {
                if (!_data.TryGetValue(id, out List<TagName>? tags))
                {
                    continue;
                }

                if (tags.RemoveAll(t => t.Equals(tag)) > 0)
                {
                    removed++;
                    if (tags.Count == 0)
                    {
                        _data.Remove(id);
                    }
                }
            }

            return removed;
        }
    }

    /// <summary>
    /// 単曲のタグ付与および削除が Undo / Redo で往復し、対象曲タグ一覧とタグクラウドが即時同期されることを検証します
    /// </summary>
    [Fact]
    public async Task AddAndRemoveTag_単曲のUndoとRedoが往復しタグクラウドと同期されること()
    {
        // Arrange
        var (sut, tagsService, undoRedo, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\t1.mp3", Title = "Track 1" };
        sut.SetTargetTrack(track);

        // Act: 追加 → Undo → Redo
        sut.AddTag("#Chill");
        Assert.Equal(new[] { "Chill" }, sut.TargetTrackTags);
        Assert.Contains(sut.TagCloudItems, i => i.TagName == "Chill" && i.TrackCount == 1);
        Assert.Equal(1, undoRedo.UndoCount);

        UndoRedoExecutionResult undoAdd = await undoRedo.UndoAsync();
        Assert.True(undoAdd.Succeeded);
        Assert.Empty(sut.TargetTrackTags);
        Assert.DoesNotContain(sut.TagCloudItems, i => i.TagName == "Chill");

        UndoRedoExecutionResult redoAdd = await undoRedo.RedoAsync();
        Assert.True(redoAdd.Succeeded);
        Assert.Equal(new[] { "Chill" }, sut.TargetTrackTags);
        Assert.Contains(sut.TagCloudItems, i => i.TagName == "Chill" && i.TrackCount == 1);

        // Act: 削除（0 件消滅）→ Undo（復活）→ Redo
        sut.RemoveTag("Chill");
        Assert.Empty(sut.TargetTrackTags);
        Assert.DoesNotContain(sut.TagCloudItems, i => i.TagName == "Chill");
        Assert.Empty(tagsService.GetTagCloud());

        UndoRedoExecutionResult undoRemove = await undoRedo.UndoAsync();
        Assert.True(undoRemove.Succeeded);
        Assert.Equal(new[] { "Chill" }, sut.TargetTrackTags);
        Assert.Contains(sut.TagCloudItems, i => i.TagName == "Chill" && i.TrackCount == 1);

        UndoRedoExecutionResult redoRemove = await undoRedo.RedoAsync();
        Assert.True(redoRemove.Succeeded);
        Assert.Empty(sut.TargetTrackTags);
        Assert.DoesNotContain(sut.TagCloudItems, i => i.TagName == "Chill");
    }

    /// <summary>
    /// アルバム一括付与で既にタグが付いていた曲は Undo で誤って剥がれず、差分曲のみ復元されることを検証します
    /// </summary>
    [Fact]
    public async Task AddTag_アルバム一括付与のUndoで既存付与曲が剥がれないこと()
    {
        // Arrange
        var (sut, tagsService, undoRedo, libraryVm, _) = CreateSut();
        var t1 = new Track { FilePath = @"C:\Music\a1.mp3", Title = "A1", Album = "Album X", Artist = "Art" };
        var t2 = new Track { FilePath = @"C:\Music\a2.mp3", Title = "A2", Album = "Album X", Artist = "Art" };
        var t3 = new Track { FilePath = @"C:\Music\a3.mp3", Title = "A3", Album = "Album X", Artist = "Art" };
        var album = new Album("Album X", "Art", tracks: [t1, t2, t3]);
        libraryVm.Tracks.Add(t1);
        libraryVm.Tracks.Add(t2);
        libraryVm.Tracks.Add(t3);
        libraryVm.Albums.Add(album);

        // t1 だけ事前に #Night を付与
        tagsService.AddTagToTracks([t1.Id], "Night", [t1]);
        sut.SetTargetTrack(t1);
        sut.EditScope = TagEditScope.Album;

        // Act: 一括付与（差分は t2, t3 のみ）
        sut.AddTag("Night");
        Assert.Equal(1, undoRedo.UndoCount);
        Assert.Contains("Night", tagsService.GetTagsForTrack(t1.Id));
        Assert.Contains("Night", tagsService.GetTagsForTrack(t2.Id));
        Assert.Contains("Night", tagsService.GetTagsForTrack(t3.Id));

        // Undo: t2, t3 のみ外れ、t1 の既存タグは維持される
        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Contains("Night", tagsService.GetTagsForTrack(t1.Id));
        Assert.DoesNotContain("Night", tagsService.GetTagsForTrack(t2.Id));
        Assert.DoesNotContain("Night", tagsService.GetTagsForTrack(t3.Id));

        // Redo: 再び全 3 曲へ付与される
        UndoRedoExecutionResult redoResult = await undoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.Contains("Night", tagsService.GetTagsForTrack(t1.Id));
        Assert.Contains("Night", tagsService.GetTagsForTrack(t2.Id));
        Assert.Contains("Night", tagsService.GetTagsForTrack(t3.Id));
    }

    /// <summary>
    /// アルバム一括削除で元々タグを保持していた差分曲のみが Undo で復元され、未保持曲へ誤付与されないことを検証します
    /// </summary>
    [Fact]
    public async Task RemoveTag_アルバム一括削除のUndoで元保持曲のみ復活すること()
    {
        // Arrange
        var (sut, tagsService, undoRedo, libraryVm, _) = CreateSut();
        var t1 = new Track { FilePath = @"C:\Music\r1.mp3", Title = "R1", Album = "Album R", Artist = "Art" };
        var t2 = new Track { FilePath = @"C:\Music\r2.mp3", Title = "R2", Album = "Album R", Artist = "Art" };
        var t3 = new Track { FilePath = @"C:\Music\r3.mp3", Title = "R3", Album = "Album R", Artist = "Art" };
        var album = new Album("Album R", "Art", tracks: [t1, t2, t3]);
        libraryVm.Tracks.Add(t1);
        libraryVm.Tracks.Add(t2);
        libraryVm.Tracks.Add(t3);
        libraryVm.Albums.Add(album);

        // t1, t3 のみ事前に #Drive を付与（t2 は未付与）
        tagsService.AddTagToTracks([t1.Id, t3.Id], "Drive", [t1, t3]);
        sut.SetTargetTrack(t1);
        sut.EditScope = TagEditScope.Album;

        // Act: 一括削除（差分は t1, t3 のみ・0 件消滅）
        sut.RemoveTag("Drive");
        Assert.Equal(1, undoRedo.UndoCount);
        Assert.Empty(tagsService.GetTagCloud());

        // Undo: t1, t3 のみ復活し、t2 には付与されない
        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Contains("Drive", tagsService.GetTagsForTrack(t1.Id));
        Assert.DoesNotContain("Drive", tagsService.GetTagsForTrack(t2.Id));
        Assert.Contains("Drive", tagsService.GetTagsForTrack(t3.Id));
        Assert.Contains(sut.TagCloudItems, i => i.TagName == "Drive" && i.TrackCount == 2);

        // Redo: 再び全曲から削除される
        UndoRedoExecutionResult redoResult = await undoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.DoesNotContain("Drive", tagsService.GetTagsForTrack(t1.Id));
        Assert.DoesNotContain("Drive", tagsService.GetTagsForTrack(t2.Id));
        Assert.DoesNotContain("Drive", tagsService.GetTagsForTrack(t3.Id));
        Assert.Empty(sut.TagCloudItems);
    }

    /// <summary>
    /// 大文字・小文字のみ異なるタグ（Chill / chill）が混同されずに独立復元されることを検証します
    /// </summary>
    [Fact]
    public async Task RemoveTag_大文字小文字のみ異なるタグが混同されずに復元されること()
    {
        // Arrange
        var (sut, tagsService, undoRedo, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\case.mp3", Title = "Case" };
        tagsService.AddTagToTracks([track.Id], "Chill", [track]);
        tagsService.AddTagToTracks([track.Id], "chill", [track]);
        sut.SetTargetTrack(track);

        // Act: 小文字 "chill" のみ削除 → Undo → Redo
        sut.RemoveTag("chill");
        Assert.Contains("Chill", sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.DoesNotContain("chill", sut.TargetTrackTags, StringComparer.Ordinal);

        UndoRedoExecutionResult undoResult = await undoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Contains("Chill", sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.Contains("chill", sut.TargetTrackTags, StringComparer.Ordinal);

        UndoRedoExecutionResult redoResult = await undoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.Contains("Chill", sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.DoesNotContain("chill", sut.TargetTrackTags, StringComparer.Ordinal);
    }

    /// <summary>
    /// 変更件数が 0 の操作（重複付与・未保持削除・空/記号のみ）は Undo 履歴へ記録されないことを検証します
    /// </summary>
    [Fact]
    public void AddAndRemoveTag_変更件数0の操作はUndo履歴に記録されないこと()
    {
        // Arrange
        var (sut, _, undoRedo, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\noop.mp3", Title = "Noop" };
        sut.SetTargetTrack(track);

        sut.AddTag("   ");
        sut.AddTag("###");
        sut.RemoveTag("NotExists");
        Assert.Equal(0, undoRedo.UndoCount);

        sut.AddTag("Focus");
        Assert.Equal(1, undoRedo.UndoCount);

        // 重複付与は履歴が増えない
        sut.AddTag("#Focus");
        Assert.Equal(1, undoRedo.UndoCount);
    }

    /// <summary>
    /// タイトルが空・空白の楽曲でも操作説明文にフォールバック文言が入ることを検証します
    /// </summary>
    [Fact]
    public void AddTag_空タイトル時はフォールバック文言で履歴記録されること()
    {
        // Arrange
        var (sut, _, undoRedo, _, _) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\untitled.mp3", Title = "  " };
        sut.SetTargetTrack(track);

        // Act
        sut.AddTag("Ambient");

        // Assert
        Assert.Equal(1, undoRedo.UndoCount);
        Assert.Contains("無題の楽曲", undoRedo.NextUndoDescription);
    }

    /// <summary>
    /// Undo 実行時の永続化例外でも失敗結果が返り、以後の TagsChanged 抑止カウンタが復帰することを検証します
    /// </summary>
    [Fact]
    public async Task Undo_永続化失敗時は失敗結果を返し抑止状態が復帰すること()
    {
        // Arrange
        var (sut, _, undoRedo, _, tagRepo) = CreateSut();
        var track = new Track { FilePath = @"C:\Music\err.mp3", Title = "Err" };
        sut.SetTargetTrack(track);
        sut.AddTag("Jazz");
        tagRepo.ThrowOnWrite = true;

        // Act
        UndoRedoExecutionResult result = await undoRedo.UndoAsync();

        // Assert
        Assert.False(result.Succeeded);
        tagRepo.ThrowOnWrite = false;
        sut.AddTag("LoFi");
        Assert.Contains("LoFi", sut.TargetTrackTags);
    }

    private static (
        SmartTagsViewModel Sut,
        SmartTagsApplicationService TagsService,
        UndoRedoService UndoRedo,
        LibraryViewModel LibraryVm,
        InMemoryTagRepository TagRepo) CreateSut()
    {
        var tagRepo = new InMemoryTagRepository();
        var tagsService = new SmartTagsApplicationService(tagRepo);
        var trackRepo = new Mock<ITrackRepository>();
        var favRepo = new Mock<IFavoriteRepository>();
        var metadata = new Mock<IMetadataExtractor>();
        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(trackRepo.Object, favRepo.Object, metadata.Object, eventBus);
        var audioMock = new Mock<IAudioService>();
        var settingsMock = new Mock<ISettingsService>();
        var undoRedo = new UndoRedoService();
        var libraryVm = new LibraryViewModel(libraryService, audioMock.Object, settingsMock.Object, undoRedoService: undoRedo);

        var sut = new SmartTagsViewModel(
            tagsService,
            audioMock.Object,
            new ImmediateUiDispatcherStub(),
            libraryViewModel: libraryVm,
            undoRedoService: undoRedo);
        sut.IsActiveView = true;

        return (sut, tagsService, undoRedo, libraryVm, tagRepo);
    }
}
