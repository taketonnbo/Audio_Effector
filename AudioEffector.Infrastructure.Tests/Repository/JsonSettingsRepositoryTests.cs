using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Enums;
using AudioEffector.Infrastructure.Repository;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// JsonSettingsRepositoryの設定値永続化およびCRUD操作を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class JsonSettingsRepositoryTests : IDisposable
{
    private static readonly JsonSerializerOptions StringEnumJsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _tempDirectory;
    private readonly string _testFilePath;

    public JsonSettingsRepositoryTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_Settings", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_tempDirectory);
        _testFilePath = Path.Combine(_tempDirectory, "settings.json");
    }

    private JsonSettingsRepository CreateSut() => new(_testFilePath);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // クリーンアップエラーは無視
        }
    }

    /// <summary>
    /// キーと設定値を保存した後、GetValueAsyncで正しく取得できるかを検証します。
    /// </summary>
    [Fact]
    public async Task SetValueAsyncおよびGetValueAsync_キーと値の保存_設定値が取得できること()
    {
        // Arrange
        using var sut = CreateSut();

        // Act
        await sut.SetValueAsync("Theme", "Dark");
        var actual = await sut.GetValueAsync("Theme");

        // Assert
        Assert.Equal("Dark", actual);
    }

    /// <summary>
    /// 大文字小文字の異なるキーで取得した場合でも、区別なく同一の設定値を取得できるかを検証します。
    /// </summary>
    [Fact]
    public async Task GetValueAsync_大文字小文字の異なるキー指定_大文字小文字を区別せず同一設定値を取得できること()
    {
        // Arrange
        using var sut = CreateSut();
        await sut.SetValueAsync("VolumeLevel", "85");

        // Act
        var lowerResult = await sut.GetValueAsync("volumelevel");
        var upperResult = await sut.GetValueAsync("VOLUMELEVEL");

        // Assert
        Assert.Equal("85", lowerResult);
        Assert.Equal("85", upperResult);
    }

    /// <summary>
    /// 存在しないキーを指定した場合、第2引数で指定したデフォルト値が返るかを検証します。
    /// </summary>
    [Fact]
    public async Task GetValueAsync_存在しないキー指定_デフォルト値が返ること()
    {
        // Arrange
        using var sut = CreateSut();

        // Act
        var actual = await sut.GetValueAsync("NonExistentKey", "DefaultFallback");

        // Assert
        Assert.Equal("DefaultFallback", actual);
    }

    /// <summary>
    /// SetValueAsyncで値にnullを指定した場合、該当キーの設定が削除されるかを検証します。
    /// </summary>
    [Fact]
    public async Task SetValueAsync_null値指定_該当キーの設定が削除されること()
    {
        // Arrange
        using var sut = CreateSut();
        await sut.SetValueAsync("TempKey", "TempValue");

        // Act
        await sut.SetValueAsync("TempKey", null);
        var actual = await sut.GetValueAsync("TempKey");

        // Assert
        Assert.Null(actual);
    }

    /// <summary>
    /// RemoveAsyncで登録済みキーを削除した場合、設定が削除されnullが返るかを検証します。
    /// </summary>
    [Fact]
    public async Task RemoveAsync_登録済みキー削除_設定が削除されること()
    {
        // Arrange
        using var sut = CreateSut();
        await sut.SetValueAsync("ShortcutPlay", "Space");

        // Act
        await sut.RemoveAsync("ShortcutPlay");
        var actual = await sut.GetValueAsync("ShortcutPlay");

        // Assert
        Assert.Null(actual);
    }

    /// <summary>
    /// 複数の設定を保存した後、GetAllAsyncですべてのキーと値のディクショナリを取得できるかを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllAsync_複数キー保存後_全設定のディクショナリを返すこと()
    {
        // Arrange
        using var sut = CreateSut();
        await sut.SetValueAsync("Key1", "Value1");
        await sut.SetValueAsync("Key2", "Value2");
        await sut.SetValueAsync("Key3", "Value3");

        // Act
        var actual = await sut.GetAllAsync();

        // Assert
        Assert.Equal(3, actual.Count);
        Assert.Equal("Value1", actual["Key1"]);
        Assert.Equal("Value2", actual["Key2"]);
        Assert.Equal("Value3", actual["Key3"]);
    }

    /// <summary>
    /// 保存先ファイルが存在しない初期状態で、GetAllAsyncが空のディクショナリを返すかを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllAsync_初期状態_空のディクショナリを返すこと()
    {
        // Arrange
        using var sut = CreateSut();

        // Act
        var actual = await sut.GetAllAsync();

        // Assert
        Assert.Empty(actual);
    }

    /// <summary>
    /// インスタンス破棄後に別インスタンスで同一ファイルを再読み込みした際、設定値が正しく復元されるかを検証します。
    /// </summary>
    [Fact]
    public async Task 永続化検証_別インスタンスで再読込_ファイルから設定値が復元されること()
    {
        // Arrange
        using (var initialSut = CreateSut())
        {
            await initialSut.SetValueAsync("SavedTheme", "Light");
            await initialSut.SetValueAsync("BufferSize", "2048");
        }

        // Act
        using var newSut = CreateSut();
        var theme = await newSut.GetValueAsync("SavedTheme");
        var buffer = await newSut.GetValueAsync("BufferSize");

        // Assert
        Assert.Equal("Light", theme);
        Assert.Equal("2048", buffer);
    }

    /// <summary>
    /// keyにnullを指定した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Fact]
    public async Task 引数null検証_keyがnullの場合_ArgumentNullExceptionをスローすること()
    {
        // Arrange
        using var sut = CreateSut();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.GetValueAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.SetValueAsync(null!, "val"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.RemoveAsync(null!));
    }

    /// <summary>
    /// 破損したJSONファイルが存在する場合でも、例外をスローせず空状態で安全に起動することを検証します。
    /// </summary>
    [Fact]
    public async Task 初期化_破損したJSONファイルが存在する場合_エラーにならず空状態で起動すること()
    {
        // Arrange
        await File.WriteAllTextAsync(_testFilePath, "{ corrupted json without close brace");
        using var sut = CreateSut();

        // Act
        var actual = await sut.GetAllAsync();

        // Assert
        Assert.Empty(actual);
    }

    /// <summary>
    /// 同一ファイルを共有する複数インスタンスから同一キーへ並行して要素追加を行った場合、ロストアップデートせずに全要素が保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task UpdateValueAsync_複数インスタンスから同一キーへ並行追加_全要素がロストアップデートせず保持されること()
    {
        // Arrange
        const string key = "CustomPresets";
        const int workerCount = 6;
        string[] expectedItems = Enumerable.Range(0, workerCount)
            .Select(i => $"Preset-{i}")
            .ToArray();

        // Act
        Task<bool>[] tasks = expectedItems.Select(item => Task.Run(async () =>
        {
            using var sut = CreateSut();
            return await sut.UpdateValueAsync(key, previous =>
            {
                List<string> items = DeserializeList(previous);
                items.Add(item);
                return JsonSerializer.Serialize(items);
            });
        })).ToArray();

        bool[] results = await Task.WhenAll(tasks);

        using var verifierSut = CreateSut();
        string? rawAfter = await verifierSut.GetValueAsync(key);
        List<string> actualItems = DeserializeList(rawAfter);

        // Assert
        Assert.All(results, Assert.True);
        Assert.Equal(workerCount, actualItems.Count);
        foreach (string expectedItem in expectedItems)
        {
            Assert.Contains(expectedItem, actualItems);
        }
    }

    /// <summary>
    /// 同一ファイルを共有する複数インスタンスから並行して要素削除と別要素追加を行った場合、削除対象のみが除去され別要素の変更が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task UpdateValueAsync_複数インスタンスから並行して要素追加と要素削除を実行_削除対象のみ除去され別要素の変更が維持されること()
    {
        // Arrange
        const string key = "CustomPresets";
        using (var initialSut = CreateSut())
        {
            await initialSut.SetValueAsync(key, JsonSerializer.Serialize(new[] { "PresetA", "PresetB" }));
        }

        // Act
        Task<bool> deleteTask = Task.Run(async () =>
        {
            using var sut = CreateSut();
            return await sut.UpdateValueAsync(key, previous =>
            {
                List<string> items = DeserializeList(previous);
                items.Remove("PresetA");
                return JsonSerializer.Serialize(items);
            });
        });

        Task<bool> addTask1 = Task.Run(async () =>
        {
            using var sut = CreateSut();
            return await sut.UpdateValueAsync(key, previous =>
            {
                List<string> items = DeserializeList(previous);
                items.Add("PresetC");
                return JsonSerializer.Serialize(items);
            });
        });

        Task<bool> addTask2 = Task.Run(async () =>
        {
            using var sut = CreateSut();
            return await sut.UpdateValueAsync(key, previous =>
            {
                List<string> items = DeserializeList(previous);
                items.Add("PresetD");
                return JsonSerializer.Serialize(items);
            });
        });

        bool[] results = await Task.WhenAll(deleteTask, addTask1, addTask2);

        using var verifierSut = CreateSut();
        List<string> actualItems = DeserializeList(await verifierSut.GetValueAsync(key));

        // Assert
        Assert.All(results, Assert.True);
        Assert.DoesNotContain("PresetA", actualItems);
        Assert.Equal(3, actualItems.Count);
        Assert.Contains("PresetB", actualItems);
        Assert.Contains("PresetC", actualItems);
        Assert.Contains("PresetD", actualItems);
    }

    /// <summary>
    /// UpdateValueAsyncのコールバックが現在値と同一の値を返した場合、falseを返しディスク上の設定値が変更されないことを検証します。
    /// </summary>
    [Fact]
    public async Task UpdateValueAsync_コールバックが変更なしを返す場合_falseを返しディスク上の設定値を維持すること()
    {
        // Arrange
        using var sut = CreateSut();
        await sut.SetValueAsync("Theme", "Dark");

        // Act
        bool unchangedExistingResult = await sut.UpdateValueAsync("Theme", previous => previous);
        bool unchangedMissingResult = await sut.UpdateValueAsync("MissingKey", previous => previous);

        using var verifierSut = CreateSut();
        string? themeAfter = await verifierSut.GetValueAsync("Theme");
        string? missingAfter = await verifierSut.GetValueAsync("MissingKey");

        // Assert
        Assert.False(unchangedExistingResult);
        Assert.False(unchangedMissingResult);
        Assert.Equal("Dark", themeAfter);
        Assert.Null(missingAfter);
    }

    /// <summary>
    /// UpdateValueAsyncのコールバックがnullを返した場合、trueを返し対象キーのみがディスクから削除されることを検証します。
    /// </summary>
    [Fact]
    public async Task UpdateValueAsync_コールバックがnullを返す場合_trueを返し対象キーのみディスクから削除されること()
    {
        // Arrange
        using var sut = CreateSut();
        await sut.SetValueAsync("TargetKey", "ValueToRemove");
        await sut.SetValueAsync("KeepKey", "ValueToKeep");

        // Act
        bool deletedResult = await sut.UpdateValueAsync("TargetKey", _ => null);

        using var verifierSut = CreateSut();
        string? targetAfter = await verifierSut.GetValueAsync("TargetKey");
        string? keepAfter = await verifierSut.GetValueAsync("KeepKey");

        // Assert
        Assert.True(deletedResult);
        Assert.Null(targetAfter);
        Assert.Equal("ValueToKeep", keepAfter);
    }

    /// <summary>
    /// SettingsApplicationService 経由で AppSettings.ShuffleSettings を保存・再読込した場合に値が復元され、
    /// ShuffleSettings キーが存在しない旧形式の settings.json からも既定値で後方互換読み込みできることを検証します。
    /// </summary>
    [Fact]
    public async Task SettingsApplicationService_ShuffleSettings保存復元および旧形式JSON読み込み_後方互換と永続化が正常に機能すること()
    {
        // Arrange
        var dataDirectoryProvider = new AudioEffector.Application.Common.DataDirectoryProvider(_tempDirectory);
        using var repo = CreateSut();
        using var sut = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            repo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default);

        var settingsToSave = AudioEffector.Domain.Entities.AppSettings.Default.WithPlayback(p => p.WithShuffleSettings(
            new AudioEffector.Domain.ValueObjects.ShuffleSettings
            {
                Mode = AudioEffector.Domain.Enums.ShuffleMode.Probabilistic,
                ArtistAffinity = -0.6,
                AlbumAffinity = 0.2,
                YearAffinity = -0.4,
                PlayCountBalance = 0.8,
            }));

        // Act（保存→別インスタンスで再読込）
        await sut.SaveSettingsAsync(settingsToSave);
        using var verifierRepo = CreateSut();
        using var verifierService = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            verifierRepo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default);
        var restored = await verifierService.LoadSettingsAsync();

        // 旧形式 JSON（ShuffleSettings 欠落）を上書きして後方互換検証
        File.WriteAllText(_testFilePath, "{\"Theme\":0,\"Volume\":0.5}");
        using var legacyRepo = CreateSut();
        using var legacyService = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            legacyRepo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default);
        var legacyRestored = await legacyService.LoadSettingsAsync();

        // Assert
        Assert.Equal(settingsToSave.Playback.ShuffleSettings, restored.Playback.ShuffleSettings);
        Assert.NotNull(legacyRestored.Playback.ShuffleSettings);
        Assert.True(legacyRestored.Playback.ShuffleSettings.IsDefault);
        Assert.Equal(0.5f, legacyRestored.Playback.Volume.Value);
    }

    /// <summary>
    /// AudioEffector.Domain.Enums へ集約された Enum プロパティ（AudioOutputMode / DsdOutputMode / McpLaunchMode / ShuffleMode）が、
    /// 既存の数値形式 JSON および文字列形式 JSON の双方から後方互換でデシリアライズでき、再保存・再読込でも値が保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task SettingsApplicationService_Enum集約後の数値および文字列JSON読み込みと保存復元_後方互換性が維持されること()
    {
        // Arrange: 数値形式で永続化された既存 settings.json（旧配置時の既定 System.Text.Json 出力互換）
        var dataDirectoryProvider = new AudioEffector.Application.Common.DataDirectoryProvider(_tempDirectory);
        string numericJson = """
            {
              "AudioOutputMode": 1,
              "DsdOutputMode": 1,
              "McpDefaultLaunchMode": 1,
              "ShuffleSettings": {
                "Mode": 1,
                "ArtistAffinity": 0.5,
                "AlbumAffinity": -0.25,
                "YearAffinity": 0.0,
                "PlayCountBalance": 0.75
              }
            }
            """;
        File.WriteAllText(_testFilePath, numericJson);

        // Act (数値形式の読み込み)
        AudioEffector.Domain.Entities.AppSettings restoredFromNumeric;
        SystemAppSettings restoredSystemFromNumeric;
        using (var repo = CreateSut())
        using (var service = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            repo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default))
        {
            restoredFromNumeric = await service.LoadSettingsAsync();
            restoredSystemFromNumeric = await service.LoadSystemSettingsAsync();
        }

        // Assert (数値形式)
        Assert.Equal(AudioOutputMode.WasapiExclusive, restoredFromNumeric.Playback.AudioOutputMode);
        Assert.Equal(DsdOutputMode.DoP, restoredFromNumeric.Playback.DsdOutputMode);
        Assert.Equal(McpLaunchMode.Normal, restoredSystemFromNumeric.McpDefaultLaunchMode);
        Assert.Equal(ShuffleMode.Probabilistic, restoredFromNumeric.Playback.ShuffleSettings.Mode);

        // Arrange: 文字列形式で記述された settings.json（JsonStringEnumConverter 互換）
        string stringJson = """
            {
              "AudioOutputMode": "WaveOut",
              "DsdOutputMode": "DoP",
              "McpDefaultLaunchMode": "Normal",
              "ShuffleSettings": {
                "Mode": "Probabilistic"
              }
            }
            """;
        // Act (文字列形式のデシリアライズ + SettingsApplicationService での保存・再読込)
        var parsedFromString = SettingsFileDocument.Parse(stringJson);
        var restoredFromString = parsedFromString.ToDomainSettings();
        var restoredSystemFromString = parsedFromString.ToSystemSettings();

        using (var saveRepo = CreateSut())
        using (var saveService = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            saveRepo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default))
        {
            await saveService.SaveSettingsAsync(restoredFromString);
            await saveService.SaveSystemSettingsAsync(restoredSystemFromString);
        }

        AudioEffector.Domain.Entities.AppSettings roundTripped;
        SystemAppSettings roundTrippedSystem;
        using (var verifyRepo = CreateSut())
        using (var verifyService = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            verifyRepo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default))
        {
            roundTripped = await verifyService.LoadSettingsAsync();
            roundTrippedSystem = await verifyService.LoadSystemSettingsAsync();
        }

        // Assert (文字列形式およびラウンドトリップ)
        Assert.Equal(AudioOutputMode.WaveOut, restoredFromString.Playback.AudioOutputMode);
        Assert.Equal(DsdOutputMode.DoP, restoredFromString.Playback.DsdOutputMode);
        Assert.Equal(McpLaunchMode.Normal, restoredSystemFromString.McpDefaultLaunchMode);
        Assert.Equal(ShuffleMode.Probabilistic, restoredFromString.Playback.ShuffleSettings.Mode);

        Assert.Equal(AudioOutputMode.WaveOut, roundTripped.Playback.AudioOutputMode);
        Assert.Equal(DsdOutputMode.DoP, roundTripped.Playback.DsdOutputMode);
        Assert.Equal(McpLaunchMode.Normal, roundTrippedSystem.McpDefaultLaunchMode);
        Assert.Equal(ShuffleMode.Probabilistic, roundTripped.Playback.ShuffleSettings.Mode);
    }

    /// <summary>
    /// 破損した settings.json（不正 JSON・0 バイト・非オブジェクト）が存在する状態で SetValueAsync を実行した際、
    /// 正常な JSON で上書き回復され、別インスタンスからの再読込でも保存値が復元されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("{ invalid json")]
    [InlineData("")]
    [InlineData("[]")]
    public async Task SetValueAsync_破損settingsJson存在時_正常JSONで回復保存され別インスタンスから復元されること(string corruptContent)
    {
        // Arrange
        await File.WriteAllTextAsync(_testFilePath, corruptContent);
        using var sut = CreateSut();

        // Act
        await sut.SetValueAsync("RecoveredKey", "RecoveredValue");

        // Assert
        using var verifierSut = CreateSut();
        string? actual = await verifierSut.GetValueAsync("RecoveredKey");
        Assert.Equal("RecoveredValue", actual);

        string rawJson = await File.ReadAllTextAsync(_testFilePath);
        SettingsFileDocument parsed = SettingsFileDocument.Parse(rawJson);
        Assert.Equal("RecoveredValue", parsed.Values["RecoveredKey"]);
    }

    /// <summary>
    /// 破損した settings.json が存在する状態で UpdateValueAsync を実行した際、
    /// 既定ドキュメントへフォールバックして正常な JSON で回復保存されることを検証します。
    /// </summary>
    [Fact]
    public async Task UpdateValueAsync_破損settingsJson存在時_既定ドキュメントへフォールバックして回復保存されること()
    {
        // Arrange
        await File.WriteAllTextAsync(_testFilePath, "{ broken json");
        using var sut = CreateSut();

        // Act
        bool updated = await sut.UpdateValueAsync("FeatureFlag", previous =>
        {
            Assert.Null(previous);
            return "Enabled";
        });

        // Assert
        Assert.True(updated);
        using var verifierSut = CreateSut();
        Assert.Equal("Enabled", await verifierSut.GetValueAsync("FeatureFlag"));
    }

    /// <summary>
    /// 破損した settings.json が存在する状態で RemoveAsync を実行した際、
    /// 例外を送出せず安全に完了することを検証します。
    /// </summary>
    [Fact]
    public async Task RemoveAsync_破損settingsJson存在時_例外を送出せず安全に完了すること()
    {
        // Arrange
        await File.WriteAllTextAsync(_testFilePath, "{ broken json");
        using var sut = CreateSut();

        // Act & Assert
        await sut.RemoveAsync("MissingKey");
        Assert.Empty(await sut.GetAllAsync());
    }

    /// <summary>
    /// 既存の正常な settings.json に Settings セクションと Values セクションが共存する状態で SetValueAsync を実行した際、
    /// 他セクションの設定が非破壊で保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task SetValueAsync_正常settingsJson部分更新時_他セクション設定が非破壊で保持されること()
    {
        // Arrange
        var dataDirectoryProvider = new DataDirectoryProvider(_tempDirectory);
        using var repo = CreateSut();
        using var settingsService = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            repo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default);
        await settingsService.SaveSettingsAsync(
            AudioEffector.Domain.Entities.AppSettings.Default.WithPlayback(p => p.WithSampleRate(96000)));
        await settingsService.SaveSystemSettingsAsync(
            SystemAppSettings.Default.WithLogLevel("Debug"));

        // Act
        await repo.SetValueAsync("CustomKey", "CustomValue");

        // Assert
        using var verifierRepo = CreateSut();
        using var verifierService = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            verifierRepo,
            dataDirectoryProvider,
            JsonFileLockHelper.Default);
        var restoredDomain = await verifierService.LoadSettingsAsync();
        var restoredSystem = await verifierService.LoadSystemSettingsAsync();
        Assert.Equal(96000, restoredDomain.Playback.SampleRate);
        Assert.Equal("Debug", restoredSystem.LogLevel);
        Assert.Equal("CustomValue", await verifierRepo.GetValueAsync("CustomKey"));
    }

    /// <summary>
    /// 既存 settings.json の読み込みで IOException が発生した場合、SetValueAsync が例外を送出して元ファイルを破壊しないことを検証します。
    /// </summary>
    [Fact]
    public async Task SetValueAsync_読み込み時IOException発生時_例外を送出し元ファイルを破壊しないこと()
    {
        // Arrange
        const string originalJson = """{"Settings":{"LogLevel":"Debug"},"Values":{"Keep":"Value"}}""";
        await File.WriteAllTextAsync(_testFilePath, originalJson);
        using var sut = CreateSut();

        // 排他ロックでファイル読み込みに IOException を発生させる
        using var exclusiveStream = new FileStream(_testFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act & Assert
        await Assert.ThrowsAsync<IOException>(() => sut.SetValueAsync("NewKey", "NewValue"));
        exclusiveStream.Dispose();

        // 元ファイルが破壊されていないこと
        Assert.Equal(originalJson, await File.ReadAllTextAsync(_testFilePath));
    }

    private static List<string> DeserializeList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<string>>(json) ?? [];
    }
}
