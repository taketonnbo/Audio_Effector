using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// EqualizerApplicationServiceのイコライザー適用、バンドゲイン調整、カスタムプリセット永続化、イベント発行を検証するテストクラス
/// </summary>
public sealed class EqualizerApplicationServiceTests
{
    private static EqualizerPreset CreateSamplePreset(string name = "MyPreset", bool isCustom = true)
    {
        var bands = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES
            .Select(f => new FrequencyBand(f, Gain.FromDecibels(2.0f)))
            .ToList();
        return new EqualizerPreset(name, bands, isCustom);
    }

    /// <summary>
    /// コンストラクタ引数にnullを指定した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void コンストラクタ_必須引数null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new EqualizerApplicationService(null!, mockSettings.Object, mockEventBus.Object));
        Assert.Throws<ArgumentNullException>(() => new EqualizerApplicationService(mockEngine.Object, null!, mockEventBus.Object));
        Assert.Throws<ArgumentNullException>(() => new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, null!));
    }

    /// <summary>
    /// ApplyPresetAsync呼び出し時、オーディオエンジンへ全バンドゲインが設定され、EqualizerPresetChangedEventが発行されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ApplyPresetAsync_プリセット適用_DSPエンジンへ全ゲインが設定されEqualizerPresetChangedEventが発行されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);

        var preset = CreateSamplePreset("RockDrive");

        // Act
        await sut.ApplyPresetAsync(preset);

        // Assert
        Assert.Equal(preset, sut.CurrentPreset);
        mockEngine.Verify(e => e.SetEqualizerAllGainsAsync(It.Is<float[]>(g => g.Length == 10 && g.All(v => Math.Abs(v - 2.0f) < 0.01f)), It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<EqualizerPresetChangedEvent>(ev => ev.Preset == preset), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// ApplyPresetAsyncにnullを指定した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ApplyPresetAsync_nullプリセット指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.ApplyPresetAsync(null!));
    }

    /// <summary>
    /// ApplyPresetAsync 後に UpdateBandGainAsync を呼び出しても、元のプリセットインスタンスのバンドゲインが破壊されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task UpdateBandGainAsync_プリセット適用後にゲイン変更_元プリセットインスタンスが変更されないこと()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);
        var originalPreset = EqualizerPreset.Create10Band("Rock", [4, 3, 2, 0, -1, 0, 2, 3, 4, 4], isCustom: false);
        await sut.ApplyPresetAsync(originalPreset);

        // Act
        await sut.UpdateBandGainAsync(0, Gain.FromDecibels(-5.0f));

        // Assert
        Assert.Equal(4.0f, originalPreset.Bands[0].Gain.Value, 3);
        Assert.Equal(-5.0f, sut.CurrentPreset.Bands[0].Gain.Value, 3);
    }

    /// <summary>
    /// UpdateBandGainAsync呼び出し時、オーディオエンジンへ単一バンドのゲインが設定され、EqualizerPresetChangedEventが発行されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task UpdateBandGainAsync_特定バンドゲイン変更_DSPエンジンへ単一ゲインが設定されイベントが発行されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);

        var gain = Gain.FromDecibels(4.5f);

        // Act
        await sut.UpdateBandGainAsync(2, gain);

        // Assert
        Assert.Equal(4.5f, sut.CurrentPreset.Bands[2].Gain.Value);
        mockEngine.Verify(e => e.SetEqualizerBandGainAsync(2, 4.5f, It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.IsAny<EqualizerPresetChangedEvent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// GetPresetsAsync呼び出し時、9つの標準プリセットと設定リポジトリから取得したカスタムプリセットが結合されて返るかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task GetPresetsAsync_呼び出し時_標準9プリセットとリポジトリのカスタムプリセットが結合されて返ること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();

        string customJson = """
            [
              {
                "Name": "CustomBass",
                "GainsDb": [5, 4, 3, 2, 1, 0, 0, 0, 0, 0]
              }
            ]
            """;
        mockSettings.Setup(r => r.GetValueAsync("Equalizer_CustomPresets", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customJson);

        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);

        // Act
        var presets = await sut.GetPresetsAsync();

        // Assert
        Assert.Equal(10, presets.Count); // 9標準 + 1カスタム
        Assert.Contains(presets, p => p.Name == "Flat");
        Assert.Contains(presets, p => p.Name == "Rock");
        Assert.Contains(presets, p => p.Name == "CustomBass" && p.IsCustom);
    }

    /// <summary>同じ設定ストアを共有する2サービスの並行保存・削除で別名のプリセットが残ることを検証します</summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task カスタムプリセット_別インスタンスの並行保存と削除で他の名前の変更が残る()
    {
        // Arrange
        var sharedStore = new SharedInMemorySettingsStore();
        var firstRepo = new InMemorySettingsRepository(sharedStore);
        var secondRepo = new InMemorySettingsRepository(sharedStore);
        var first = new EqualizerApplicationService(Mock.Of<IAudioEngine>(), firstRepo, new InMemoryEventBus());
        var second = new EqualizerApplicationService(Mock.Of<IAudioEngine>(), secondRepo, new InMemoryEventBus());

        // Act
        await Task.WhenAll(first.SaveCustomPresetAsync(CreateSamplePreset("A")), second.SaveCustomPresetAsync(CreateSamplePreset("B")));
        var both = await first.GetPresetsAsync();
        var deletion = second.DeleteCustomPresetAsync("a");
        await Task.WhenAll(deletion, first.SaveCustomPresetAsync(CreateSamplePreset("C")));

        // Assert
        Assert.Equal(new[] { "A", "B" }, both.Where(p => p.IsCustom).Select(p => p.Name).OrderBy(n => n));
        Assert.True(await deletion);
        Assert.False(await second.DeleteCustomPresetAsync("a"));
        var remaining = await second.GetPresetsAsync();
        Assert.Equal(new[] { "B", "C" }, remaining.Where(p => p.IsCustom).Select(p => p.Name).OrderBy(n => n));
    }

    /// <summary>
    /// 新規カスタムプリセットをSaveCustomPresetAsyncで保存した際、リポジトリへJSONシリアライズされて保存されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveCustomPresetAsync_新規カスタムプリセット_リポジトリへJSONシリアライズして保存されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();

        var readSaved = CapturePresetUpdates(mockSettings, null);

        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);
        var custom = CreateSamplePreset("MyStudio");

        // Act
        await sut.SaveCustomPresetAsync(custom);

        // Assert
        Assert.Contains("MyStudio", readSaved());
    }

    /// <summary>
    /// 既存の同名カスタムプリセットが存在する場合、SaveCustomPresetAsyncで上書き保存されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveCustomPresetAsync_既存同名カスタムプリセット_上書き更新されて保存されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();

        string existingJson = """
            [
              {
                "Name": "MyStudio",
                "GainsDb": [1, 1, 1, 1, 1, 1, 1, 1, 1, 1]
              }
            ]
            """;
        var readSaved = CapturePresetUpdates(mockSettings, existingJson);

        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);
        var updated = CreateSamplePreset("MyStudio"); // 全ゲイン 2.0f

        // Act
        await sut.SaveCustomPresetAsync(updated);

        // Assert
        using var document = JsonDocument.Parse(readSaved()!);
        var stored = Assert.Single(document.RootElement.EnumerateArray());
        Assert.Equal("MyStudio", stored.GetProperty("Name").GetString());
        Assert.All(stored.GetProperty("GainsDb").EnumerateArray(), gain => Assert.Equal(2f, gain.GetSingle()));
    }

    /// <summary>
    /// 登録済みのカスタムプリセットをDeleteCustomPresetAsyncで削除した際、リポジトリが更新されtrueが返るかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteCustomPresetAsync_存在するプリセット名_リポジトリから削除されtrueを返すこと()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();

        string existingJson = """
            [
              {
                "Name": "ToDelete",
                "GainsDb": [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]
              }
            ]
            """;
        var readSaved = CapturePresetUpdates(mockSettings, existingJson);

        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);

        // Act
        bool result = await sut.DeleteCustomPresetAsync("ToDelete");

        // Assert
        Assert.True(result);
        Assert.Equal("[]", readSaved());
    }

    /// <summary>
    /// IDataDirectoryProvider が注入された場合、カスタムプリセットが presets.json へ保存され、データディレクトリ切替後に新フォルダのプリセットが読み込まれることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task DataDirectoryProvider連携時_presetsJsonへ保存されディレクトリ切替で動的追従すること()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_EqDir_{Guid.NewGuid():N}");
        string dirA = System.IO.Path.Combine(tempRoot, "DirA");
        string dirB = System.IO.Path.Combine(tempRoot, "DirB");
        try
        {
            var provider = new DataDirectoryProvider(dirA);
            var mockEngine = new Mock<IAudioEngine>();
            var mockSettings = new Mock<ISettingsRepository>();
            var mockEventBus = new Mock<IEventBus>();
            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettings.Object,
                mockEventBus.Object,
                legacyAudioService: null,
                dataDirectoryProvider: provider);

            // Act
            await sut.SaveCustomPresetAsync(CreateSamplePreset("PresetInA"));
            var presetsInA = await sut.GetPresetsAsync();

            provider.UpdateDataDirectory(dirB);
            var presetsInBEmpty = await sut.GetPresetsAsync();
            await sut.SaveCustomPresetAsync(CreateSamplePreset("PresetInB"));
            var presetsInB = await sut.GetPresetsAsync();

            // Assert
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dirA, "presets.json")));
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dirB, "presets.json")));
            Assert.Contains(presetsInA, p => p.IsCustom && p.Name == "PresetInA");
            Assert.DoesNotContain(presetsInBEmpty, p => p.IsCustom);
            Assert.Contains(presetsInB, p => p.IsCustom && p.Name == "PresetInB");
            Assert.DoesNotContain(presetsInB, p => p.IsCustom && p.Name == "PresetInA");
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// settings.json 側に旧カスタムプリセットが残っている状態で空のカスタムディレクトリへ切り替えても、
    /// 旧プリセットが読み込まれず、新規保存時にも混入しないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task カスタムディレクトリ切替時_旧settingsJsonのカスタムプリセットが復活または混入しないこと()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_EqCustom_{Guid.NewGuid():N}");
        string customDir = System.IO.Path.Combine(tempRoot, "EmptyCustom");
        try
        {
            var provider = new DataDirectoryProvider(customDir);
            var mockEngine = new Mock<IAudioEngine>();
            var mockSettings = new Mock<ISettingsRepository>();
            mockSettings.Setup(r => r.GetValueAsync("Equalizer_CustomPresets", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync("[{\"Name\":\"LegacyGhost\",\"GainsDb\":[1,1,1,1,1,1,1,1,1,1]}]");
            var mockEventBus = new Mock<IEventBus>();

            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettings.Object,
                mockEventBus.Object,
                legacyAudioService: null,
                dataDirectoryProvider: provider);

            // Act
            var initialPresets = await sut.GetPresetsAsync();
            await sut.SaveCustomPresetAsync(CreateSamplePreset("FreshCustom"));
            var afterSavePresets = await sut.GetPresetsAsync();

            // Assert
            Assert.DoesNotContain(initialPresets, p => p.IsCustom);
            Assert.DoesNotContain(afterSavePresets, p => p.Name == "LegacyGhost");
            Assert.Single(afterSavePresets, p => p.IsCustom && p.Name == "FreshCustom");
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 既定ディレクトリで presets.json が未作成かつ旧 settings.json にカスタムプリセットが存在する場合、
    /// 初回読み込み時に presets.json へ自動移行され旧キーが削除されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task 既定ディレクトリ初回読込時_旧settingsJsonのカスタムプリセットがpresetsJsonへ移行され旧キーが削除されること()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_EqDefault_{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempRoot);
        try
        {
            var providerMock = new Mock<IDataDirectoryProvider>();
            providerMock.SetupGet(p => p.IsCustomDirectory).Returns(false);
            providerMock.SetupGet(p => p.DataDirectory).Returns(tempRoot);
            providerMock.Setup(p => p.GetFilePath("presets.json")).Returns(System.IO.Path.Combine(tempRoot, "presets.json"));

            var mockEngine = new Mock<IAudioEngine>();
            var mockSettings = new Mock<ISettingsRepository>();
            mockSettings.Setup(r => r.GetValueAsync("Equalizer_CustomPresets", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync("[{\"Name\":\"MigratedPreset\",\"GainsDb\":[2,2,2,2,2,2,2,2,2,2]}]");
            var mockEventBus = new Mock<IEventBus>();

            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettings.Object,
                mockEventBus.Object,
                legacyAudioService: null,
                dataDirectoryProvider: providerMock.Object);

            // Act
            var presets = await sut.GetPresetsAsync();

            // Assert
            Assert.Contains(presets, p => p.IsCustom && p.Name == "MigratedPreset");
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(tempRoot, "presets.json")));
            mockSettings.Verify(r => r.RemoveAsync("Equalizer_CustomPresets", It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// CalculateAutoGainPreampDb が全バンドの最大正ゲインに応じて -maxGain を算出し、負ゲインのみの場合は 0dB を返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void CalculateAutoGainPreampDb_各種バンドゲイン指定時_最大正ブーストに応じた減衰値を返すこと()
    {
        // Arrange & Act
        float boosted = EqualizerSettings.CalculateAutoGainPreampDb([-2.0f, 3.5f, 6.0f, 1.0f]);
        float cutOnly = EqualizerSettings.CalculateAutoGainPreampDb([-4.0f, -2.0f, 0.0f]);
        float clamped = EqualizerSettings.CalculateAutoGainPreampDb([15.0f, float.NaN, float.PositiveInfinity]);

        // Assert
        Assert.Equal(-6.0f, boosted, 3);
        Assert.Equal(0.0f, cutOnly, 3);
        Assert.Equal(-12.0f, clamped, 3);
    }

    /// <summary>
    /// SetEnabledAsync・SetPreampAsync・SetLimiterEnabledAsync が IAudioEngine およびレガシーオーディオサービスへ状態を伝播することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task バイパスプリアンプおよびリミッター更新_オーディオエンジンとレガシーサービスへ伝播すること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var mockLegacy = new Mock<IAudioService>();
        mockEngine.Setup(e => e.GetEqualizerPeakLevel()).Returns(0.45f);
        mockLegacy.Setup(s => s.GetEqualizerPeakLevel()).Returns(0.72f);

        var sut = new EqualizerApplicationService(
            mockEngine.Object,
            mockSettings.Object,
            mockEventBus.Object,
            mockLegacy.Object);

        // Act
        await sut.SetEnabledAsync(false);
        float appliedPreamp = await sut.SetPreampAsync(-4.5f);
        await sut.SetLimiterEnabledAsync(false);
        float peak = sut.GetOutputPeakLevel();

        // Assert
        Assert.False(sut.IsEnabled);
        Assert.Equal(-4.5f, appliedPreamp, 3);
        Assert.Equal(-4.5f, sut.PreampDb, 3);
        Assert.False(sut.IsLimiterEnabled);
        Assert.Equal(0.72f, peak, 3);
        mockEngine.Verify(e => e.SetEqualizerEnabledAsync(false, It.IsAny<CancellationToken>()), Times.Once);
        mockEngine.Verify(e => e.SetEqualizerPreampAsync(-4.5f, It.IsAny<CancellationToken>()), Times.Once);
        mockEngine.Verify(e => e.SetEqualizerLimiterEnabledAsync(false, It.IsAny<CancellationToken>()), Times.Once);
        mockLegacy.Verify(s => s.SetEqualizerEnabled(false), Times.Once);
        mockLegacy.Verify(s => s.SetEqualizerPreamp(-4.5f), Times.Once);
        mockLegacy.Verify(s => s.SetEqualizerLimiterEnabled(false), Times.Once);
    }

    /// <summary>
    /// JSON エクスポート・インポート往復時に同名プリセットが存在する場合は連番リネームで安全に保存されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task JSONエクスポートおよびインポート_同名プリセット存在時に連番リネームで保存されること()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_EqTransfer_{Guid.NewGuid():N}");
        string exportPath = System.IO.Path.Combine(tempRoot, "export.json");
        try
        {
            var provider = new DataDirectoryProvider(tempRoot);
            var mockEngine = new Mock<IAudioEngine>();
            var mockSettings = new Mock<ISettingsRepository>();
            var mockEventBus = new Mock<IEventBus>();
            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettings.Object,
                mockEventBus.Object,
                legacyAudioService: null,
                dataDirectoryProvider: provider);

            var original = CreateSamplePreset("MyExport");
            await sut.SaveCustomPresetAsync(original);

            // Act
            var exportResult = await sut.ExportPresetToJsonAsync(original, exportPath, preampDb: -2.0f);
            var importResult = await sut.ImportPresetsFromJsonAsync(exportPath, overwriteExisting: false);
            var allPresets = await sut.GetPresetsAsync();

            // Assert
            Assert.True(exportResult.IsSuccess);
            Assert.True(importResult.IsSuccess);
            Assert.Single(importResult.Value!);
            Assert.Equal("MyExport (2)", importResult.Value![0].Preset.Name);
            Assert.NotEqual(original.Id, importResult.Value[0].Preset.Id);
            Assert.Equal(-2.0f, importResult.Value[0].PreampDb!.Value, 3);
            Assert.Contains(allPresets, p => p.IsCustom && p.Name == "MyExport" && p.Id == original.Id);
            Assert.Contains(allPresets, p => p.IsCustom && p.Name == "MyExport (2)" && p.Id == importResult.Value[0].Preset.Id);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// カスタムプリセットの保存・再読込およびリネーム後の再保存で EqualizerPresetId が永続化・維持され、同一 ID エントリが重複しないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task SaveCustomPresetAsync_保存とリネーム再保存時_EqualizerPresetIdが維持され重複しないこと()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_EqId_{Guid.NewGuid():N}");
        try
        {
            var provider = new DataDirectoryProvider(tempRoot);
            var mockEngine = new Mock<IAudioEngine>();
            var mockSettings = new Mock<ISettingsRepository>();
            var mockEventBus = new Mock<IEventBus>();
            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettings.Object,
                mockEventBus.Object,
                legacyAudioService: null,
                dataDirectoryProvider: provider);

            var preset = CreateSamplePreset("OriginalName");
            var originalId = preset.Id;

            // Act
            await sut.SaveCustomPresetAsync(preset);
            var loadedFirst = (await sut.GetPresetsAsync()).Single(p => p.IsCustom);

            loadedFirst.Rename("RenamedPreset");
            await sut.SaveCustomPresetAsync(loadedFirst);
            var loadedAfterRename = (await sut.GetPresetsAsync()).Where(p => p.IsCustom).ToList();

            // Assert
            Assert.Equal(originalId, loadedFirst.Id);
            Assert.Single(loadedAfterRename);
            Assert.Equal(originalId, loadedAfterRename[0].Id);
            Assert.Equal("RenamedPreset", loadedAfterRename[0].Name);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 起動直後の CurrentPreset が GetPresetsAsync で返却される標準 Flat プリセットと同一の EqualizerPresetId を持つことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task CurrentPreset_初期状態_標準Flatプリセットと同一Idを持つこと()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);

        // Act
        var presets = await sut.GetPresetsAsync();
        var builtInFlat = presets.Single(p => !p.IsCustom && p.Name == "Flat");

        // Assert
        Assert.Equal(builtInFlat.Id, sut.CurrentPreset.Id);
        Assert.Equal(builtInFlat, sut.CurrentPreset);
    }

    /// <summary>
    /// overwriteExisting: true でインポートした際、組み込みプリセット ID の流用や別名カスタムプリセットの上書き消滅・同名重複が発生しないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportPresetsFromJsonAsync_上書き有効で組み込みIDおよび別名ID衝突時_新規ID採番され既存プリセットを破壊しないこと()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_EqIdConflict_{Guid.NewGuid():N}");
        string importPath = System.IO.Path.Combine(tempRoot, "conflict_import.json");
        try
        {
            System.IO.Directory.CreateDirectory(tempRoot);
            var provider = new DataDirectoryProvider(tempRoot);
            var mockEngine = new Mock<IAudioEngine>();
            var mockSettings = new Mock<ISettingsRepository>();
            var mockEventBus = new Mock<IEventBus>();
            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettings.Object,
                mockEventBus.Object,
                legacyAudioService: null,
                dataDirectoryProvider: provider);

            var presetA = CreateSamplePreset("PresetA");
            var presetB = CreateSamplePreset("PresetB");
            await sut.SaveCustomPresetAsync(presetA);
            await sut.SaveCustomPresetAsync(presetB);

            var builtInFlat = (await sut.GetPresetsAsync()).Single(p => !p.IsCustom && p.Name == "Flat");

            // 1) 組み込み Flat の ID を持つ別名エントリ
            // 2) 既存 PresetA と同名だが別名 PresetB の ID を持つエントリ
            // 3) 新規名 PresetC だが別名 PresetB の ID を持つエントリ
            string json = $$"""
            {
              "Version": 1,
              "Presets": [
                {
                  "Id": "{{builtInFlat.Id}}",
                  "Name": "MyFlat",
                  "GainsDb": [1, 0, 0, 0, 0, 0, 0, 0, 0, 1]
                },
                {
                  "Id": "{{presetB.Id}}",
                  "Name": "PresetA",
                  "GainsDb": [2, 0, 0, 0, 0, 0, 0, 0, 0, 2]
                },
                {
                  "Id": "{{presetB.Id}}",
                  "Name": "PresetC",
                  "GainsDb": [3, 0, 0, 0, 0, 0, 0, 0, 0, 3]
                }
              ]
            }
            """;
            await System.IO.File.WriteAllTextAsync(importPath, json);

            // Act
            var importResult = await sut.ImportPresetsFromJsonAsync(importPath, overwriteExisting: true);
            var allPresets = await sut.GetPresetsAsync();
            var customPresets = allPresets.Where(p => p.IsCustom).ToList();

            // Assert
            Assert.True(importResult.IsSuccess);
            Assert.Equal(3, importResult.Value!.Count);

            // 全プリセットで ID 重複がないこと（組み込み含む）
            Assert.Equal(allPresets.Count, allPresets.Select(p => p.Id).Distinct().Count());

            // 組み込み Flat の ID が MyFlat に流用されていないこと
            var myFlat = Assert.Single(customPresets, p => p.Name == "MyFlat");
            Assert.NotEqual(builtInFlat.Id, myFlat.Id);

            // PresetB が上書き消滅せず元の ID を維持していること
            var preservedB = Assert.Single(customPresets, p => p.Name == "PresetB");
            Assert.Equal(presetB.Id, preservedB.Id);

            // PresetA が重複せず 1 件だけ存在し、新ゲインが反映されていること
            var updatedA = Assert.Single(customPresets, p => p.Name == "PresetA");
            Assert.NotEqual(presetB.Id, updatedA.Id);
            Assert.Equal(2.0f, updatedA.Bands[0].Gain.Value);

            // PresetC が PresetB とは別の ID で新規作成されていること
            var importedC = Assert.Single(customPresets, p => p.Name == "PresetC");
            Assert.NotEqual(presetB.Id, importedC.Id);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// ImportAutoEqProfileAsync で AutoEQ テキストを取り込むとカスタムプリセット保存・即時適用・プリアンプ反映が行われることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportAutoEqProfileAsync_正常テキスト入力時_保存およびDSP即時適用が行われること()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_AutoEq_{Guid.NewGuid():N}");
        try
        {
            var provider = new DataDirectoryProvider(tempRoot);
            var mockEngine = new Mock<IAudioEngine>();
            var mockSettings = new Mock<ISettingsRepository>();
            var mockEventBus = new Mock<IEventBus>();
            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettings.Object,
                mockEventBus.Object,
                legacyAudioService: null,
                dataDirectoryProvider: provider);

            const string autoEqText = """
                Preamp: -3.5 dB
                Filter 1: ON PK Fc 1000 Hz Gain 4.0 dB Q 1.0
                """;

            // Act
            var result = await sut.ImportAutoEqProfileAsync(autoEqText, "Sony WH-1000XM5");

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal("Sony WH-1000XM5", sut.CurrentPreset.Name);
            Assert.Equal(-3.5f, sut.PreampDb, 3);
            mockEngine.Verify(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Once);
            mockEngine.Verify(e => e.SetEqualizerPreampAsync(-3.5f, It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// overwriteExisting が true でも標準プリセット名（Rock）と衝突した場合は連番リネームされることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportAutoEqProfileAsync_標準プリセット同名かつ上書き指定時_連番リネームされること()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_BuiltInGuard_{Guid.NewGuid():N}");
        try
        {
            var provider = new DataDirectoryProvider(tempRoot);
            var sut = new EqualizerApplicationService(
                Mock.Of<IAudioEngine>(),
                Mock.Of<ISettingsRepository>(),
                Mock.Of<IEventBus>(),
                legacyAudioService: null,
                dataDirectoryProvider: provider);

            const string autoEqText = "Filter 1: ON PK Fc 1000 Hz Gain 2.0 dB Q 1.0";

            // Act
            var result = await sut.ImportAutoEqProfileAsync(autoEqText, "Rock", overwriteExisting: true);

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal("Rock (2)", result.Value.Preset.Name);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 組み込み 9 プリセット名または非カスタムプリセットを SaveCustomPresetAsync へ渡した場合、
    /// InvalidOperationException で拒否されることを検証します（CN-EQ-INV-001）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("Flat")]
    [InlineData("Rock")]
    [InlineData("Pop")]
    [InlineData("Jazz")]
    [InlineData("Classic")]
    [InlineData("Club")]
    [InlineData("Vocal")]
    [InlineData("Treble Boost")]
    [InlineData("Bass Boost")]
    [InlineData("rock")]
    public async Task SaveCustomPresetAsync_組み込み9プリセット名_InvalidOperationExceptionをスローすること(string builtInName)
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);
        var preset = CreateSamplePreset(builtInName, isCustom: true);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SaveCustomPresetAsync(preset));
        mockSettings.Verify(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// IsCustom = false のプリセットを SaveCustomPresetAsync へ渡した場合、InvalidOperationException をスローすることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveCustomPresetAsync_非カスタムプリセット_InvalidOperationExceptionをスローすること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockSettings = new Mock<ISettingsRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new EqualizerApplicationService(mockEngine.Object, mockSettings.Object, mockEventBus.Object);
        var nonCustomPreset = CreateSamplePreset("NotBuiltInButNotCustom", isCustom: false);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SaveCustomPresetAsync(nonCustomPreset));
    }

    /// <summary>
    /// RenameCustomPresetAsync でカスタムプリセットを正常リネームした場合、
    /// presets.json 永続化・現在プリセット名・自動切替ルール参照名・LastUsedEffectPreset がすべて追従更新されることを検証します（CN-EQ-009）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RenameCustomPresetAsync_正常リネーム_永続化と自動切替ルールおよびLastUsedEffectPresetが追従更新されること()
    {
        // Arrange
        string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_EqRename_{Guid.NewGuid():N}");
        try
        {
            var provider = new DataDirectoryProvider(tempRoot);
            var mockEngine = new Mock<IAudioEngine>();
            var mockSettingsRepo = new Mock<ISettingsRepository>();
            var mockEventBus = new Mock<IEventBus>();
            var mockSettingsService = new Mock<ISettingsService>();

            AppSettings storedSettings = AppSettings.Default.WithEqualizer(eq => eq
                .WithLastUsedEffectPreset("Late Night")
                .WithTagPresetMappings(new Dictionary<string, string> { ["chill"] = "Late Night", ["gym"] = "Rock" })
                .WithGenrePresetMappings(new Dictionary<string, string> { ["Jazz"] = "late night" })
                .WithDevicePresetMappings(new Dictionary<string, string> { ["Headphones"] = "Late Night" }));

            mockSettingsService.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => storedSettings);
            mockSettingsService.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
                .Returns(Task.CompletedTask);

            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                mockSettingsRepo.Object,
                mockEventBus.Object,
                dataDirectoryProvider: provider,
                settingsService: mockSettingsService.Object);

            var original = CreateSamplePreset("Late Night", isCustom: true);
            await sut.SaveCustomPresetAsync(original);
            await sut.ApplyPresetAsync(original);

            // Act
            Result<EqualizerPreset> result = await sut.RenameCustomPresetAsync("Late Night", "  Midnight Warm  ");

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal("Midnight Warm", result.Value.Name);
            Assert.Equal(original.Id, result.Value.Id);
            Assert.Equal("Midnight Warm", sut.CurrentPreset.Name);

            IReadOnlyList<EqualizerPreset> reloaded = await sut.GetPresetsAsync();
            Assert.DoesNotContain(reloaded, p => p.Name == "Late Night");
            EqualizerPreset persisted = Assert.Single(reloaded, p => p.IsCustom && p.Name == "Midnight Warm");
            Assert.Equal(original.Id, persisted.Id);
            Assert.All(persisted.Bands, b => Assert.Equal(2.0f, b.Gain.Value));

            Assert.Equal("Midnight Warm", storedSettings.Equalizer.LastUsedEffectPreset);
            Assert.Equal("Midnight Warm", storedSettings.Equalizer.TagPresetMappings["chill"]);
            Assert.Equal("Rock", storedSettings.Equalizer.TagPresetMappings["gym"]);
            Assert.Equal("Midnight Warm", storedSettings.Equalizer.GenrePresetMappings["Jazz"]);
            Assert.Equal("Midnight Warm", storedSettings.Equalizer.DevicePresetMappings["Headphones"]);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// RenameCustomPresetAsync で空名称・組み込み名・既存カスタム重複名・未存在プリセットを指定した場合に失敗 Result を返し、
    /// 既存のカスタムプリセットが破壊されないことを検証します（CN-EQ-INV-001, CN-EQ-INV-006）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task RenameCustomPresetAsync_不正条件指定時_失敗Resultを返し既存データを破壊しないこと()
    {
        // Arrange
        var sharedStore = new SharedInMemorySettingsStore();
        var repo = new InMemorySettingsRepository(sharedStore);
        var sut = new EqualizerApplicationService(Mock.Of<IAudioEngine>(), repo, new InMemoryEventBus());
        await sut.SaveCustomPresetAsync(CreateSamplePreset("Custom A"));
        await sut.SaveCustomPresetAsync(CreateSamplePreset("Custom B"));

        // Act & Assert: 空名称
        Result<EqualizerPreset> emptyResult = await sut.RenameCustomPresetAsync("Custom A", "   ");
        Assert.False(emptyResult.IsSuccess);

        // Act & Assert: 組み込みプリセット自身のリネーム禁止
        Result<EqualizerPreset> builtInSourceResult = await sut.RenameCustomPresetAsync("Rock", "My Rock");
        Assert.False(builtInSourceResult.IsSuccess);

        // Act & Assert: 組み込みプリセット名への変更禁止
        Result<EqualizerPreset> builtInTargetResult = await sut.RenameCustomPresetAsync("Custom A", "jazz");
        Assert.False(builtInTargetResult.IsSuccess);

        // Act & Assert: 他カスタムプリセットとの重複禁止
        Result<EqualizerPreset> duplicateResult = await sut.RenameCustomPresetAsync("Custom A", "custom b");
        Assert.False(duplicateResult.IsSuccess);

        // Act & Assert: 存在しないカスタムプリセット
        Result<EqualizerPreset> notFoundResult = await sut.RenameCustomPresetAsync("NonExistent", "NewName");
        Assert.False(notFoundResult.IsSuccess);

        // 既存プリセットが破壊されていないこと
        IReadOnlyList<EqualizerPreset> presets = await sut.GetPresetsAsync();
        Assert.Equal(new[] { "Custom A", "Custom B" }, presets.Where(p => p.IsCustom).Select(p => p.Name).OrderBy(n => n));
    }

    /// <summary>
    /// カスタムプリセットの保存・名称変更・削除成功時に <see cref="EqualizerPresetsCatalogChangedEvent"/> が適切な種別で発行され、
    /// 存在しないプリセットの削除時は発行されないことを検証します（CN-EQ-INV-005）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task カスタムプリセットの保存名称変更削除時_EqualizerPresetsCatalogChangedEventが適切に発行されること()
    {
        // Arrange
        var store = new SharedInMemorySettingsStore();
        var repo = new InMemorySettingsRepository(store);
        var eventBus = new InMemoryEventBus();
        var publishedEvents = new List<EqualizerPresetsCatalogChangedEvent>();
        eventBus.Subscribe<EqualizerPresetsCatalogChangedEvent>((ev, _) =>
        {
            publishedEvents.Add(ev);
            return Task.CompletedTask;
        });

        var sut = new EqualizerApplicationService(
            new Mock<IAudioEngine>().Object,
            repo,
            eventBus);

        var preset = CreateSamplePreset("CatalogTarget");

        // Act
        await sut.SaveCustomPresetAsync(preset);
        Result<EqualizerPreset> renameResult = await sut.RenameCustomPresetAsync("CatalogTarget", "CatalogRenamed");
        bool missingDeleted = await sut.DeleteCustomPresetAsync("NoSuchPreset");
        bool existingDeleted = await sut.DeleteCustomPresetAsync("CatalogRenamed");

        // Assert
        Assert.True(renameResult.IsSuccess);
        Assert.False(missingDeleted);
        Assert.True(existingDeleted);
        Assert.Equal(3, publishedEvents.Count);
        Assert.Equal(EqualizerPresetCatalogChangeKind.Saved, publishedEvents[0].ChangeKind);
        Assert.Equal("CatalogTarget", publishedEvents[0].PresetName);
        Assert.Equal(EqualizerPresetCatalogChangeKind.Renamed, publishedEvents[1].ChangeKind);
        Assert.Equal("CatalogRenamed", publishedEvents[1].PresetName);
        Assert.Equal("CatalogTarget", publishedEvents[1].PreviousPresetName);
        Assert.Equal(EqualizerPresetCatalogChangeKind.Deleted, publishedEvents[2].ChangeKind);
        Assert.Equal("CatalogRenamed", publishedEvents[2].PresetName);
    }

    /// <summary>
    /// カスタムプリセットの PreampDb が presets.json へ永続化・読み込み・リネーム維持され、
    /// PreampDb 未記載の旧 JSON も後方互換で null として読み込めること、および ApplyPresetAsync で DSP へプリアンプ適用されることを検証します（#1279）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task カスタムプリセットPreampDb_永続化リネーム旧JSON互換およびApplyPresetAsyncのDSP適用が一貫動作すること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var appliedPreampHistory = new List<float>();
        mockEngine.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        mockEngine.Setup(e => e.SetEqualizerPreampAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Callback<float, CancellationToken>((db, _) => appliedPreampHistory.Add(db))
            .Returns(Task.CompletedTask);

        var settingsRepo = new InMemorySettingsRepository(new SharedInMemorySettingsStore());
        var eventBus = new InMemoryEventBus();
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_EqPreampPersist_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dataDirMock = new Mock<IDataDirectoryProvider>();
            dataDirMock.Setup(d => d.GetFilePath("presets.json")).Returns(Path.Combine(tempDir, "presets.json"));
            dataDirMock.SetupGet(d => d.IsCustomDirectory).Returns(true);

            var sut = new EqualizerApplicationService(
                mockEngine.Object,
                settingsRepo,
                eventBus,
                dataDirectoryProvider: dataDirMock.Object);

            // Act 1: PreampDb 付きカスタムプリセット保存・読込・リネーム
            var customPreset = EqualizerPreset.Create10Band(
                "WarmPreamp",
                [3f, 2f, 1f, 0f, 0f, 0f, 0f, 1f, 2f, 3f],
                isCustom: true,
                preampDb: -4.5f);
            await sut.SaveCustomPresetAsync(customPreset);

            IReadOnlyList<EqualizerPreset> loaded = await sut.GetPresetsAsync();
            EqualizerPreset reloaded = Assert.Single(loaded, p => p.IsCustom && p.Name == "WarmPreamp");
            Assert.Equal(-4.5f, reloaded.PreampDb);

            Result<EqualizerPreset> renamed = await sut.RenameCustomPresetAsync("WarmPreamp", "WarmPreampRenamed");
            Assert.True(renamed.IsSuccess);
            Assert.Equal(-4.5f, renamed.Value!.PreampDb);

            IReadOnlyList<EqualizerPreset> loadedAfterRename = await sut.GetPresetsAsync();
            EqualizerPreset reloadedAfterRename = Assert.Single(loadedAfterRename, p => p.IsCustom && p.Name == "WarmPreampRenamed");
            Assert.Equal(-4.5f, reloadedAfterRename.PreampDb);

            // Act 2: ApplyPresetAsync で保存済み PreampDb が DSP およびサービス状態へ即時適用されること
            await sut.ApplyPresetAsync(reloadedAfterRename);
            Assert.Equal(-4.5f, sut.PreampDb, 3);
            Assert.Contains(appliedPreampHistory, v => Math.Abs(v - (-4.5f)) < 0.001f);

            // Act 3: PreampDb フィールドが存在しない旧形式 presets.json も後方互換で null 読み込みできること
            string legacyJson = """
                [
                  {
                    "Id": "5b1f0001-2222-4000-8000-000000000099",
                    "Name": "LegacyNoPreamp",
                    "GainsDb": [1, 0, 0, 0, 0, 0, 0, 0, 0, 1]
                  }
                ]
                """;
            await File.WriteAllTextAsync(Path.Combine(tempDir, "presets.json"), legacyJson);
            IReadOnlyList<EqualizerPreset> legacyLoaded = await sut.GetPresetsAsync();
            EqualizerPreset legacyPreset = Assert.Single(legacyLoaded, p => p.IsCustom && p.Name == "LegacyNoPreamp");
            Assert.Null(legacyPreset.PreampDb);

            // Act 4: JSON エクスポート／インポートおよび AutoEQ 取込でも PreampDb がエンティティへ保存されること
            string exportPath = Path.Combine(tempDir, "exported.json");
            Result exportRes = await sut.ExportPresetToJsonAsync(reloadedAfterRename, exportPath);
            Assert.True(exportRes.IsSuccess);
            var importRes = await sut.ImportPresetsFromJsonAsync(exportPath);
            Assert.True(importRes.IsSuccess);
            EqualizerPreset importedPreset = Assert.Single(importRes.Value).Preset;
            Assert.Equal(-4.5f, importedPreset.PreampDb);

            string autoEqText = """
                Preamp: -2.5 dB
                Filter 1: ON PK Fc 100 Hz Gain 2.0 dB Q 1.41
                """;
            appliedPreampHistory.Clear();
            var autoEqRes = await sut.ImportAutoEqProfileAsync(autoEqText, "AutoEqWithPreamp");
            Assert.True(autoEqRes.IsSuccess);
            Assert.Equal(-2.5f, autoEqRes.Value!.Preset.PreampDb);
            Assert.Single(appliedPreampHistory, v => Math.Abs(v - (-2.5f)) < 0.001f);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static Func<string?> CapturePresetUpdates(Mock<ISettingsRepository> mockSettings, string? value)
    {
        mockSettings.Setup(r => r.UpdateValueAsync("Equalizer_CustomPresets", It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .Returns<string, Func<string?, string?>, CancellationToken>((_, update, _) =>
            {
                var previous = value;
                value = update(previous);
                return Task.FromResult(value != previous);
            });
        return () => value;
    }

    private sealed class SharedInMemorySettingsStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public string? GetValue(string key, string? defaultValue)
        {
            lock (_sync)
            {
                return _values.TryGetValue(key, out var val) ? val : defaultValue;
            }
        }

        public void SetValue(string key, string? value)
        {
            lock (_sync)
            {
                if (value is null)
                {
                    _values.Remove(key);
                }
                else
                {
                    _values[key] = value;
                }
            }
        }

        public Dictionary<string, string> GetAll()
        {
            lock (_sync)
            {
                return new Dictionary<string, string>(_values, StringComparer.Ordinal);
            }
        }

        public void Remove(string key)
        {
            lock (_sync)
            {
                _values.Remove(key);
            }
        }

        public bool UpdateValue(string key, Func<string?, string?> update)
        {
            lock (_sync)
            {
                _values.TryGetValue(key, out var previous);
                var updated = update(previous);
                if (string.Equals(previous, updated, StringComparison.Ordinal))
                {
                    return false;
                }

                if (updated is null)
                {
                    _values.Remove(key);
                }
                else
                {
                    _values[key] = updated;
                }

                return true;
            }
        }
    }

    private sealed class InMemorySettingsRepository : ISettingsRepository
    {
        private readonly SharedInMemorySettingsStore _store;

        public InMemorySettingsRepository(SharedInMemorySettingsStore store)
        {
            _store = store;
        }

        public Task<string?> GetValueAsync(string key, string? defaultValue = null, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.GetValue(key, defaultValue));

        public Task SetValueAsync(string key, string? value, CancellationToken cancellationToken = default)
        {
            _store.SetValue(key, value);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(_store.GetAll());

        public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
        {
            _store.Remove(key);
            return Task.CompletedTask;
        }

        public Task<bool> UpdateValueAsync(string key, Func<string?, string?> update, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.UpdateValue(key, update));
    }
}
