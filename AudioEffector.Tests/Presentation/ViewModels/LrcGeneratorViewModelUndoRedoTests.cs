using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.LrcGeneration;
using AudioEffector.Infrastructure.Lyrics;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="LrcGeneratorViewModel"/> のローカル Undo / Redo（個別行編集・全体オフセット調整/リセット・合算・[re:] 保持・ドキュメント切替分離・未保存状態追従・破棄安全）を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class LrcGeneratorViewModelUndoRedoTests : IDisposable
{
    private readonly string _tempDir;

    public LrcGeneratorViewModelUndoRedoTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_LrcUndoTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // テスト後処理失敗は無視
        }
    }

    private sealed class ImmediateUiDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();
        public void BeginInvoke(Action action) => action();
    }

    /// <summary>
    /// 個別行の歌詞本文・タイムスタンプ編集が Undo / Redo で往復し、[re:] メタデータと未保存状態が正しく追従することを検証します
    /// </summary>
    [Fact]
    public async Task LineEdit_本文と時刻の編集がUndoとRedoで往復しメタデータと未保存状態が追従すること()
    {
        // Arrange
        var (sut, lrcPath, track) = CreateSutWithExistingLrc(
            "[ti:Song]\n[re:Audio Effector (TextAlignment)]\n[00:10.00]First line\n[00:20.00]Second line\n");
        using var _ = sut;
        await sut.SetTargetTrackAsync(track);
        Assert.Equal(2, sut.PreviewLines.Count);
        Assert.False(sut.HasUnsavedEdits);

        // Act: 1 行目を編集
        LrcPreviewLineViewModel line = sut.PreviewLines[0];
        line.BeginEdit();
        line.EditingTimestampText = "00:12.50";
        line.EditingLyricText = "Edited line";
        Assert.True(line.CommitEdit());

        Assert.Equal(1, sut.LocalUndoRedoService.UndoCount);
        Assert.True(sut.HasUnsavedEdits);
        Assert.Contains("[00:12.50]Edited line", sut.PreviewLrcText);
        Assert.Contains("[re:Audio Effector (TextAlignment)]", sut.PreviewLrcText);

        // Undo
        UndoRedoExecutionResult undoResult = await sut.LocalUndoRedoService.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal("First line", line.Text);
        Assert.Equal(TimeSpan.FromSeconds(10), line.Timestamp);
        Assert.False(sut.HasUnsavedEdits);
        Assert.Contains("[re:Audio Effector (TextAlignment)]", sut.PreviewLrcText);

        // Redo
        UndoRedoExecutionResult redoResult = await sut.LocalUndoRedoService.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.Equal("Edited line", line.Text);
        Assert.Equal(TimeSpan.FromSeconds(12.5), line.Timestamp);
        Assert.True(sut.HasUnsavedEdits);
        Assert.Contains("[re:Audio Effector (TextAlignment)]", sut.PreviewLrcText);
        Assert.True(File.Exists(lrcPath));
    }

    /// <summary>
    /// 変更なし確定・キャンセル時は Undo 履歴へ記録されないことを検証します
    /// </summary>
    [Fact]
    public async Task LineEdit_変更なし確定とキャンセル時は履歴に記録されないこと()
    {
        var (sut, _, track) = CreateSutWithExistingLrc("[00:05.00]Hello\n");
        using var _ = sut;
        await sut.SetTargetTrackAsync(track);

        LrcPreviewLineViewModel line = sut.PreviewLines[0];
        line.BeginEdit();
        line.CancelEdit();
        Assert.Equal(0, sut.LocalUndoRedoService.UndoCount);

        line.BeginEdit();
        Assert.True(line.CommitEdit());
        Assert.Equal(0, sut.LocalUndoRedoService.UndoCount);
        Assert.False(sut.HasUnsavedEdits);
    }

    /// <summary>
    /// 全体オフセットの連続調整が 1 履歴へ合算され、リセットおよび Undo / Redo で往復することを検証します
    /// </summary>
    [Fact]
    public async Task Offset_連続調整合算とリセットがUndoとRedoで往復すること()
    {
        var (sut, _, track) = CreateSutWithExistingLrc(
            "[re:Audio Effector (AudioTranscription)]\n[00:10.00]Line A\n");
        using var _ = sut;
        await sut.SetTargetTrackAsync(track);

        sut.AdjustOffsetCommand.Execute("0.5");
        sut.AdjustOffsetCommand.Execute("0.5");
        Assert.Equal(1.0, sut.TotalOffsetSeconds, 2);
        Assert.Equal(1, sut.LocalUndoRedoService.UndoCount);
        Assert.Equal(TimeSpan.FromSeconds(11), sut.PreviewLines[0].Timestamp);

        sut.ResetOffsetCommand.Execute(null);
        Assert.Equal(0.0, sut.TotalOffsetSeconds, 2);
        Assert.Equal(2, sut.LocalUndoRedoService.UndoCount);

        // Undo リセット → 1.0s
        UndoRedoExecutionResult undoReset = await sut.LocalUndoRedoService.UndoAsync();
        Assert.True(undoReset.Succeeded);
        Assert.Equal(1.0, sut.TotalOffsetSeconds, 2);
        Assert.Equal(TimeSpan.FromSeconds(11), sut.PreviewLines[0].Timestamp);
        Assert.Contains("[re:Audio Effector (AudioTranscription)]", sut.PreviewLrcText);

        // Undo 連続調整 → 0.0s & 未保存解除
        UndoRedoExecutionResult undoAdjust = await sut.LocalUndoRedoService.UndoAsync();
        Assert.True(undoAdjust.Succeeded);
        Assert.Equal(0.0, sut.TotalOffsetSeconds, 2);
        Assert.Equal(TimeSpan.FromSeconds(10), sut.PreviewLines[0].Timestamp);
        Assert.False(sut.HasUnsavedEdits);
    }

    /// <summary>
    /// 別楽曲へ切り替えた際にローカル Undo 履歴のみがクリアされ、直前曲の歌詞混入が起きないことを検証します
    /// </summary>
    [Fact]
    public async Task SetTargetTrack_別楽曲切替時にローカルUndo履歴がクリアされること()
    {
        var (sut, _, track1) = CreateSutWithExistingLrc("[00:10.00]Song1\n");
        using var _ = sut;
        await sut.SetTargetTrackAsync(track1);

        LrcPreviewLineViewModel line = sut.PreviewLines[0];
        line.BeginEdit();
        line.EditingLyricText = "Song1 Edited";
        Assert.True(line.CommitEdit());
        Assert.Equal(1, sut.LocalUndoRedoService.UndoCount);

        // 別曲へ切替
        string audio2 = Path.Combine(_tempDir, "song2.mp3");
        File.WriteAllText(audio2, "dummy");
        string lrc2 = Path.Combine(_tempDir, "song2.lrc");
        File.WriteAllText(lrc2, "[00:05.00]Song2\n");
        var track2 = new Track { FilePath = audio2, Title = "Song2" };

        await sut.SetTargetTrackAsync(track2);

        Assert.Equal(0, sut.LocalUndoRedoService.UndoCount);
        Assert.Equal("Song2", sut.PreviewLines[0].Text);
    }

    /// <summary>
    /// 編集後に上書き保存すると UTF-8（BOM なし）で保存され、保存前状態へ Undo すると HasUnsavedEdits が true に戻ることを検証します
    /// </summary>
    [Fact]
    public async Task SaveAndUndo_UTF8BOMなし保存とUndo後の未保存状態復帰が正しいこと()
    {
        var (sut, lrcPath, track) = CreateSutWithExistingLrc(
            "[re:Audio Effector (TextAlignment)]\n[00:10.00]Before save\n");
        using var _ = sut;
        await sut.SetTargetTrackAsync(track);

        LrcPreviewLineViewModel line = sut.PreviewLines[0];
        line.BeginEdit();
        line.EditingLyricText = "After save";
        Assert.True(line.CommitEdit());
        Assert.True(sut.HasUnsavedEdits);

        await sut.ExecuteSaveAsync(overwrite: true);
        Assert.False(sut.HasUnsavedEdits);

        byte[] savedBytes = await File.ReadAllBytesAsync(lrcPath);
        Assert.False(savedBytes.Length >= 3 && savedBytes[0] == 0xEF && savedBytes[1] == 0xBB && savedBytes[2] == 0xBF);

        UndoRedoExecutionResult undoResult = await sut.LocalUndoRedoService.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal("Before save", line.Text);
        Assert.True(sut.HasUnsavedEdits);
    }

    /// <summary>
    /// 全体オフセット調整が +0.5s → -0.5s で相殺された場合、未保存フラグが解除され表示名が「リセット」と誤認されないことを検証します
    /// </summary>
    [Fact]
    public async Task Offset_連続調整が相殺された場合は未保存解除されリセット誤表示されないこと()
    {
        var (sut, _, track) = CreateSutWithExistingLrc("[00:10.00]Line A\n");
        using var _ = sut;
        await sut.SetTargetTrackAsync(track);

        sut.AdjustOffsetCommand.Execute("0.5");
        sut.AdjustOffsetCommand.Execute("-0.5");

        Assert.Equal(0.0, sut.TotalOffsetSeconds, 2);
        Assert.False(sut.HasUnsavedEdits);
        Assert.DoesNotContain("リセット", sut.LocalUndoRedoService.NextUndoDescription ?? string.Empty);

        // Undo しても 0.0s・未保存解除のまま破綻しない
        UndoRedoExecutionResult undoResult = await sut.LocalUndoRedoService.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal(0.0, sut.TotalOffsetSeconds, 2);
        Assert.False(sut.HasUnsavedEdits);
    }

    /// <summary>
    /// 個別行編集と全体オフセット調整を複合させた際、Undo 復元時に現在の全体オフセット基準でズレなく復元されることを検証します
    /// </summary>
    [Fact]
    public async Task LineEditAndOffset_複合操作のUndoでオフセットがズレないこと()
    {
        var (sut, _, track) = CreateSutWithExistingLrc("[00:10.00]Original\n");
        using var _ = sut;
        await sut.SetTargetTrackAsync(track);

        LrcPreviewLineViewModel line = sut.PreviewLines[0];
        line.BeginEdit();
        line.EditingTimestampText = "00:12.00";
        line.EditingLyricText = "Changed";
        Assert.True(line.CommitEdit());

        sut.AdjustOffsetCommand.Execute("1.0");
        Assert.Equal(TimeSpan.FromSeconds(13), line.Timestamp);

        UndoRedoExecutionResult undoOffset = await sut.LocalUndoRedoService.UndoAsync();
        Assert.True(undoOffset.Succeeded);
        Assert.Equal(TimeSpan.FromSeconds(12), line.Timestamp);

        UndoRedoExecutionResult undoLine = await sut.LocalUndoRedoService.UndoAsync();
        Assert.True(undoLine.Succeeded);
        Assert.Equal(TimeSpan.FromSeconds(10), line.Timestamp);
        Assert.Equal("Original", line.Text);
        Assert.False(sut.HasUnsavedEdits);
    }

    /// <summary>
    /// ViewModel 破棄時はローカル履歴も安全にクリアされることを検証します
    /// </summary>
    [Fact]
    public async Task Dispose_破棄時にローカルUndo履歴がクリアされること()
    {
        var (sut, _, track) = CreateSutWithExistingLrc("[00:10.00]Dispose test\n");
        await sut.SetTargetTrackAsync(track);
        LrcPreviewLineViewModel line = sut.PreviewLines[0];
        line.BeginEdit();
        line.EditingLyricText = "Edited";
        Assert.True(line.CommitEdit());
        Assert.Equal(1, sut.LocalUndoRedoService.UndoCount);

        sut.Dispose();

        Assert.Equal(0, sut.LocalUndoRedoService.UndoCount);
        Assert.False(sut.LocalUndoRedoService.CanUndo);
    }

    private (LrcGeneratorViewModel Sut, string LrcPath, Track Track) CreateSutWithExistingLrc(string lrcContent)
    {
        string audioPath = Path.Combine(_tempDir, $"song_{Guid.NewGuid():N}.mp3");
        string lrcPath = Path.ChangeExtension(audioPath, ".lrc");
        File.WriteAllText(audioPath, "dummy audio");
        File.WriteAllText(lrcPath, lrcContent);

        var track = new Track { FilePath = audioPath, Title = "Song" };
        var parser = new LrcParser();
        var modelManager = new Mock<ILocalSpeechModelManager>();
        modelManager.Setup(m => m.GetActiveModelInfo())
            .Returns(new LocalSpeechModelInfo("base", "Whisper (base)", "ggml-base.bin", "ggml-base.bin", isAvailable: true, estimatedSizeBytes: 1024));
        var engine = new Mock<IAudioAlignmentEngine>();
        var encoding = new TextEncodingService();
        var lyricsApp = new LyricsApplicationService(new Mock<ILyricsProvider>().Object, new InMemoryEventBus());
        var genService = new LrcGenerationApplicationService(
            engine.Object,
            encoding,
            modelManager.Object,
            parser,
            lyricsApp);
        var audioMock = new Mock<IAudioService>();
        var sut = new LrcGeneratorViewModel(
            genService,
            audioMock.Object,
            new ImmediateUiDispatcherStub(),
            selectTextFileFunc: null,
            selectModelFileFunc: null,
            openFolderAction: null,
            fileExistsFunc: File.Exists,
            settingsService: null,
            toastService: null,
            lrcParser: parser);

        return (sut, lrcPath, track);
    }
}
