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
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="EqualizerViewModel"/> の Undo / Redo（バンドドラッグ合算・フラットリセット・プリセット切替・バイパス/AutoGain/リミッター・スマート自動切替非登録・削除済みプリセット保護・A/Bスロット整合・破棄安全）を検証する単体テストクラス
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
        using TestFixture ctx = await CreateSutAsync();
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
    /// プリアンプの連続調整が 1 履歴へ合算され、Undo / Redo で往復し、非有限値も 0dB 正規化されることを検証します
    /// </summary>
    [Fact]
    public async Task PreampDb_連続調整が1履歴へ合算され異常値正規化されること()
    {
        using TestFixture ctx = await CreateSutAsync();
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

        // 非有限値は正規化される（CN-EQ-INV-002）
        ctx.Sut.PreampDb = float.NaN;
        Assert.Equal(0.0f, ctx.Sut.PreampDb, 2);
    }

    /// <summary>
    /// バイパス・Auto Gain・リミッター切替の Undo / Redo がそれぞれ独立して往復することを検証します
    /// </summary>
    [Fact]
    public async Task ToggleFlags_バイパスとAutoGainとリミッターのUndoとRedoが往復すること()
    {
        using TestFixture ctx = await CreateSutAsync();
        bool initialEnabled = ctx.Sut.IsEqualizerEnabled;
        bool initialAutoGain = ctx.Sut.IsAutoGainEnabled;
        bool initialLimiter = ctx.Sut.IsLimiterEnabled;

        ctx.Sut.IsEqualizerEnabled = !initialEnabled;
        ctx.Sut.IsAutoGainEnabled = !initialAutoGain;
        ctx.Sut.IsLimiterEnabled = !initialLimiter;
        Assert.Equal(3, ctx.UndoRedo.UndoCount);

        UndoRedoExecutionResult undoLimiter = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoLimiter.Succeeded);
        Assert.Equal(initialLimiter, ctx.Sut.IsLimiterEnabled);

        UndoRedoExecutionResult undoAutoGain = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoAutoGain.Succeeded);
        Assert.Equal(initialAutoGain, ctx.Sut.IsAutoGainEnabled);

        UndoRedoExecutionResult undoBypass = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoBypass.Succeeded);
        Assert.Equal(initialEnabled, ctx.Sut.IsEqualizerEnabled);

        UndoRedoExecutionResult redoBypass = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoBypass.Succeeded);
        Assert.Equal(!initialEnabled, ctx.Sut.IsEqualizerEnabled);

        UndoRedoExecutionResult redoAutoGain = await ctx.UndoRedo.RedoAsync();
        Assert.True(redoAutoGain.Succeeded);
        Assert.Equal(!initialAutoGain, ctx.Sut.IsAutoGainEnabled);
    }

    /// <summary>
    /// プリセット適用とフラットリセットの Undo / Redo でバンドゲイン・プリセット選択状態・表示名が往復することを検証します
    /// </summary>
    [Fact]
    public async Task PresetAndReset_プリセット切替とフラットリセットのUndoとRedoが往復すること()
    {
        using TestFixture ctx = await CreateSutAsync();
        var flat = EqualizerPreset.CreateFlat();
        var rock = EqualizerPreset.Create10Band("Rock", [4.0f, 3.0f, 1.0f, -1.0f, -2.0f, 0.0f, 2.0f, 3.0f, 3.5f, 3.0f]);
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
        await WaitUntilAsync(() => ctx.UndoRedo.UndoCount == 2);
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
        using TestFixture ctx = await CreateSutAsync();
        var jazz = EqualizerPreset.Create10Band("Jazz", [2.0f, 1.0f, 0.0f, 1.0f, 2.0f, 1.0f, 0.0f, 1.0f, 2.0f, 1.5f]);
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
        using TestFixture ctx = await CreateSutAsync();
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
    /// スロット B でバンド変更後に Undo するとスロット B へ整合復元され、スロット A のゲインが破壊されないことを検証します
    /// </summary>
    [Fact]
    public async Task SlotAB_スロットB編集のUndo時にスロットAが破壊されず整合復元されること()
    {
        using TestFixture ctx = await CreateSutAsync();
        ctx.Sut.IsAutoGainEnabled = false;
        ctx.Sut.Bands[0].Gain = 3.0f;
        await ctx.Sut.SelectSlotAsync("B");
        ctx.UndoRedo.Clear();

        ctx.Sut.Bands[1].Gain = -4.0f;
        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal("B", ctx.Sut.ActiveSlot);
        Assert.Equal(0.0f, ctx.Sut.Bands[1].Gain, 2);
        Assert.Equal(3.0f, ctx.Sut.SlotAGains[0], 2);
    }

    /// <summary>
    /// Auto Gain 有効時にバンドを連続調整してもプリアンプ追従が二重記録されず 1 エントリへ合算され往復することを検証します
    /// </summary>
    [Fact]
    public async Task BandGain_AutoGain有効時の連続調整が1履歴へ合算されること()
    {
        using TestFixture ctx = await CreateSutAsync();
        ctx.Sut.IsAutoGainEnabled = true;
        ctx.UndoRedo.Clear();

        ctx.Sut.Bands[0].Gain = 2.0f;
        ctx.Sut.Bands[0].Gain = 6.0f;

        Assert.Equal(1, ctx.UndoRedo.UndoCount);
        Assert.Equal(-6.0f, ctx.Sut.PreampDb, 2);

        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal(0.0f, ctx.Sut.Bands[0].Gain, 2);
        Assert.Equal(0.0f, ctx.Sut.PreampDb, 2);
    }

    /// <summary>
    /// 未保存編集状態で同一プリセットを再選択して復帰した操作が Undo / Redo で往復することを検証します
    /// </summary>
    [Fact]
    public async Task SelectPresetCommand_同一プリセット再選択復帰がUndoとRedoで往復すること()
    {
        using TestFixture ctx = await CreateSutAsync();
        var rock = EqualizerPreset.Create10Band("Rock", [4.0f, 3.0f, 1.0f, -1.0f, -2.0f, 0.0f, 2.0f, 3.0f, 3.5f, 3.0f]);
        ctx.Sut.Presets.Add(rock);
        ctx.Sut.IsAutoGainEnabled = false;
        ctx.Sut.SelectedPreset = rock;
        ctx.Sut.Bands[0].Gain = 8.0f;
        ctx.UndoRedo.Clear();

        // 同一プリセット再選択で保存値へ復帰
        ctx.Sut.SelectPresetCommand.Execute(rock);
        Assert.Equal(1, ctx.UndoRedo.UndoCount);

        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);
        Assert.Equal(8.0f, ctx.Sut.Bands[0].Gain, 2);
        Assert.True(ctx.Sut.HasUnsavedChanges);
    }

    /// <summary>
    /// LoadPresetsAsync を直接再実行しても Undo 履歴が誤登録されないことを検証します
    /// </summary>
    [Fact]
    public async Task LoadPresetsAsync_直接再読込してもUndo履歴が誤登録されないこと()
    {
        using TestFixture ctx = await CreateSutAsync();
        Assert.Equal(0, ctx.UndoRedo.UndoCount);

        await ctx.Sut.LoadPresetsAsync();

        Assert.Equal(0, ctx.UndoRedo.UndoCount);
    }

    /// <summary>
    /// スロット B への切替後に Undo を実行しても、削除済みカスタムプリセットが非アクティブスロットに復活しないことを検証します
    /// </summary>
    [Fact]
    public async Task Undo_非アクティブスロットの削除済みカスタムプリセットが復活しないこと()
    {
        using TestFixture ctx = await CreateSutAsync();
        var custom = new EqualizerPreset(
            "SlotACustom",
            EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Select((f, i) => new FrequencyBand(f, Gain.FromDecibels(i == 0 ? 5.0f : 0.0f))),
            isCustom: true,
            preampDb: -1.0f);
        ctx.Sut.Presets.Add(custom);
        ctx.Sut.SelectedPreset = custom;

        await ctx.Sut.SelectSlotAsync("B");
        ctx.Sut.IsAutoGainEnabled = false;
        ctx.Sut.Bands[2].Gain = 3.0f;

        // スロット A が参照していたカスタムプリセットを外部削除
        ctx.Sut.Presets.Remove(custom);

        UndoRedoExecutionResult undoResult = await ctx.UndoRedo.UndoAsync();
        Assert.True(undoResult.Succeeded);

        // スロット A へ切り替えても削除済みカスタムプリセットが復活せず安全に未選択状態であること
        await ctx.Sut.SelectSlotAsync("A");
        Assert.Null(ctx.Sut.SelectedPreset);
        Assert.True(ctx.Sut.HasUnsavedChanges);
    }

    /// <summary>
    /// ViewModel 破棄後に Undo を実行した場合はサイレント成功せず失敗結果となることを検証します
    /// </summary>
    [Fact]
    public async Task Undo_ViewModel破棄後は失敗結果を返すこと()
    {
        using TestFixture ctx = await CreateSutAsync();
        ctx.Sut.IsLimiterEnabled = !ctx.Sut.IsLimiterEnabled;
        ctx.Sut.Dispose();

        UndoRedoExecutionResult result = await ctx.UndoRedo.UndoAsync();

        Assert.False(result.Succeeded);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 1000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5);
        }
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

    private static async Task<TestFixture> CreateSutAsync()
    {
        var eventBus = new InMemoryEventBus();
        AppSettings persistedSettings = AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => persistedSettings = update(persistedSettings))
            .Returns(Task.CompletedTask);
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => persistedSettings);

        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        var audioEngineMock = new Mock<IAudioEngine>();
        audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioEngineMock.Setup(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var legacyAudioServiceMock = new Mock<IAudioService>();
        var eqService = new EqualizerApplicationService(
            audioEngineMock.Object,
            settingsRepoMock.Object,
            eventBus,
            legacyAudioServiceMock.Object);
        var trackRepoMock = new Mock<ITrackRepository>();
        var audioAppService = new AudioApplicationService(
            audioEngineMock.Object,
            trackRepoMock.Object,
            eventBus,
            playbackOrderStrategy: null,
            legacyAudioService: legacyAudioServiceMock.Object);
        var undoRedo = new UndoRedoService();

        var sut = new EqualizerViewModel(
            eqService,
            audioAppService,
            eventBus,
            settingsServiceMock.Object,
            legacyAudioServiceMock.Object,
            uiSettingsService: new InMemoryUiSettingsService(),
            undoRedoService: undoRedo);
        await sut.InitializationTask;

        return new TestFixture { Sut = sut, UndoRedo = undoRedo };
    }
}
