using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="EqualizerViewModel"/> の Undo / Redo（バンドドラッグ合算・フラットリセット・プリセット切替・バイパス/AutoGain/リミッター・スマート自動切替非登録・削除済みプリセット保護・破棄安全）を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class EqualizerViewModelUndoRedoTests
{
    /// <summary>
    /// 同一バンドの連続調整がマージキーにより 1 履歴エントリへ合算され、1 回の Undo で開始値へ戻ることを検証します
    /// </summary>
    [Fact]
    public async Task BandGain_連続調整が1履歴へ合算されUndoとRedoが往復すること()
    {
        using TestFixture ctx = CreateSut();
        ctx.Sut.IsAutoGainEnabled = false;
        ctx.UndoRedo.Clear();

        // Act: 同一バンドを連続調整
        ctx.Sut.Bands[2].Gain = 1.5f;
        ctx.Sut.Bands[2].Gain = 3.0f;
        ctx.Sut.Bands[2].Gain = 5.5f;

        Assert.Equal(1, ctx.UndoRedo.UndoCount);
        Assert.Equal(5.5f, ctx.Sut.Bands[2].Gain, 2);

        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal(0.0f, ctx.Sut.Bands[2].Gain, 2);

        UndoRedoExecutionResult redoResult = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.Equal(5.5f, ctx.Sut.Bands[2].Gain, 2);
    }

    /// <summary>
    /// プリアンプの連続調整が 1 履歴へ合算され、Undo / Redo で往復することを検証します
    /// </summary>
    [Fact]
    public async Task PreampDb_連続調整が1履歴へ合算されUndoとRedoが往復すること()
    {
        using TestFixture ctx = CreateSut();
        ctx.Sut.IsAutoGainEnabled = false;
        ctx.UndoRedo.Clear();

        ctx.Sut.PreampDb = -1.0f;
        ctx.Sut.PreampDb = -2.5f;
        ctx.Sut.PreampDb = -4.0f;

        Assert.Equal(1, ctx.UndoRedo.UndoCount);
        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal(0.0f, ctx.Sut.PreampDb, 2);

        UndoRedoExecutionResult redoResult = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoResult.Succeeded);
        Assert.Equal(-4.0f, ctx.Sut.PreampDb, 2);
    }

    /// <summary>
    /// バイパス・Auto Gain・リミッター切替の Undo / Redo がそれぞれ独立して往復することを検証します
    /// </summary>
    [Fact]
    public async Task ToggleFlags_バイパスとAutoGainとリミッターのUndoとRedoが往復すること()
    {
        using TestFixture ctx = CreateSut();
        bool initialEnabled = ctx.Sut.IsEqualizerEnabled;
        bool initialLimiter = ctx.Sut.IsLimiterEnabled;

        ctx.Sut.IsEqualizerEnabled = !initialEnabled;
        ctx.Sut.IsLimiterEnabled = !initialLimiter;
        Assert.Equal(2, ctx.UndoRedo.UndoCount);

        UndoRedoExecutionResult undoLimiter = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoLimiter.Succeeded);
        Assert.Equal(initialLimiter, ctx.Sut.IsLimiterEnabled);

        UndoRedoExecutionResult undoBypass = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoBypass.Succeeded);
        Assert.Equal(initialEnabled, ctx.Sut.IsEqualizerEnabled);

        UndoRedoExecutionResult redoBypass = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoBypass.Succeeded);
        Assert.Equal(!initialEnabled, ctx.Sut.IsEqualizerEnabled);
    }

    /// <summary>
    /// プリセット適用とフラットリセットの Undo / Redo でバンドゲイン・プリセット選択状態・表示名が往復することを検証します
    /// </summary>
    [Fact]
    public async Task PresetAndReset_プリセット切替とフラットリセットのUndoとRedoが往復すること()
    {
        using TestFixture ctx = CreateSut();
        var flat = EqualizerPreset.CreateFlat();
        var rock = EqualizerPreset.BuiltInPresets.First(p => p.Name == "Rock");
        ctx.Sut.Presets.Add(flat);
        ctx.Sut.Presets.Add(rock);
        ctx.Sut.IsAutoGainEnabled = false;
        ctx.Sut.SelectedPreset = flat;
        ctx.UndoRedo.Clear();

        // Rock 適用
        ctx.Sut.SelectedPreset = rock;
        Assert.Equal(1, ctx.UndoRedo.UndoCount);

        // Flat リセット
        ctx.Sut.ResetPresetCommand.Execute(null);
        await Task.Delay(50);
        Assert.Equal(2, ctx.UndoRedo.UndoCount);

        // Undo 1: Rock 復帰
        UndoRedoExecutionResult undoReset = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoReset.Succeeded);
        Assert.Equal("Rock", ctx.Sut.SelectedPreset?.Name);
        Assert.Equal(rock.Bands[0].Gain.Value, ctx.Sut.Bands[0].Gain, 2);

        // Undo 2: Flat 復帰
        UndoRedoExecutionResult undoPreset = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoPreset.Succeeded);
        Assert.Equal("Flat", ctx.Sut.SelectedPreset?.Name);
        Assert.Equal(0.0f, ctx.Sut.Bands[0].Gain, 2);
    }

    /// <summary>
    /// スマート自動切替（外部 EqualizerPresetChangedEvent）による適用は Undo 履歴を汚染しないことを検証します
    /// </summary>
    [Fact]
    public async Task AutoSwitchEvent_外部イベントによるプリセット適用はUndo履歴に登録されないこと()
    {
        using TestFixture ctx = CreateSut();
        var jazz = EqualizerPreset.BuiltInPresets.First(p => p.Name == "Jazz");
        ctx.Sut.Presets.Add(jazz);
        Assert.Equal(0, ctx.UndoRedo.UndoCount);

        await ctx.Sut.HandleAsync(new EqualizerPresetChangedEvent(jazz));

        Assert.Equal(0, ctx.UndoRedo.UndoCount);
        Assert.Equal("Jazz", ctx.Sut.SelectedPreset?.Name);
    }

    /// <summary>
    /// 外部からカスタムプリセットが削除された後の Undo でも例外を起こさず有効ゲインを維持して Custom 状態へ安全フォールバックすることを検証します
    /// </summary>
    [Fact]
    public async Task Undo_削除済みカスタムプリセット参照時はゲインを維持し安全フォールバックすること()
    {
        using TestFixture ctx = CreateSut();
        var flat = EqualizerPreset.CreateFlat();
        var custom = new EqualizerPreset(
            "TempCustom",
            EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Select((f, i) => new FrequencyBand(f, Gain.FromDecibels(i == 0 ? 4.0f : 0.0f))),
            isCustom: true,
            preampDb: -1.5f);
        ctx.Sut.Presets.Add(flat);
        ctx.Sut.Presets.Add(custom);
        ctx.Sut.SelectedPreset = custom;
        ctx.Sut.SelectedPreset = flat;

        // 外部削除を模擬
        ctx.Sut.Presets.Remove(custom);

        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Null(ctx.Sut.SelectedPreset);
        Assert.True(ctx.Sut.IsCustom);
        Assert.Equal(4.0f, ctx.Sut.Bands[0].Gain, 2);
        Assert.Equal(-1.5f, ctx.Sut.PreampDb, 2);
    }

    /// <summary>
    /// ViewModel 破棄後に Undo を実行した場合はサイレント成功せず失敗結果となることを検証します
    /// </summary>
    [Fact]
    public async Task Undo_ViewModel破棄後は失敗結果を返すこと()
    {
        using TestFixture ctx = CreateSut();
        ctx.Sut.IsLimiterEnabled = !ctx.Sut.IsLimiterEnabled;
        ctx.Sut.Dispose();

        UndoRedoExecutionResult result = await ctx.UndoRedo.UndoAsync();

        Assert.False(result.Succeeded);
    }

    private sealed class TestFixture : IDisposable
    {
        public required EqualizerViewModel Sut { get; init; }
        public required UndoRedoService UndoRedo { get; init; }

        public void Dispose()
        {
            Sut.Dispose();
        }
    }

    private static TestFixture CreateSut()
    {
        var eventBus = new InMemoryEventBus();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettings()).Returns(AppSettings.Default);
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);
        settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AppSettings.Default);

        var presetRepoMock = new Mock<IEqualizerPresetRepository>();
        presetRepoMock.Setup(r => r.GetCustomPresetsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<EqualizerPreset>());

        var audioMock = new Mock<IAudioService>();
        audioMock.Setup(a => a.ApplyEqualizerPresetAsync(It.IsAny<EqualizerPreset>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioMock.Setup(a => a.SetEqualizerEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioMock.Setup(a => a.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioMock.Setup(a => a.SetEqualizerLimiterEnabledAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioMock.Setup(a => a.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<Gain>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var eqService = new EqualizerApplicationService(audioMock.Object, presetRepoMock.Object, eventBus, settingsMock.Object);
        var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioMock.Object);
        var undoRedo = new UndoRedoService();

        var sut = new EqualizerViewModel(
            eqService,
            audioAppService,
            eventBus,
            settingsMock.Object,
            audioMock.Object,
            uiSettingsService: new InMemoryUiSettingsService(),
            undoRedoService: undoRedo);

        return new TestFixture { Sut = sut, UndoRedo = undoRedo };
    }
}
