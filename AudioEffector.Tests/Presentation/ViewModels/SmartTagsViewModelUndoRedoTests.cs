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
/// <see cref="SmartTagsViewModel"/> のタグ付与・削除における Undo / Redo（差分復元・0 件消滅タグ復活・大小文字区別・無変化／部分反映非記録・破棄安全）を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class SmartTagsViewModelUndoRedoTests
{
    private sealed class ImmediateUiDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();
        public void BeginInvoke(Action action) => action();
    }

    private sealed class TestFixture : IDisposable
    {
        public required SmartTagsViewModel Sut { get; init; }
        public required SmartTagsApplicationService TagsService { get; init; }
        public required UndoRedoService UndoRedo { get; init; }
        public required LibraryViewModel LibraryVm { get; init; }
        public required InMemoryTagRepository TagRepo { get; init; }

        public void Dispose()
        {
            Sut.Dispose();
            LibraryVm.Dispose();
        }
    }

    private sealed class InMemoryTagRepository : ITagRepository
    {
        private readonly Dictionary<TrackId, List<TagName>> _data = new();

        public bool ThrowOnWrite { get; set; }
        public int? OverrideAddReturnCount { get; set; }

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

            int added = AddTagToTracksInternal(trackIds, tag);
            return Task.FromResult(OverrideAddReturnCount ?? added);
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
    /// 単曲のタグ付与および削除が Undo / Redo で往復し、対象曲タグ一覧・Track.Tags・タグクラウド・オートコンプリートが即時同期されることを検証します
    /// </summary>
    [Fact]
    public async Task AddAndRemoveTag_単曲のUndoとRedoが往復しタグクラウドと同期されること()
    {
        using TestFixture ctx = CreateSut();
        var track = new Track { FilePath = @"C:\Music\t1.mp3", Title = "Track 1" };
        ctx.Sut.SetTargetTrack(track);

        // Act: 追加 → Undo → Redo
        ctx.Sut.AddTag("#Chill");
        Assert.Equal(new[] { "Chill" }, ctx.Sut.TargetTrackTags);
        Assert.Contains(track.Tags, t => t.Value == "Chill");
        Assert.Contains(ctx.Sut.TagCloudItems, i => i.TagName == "Chill" && i.TrackCount == 1);
        Assert.Equal(1, ctx.UndoRedo.UndoCount);

        UndoRedoExecutionResult undoAdd = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoAdd.Succeeded);
        Assert.Empty(ctx.Sut.TargetTrackTags);
        Assert.Empty(track.Tags);
        Assert.DoesNotContain(ctx.Sut.TagCloudItems, i => i.TagName == "Chill");

        UndoRedoExecutionResult redoAdd = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoAdd.Succeeded);
        Assert.Equal(new[] { "Chill" }, ctx.Sut.TargetTrackTags);
        Assert.Contains(ctx.Sut.TagCloudItems, i => i.TagName == "Chill" && i.TrackCount == 1);

        // Act: 削除（0 件消滅）→ Undo（復活）→ Redo
        ctx.Sut.RemoveTag("Chill");
        Assert.Empty(ctx.Sut.TargetTrackTags);
        Assert.DoesNotContain(ctx.Sut.TagCloudItems, i => i.TagName == "Chill");
        Assert.Empty(ctx.TagsService.GetTagCloud());

        UndoRedoExecutionResult undoRemove = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoRemove.Succeeded);
        Assert.Equal(new[] { "Chill" }, ctx.Sut.TargetTrackTags);
        Assert.Contains(ctx.Sut.TagCloudItems, i => i.TagName == "Chill" && i.TrackCount == 1);
        Assert.DoesNotContain("Chill", ctx.Sut.AutocompleteSuggestions, StringComparer.Ordinal);

        UndoRedoExecutionResult redoRemove = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoRemove.Succeeded);
        Assert.Empty(ctx.Sut.TargetTrackTags);
        Assert.DoesNotContain(ctx.Sut.TagCloudItems, i => i.TagName == "Chill");
    }

    /// <summary>
    /// アルバム一括付与で既にタグが付いていた曲は Undo で誤って剥がれず、差分曲のみ復元されることを検証します
    /// </summary>
    [Fact]
    public async Task AddTag_アルバム一括付与のUndoで既存付与曲が剥がれないこと()
    {
        using TestFixture ctx = CreateSut();
        var t1 = new Track { FilePath = @"C:\Music\a1.mp3", Title = "A1", Album = "Album X", Artist = "Art" };
        var t2 = new Track { FilePath = @"C:\Music\a2.mp3", Title = "A2", Album = "Album X", Artist = "Art" };
        var t3 = new Track { FilePath = @"C:\Music\a3.mp3", Title = "A3", Album = "Album X", Artist = "Art" };
        var album = new Album("Album X", "Art", tracks: [t1, t2, t3]);
        ctx.LibraryVm.Tracks.Add(t1);
        ctx.LibraryVm.Tracks.Add(t2);
        ctx.LibraryVm.Tracks.Add(t3);
        ctx.LibraryVm.Albums.Add(album);

        // t1 だけ事前に #Night を付与
        ctx.TagsService.AddTagToTracks([t1.Id], "Night", [t1]);
        ctx.Sut.SetTargetTrack(t1);
        ctx.Sut.EditScope = TagEditScope.Album;

        // Act: 一括付与（差分は t2, t3 のみ）
        ctx.Sut.AddTag("Night");
        Assert.Equal(1, ctx.UndoRedo.UndoCount);
        Assert.Contains("Night", ctx.TagsService.GetTagsForTrack(t1.Id));
        Assert.Contains("Night", ctx.TagsService.GetTagsForTrack(t2.Id));
        Assert.Contains("Night", ctx.TagsService.GetTagsForTrack(t3.Id));

        // Undo: t2, t3 のみ外れ、t1 の既存タグは維持される
        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Contains("Night", ctx.TagsService.GetTagsForTrack(t1.Id));
        Assert.DoesNotContain("Night", ctx.TagsService.GetTagsForTrack(t2.Id));
        Assert.DoesNotContain("Night", ctx.TagsService.GetTagsForTrack(t3.Id));

        // Redo: 再び全 3 曲へ付与される
        UndoRedoExecutionResult redoResult = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.Contains("Night", ctx.TagsService.GetTagsForTrack(t1.Id));
        Assert.Contains("Night", ctx.TagsService.GetTagsForTrack(t2.Id));
        Assert.Contains("Night", ctx.TagsService.GetTagsForTrack(t3.Id));
    }

    /// <summary>
    /// アルバム一括削除で元々タグを保持していた差分曲のみが Undo で復元され、未保持曲へ誤付与されないことを検証します
    /// </summary>
    [Fact]
    public async Task RemoveTag_アルバム一括削除のUndoで元保持曲のみ復活すること()
    {
        using TestFixture ctx = CreateSut();
        var t1 = new Track { FilePath = @"C:\Music\r1.mp3", Title = "R1", Album = "Album R", Artist = "Art" };
        var t2 = new Track { FilePath = @"C:\Music\r2.mp3", Title = "R2", Album = "Album R", Artist = "Art" };
        var t3 = new Track { FilePath = @"C:\Music\r3.mp3", Title = "R3", Album = "Album R", Artist = "Art" };
        var album = new Album("Album R", "Art", tracks: [t1, t2, t3]);
        ctx.LibraryVm.Tracks.Add(t1);
        ctx.LibraryVm.Tracks.Add(t2);
        ctx.LibraryVm.Tracks.Add(t3);
        ctx.LibraryVm.Albums.Add(album);

        // t1, t3 のみ事前に #Drive を付与（t2 は未付与）
        ctx.TagsService.AddTagToTracks([t1.Id, t3.Id], "Drive", [t1, t3]);
        ctx.Sut.SetTargetTrack(t1);
        ctx.Sut.EditScope = TagEditScope.Album;

        // Act: 一括削除（差分は t1, t3 のみ・0 件消滅）
        ctx.Sut.RemoveTag("Drive");
        Assert.Equal(1, ctx.UndoRedo.UndoCount);
        Assert.Empty(ctx.TagsService.GetTagCloud());

        // Undo: t1, t3 のみ復活し、t2 には付与されない
        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Contains("Drive", ctx.TagsService.GetTagsForTrack(t1.Id));
        Assert.DoesNotContain("Drive", ctx.TagsService.GetTagsForTrack(t2.Id));
        Assert.Contains("Drive", ctx.TagsService.GetTagsForTrack(t3.Id));
        Assert.Contains(ctx.Sut.TagCloudItems, i => i.TagName == "Drive" && i.TrackCount == 2);

        // Redo: 再び全曲から削除される
        UndoRedoExecutionResult redoResult = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.DoesNotContain("Drive", ctx.TagsService.GetTagsForTrack(t1.Id));
        Assert.DoesNotContain("Drive", ctx.TagsService.GetTagsForTrack(t2.Id));
        Assert.DoesNotContain("Drive", ctx.TagsService.GetTagsForTrack(t3.Id));
        Assert.Empty(ctx.Sut.TagCloudItems);
    }

    /// <summary>
    /// 大文字・小文字のみ異なるタグ（Chill / chill）が追加・削除の双方で混同されずに独立復元されることを検証します
    /// </summary>
    [Fact]
    public async Task AddAndRemoveTag_大文字小文字のみ異なるタグが混同されずに復元されること()
    {
        using TestFixture ctx = CreateSut();
        var track = new Track { FilePath = @"C:\Music\case.mp3", Title = "Case" };
        ctx.TagsService.AddTagToTracks([track.Id], "Chill", [track]);
        ctx.Sut.SetTargetTrack(track);

        // 追加側: 大文字 "Chill" が既にある状態で小文字 "chill" を追加 → Undo → Redo
        ctx.Sut.AddTag("chill");
        Assert.Contains("Chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.Contains("chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);

        UndoRedoExecutionResult undoAdd = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoAdd.Succeeded);
        Assert.Contains("Chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.DoesNotContain("chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);

        UndoRedoExecutionResult redoAdd = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoAdd.Succeeded);
        Assert.Contains("chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);

        // 削除側: 小文字 "chill" のみ削除 → Undo → Redo
        ctx.Sut.RemoveTag("chill");
        Assert.Contains("Chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.DoesNotContain("chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);

        UndoRedoExecutionResult undoRemove = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoRemove.Succeeded);
        Assert.Contains("Chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.Contains("chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);

        UndoRedoExecutionResult redoRemove = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoRemove.Succeeded);
        Assert.Contains("Chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);
        Assert.DoesNotContain("chill", ctx.Sut.TargetTrackTags, StringComparer.Ordinal);
    }

    /// <summary>
    /// 変更件数が 0 の操作（重複付与・未保持削除・空/記号のみ）は Undo 履歴へ記録されないことを検証します
    /// </summary>
    [Fact]
    public void AddAndRemoveTag_変更件数0の操作はUndo履歴に記録されないこと()
    {
        using TestFixture ctx = CreateSut();
        var track = new Track { FilePath = @"C:\Music\noop.mp3", Title = "Noop" };
        ctx.Sut.SetTargetTrack(track);

        ctx.Sut.AddTag("   ");
        ctx.Sut.AddTag("###");
        ctx.Sut.RemoveTag("NotExists");
        Assert.Equal(0, ctx.UndoRedo.UndoCount);

        ctx.Sut.AddTag("Focus");
        Assert.Equal(1, ctx.UndoRedo.UndoCount);

        // 重複付与は履歴が増えない
        ctx.Sut.AddTag("#Focus");
        Assert.Equal(1, ctx.UndoRedo.UndoCount);
    }

    /// <summary>
    /// 外部更新等による部分反映（予定件数と実変更件数が不一致）の場合は誤復元を防ぐため Undo 履歴へ記録されないことを検証します
    /// </summary>
    [Fact]
    public void AddTag_部分反映時はUndo履歴に記録されないこと()
    {
        using TestFixture ctx = CreateSut();
        var t1 = new Track { FilePath = @"C:\Music\p1.mp3", Title = "P1", Album = "Album P", Artist = "Art" };
        var t2 = new Track { FilePath = @"C:\Music\p2.mp3", Title = "P2", Album = "Album P", Artist = "Art" };
        var album = new Album("Album P", "Art", tracks: [t1, t2]);
        ctx.LibraryVm.Tracks.Add(t1);
        ctx.LibraryVm.Tracks.Add(t2);
        ctx.LibraryVm.Albums.Add(album);
        ctx.Sut.SetTargetTrack(t1);
        ctx.Sut.EditScope = TagEditScope.Album;

        // 予定 2 件に対し実反映 1 件を模擬
        ctx.TagRepo.OverrideAddReturnCount = 1;
        ctx.Sut.AddTag("Partial");

        Assert.Equal(0, ctx.UndoRedo.UndoCount);
    }

    /// <summary>
    /// タイトルが空・空白の楽曲でも操作説明文にフォールバック文言が入ることを検証します
    /// </summary>
    [Fact]
    public void AddTag_空タイトル時はフォールバック文言で履歴記録されること()
    {
        using TestFixture ctx = CreateSut();
        var track = new Track { FilePath = @"C:\Music\untitled.mp3", Title = "  " };
        ctx.Sut.SetTargetTrack(track);

        ctx.Sut.AddTag("Ambient");

        Assert.Equal(1, ctx.UndoRedo.UndoCount);
        Assert.Contains("無題の楽曲", ctx.UndoRedo.NextUndoDescription);
    }

    /// <summary>
    /// Undo 実行時の永続化例外でも失敗結果が返り、以後の外部 TagsChanged イベント抑止カウンタが復帰することを検証します
    /// </summary>
    [Fact]
    public async Task Undo_永続化失敗時は失敗結果を返し外部TagsChangedが再反映されること()
    {
        using TestFixture ctx = CreateSut();
        var track = new Track { FilePath = @"C:\Music\err.mp3", Title = "Err" };
        ctx.Sut.SetTargetTrack(track);
        ctx.Sut.AddTag("Jazz");
        ctx.TagRepo.ThrowOnWrite = true;

        UndoRedoExecutionResult result = await ctx.UndoRedo.UndoAsync();

        Assert.False(result.Succeeded);
        ctx.TagRepo.ThrowOnWrite = false;
        // 直接 RefreshCore を呼ばない外部経路から変更し、TagsChanged 経由で画面反映されることを確認
        ctx.TagsService.AddTagToTracks([track.Id], "LoFi", [track]);
        Assert.Contains("LoFi", ctx.Sut.TargetTrackTags);
    }

    /// <summary>
    /// ViewModel 破棄後に Undo を実行した場合はサイレント成功せず失敗結果となることを検証します
    /// </summary>
    [Fact]
    public async Task Undo_ViewModel破棄後は失敗結果を返すこと()
    {
        using TestFixture ctx = CreateSut();
        var track = new Track { FilePath = @"C:\Music\disposed.mp3", Title = "Disposed" };
        ctx.Sut.SetTargetTrack(track);
        ctx.Sut.AddTag("Echo");
        ctx.Sut.Dispose();

        UndoRedoExecutionResult result = await ctx.UndoRedo.UndoAsync();

        Assert.False(result.Succeeded);
    }

    private static TestFixture CreateSut()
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

        return new TestFixture
        {
            Sut = sut,
            TagsService = tagsService,
            UndoRedo = undoRedo,
            LibraryVm = libraryVm,
            TagRepo = tagRepo,
        };
    }
}
