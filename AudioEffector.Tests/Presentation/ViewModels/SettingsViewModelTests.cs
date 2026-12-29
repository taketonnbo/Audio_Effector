using System;
using System.Collections.Generic;
using System.IO;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using AudioEffector.Tests.TestDoubles;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="SettingsViewModel"/> の設定読み込み、カテゴリ選択、および各種設定値変更・保存処理を検証するテストクラス。
/// </summary>
public class SettingsViewModelTests
{
    private AppSettings _persistedSettings = AppSettings.Default;
    private SystemAppSettings _persistedSystemSettings = SystemAppSettings.Default;
    private readonly UiSettings _persistedUiSettings = new();
    private readonly Mock<ISettingsService> _settingsServiceMock = new();
    private readonly Mock<IUiSettingsService> _uiSettingsServiceMock = new();
    private readonly Mock<IAudioService> _audioServiceMock = new();
    private AppSettings _initialSettings;
    private SystemAppSettings _initialSystemSettings;
    private readonly UiSettings _initialUiSettings;

    public SettingsViewModelTests()
    {
        _initialSettings = AppSettings.Default.WithPlayback(p => p
            .WithVolume(0.6f)
            .WithAudioBufferSizeMs(200)
            .WithEnableNormalize(false));
        _initialSystemSettings = SystemAppSettings.Default.WithStartMinimized(false);
        _initialUiSettings = new UiSettings();
        _settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => _persistedSettings = update(_persistedSettings))
            .Returns(Task.CompletedTask);
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _initialSettings);
        _settingsServiceMock.Setup(s => s.UpdateSystemSettingsAsync(It.IsAny<Func<SystemAppSettings, SystemAppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<SystemAppSettings, SystemAppSettings>, CancellationToken>((update, _) => _persistedSystemSettings = update(_persistedSystemSettings))
            .Returns(Task.CompletedTask);
        _settingsServiceMock.Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _initialSystemSettings);
        _uiSettingsServiceMock.Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(_persistedUiSettings));
        _uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(_initialUiSettings);
    }

    /// <summary>
    /// コンストラクタ呼び出し時、設定サービスから初期値がロードされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void コンストラクタ_初期設定値がプロパティにロードされる()
    {
        // Arrange & Act
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);

        // Assert
        Assert.False(sut.StartMinimized);
        Assert.False(sut.DisableMiniPlayerOnMinimize);
        Assert.Equal("横長（標準）", sut.SelectedMiniPlayerDesignStyle);
        Assert.False(sut.IsSquareMiniPlayerDesignSelected);
        Assert.True(sut.MiniPlayerRotateAlbumArt);
        Assert.Equal(200, sut.SelectedBufferSize);
        Assert.False(sut.EnableNormalize);
        Assert.False(sut.DetectMetadataChangesOnRescan);
        _settingsServiceMock.Verify(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SelectedCategoryプロパティを変更した際、PropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedCategory_変更時_PropertyChangedが発火する()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);
        string? changedProp = null;
        sut.PropertyChanged += (s, e) => changedProp = e.PropertyName;

        // Act
        sut.SelectedCategory = "オーディオデバイス";

        // Assert
        Assert.Equal("オーディオデバイス", sut.SelectedCategory);
        Assert.Equal(nameof(SettingsViewModel.SelectedCategory), changedProp);
    }

    /// <summary>
    /// StartMinimizedプロパティを変更した際、設定サービスへ保存されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void StartMinimized_変更時_設定サービスへ保存される()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);

        // Act
        sut.StartMinimized = true;

        // Assert
        Assert.True(sut.StartMinimized);
        Assert.True(_persistedSystemSettings.StartMinimized == true);
        _settingsServiceMock.Verify(s => s.UpdateSystemSettingsAsync(It.IsAny<Func<SystemAppSettings, SystemAppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SelectedBufferSizeプロパティを変更した際、設定サービスへ保存されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedBufferSize_変更時_設定サービスへ保存される()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);

        // Act
        sut.SelectedBufferSize = 300;

        // Assert
        Assert.Equal(300, sut.SelectedBufferSize);
        Assert.True(_persistedSettings.Playback.AudioBufferSizeMs == 300);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// EnableNormalizeプロパティを変更した際、設定サービスへ保存されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void EnableNormalize_変更時_設定サービスへ保存される()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);

        // Act
        sut.EnableNormalize = true;

        // Assert
        Assert.True(sut.EnableNormalize);
        Assert.True(_persistedSettings.Playback.EnableNormalize == true);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// DetectMetadataChangesOnRescanプロパティを変更した際、設定サービスへ保存されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void DetectMetadataChangesOnRescan_変更時_設定サービスへ保存される()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);

        // Act
        sut.DetectMetadataChangesOnRescan = true;

        // Assert
        Assert.True(sut.DetectMetadataChangesOnRescan);
        Assert.True(_persistedSettings.Library.DetectMetadataChangesOnRescan == true);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// DisableMiniPlayerOnMinimizeプロパティを変更した際、設定サービスへ保存されPropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void DisableMiniPlayerOnMinimize_変更時_設定サービスへ保存されPropertyChangedが発火する()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object, uiSettingsService: _uiSettingsServiceMock.Object);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.DisableMiniPlayerOnMinimize = true;
        sut.DisableMiniPlayerOnMinimize = true; // 同値再代入では再保存されないこと

        // Assert
        Assert.True(sut.DisableMiniPlayerOnMinimize);
        Assert.Contains(nameof(SettingsViewModel.DisableMiniPlayerOnMinimize), notified);
        Assert.Single(notified);
        Assert.True(_persistedUiSettings.DisableMiniPlayerOnMinimize == true);
        _uiSettingsServiceMock.Verify(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()), Times.Once);
    }

    /// <summary>
    /// SelectedMiniPlayerDesignStyleプロパティを変更した際、設定サービスへ保存され関連するPropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedMiniPlayerDesignStyle_変更時_設定サービスへ保存されPropertyChangedが発火する()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object, uiSettingsService: _uiSettingsServiceMock.Object);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.SelectedMiniPlayerDesignStyle = "正方形（アルバムアート）";
        sut.SelectedMiniPlayerDesignStyle = "正方形（アルバムアート）"; // 同値再代入では再保存されないこと

        // Assert
        Assert.Equal("正方形（アルバムアート）", sut.SelectedMiniPlayerDesignStyle);
        Assert.True(sut.IsSquareMiniPlayerDesignSelected);
        Assert.Contains(nameof(SettingsViewModel.SelectedMiniPlayerDesignStyle), notified);
        Assert.Contains(nameof(SettingsViewModel.IsSquareMiniPlayerDesignSelected), notified);
        Assert.Equal(2, notified.Count);
        Assert.True(_persistedUiSettings.MiniPlayerDesignStyle == MiniPlayerDesignStyle.SquareAlbumArt);
        _uiSettingsServiceMock.Verify(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()), Times.Once);
    }

    /// <summary>
    /// MiniPlayerRotateAlbumArtプロパティを変更した際、設定サービスへ保存されPropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void MiniPlayerRotateAlbumArt_変更時_設定サービスへ保存されPropertyChangedが発火する()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object, uiSettingsService: _uiSettingsServiceMock.Object);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.MiniPlayerRotateAlbumArt = false;
        sut.MiniPlayerRotateAlbumArt = false; // 同値再代入では再保存されないこと

        // Assert
        Assert.False(sut.MiniPlayerRotateAlbumArt);
        Assert.Contains(nameof(SettingsViewModel.MiniPlayerRotateAlbumArt), notified);
        Assert.Single(notified);
        Assert.True(_persistedUiSettings.MiniPlayerRotateAlbumArt == false);
        _uiSettingsServiceMock.Verify(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()), Times.Once);
    }

    /// <summary>
    /// ConvertMp4ToM4aプロパティを変更した際、設定サービスへ保存されPropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ConvertMp4ToM4a_変更時_設定サービスへ保存されPropertyChangedが発火する()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.ConvertMp4ToM4a = true;
        sut.ConvertMp4ToM4a = true; // 同値再代入では再保存されないこと

        // Assert
        Assert.True(sut.ConvertMp4ToM4a);
        Assert.Contains(nameof(SettingsViewModel.ConvertMp4ToM4a), notified);
        Assert.Single(notified);
        Assert.True(_persistedSettings.DeviceTransfer.ConvertMp4ToM4a);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// ConvertFlacToMp3プロパティを変更した際、設定サービスへ保存されPropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ConvertFlacToMp3_変更時_設定サービスへ保存されPropertyChangedが発火する()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.ConvertFlacToMp3 = true;
        sut.ConvertFlacToMp3 = true; // 同値再代入では再保存されないこと

        // Assert
        Assert.True(sut.ConvertFlacToMp3);
        Assert.Contains(nameof(SettingsViewModel.ConvertFlacToMp3), notified);
        Assert.Single(notified);
        Assert.True(_persistedSettings.DeviceTransfer.ConvertFlacToMp3);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// BrowseDataDirectoryCommand 実行時、既存データがあれば移行確認プロンプトの結果（Copy）に従って移行サービスが呼ばれ、変更通知とイベントが発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task BrowseDataDirectoryCommand_既存データありでコピー選択時_移行サービスがCopyで実行され通知が発火すること()
    {
        // Arrange
        var providerMock = new Mock<AudioEffector.Application.Common.IDataDirectoryProvider>();
        string currentPath = @"C:\Users\Test\AppData\Roaming\AudioEffector";
        bool isCustom = false;
        providerMock.SetupGet(p => p.DefaultDataDirectory).Returns(currentPath);
        providerMock.SetupGet(p => p.DataDirectory).Returns(() => currentPath);
        providerMock.SetupGet(p => p.IsCustomDirectory).Returns(() => isCustom);

        var fileSystemMock = new Mock<AudioEffector.Application.Common.IFileSystemService>();
        fileSystemMock.Setup(fs => fs.DirectoryExists(currentPath)).Returns(true);
        fileSystemMock.Setup(fs => fs.DirectoryExists(@"D:\SyncData")).Returns(true);
        fileSystemMock.Setup(fs => fs.FileExists(It.IsAny<string?>())).Returns(true);

        var migrationMock = new Mock<IDataDirectoryMigrationService>();
        migrationMock.Setup(m => m.ChangeDataDirectoryAsync(@"D:\SyncData", DataMigrationMode.Copy, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                currentPath = @"D:\SyncData";
                isCustom = true;
            })
            .ReturnsAsync(new DataDirectoryChangeResult(true, true, @"D:\SyncData", 3));

        bool? observedDestinationHasExisting = null;
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            providerMock.Object,
            migrationMock.Object,
            folderPicker: _ => @"D:\SyncData",
            migrationPrompt: (_, _, destExists) =>
            {
                observedDestinationHasExisting = destExists;
                return DataMigrationChoice.Copy;
            },
            messageNotifier: (_, _, _) => { },
            fileSystemService: fileSystemMock.Object);

        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        int changedEventCount = 0;
        sut.DataDirectoryChanged += () => changedEventCount++;

        // Act
        await sut.BrowseDataDirectoryAsync();

        // Assert
        Assert.True(observedDestinationHasExisting);
        Assert.Equal(@"D:\SyncData", sut.DataDirectoryPath);
        Assert.True(sut.IsCustomDataDirectory);
        Assert.Contains(nameof(SettingsViewModel.DataDirectoryPath), notified);
        Assert.Contains(nameof(SettingsViewModel.IsCustomDataDirectory), notified);
        Assert.Equal(1, changedEventCount);
        migrationMock.Verify(m => m.ChangeDataDirectoryAsync(@"D:\SyncData", DataMigrationMode.Copy, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// 移行確認ダイアログでキャンセルを選択した場合、データディレクトリ変更が中止されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task BrowseDataDirectoryCommand_移行確認でキャンセル時_変更処理が実行されないこと()
    {
        // Arrange
        var providerMock = new Mock<AudioEffector.Application.Common.IDataDirectoryProvider>();
        providerMock.SetupGet(p => p.DefaultDataDirectory).Returns(@"C:\Default");
        providerMock.SetupGet(p => p.DataDirectory).Returns(@"C:\Default");
        providerMock.SetupGet(p => p.IsCustomDirectory).Returns(false);

        var fileSystemMock = new Mock<AudioEffector.Application.Common.IFileSystemService>();
        fileSystemMock.Setup(fs => fs.DirectoryExists(@"C:\Default")).Returns(true);
        fileSystemMock.Setup(fs => fs.FileExists(It.IsAny<string?>())).Returns(true);

        var migrationMock = new Mock<IDataDirectoryMigrationService>();

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            providerMock.Object,
            migrationMock.Object,
            folderPicker: _ => @"D:\Other",
            migrationPrompt: (_, _, _) => DataMigrationChoice.Cancel,
            messageNotifier: (_, _, _) => { },
            fileSystemService: fileSystemMock.Object);

        // Act
        await sut.BrowseDataDirectoryAsync();

        // Assert
        migrationMock.Verify(m => m.ChangeDataDirectoryAsync(It.IsAny<string?>(), It.IsAny<DataMigrationMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// ResetDataDirectoryCommand がカスタムディレクトリ設定中のみ実行可能であり、実行時に既定ディレクトリへ復帰することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ResetDataDirectoryCommand_カスタム設定中のみ実行可能で既定ディレクトリへ復帰すること()
    {
        // Arrange
        var providerMock = new Mock<AudioEffector.Application.Common.IDataDirectoryProvider>();
        string defaultPath = @"C:\Default";
        string currentPath = @"D:\Custom";
        bool isCustom = true;
        providerMock.SetupGet(p => p.DefaultDataDirectory).Returns(defaultPath);
        providerMock.SetupGet(p => p.DataDirectory).Returns(() => currentPath);
        providerMock.SetupGet(p => p.IsCustomDirectory).Returns(() => isCustom);

        var fileSystemMock = new Mock<AudioEffector.Application.Common.IFileSystemService>();
        fileSystemMock.Setup(fs => fs.DirectoryExists(It.IsAny<string?>())).Returns(false);

        var migrationMock = new Mock<IDataDirectoryMigrationService>();
        migrationMock.Setup(m => m.ChangeDataDirectoryAsync(null, DataMigrationMode.None, It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                currentPath = defaultPath;
                isCustom = false;
            })
            .ReturnsAsync(new DataDirectoryChangeResult(true, true, defaultPath, 0));

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            providerMock.Object,
            migrationMock.Object,
            folderPicker: _ => null,
            migrationPrompt: (_, _, _) => DataMigrationChoice.Cancel,
            messageNotifier: (_, _, _) => { },
            fileSystemService: fileSystemMock.Object);

        // Act
        bool canExecuteBefore = sut.ResetDataDirectoryCommand.CanExecute(null);
        await sut.ResetDataDirectoryAsync();
        bool canExecuteAfter = sut.ResetDataDirectoryCommand.CanExecute(null);

        // Assert
        Assert.True(canExecuteBefore);
        Assert.False(canExecuteAfter);
        Assert.Equal(defaultPath, sut.DataDirectoryPath);
        Assert.False(sut.IsCustomDataDirectory);
        migrationMock.Verify(m => m.ChangeDataDirectoryAsync(null, DataMigrationMode.None, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SelectedLogLevel を変更した際、設定サービスへ保存され ILogConfigurationManager.ApplyConfiguration が即時呼び出されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedLogLevel_変更時_設定保存およびログ構成マネージャへ即時反映されること()
    {
        // Arrange
        var logManagerMock = new Mock<AudioEffector.Application.Common.ILogConfigurationManager>();
        logManagerMock.SetupGet(m => m.AvailableLogLevels).Returns(["Trace", "Debug", "Info", "Warn", "Error", "Off"]);
        logManagerMock.SetupGet(m => m.DefaultLogDirectory).Returns(@"C:\App\logs");
        logManagerMock.SetupGet(m => m.CurrentLogDirectory).Returns(@"C:\App\logs");
        logManagerMock.SetupGet(m => m.IsCustomLogDirectory).Returns(false);
        logManagerMock.Setup(m => m.NormalizeLogLevel(It.IsAny<string?>()))
            .Returns<string?>(v => string.IsNullOrWhiteSpace(v) ? "Info" : v);
        logManagerMock.Setup(m => m.ApplyConfiguration(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>()))
            .Returns<string?, string?, bool>((lvl, dir, _) => new AudioEffector.Application.Common.LogConfigurationApplyResult(true, lvl ?? "Info", dir ?? @"C:\App\logs", false));

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            logConfigurationManager: logManagerMock.Object);

        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Act
        sut.SelectedLogLevel = "Debug";
        sut.SelectedLogLevel = "Debug"; // 同値再代入では再適用されないこと

        // Assert
        Assert.Equal("Debug", sut.SelectedLogLevel);
        Assert.Equal("Debug", _persistedSystemSettings.LogLevel);
        Assert.Single(notified, p => p == nameof(SettingsViewModel.SelectedLogLevel));
        _settingsServiceMock.Verify(s => s.UpdateSystemSettingsAsync(It.IsAny<Func<SystemAppSettings, SystemAppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
        logManagerMock.Verify(m => m.ApplyConfiguration("Debug", null, true), Times.Once);
    }

    /// <summary>
    /// 起動時フォールバック後にログレベルを変更しても、無効な旧カスタムパスを再適用せず現在有効なディレクトリ（既定）を維持することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedLogLevel_起動時フォールバック後の変更時_無効な旧パスを再適用しないこと()
    {
        // Arrange
        _initialSystemSettings = _initialSystemSettings.WithLogDirectoryPath(@"Z:\DisconnectedDrive\Logs");
        var logManagerMock = new Mock<AudioEffector.Application.Common.ILogConfigurationManager>();
        logManagerMock.SetupGet(m => m.AvailableLogLevels).Returns(["Trace", "Debug", "Info", "Warn", "Error", "Off"]);
        logManagerMock.SetupGet(m => m.DefaultLogDirectory).Returns(@"C:\App\logs");
        logManagerMock.SetupGet(m => m.CurrentLogDirectory).Returns(@"C:\App\logs");
        logManagerMock.SetupGet(m => m.IsCustomLogDirectory).Returns(false);
        logManagerMock.Setup(m => m.NormalizeLogLevel(It.IsAny<string?>()))
            .Returns<string?>(v => string.IsNullOrWhiteSpace(v) ? "Info" : v);
        logManagerMock.Setup(m => m.ApplyConfiguration("Warn", null, true))
            .Returns(new AudioEffector.Application.Common.LogConfigurationApplyResult(true, "Warn", @"C:\App\logs", false));

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            logConfigurationManager: logManagerMock.Object);

        // Act
        sut.SelectedLogLevel = "Warn";

        // Assert
        logManagerMock.Verify(m => m.ApplyConfiguration("Warn", null, true), Times.Once);
        logManagerMock.Verify(m => m.ApplyConfiguration("Warn", @"Z:\DisconnectedDrive\Logs", It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// BrowseLogDirectoryCommand で有効なフォルダを選択した場合に設定保存・構成反映され、
    /// ResetLogDirectoryCommand で既定フォルダへ復帰することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void BrowseAndResetLogDirectoryCommand_カスタム設定とリセット時_設定保存と構成反映が行われること()
    {
        // Arrange
        string defaultLogs = @"C:\App\logs";
        string currentLogs = defaultLogs;
        bool isCustom = false;
        var logManagerMock = new Mock<AudioEffector.Application.Common.ILogConfigurationManager>();
        logManagerMock.SetupGet(m => m.AvailableLogLevels).Returns(["Trace", "Debug", "Info", "Warn", "Error", "Off"]);
        logManagerMock.SetupGet(m => m.DefaultLogDirectory).Returns(defaultLogs);
        logManagerMock.SetupGet(m => m.CurrentLogDirectory).Returns(() => currentLogs);
        logManagerMock.SetupGet(m => m.IsCustomLogDirectory).Returns(() => isCustom);
        logManagerMock.Setup(m => m.NormalizeLogLevel(It.IsAny<string?>())).Returns<string?>(v => v ?? "Info");
        logManagerMock.Setup(m => m.ApplyConfiguration(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>()))
            .Returns<string?, string?, bool>((lvl, dir, _) =>
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    currentLogs = defaultLogs;
                    isCustom = false;
                }
                else
                {
                    currentLogs = dir;
                    isCustom = true;
                }

                return new AudioEffector.Application.Common.LogConfigurationApplyResult(true, lvl ?? "Info", currentLogs, false);
            });

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            folderPicker: _ => @"D:\DebugLogs",
            migrationPrompt: null,
            messageNotifier: (_, _, _) => { },
            logConfigurationManager: logManagerMock.Object,
            folderOpener: _ => { });

        // Act
        Assert.False(sut.ResetLogDirectoryCommand.CanExecute(null));
        sut.BrowseLogDirectoryCommand.Execute(null);
        string afterBrowsePath = sut.LogDirectoryPath;
        bool canResetAfterBrowse = sut.ResetLogDirectoryCommand.CanExecute(null);
        sut.ResetLogDirectoryCommand.Execute(null);

        // Assert
        Assert.Equal(@"D:\DebugLogs", afterBrowsePath);
        Assert.True(canResetAfterBrowse);
        Assert.Equal(defaultLogs, sut.LogDirectoryPath);
        Assert.False(sut.IsCustomLogDirectory);
        Assert.False(sut.ResetLogDirectoryCommand.CanExecute(null));
        Assert.Null(_persistedSystemSettings.LogDirectoryPath);
    }

    /// <summary>
    /// BrowseLogDirectoryCommand で書き込み不可フォルダが選択された場合、現行の有効設定を保持したままエラー通知され設定値が汚染されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void BrowseLogDirectoryCommand_書き込み不可フォルダ選択時_エラー通知され設定が書き換わらないこと()
    {
        // Arrange
        var logManagerMock = new Mock<AudioEffector.Application.Common.ILogConfigurationManager>();
        logManagerMock.SetupGet(m => m.AvailableLogLevels).Returns(["Trace", "Debug", "Info", "Warn", "Error", "Off"]);
        logManagerMock.SetupGet(m => m.DefaultLogDirectory).Returns(@"C:\App\logs");
        logManagerMock.SetupGet(m => m.CurrentLogDirectory).Returns(@"D:\ExistingCustomLogs");
        logManagerMock.SetupGet(m => m.IsCustomLogDirectory).Returns(true);
        logManagerMock.Setup(m => m.NormalizeLogLevel(It.IsAny<string?>())).Returns<string?>(v => v ?? "Info");
        logManagerMock.Setup(m => m.ApplyConfiguration("Info", @"Z:\ReadOnlyLogs", false))
            .Returns(new AudioEffector.Application.Common.LogConfigurationApplyResult(
                Succeeded: false,
                AppliedLogLevel: "Info",
                EffectiveLogDirectory: @"D:\ExistingCustomLogs",
                UsedFallbackDirectory: false,
                WarningMessage: "アクセス拒否"));

        bool notifiedError = false;
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            folderPicker: _ => @"Z:\ReadOnlyLogs",
            migrationPrompt: null,
            messageNotifier: (_, _, isError) => notifiedError = isError,
            logConfigurationManager: logManagerMock.Object,
            folderOpener: _ => { });

        // Act
        sut.BrowseLogDirectoryCommand.Execute(null);

        // Assert
        Assert.True(notifiedError);
        Assert.Equal(@"D:\ExistingCustomLogs", sut.LogDirectoryPath);
        Assert.True(sut.IsCustomLogDirectory);
        _settingsServiceMock.Verify(s => s.UpdateSystemSettingsAsync(It.IsAny<Func<SystemAppSettings, SystemAppSettings>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// OpenLogFolderCommand 実行時、現在のログ保存先フォルダパスでフォルダを開くデリゲートが呼ばれることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void OpenLogFolderCommand_実行時_現在のログ保存先フォルダでエクスプローラー起動デリゲートが呼ばれること()
    {
        // Arrange
        string tempLogDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_OpenLog_{Guid.NewGuid():N}");
        try
        {
            var logManagerMock = new Mock<AudioEffector.Application.Common.ILogConfigurationManager>();
            logManagerMock.SetupGet(m => m.CurrentLogDirectory).Returns(tempLogDir);
            logManagerMock.SetupGet(m => m.DefaultLogDirectory).Returns(tempLogDir);

            string? openedPath = null;
            var sut = new SettingsViewModel(
                _settingsServiceMock.Object,
                _audioServiceMock.Object,
                dataDirectoryProvider: null,
                dataDirectoryMigrationService: null,
                folderPicker: null,
                migrationPrompt: null,
                messageNotifier: (_, _, _) => { },
                logConfigurationManager: logManagerMock.Object,
                folderOpener: p => openedPath = p);

            // Act
            sut.OpenLogFolderCommand.Execute(null);

            // Assert
            Assert.Equal(tempLogDir, openedPath);
            Assert.True(System.IO.Directory.Exists(tempLogDir));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempLogDir))
            {
                System.IO.Directory.Delete(tempLogDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 機器転送時の .lrc 歌詞ファイル同梱設定 3 プロパティが既定 false であり、変更時に PropertyChanged 発火と ISettingsService.UpdateSettings 呼び出しが行われ、同値代入では再保存されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void LrcTransferSettings_各プロパティ変更時_即時永続化とPropertyChanged発火および同値スキップが行われること()
    {
        // Arrange
        var persisted = AppSettings.Default;
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => AppSettings.Default);
        _settingsServiceMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => persisted = update(persisted))
            .Returns(Task.CompletedTask);

        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);
        var changedProps = new List<string>();
        sut.PropertyChanged += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.PropertyName))
            {
                changedProps.Add(e.PropertyName);
            }
        };

        // Assert default
        Assert.False(sut.TransferManualLrcFiles);
        Assert.False(sut.TransferTextAlignedLrcFiles);
        Assert.False(sut.TransferTranscribedLrcFiles);

        // Act
        sut.TransferManualLrcFiles = true;
        sut.TransferManualLrcFiles = true; // 同値スキップ
        sut.TransferTextAlignedLrcFiles = true;
        sut.TransferTranscribedLrcFiles = true;

        // Assert
        Assert.True(sut.TransferManualLrcFiles);
        Assert.True(sut.TransferTextAlignedLrcFiles);
        Assert.True(sut.TransferTranscribedLrcFiles);
        Assert.True(persisted.DeviceTransfer.TransferManualLrcFiles);
        Assert.True(persisted.DeviceTransfer.TransferTextAlignedLrcFiles);
        Assert.True(persisted.DeviceTransfer.TransferTranscribedLrcFiles);

        Assert.Equal(
            [
                nameof(SettingsViewModel.TransferManualLrcFiles),
                nameof(SettingsViewModel.TransferTextAlignedLrcFiles),
                nameof(SettingsViewModel.TransferTranscribedLrcFiles),
            ],
            changedProps);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    /// <summary>
    /// ResetListeningStatsCommand で確認ダイアログを承認した場合、リポジトリが全クリアされ、
    /// ListeningStatsReset イベントおよび完了通知（エラーでない情報通知）が発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_承認時_データ全クリアとイベント発火および完了通知が行われること()
    {
        // Arrange
        var statsRepo = new InMemoryListeningStatsRepository();
        var track = new Track
        {
            FilePath = @"C:\Music\sample.flac",
            Title = "Sample",
            Artist = "Artist",
            Album = "Album",
            Duration = TimeSpan.FromMinutes(3),
        };
        using var statsService = new ListeningStatsApplicationService(statsRepo, _audioServiceMock.Object);
        statsService.RecordPlaybackCompleted(track);
        Assert.Single(statsRepo.CurrentSnapshot.TrackStats);
        Assert.Single(statsRepo.CurrentSnapshot.PlayRecords);

        string? promptTitle = null;
        string? promptMessage = null;
        string? notifiedTitle = null;
        string? notifiedMessage = null;
        bool? notifiedIsError = null;
        int resetEventCount = 0;

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            folderPicker: null,
            migrationPrompt: null,
            messageNotifier: (msg, title, isError) =>
            {
                notifiedMessage = msg;
                notifiedTitle = title;
                notifiedIsError = isError;
            },
            logConfigurationManager: null,
            folderOpener: null,
            listeningStatsService: statsService,
            resetConfirmationPrompt: (msg, title) =>
            {
                promptMessage = msg;
                promptTitle = title;
                return true;
            });
        sut.ListeningStatsReset += () => resetEventCount++;

        // Act
        bool canExecute = sut.ResetListeningStatsCommand.CanExecute(null);
        sut.ResetListeningStatsCommand.Execute(null);

        // Assert
        Assert.True(canExecute);
        Assert.True(sut.CanResetListeningStats);
        Assert.Equal("再生履歴・リスニング統計のリセット確認", promptTitle);
        Assert.Contains("元に戻せません", promptMessage);
        Assert.Contains("音楽ファイル本体・プレイリスト・お気に入りには影響しません", promptMessage);
        Assert.Empty(statsRepo.CurrentSnapshot.TrackStats);
        Assert.Empty(statsRepo.CurrentSnapshot.PlayRecords);
        Assert.Equal(1, resetEventCount);
        Assert.Equal(false, notifiedIsError);
        Assert.Equal("リセット完了", notifiedTitle);
        Assert.Contains("リセットしました", notifiedMessage);
    }

    /// <summary>
    /// ResetListeningStatsCommand で確認ダイアログをキャンセルした場合、統計データが保持され、
    /// ListeningStatsReset イベントおよび完了通知が発生しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_キャンセル時_データが保持されイベント発火も通知も行われないこと()
    {
        // Arrange
        var statsRepo = new InMemoryListeningStatsRepository();
        var track = new Track
        {
            FilePath = @"C:\Music\keep.flac",
            Title = "Keep",
            Artist = "Artist",
            Album = "Album",
            Duration = TimeSpan.FromMinutes(4),
        };
        using var statsService = new ListeningStatsApplicationService(statsRepo, _audioServiceMock.Object);
        statsService.RecordPlaybackCompleted(track);

        int notifyCount = 0;
        int resetEventCount = 0;
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            folderPicker: null,
            migrationPrompt: null,
            messageNotifier: (_, _, _) => notifyCount++,
            logConfigurationManager: null,
            folderOpener: null,
            listeningStatsService: statsService,
            resetConfirmationPrompt: (_, _) => false);
        sut.ListeningStatsReset += () => resetEventCount++;

        // Act
        sut.ResetListeningStatsCommand.Execute(null);

        // Assert
        Assert.Single(statsRepo.CurrentSnapshot.TrackStats);
        Assert.Single(statsRepo.CurrentSnapshot.PlayRecords);
        Assert.Equal(0, resetEventCount);
        Assert.Equal(0, notifyCount);
    }

    /// <summary>
    /// ListeningStatsApplicationService が未注入の場合、ResetListeningStatsCommand が実行不可であることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_サービス未注入時_実行不可であること()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);

        // Act & Assert
        Assert.False(sut.CanResetListeningStats);
        Assert.False(sut.ResetListeningStatsCommand.CanExecute(null));
    }

    /// <summary>
    /// ストレージアクセス失敗時に ResetListeningStatsCommand がエラー通知を出し、
    /// ListeningStatsReset イベントを発火しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_ストレージ書込失敗時_エラー通知されイベントが発火しないこと()
    {
        // Arrange
        var failingRepoMock = new Mock<IListeningStatsRepository>();
        failingRepoMock.Setup(r => r.ClearAllAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("Disk full"));
        using var statsService = new ListeningStatsApplicationService(failingRepoMock.Object, _audioServiceMock.Object);

        bool? notifiedIsError = null;
        string? notifiedTitle = null;
        int resetEventCount = 0;
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            folderPicker: null,
            migrationPrompt: null,
            messageNotifier: (_, title, isError) =>
            {
                notifiedTitle = title;
                notifiedIsError = isError;
            },
            logConfigurationManager: null,
            folderOpener: null,
            listeningStatsService: statsService,
            resetConfirmationPrompt: (_, _) => true);
        sut.ListeningStatsReset += () => resetEventCount++;

        // Act
        sut.ResetListeningStatsCommand.Execute(null);

        // Assert
        Assert.Equal(true, notifiedIsError);
        Assert.Equal("リセットエラー", notifiedTitle);
        Assert.Equal(0, resetEventCount);
    }

    /// <summary>
    /// アルバム一覧のアートサイズ設定（AvailableAlbumArtSizes / SelectedAlbumArtSize）の初期値、全 4 段階の切替、
    /// 設定保存（UpdateSettings）および AlbumArtSizeChanged イベント発火、未定義値の Medium フォールバックを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedAlbumArtSize_初期読み込みおよびサイズ変更時_設定保存とAlbumArtSizeChangedイベントが発火すること()
    {
        // Arrange
        var storedUiSettings = new UiSettings();
        var uiSettingsServiceMock = new Mock<IUiSettingsService>();
        uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsServiceMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object, uiSettingsService: uiSettingsServiceMock.Object);
        var notifiedSizes = new List<AlbumArtGridSize>();
        sut.AlbumArtSizeChanged += size => notifiedSizes.Add(size);

        // Assert: 初期状態
        Assert.Equal(new[] { "小 (100px)", "中 (標準 130px)", "大 (170px)", "特大 (210px)" }, sut.AvailableAlbumArtSizes);
        Assert.Equal("中 (標準 130px)", sut.SelectedAlbumArtSize);

        // Act: 全サイズへ順に切替 + 同値再代入
        sut.SelectedAlbumArtSize = "小 (100px)";
        sut.SelectedAlbumArtSize = "小 (100px)";
        sut.SelectedAlbumArtSize = "大 (170px)";
        sut.SelectedAlbumArtSize = "特大 (210px)";
        sut.SelectedAlbumArtSize = "中 (標準 130px)";

        // Assert: 変更分のみ保存・通知されること
        Assert.Equal(
            new[]
            {
                AlbumArtGridSize.Small,
                AlbumArtGridSize.Large,
                AlbumArtGridSize.ExtraLarge,
                AlbumArtGridSize.Medium
            },
            notifiedSizes);
        Assert.Equal(AlbumArtGridSize.Medium, storedUiSettings.AlbumArtSize);
        uiSettingsServiceMock.Verify(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()), Times.Exactly(4));

        // Arrange & Act: 未定義の enum 値が設定されていた場合でも既定の中サイズへフォールバックすること
        storedUiSettings.AlbumArtSize = (AlbumArtGridSize)999;
        var fallbackSut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object, uiSettingsService: uiSettingsServiceMock.Object);

        // Assert
        Assert.Equal("中 (標準 130px)", fallbackSut.SelectedAlbumArtSize);
    }

    /// <summary>
    /// AutoPlayNextAlbum プロパティの初期読み込み（既定 true）、変更時の設定保存（UpdateSettings）・PropertyChanged および AutoPlayNextAlbumChanged 発火、
    /// 同値再代入時の再保存抑止を検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AutoPlayNextAlbum_変更時_設定サービスへ保存されPropertyChangedとAutoPlayNextAlbumChangedが発火すること()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);
        var notifiedProperties = new List<string?>();
        var notifiedValues = new List<bool>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);
        sut.AutoPlayNextAlbumChanged += value => notifiedValues.Add(value);

        // Assert: 初期状態
        Assert.True(sut.AutoPlayNextAlbum);

        // Act
        sut.AutoPlayNextAlbum = false;
        sut.AutoPlayNextAlbum = false; // 同値再代入では再保存・再通知されないこと
        sut.AutoPlayNextAlbum = true;

        // Assert
        Assert.True(sut.AutoPlayNextAlbum);
        Assert.Equal(new[] { nameof(SettingsViewModel.AutoPlayNextAlbum), nameof(SettingsViewModel.AutoPlayNextAlbum) }, notifiedProperties);
        Assert.Equal(new[] { false, true }, notifiedValues);
        Assert.True(_persistedSettings.Playback.AutoPlayNextAlbum);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    /// <summary>
    /// SelectedMcpLaunchMode の初期読み込み（既定 MiniPlayer）、通常起動・ミニプレイヤー起動の切替による設定保存（UpdateSettings）と PropertyChanged 発火、
    /// 同値再代入時の再保存抑止、および未定義値代入時のフォールバックを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedMcpLaunchMode_変更時_設定サービスへ保存されPropertyChangedが発火すること()
    {
        // Arrange
        var storedSystemSettings = SystemAppSettings.Default;
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);
        settingsServiceMock.Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSystemSettings);
        settingsServiceMock
            .Setup(s => s.UpdateSystemSettingsAsync(It.IsAny<Func<SystemAppSettings, SystemAppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<SystemAppSettings, SystemAppSettings>, CancellationToken>((update, _) => storedSystemSettings = update(storedSystemSettings))
            .Returns(Task.CompletedTask);

        var sut = new SettingsViewModel(settingsServiceMock.Object, _audioServiceMock.Object);
        var notifiedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

        // Assert: 初期状態
        Assert.Equal(new[] { "ミニプレイヤーで起動", "通常画面で起動" }, sut.AvailableMcpLaunchModes);
        Assert.Equal("ミニプレイヤーで起動", sut.SelectedMcpLaunchMode);

        // Act
        sut.SelectedMcpLaunchMode = "通常画面で起動";
        sut.SelectedMcpLaunchMode = "通常画面で起動"; // 同値再代入では再保存・再通知されないこと
        sut.SelectedMcpLaunchMode = "未定義の値"; // 未知文字列はミニプレイヤーへフォールバック

        // Assert
        Assert.Equal("ミニプレイヤーで起動", sut.SelectedMcpLaunchMode);
        Assert.Equal(McpLaunchMode.MiniPlayer, storedSystemSettings.McpDefaultLaunchMode);
        Assert.Equal(
            new[] { nameof(SettingsViewModel.SelectedMcpLaunchMode), nameof(SettingsViewModel.SelectedMcpLaunchMode) },
            notifiedProperties);
        settingsServiceMock.Verify(s => s.UpdateSystemSettingsAsync(It.IsAny<Func<SystemAppSettings, SystemAppSettings>>(), It.IsAny<CancellationToken>()), Times.Exactly(2));

        // Arrange & Act: 初期設定が Normal の状態で再生成した場合に通常画面が選択されること
        storedSystemSettings = storedSystemSettings.WithMcpDefaultLaunchMode(McpLaunchMode.Normal);
        var normalInitialSut = new SettingsViewModel(settingsServiceMock.Object, _audioServiceMock.Object);

        // Assert
        Assert.Equal("通常画面で起動", normalInitialSut.SelectedMcpLaunchMode);
    }

    /// <summary>
    /// タブ背景設定において、共通設定・個別タブ上書き・カスタム画像選択＆クリア・スライダークランプ・
    /// 共通設定へのリセット・リアルタイム通知イベントおよび永続化が一貫動作することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void タブ背景設定_共通設定および個別タブ上書きとリセット時_設定保存とリアルタイム通知が行われること()
    {
        // Arrange
        var storedUiSettings = new UiSettings();
        var uiSettingsServiceMock = new Mock<IUiSettingsService>();
        uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsServiceMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        string tempImagePath = Path.Combine(Path.GetTempPath(), $"ae_tab_bg_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(tempImagePath, CreateMinimalPngBytes());

        try
        {
            int eventCount = 0;
            TabBackgroundConfig? latestDefault = null;
            IReadOnlyDictionary<string, TabBackgroundConfig>? latestTabs = null;

            var sut = new SettingsViewModel(
                _settingsServiceMock.Object,
                _audioServiceMock.Object,
                dataDirectoryProvider: null,
                dataDirectoryMigrationService: null,
                folderPicker: null,
                migrationPrompt: null,
                messageNotifier: null,
                logConfigurationManager: null,
                folderOpener: null,
                listeningStatsService: null,
                resetConfirmationPrompt: null,
                imageFilePicker: _ => tempImagePath,
                currentAlbumArtProvider: null,
                uiSettingsService: uiSettingsServiceMock.Object);

            sut.TabBackgroundSettingsChanged += (def, tabs) =>
            {
                eventCount++;
                latestDefault = def;
                latestTabs = tabs;
            };

            // Assert: 初期状態
            Assert.Contains("外観・背景", sut.Categories);
            Assert.True(sut.SelectedTabBackgroundTarget.IsDefaultTarget);
            Assert.Equal("デフォルト（なし）", sut.SelectedTabBackgroundType);
            Assert.False(sut.IsCustomImageBackgroundSelected);
            Assert.False(sut.IsTabBackgroundEffectEnabled);
            Assert.False(sut.CanResetSelectedTabBackground);

            // Act 1: 全体共通をアルバムアートへ変更＋不透明度・ぼかし調整（範囲外クランプ含む）
            sut.SelectedTabBackgroundType = "再生中のアルバムアート";
            sut.SelectedTabBackgroundOpacity = 1.5;
            sut.SelectedTabBackgroundBlurRadius = 80.0;

            // Assert 1
            Assert.Equal(TabBackgroundType.AlbumArt, storedUiSettings.DefaultTabBackground.BackgroundType);
            Assert.Equal(1.0, sut.SelectedTabBackgroundOpacity);
            Assert.Equal(50.0, sut.SelectedTabBackgroundBlurRadius);
            Assert.True(sut.IsTabBackgroundEffectEnabled);
            Assert.NotNull(latestDefault);
            Assert.Equal(TabBackgroundType.AlbumArt, latestDefault!.BackgroundType);
            Assert.Equal(3, eventCount);

            // Act 2: 「すべての曲」タブへ切り替え → 共通設定を継承表示していること
            var allSongsTarget = System.Linq.Enumerable.Single(
                sut.AvailableTabBackgroundTargets,
                t => t.TabKey == nameof(ViewType.AllSongs));
            sut.SelectedTabBackgroundTarget = allSongsTarget;

            // Assert 2: まだ個別設定は作成されていない
            Assert.False(sut.IsSelectedTabUsingCustomOverride);
            Assert.False(sut.CanResetSelectedTabBackground);
            Assert.Equal("再生中のアルバムアート", sut.SelectedTabBackgroundType);

            // Act 3: 「すべての曲」タブをカスタム画像へ変更して画像選択
            sut.SelectedTabBackgroundType = "カスタム画像";
            Assert.True(sut.IsCustomImageBackgroundSelected);
            Assert.True(sut.BrowseTabBackgroundImageCommand.CanExecute(null));
            sut.BrowseTabBackgroundImageCommand.Execute(null);

            // Assert 3: 個別設定が保存されプレビュー画像も読み込まれること
            Assert.True(sut.IsSelectedTabUsingCustomOverride);
            Assert.True(sut.CanResetSelectedTabBackground);
            Assert.Equal(tempImagePath, sut.SelectedTabBackgroundImagePath);
            Assert.True(sut.HasTabBackgroundPreviewImage);
            Assert.Equal(string.Empty, sut.TabBackgroundPreviewPlaceholderText);
            Assert.True(storedUiSettings.TabBackgrounds.ContainsKey(nameof(ViewType.AllSongs)));
            Assert.Equal(tempImagePath, storedUiSettings.TabBackgrounds[nameof(ViewType.AllSongs)].ImagePath);
            Assert.NotNull(latestTabs);
            Assert.True(latestTabs!.ContainsKey(nameof(ViewType.AllSongs)));

            // Act 4: クリアコマンドで画像パスを削除
            Assert.True(sut.ClearTabBackgroundImageCommand.CanExecute(null));
            sut.ClearTabBackgroundImageCommand.Execute(null);

            // Assert 4
            Assert.Equal(string.Empty, sut.SelectedTabBackgroundImagePath);
            Assert.False(sut.HasTabBackgroundPreviewImage);
            Assert.Contains("画像ファイルを選択", sut.TabBackgroundPreviewPlaceholderText);

            // Act 5: 共通設定に戻すリセットコマンド
            Assert.True(sut.ResetSelectedTabBackgroundCommand.CanExecute(null));
            sut.ResetSelectedTabBackgroundCommand.Execute(null);

            // Assert 5: 個別設定が削除され共通設定（AlbumArt）へ戻ること
            Assert.False(sut.IsSelectedTabUsingCustomOverride);
            Assert.False(sut.CanResetSelectedTabBackground);
            Assert.False(storedUiSettings.TabBackgrounds.ContainsKey(nameof(ViewType.AllSongs)));
            Assert.Equal("再生中のアルバムアート", sut.SelectedTabBackgroundType);
        }
        finally
        {
            if (File.Exists(tempImagePath))
            {
                File.Delete(tempImagePath);
            }
        }
    }

    /// <summary>
    /// プレビュー画像が有効に読み込まれている場合（カスタム画像・再生中アルバムアート）はプレースホルダ案内テキストが空文字になり、
    /// 破損画像や未再生時はそれぞれ適切な案内テキストが返ることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void タブ背景プレビュー_有効画像表示時と破損および未再生時_案内テキストが適切に切り替わること()
    {
        // Arrange
        string brokenPath = Path.Combine(Path.GetTempPath(), $"ae_broken_preview_{Guid.NewGuid():N}.png");
        File.WriteAllText(brokenPath, "corrupted-image-data");

        try
        {
            using var ms = new MemoryStream(CreateMinimalPngBytes());
            var albumArt = new System.Windows.Media.Imaging.BitmapImage();
            albumArt.BeginInit();
            albumArt.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            albumArt.StreamSource = ms;
            albumArt.EndInit();
            albumArt.Freeze();

            var storedUiSettings = new UiSettings
            {
                DefaultTabBackground = new TabBackgroundConfig
                {
                    BackgroundType = TabBackgroundType.CustomImage,
                    ImagePath = brokenPath
                }
            };
            var uiSettingsServiceMock = new Mock<IUiSettingsService>();
            uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
            uiSettingsServiceMock
                .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
                .Callback<Action<UiSettings>>(update => update(storedUiSettings));

            var sut = new SettingsViewModel(
                _settingsServiceMock.Object,
                _audioServiceMock.Object,
                dataDirectoryProvider: null,
                dataDirectoryMigrationService: null,
                folderPicker: null,
                migrationPrompt: null,
                messageNotifier: null,
                logConfigurationManager: null,
                folderOpener: null,
                listeningStatsService: null,
                resetConfirmationPrompt: null,
                imageFilePicker: null,
                currentAlbumArtProvider: () => albumArt,
                uiSettingsService: uiSettingsServiceMock.Object);

            // Assert 1: 破損カスタム画像では読み込み失敗案内が返ること
            Assert.False(sut.HasTabBackgroundPreviewImage);
            Assert.Contains("読み込めませんでした", sut.TabBackgroundPreviewPlaceholderText);

            // Act 2: 再生中アルバムアートありの状態で AlbumArt へ切替
            sut.SelectedTabBackgroundType = "再生中のアルバムアート";

            // Assert 2: 有効プレビュー表示中は案内テキストが空文字になること
            Assert.True(sut.HasTabBackgroundPreviewImage);
            Assert.Equal(string.Empty, sut.TabBackgroundPreviewPlaceholderText);
        }
        finally
        {
            if (File.Exists(brokenPath))
            {
                File.Delete(brokenPath);
            }
        }
    }

    /// <summary>
    /// LrcDefaultOffsetSeconds の微調整コマンド・範囲クランプ・異常値保護・リセットおよび設定サービスへの即時永続化を検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void LrcDefaultOffsetSeconds_微調整およびリセットと範囲クランプ時_表示テキスト更新と即時永続化が正しく動作すること()
    {
        // Arrange
        var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object);
        var notified = new List<string?>();
        sut.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        // Assert 初期状態
        Assert.Equal(0.0, sut.LrcDefaultOffsetSeconds);
        Assert.Equal("+0.0s", sut.LrcDefaultOffsetDisplayText);
        Assert.False(sut.CanResetLrcDefaultOffset);
        Assert.False(sut.ResetLrcDefaultOffsetCommand.CanExecute(null));

        // Act 1: -0.5s → +0.1s の微調整
        sut.AdjustLrcDefaultOffsetCommand.Execute("-0.5");
        sut.AdjustLrcDefaultOffsetCommand.Execute("0.1");

        // Assert 1
        Assert.Equal(-0.4, sut.LrcDefaultOffsetSeconds);
        Assert.Equal("-0.4s", sut.LrcDefaultOffsetDisplayText);
        Assert.True(sut.CanResetLrcDefaultOffset);
        Assert.True(sut.ResetLrcDefaultOffsetCommand.CanExecute(null));
        Assert.Equal(-0.4, _persistedSettings.LrcGeneration.DefaultOffsetSeconds);
        Assert.Contains(nameof(SettingsViewModel.LrcDefaultOffsetSeconds), notified);
        Assert.Contains(nameof(SettingsViewModel.LrcDefaultOffsetDisplayText), notified);
        Assert.Contains(nameof(SettingsViewModel.CanResetLrcDefaultOffset), notified);

        // Act 2: 上限超過および下限超過のクランプ
        sut.LrcDefaultOffsetSeconds = 25.0;
        Assert.Equal(LrcGenerationSettings.MaxDefaultOffsetSeconds, sut.LrcDefaultOffsetSeconds);
        Assert.Equal("+10.0s", sut.LrcDefaultOffsetDisplayText);
        Assert.Equal(10.0, _persistedSettings.LrcGeneration.DefaultOffsetSeconds);

        sut.LrcDefaultOffsetSeconds = -25.0;
        Assert.Equal(LrcGenerationSettings.MinDefaultOffsetSeconds, sut.LrcDefaultOffsetSeconds);
        Assert.Equal("-10.0s", sut.LrcDefaultOffsetDisplayText);
        Assert.Equal(-10.0, _persistedSettings.LrcGeneration.DefaultOffsetSeconds);

        // Act 3: 無効パラメータは無視され、リセットで 0.0s へ戻ること
        sut.AdjustLrcDefaultOffsetCommand.Execute("invalid");
        Assert.Equal(-10.0, sut.LrcDefaultOffsetSeconds);

        sut.ResetLrcDefaultOffsetCommand.Execute(null);

        // Assert 3
        Assert.Equal(0.0, sut.LrcDefaultOffsetSeconds);
        Assert.Equal("+0.0s", sut.LrcDefaultOffsetDisplayText);
        Assert.False(sut.CanResetLrcDefaultOffset);
        Assert.False(sut.ResetLrcDefaultOffsetCommand.CanExecute(null));
        Assert.Equal(0.0, _persistedSettings.LrcGeneration.DefaultOffsetSeconds);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Exactly(5));
    }

    /// <summary>
    /// タブ背景プレビューのぼかし半径をキャッシュ済みの値へ戻した際、
    /// 元の画像ファイルへ再アクセスせずメモリキャッシュ済みインスタンスが即時再利用されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void SelectedTabBackgroundBlurRadius_キャッシュ済みぼかし半径へ戻す時_ファイル再読込を行わずキャッシュ画像が即時再利用されること()
    {
        // Arrange
        string tempImagePath = Path.Combine(Path.GetTempPath(), $"ae_settings_cache_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(tempImagePath, CreateMinimalPngBytes());

        try
        {
            var storedUiSettings = new UiSettings
            {
                DefaultTabBackground = new TabBackgroundConfig
                {
                    BackgroundType = TabBackgroundType.CustomImage,
                    ImagePath = tempImagePath,
                    Opacity = 0.5,
                    BlurRadius = 0.0
                }
            };
            var uiSettingsServiceMock = new Mock<IUiSettingsService>();
            uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
            uiSettingsServiceMock
                .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
                .Callback<Action<UiSettings>>(update => update(storedUiSettings));

            var sut = new SettingsViewModel(_settingsServiceMock.Object, _audioServiceMock.Object, uiSettingsService: uiSettingsServiceMock.Object);
            var cachedZero = sut.TabBackgroundPreviewImageSource;
            Assert.NotNull(cachedZero);

            sut.SelectedTabBackgroundBlurRadius = 20.0;
            var cachedTwenty = sut.TabBackgroundPreviewImageSource;
            Assert.NotNull(cachedTwenty);
            Assert.NotSame(cachedZero, cachedTwenty);

            // 元ファイルを削除した状態でキャッシュ済みの値へ戻す（再読込が走れば null になる）
            File.Delete(tempImagePath);

            // Act
            sut.SelectedTabBackgroundBlurRadius = 0.0;
            var reusedZero = sut.TabBackgroundPreviewImageSource;
            sut.SelectedTabBackgroundBlurRadius = 20.0;
            var reusedTwenty = sut.TabBackgroundPreviewImageSource;

            // Assert
            Assert.Same(cachedZero, reusedZero);
            Assert.Same(cachedTwenty, reusedTwenty);
        }
        finally
        {
            if (File.Exists(tempImagePath))
            {
                File.Delete(tempImagePath);
            }
        }
    }

    /// <summary>
    /// 出力モード・ソースサンプルレート自動追従・DSD 出力方式の変更時に永続化・IAudioService 反映・UI 連動プロパティ通知が行われることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AudioOutputSettings_プロパティ変更時_設定永続化とAudioService反映および案内テキスト更新が行われること()
    {
        // Arrange
        var storedSettings = AppSettings.Default;
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsServiceMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        var sut = new SettingsViewModel(settingsServiceMock.Object, _audioServiceMock.Object);

        // Assert: 初期状態
        Assert.Contains(176400, sut.AvailableSampleRates);
        Assert.Contains(352800, sut.AvailableSampleRates);
        Assert.Equal(AudioOutputMode.WasapiShared, sut.SelectedAudioOutputMode);
        Assert.False(sut.FollowSourceSampleRate);
        Assert.True(sut.IsManualSampleRateEnabled);
        Assert.Equal(DsdOutputMode.PcmConversion, sut.SelectedDsdOutputMode);
        Assert.False(sut.IsDoPModeAvailable);

        // Act
        sut.SelectedAudioOutputMode = AudioOutputMode.WasapiExclusive;
        sut.FollowSourceSampleRate = true;
        sut.SelectedDsdOutputMode = DsdOutputMode.DoP;

        // Assert
        Assert.Equal(AudioOutputMode.WasapiExclusive, storedSettings.Playback.AudioOutputMode);
        Assert.True(storedSettings.Playback.FollowSourceSampleRate);
        Assert.Equal(DsdOutputMode.DoP, storedSettings.Playback.DsdOutputMode);
        Assert.True(sut.IsWasapiExclusiveSelected);
        Assert.True(sut.IsDoPModeAvailable);
        Assert.False(sut.IsManualSampleRateEnabled);
        Assert.Contains("DoP", sut.OutputModeNoticeText);

        _audioServiceMock.Verify(
            a => a.UpdateAudioOutputSettings(AudioOutputMode.WasapiExclusive, true, DsdOutputMode.DoP),
            Times.Once);
        settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Exactly(3));

        // WaveOut + PCM 変換時の専用案内テキスト検証
        sut.SelectedDsdOutputMode = DsdOutputMode.PcmConversion;
        sut.SelectedAudioOutputMode = AudioOutputMode.WaveOut;
        Assert.Contains("WaveOut 互換モード", sut.OutputModeNoticeText);
    }

    /// <summary>
    /// DoP 出力方式選択時の注意事項テキストに、DAC 側での音量調整とスペクトラムアナライザー OFF・EQ バイパスの案内が含まれることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(AudioOutputMode.WasapiExclusive)]
    [InlineData(AudioOutputMode.WasapiShared)]
    public void OutputModeNoticeText_DoP選択時_DAC音量調整とスペクトラムアナライザーOFFの案内を含むこと(AudioOutputMode outputMode)
    {
        // Arrange
        var storedSettings = AppSettings.Default.WithPlayback(p => p
            .WithAudioOutputMode(outputMode)
            .WithDsdOutputMode(DsdOutputMode.DoP));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        var sut = new SettingsViewModel(settingsServiceMock.Object, _audioServiceMock.Object);

        // Act
        string notice = sut.OutputModeNoticeText;

        // Assert
        Assert.Contains("DoP", notice);
        Assert.Contains("DAC", notice);
        Assert.Contains("音量", notice);
        Assert.Contains("スペクトラムアナライザー", notice);
        Assert.Contains("OFF", notice);
        Assert.Contains("バイパス", notice);
    }

    /// <summary>
    /// シャッフル再生設定の初期ロード復元・モードおよび各スライダー変更時の永続化と AudioService 反映・
    /// ResetShuffleSettingsCommand による既定値リセットを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ShuffleSettings_初期復元および変更永続化とリセットコマンドが正しく動作すること()
    {
        // Arrange
        var storedSettings = AppSettings.Default.WithPlayback(p => p.WithShuffleSettings(new ShuffleSettings
        {
            Mode = ShuffleMode.Probabilistic,
            ArtistAffinity = -0.5,
            AlbumAffinity = 0.2,
            YearAffinity = -0.7,
            PlayCountBalance = 0.6,
        }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsServiceMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        var sut = new SettingsViewModel(settingsServiceMock.Object, _audioServiceMock.Object);

        // Assert（初期復元）
        Assert.Equal(ShuffleMode.Probabilistic, sut.SelectedShuffleMode);
        Assert.Equal(-0.5, sut.ShuffleArtistAffinity);
        Assert.Equal(0.2, sut.ShuffleAlbumAffinity);
        Assert.Equal(-0.7, sut.ShuffleYearAffinity);
        Assert.Equal(0.6, sut.ShufflePlayCountBalance);
        Assert.True(sut.CanResetShuffleSettings);
        Assert.True(sut.ResetShuffleSettingsCommand.CanExecute(null));
        Assert.Contains("確率抽選", sut.ShuffleModeDescription);
        Assert.Contains("全曲リピートが自動的に有効", sut.ShuffleModeDescription);

        // Act（各スライダーおよびモード変更）
        sut.ShuffleArtistAffinity = -0.8;
        sut.ShuffleAlbumAffinity = 0.9;
        sut.ShuffleYearAffinity = 0.4;
        sut.ShufflePlayCountBalance = -0.9;
        sut.SelectedShuffleMode = ShuffleMode.FullCycle;

        // Assert（永続化・AudioService 反映・表示テキスト更新）
        Assert.Equal(ShuffleMode.FullCycle, storedSettings.Playback.ShuffleSettings.Mode);
        Assert.Equal(-0.8, storedSettings.Playback.ShuffleSettings.ArtistAffinity);
        Assert.Equal(0.9, storedSettings.Playback.ShuffleSettings.AlbumAffinity);
        Assert.Equal(0.4, storedSettings.Playback.ShuffleSettings.YearAffinity);
        Assert.Equal(-0.9, storedSettings.Playback.ShuffleSettings.PlayCountBalance);
        Assert.Contains("-0.8", sut.ShuffleArtistAffinityDisplayText);
        Assert.Contains("+0.9", sut.ShuffleAlbumAffinityDisplayText);
        Assert.Contains("+0.4", sut.ShuffleYearAffinityDisplayText);
        Assert.Contains("-0.9", sut.ShufflePlayCountBalanceDisplayText);
        _audioServiceMock.Verify(
            a => a.ApplyShuffleSettings(It.Is<ShuffleSettings>(s =>
                s.Mode == ShuffleMode.FullCycle
                && s.ArtistAffinity == -0.8
                && s.AlbumAffinity == 0.9
                && s.YearAffinity == 0.4
                && s.PlayCountBalance == -0.9)),
            Times.AtLeastOnce);

        // Act（既定値リセット）
        sut.ResetShuffleSettingsCommand.Execute(null);

        // Assert（既定値へ復帰し CanResetShuffleSettings が false になること）
        Assert.Equal(ShuffleMode.FullCycle, sut.SelectedShuffleMode);
        Assert.Equal(0.0, sut.ShuffleArtistAffinity);
        Assert.Equal(0.0, sut.ShuffleAlbumAffinity);
        Assert.Equal(0.0, sut.ShuffleYearAffinity);
        Assert.Equal(0.0, sut.ShufflePlayCountBalance);
        Assert.True(storedSettings.Playback.ShuffleSettings.IsDefault);
        Assert.False(sut.CanResetShuffleSettings);
        Assert.False(sut.ResetShuffleSettingsCommand.CanExecute(null));
    }

    /// <summary>
    /// IDialogService を直接注入した状態で統計リセットを実行し「いいえ」を選択した場合、
    /// 破壊的操作確認ダイアログが呼び出され統計データが保持されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_IDialogService経由でいいえ選択時_統計が保持されること()
    {
        // Arrange
        var statsRepo = new InMemoryListeningStatsRepository();
        var track = new Track
        {
            FilePath = @"C:\Music\sample.flac",
            Title = "Sample",
            Artist = "Artist",
            Album = "Album",
            Duration = TimeSpan.FromMinutes(3),
        };
        using var statsService = new ListeningStatsApplicationService(statsRepo, _audioServiceMock.Object);
        statsService.RecordPlaybackCompleted(track);
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            listeningStatsService: statsService,
            dialogService: dialogService);

        // Act
        sut.ResetListeningStatsCommand.Execute(null);

        // Assert
        Assert.Single(statsRepo.CurrentSnapshot.TrackStats);
        Assert.Single(statsRepo.CurrentSnapshot.PlayRecords);
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("再生履歴・リスニング統計のリセット確認", call.Title);
        Assert.Contains("元に戻せません", call.Message);
        Assert.True(call.IsDestructive);
        Assert.Equal(DialogIcon.Warning, call.Icon);
    }

    /// <summary>
    /// IDialogService を直接注入した状態でログフォルダを開く際に例外が発生した場合、
    /// エラーアイコン付きの共通ダイアログが表示されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void OpenLogFolderCommand_例外発生時_IDialogServiceでエラーダイアログが表示されること()
    {
        // Arrange
        var dialogService = new FakeDialogService();
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            folderPicker: null,
            migrationPrompt: null,
            messageNotifier: null,
            logConfigurationManager: null,
            folderOpener: _ => throw new InvalidOperationException("open failed"),
            dialogService: dialogService);

        // Act
        sut.OpenLogFolderCommand.Execute(null);

        // Assert
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowError), call.MethodName);
        Assert.Equal("ログフォルダを開くエラー", call.Title);
        Assert.Contains("ログ保存先フォルダを開けませんでした。", call.Message);
        Assert.DoesNotContain("open failed", call.Message);
        Assert.NotNull(call.Details);
        Assert.Contains(nameof(InvalidOperationException), call.Details);
        Assert.Contains("open failed", call.Details);
        Assert.Equal(DialogIcon.Error, call.Icon);
    }

    /// <summary>
    /// 統計リセット承認時（カスタム通知デリゲート未指定時）に MessageBox ではなく IToastService.ShowSuccess が呼ばれることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_承認かつ既定通知経路時_IToastServiceで完了トーストが発行されること()
    {
        // Arrange
        var statsRepo = new InMemoryListeningStatsRepository();
        var track = new Track
        {
            FilePath = @"C:\Music\reset_toast.flac",
            Title = "Reset Target",
            Artist = "Artist",
            Album = "Album",
            Duration = TimeSpan.FromMinutes(3),
        };
        using var statsService = new ListeningStatsApplicationService(statsRepo, _audioServiceMock.Object);
        statsService.RecordPlaybackCompleted(track);
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var toastService = new FakeToastService();
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            listeningStatsService: statsService,
            dialogService: dialogService,
            toastService: toastService);

        // Act
        sut.ResetListeningStatsCommand.Execute(null);

        // Assert
        Assert.Empty(statsRepo.CurrentSnapshot.TrackStats);
        var toast = Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Success, toast.Type);
        Assert.Contains("リセットしました", toast.Message);
        Assert.True(sut.HasResetListeningStatsStatusMessage);
        Assert.False(sut.IsResetListeningStatsStatusError);
        Assert.Contains("リセットしました", sut.ResetListeningStatsStatusMessage);
    }

    /// <summary>
    /// 統計リセット確認でキャンセルした場合（既定通知経路時）、IToastService もダイアログ内ステータスも更新されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_キャンセルかつ既定通知経路時_トーストもダイアログ内フィードバックも表示されないこと()
    {
        // Arrange
        var statsRepo = new InMemoryListeningStatsRepository();
        var track = new Track
        {
            FilePath = @"C:\Music\reset_cancel_toast.flac",
            Title = "Reset Cancel Target",
            Artist = "Artist",
            Album = "Album",
            Duration = TimeSpan.FromMinutes(3),
        };
        using var statsService = new ListeningStatsApplicationService(statsRepo, _audioServiceMock.Object);
        statsService.RecordPlaybackCompleted(track);
        var dialogService = new FakeDialogService { ConfirmationResult = false };
        using var toastService = new FakeToastService();
        int resetEventCount = 0;
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            listeningStatsService: statsService,
            dialogService: dialogService,
            toastService: toastService);
        sut.ListeningStatsReset += () => resetEventCount++;

        // Act
        sut.ResetListeningStatsCommand.Execute(null);

        // Assert
        Assert.Single(statsRepo.CurrentSnapshot.TrackStats);
        Assert.Equal(0, resetEventCount);
        Assert.Empty(toastService.Calls);
        Assert.False(sut.HasResetListeningStatsStatusMessage);
        Assert.False(sut.IsResetListeningStatsStatusError);
        Assert.Equal(string.Empty, sut.ResetListeningStatsStatusMessage);
    }

    /// <summary>
    /// 統計リセット失敗時（既定通知経路時）に、エラートースト・エラーダイアログ・ダイアログ内エラーフィードバックが通知され、
    /// ListeningStatsReset イベントが発火しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ResetListeningStatsCommand_失敗かつ既定通知経路時_エラートーストとダイアログ内エラーフィードバックが通知されること()
    {
        // Arrange
        var failingRepoMock = new Mock<IListeningStatsRepository>();
        failingRepoMock.Setup(r => r.ClearAllAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("Disk full"));
        using var statsService = new ListeningStatsApplicationService(failingRepoMock.Object, _audioServiceMock.Object);
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var toastService = new FakeToastService();
        int resetEventCount = 0;
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            listeningStatsService: statsService,
            dialogService: dialogService,
            toastService: toastService);
        sut.ListeningStatsReset += () => resetEventCount++;

        // Act
        sut.ResetListeningStatsCommand.Execute(null);

        // Assert
        Assert.Equal(0, resetEventCount);
        var toast = Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Error, toast.Type);
        Assert.Contains("リセットに失敗しました", toast.Message);
        Assert.Equal(2, dialogService.Calls.Count);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), dialogService.Calls[0].MethodName);
        Assert.Equal(nameof(IDialogService.ShowMessage), dialogService.Calls[1].MethodName);
        Assert.Equal("リセットエラー", dialogService.Calls[1].Title);
        Assert.Equal(DialogIcon.Error, dialogService.Calls[1].Icon);
        Assert.True(sut.HasResetListeningStatsStatusMessage);
        Assert.True(sut.IsResetListeningStatsStatusError);
        Assert.Contains("リセットに失敗しました", sut.ResetListeningStatsStatusMessage);
    }

    /// <summary>
    /// データ保存先の移行・切替完了時に IToastService.ShowSuccess で完了トーストが発行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task BrowseDataDirectoryCommand_保存先移行成功時_IToastServiceで完了トーストが発行されること()
    {
        // Arrange
        string targetDir = Path.Combine(Path.GetTempPath(), $"AE_ToastDataDir_{Guid.NewGuid():N}");
        var providerMock = new Mock<AudioEffector.Application.Common.IDataDirectoryProvider>();
        providerMock.SetupGet(p => p.DataDirectory).Returns(@"C:\OldData");
        providerMock.SetupGet(p => p.DefaultDataDirectory).Returns(@"C:\DefaultData");
        var fileSystemMock = new Mock<AudioEffector.Application.Common.IFileSystemService>();
        fileSystemMock.Setup(fs => fs.DirectoryExists(It.IsAny<string?>())).Returns(false);
        var migrationMock = new Mock<IDataDirectoryMigrationService>();
        migrationMock.Setup(m => m.ChangeDataDirectoryAsync(targetDir, DataMigrationMode.None, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DataDirectoryChangeResult(true, true, targetDir, 0));
        using var toastService = new FakeToastService();
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: providerMock.Object,
            dataDirectoryMigrationService: migrationMock.Object,
            folderPicker: _ => targetDir,
            migrationPrompt: null,
            messageNotifier: null,
            toastService: toastService,
            fileSystemService: fileSystemMock.Object);

        // Act
        await sut.BrowseDataDirectoryAsync();

        // Assert
        var toast = Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Success, toast.Type);
        Assert.Contains("データ保存先を変更しました", toast.Message);
        Assert.Contains(targetDir, toast.Message);
    }

    /// <summary>
    /// AutoStart プロパティ変更時に OS レジストリ具象クラスではなく IStartupManager ポート経由で SetAutoStart が呼ばれることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AutoStart_カスタムIStartupManager注入時_ポート経由でSetAutoStartを呼び出す()
    {
        // Arrange
        var startupManagerMock = new Mock<AudioEffector.Application.Common.IStartupManager>();
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            startupManager: startupManagerMock.Object);

        // Act
        sut.AutoStart = true;
        sut.AutoStart = false;

        // Assert
        startupManagerMock.Verify(m => m.SetAutoStart(true), Times.Once);
        startupManagerMock.Verify(m => m.SetAutoStart(false), Times.Once);
    }

    /// <summary>
    /// BrowseDataDirectoryAsync で非同期移行・保存処理が予期しない例外を送出した場合でも、
    /// 未処理例外としてクラッシュせずエラー通知が行われ、再入ガードが解除されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task BrowseDataDirectoryAsync_非同期例外発生時_未処理例外にせずエラー通知して再入ガードが解除されること()
    {
        // Arrange
        var providerMock = new Mock<AudioEffector.Application.Common.IDataDirectoryProvider>();
        providerMock.SetupGet(p => p.DefaultDataDirectory).Returns(@"C:\Default");
        providerMock.SetupGet(p => p.DataDirectory).Returns(@"C:\Default");
        providerMock.SetupGet(p => p.IsCustomDirectory).Returns(false);

        var fileSystemMock = new Mock<AudioEffector.Application.Common.IFileSystemService>();
        fileSystemMock.Setup(fs => fs.DirectoryExists(It.IsAny<string?>())).Returns(false);

        var migrationMock = new Mock<IDataDirectoryMigrationService>();
        migrationMock.SetupSequence(m => m.ChangeDataDirectoryAsync(@"D:\BrokenDir", DataMigrationMode.None, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("unexpected failure"))
            .ReturnsAsync(new DataDirectoryChangeResult(true, true, @"D:\BrokenDir", 0));

        var notifiedMessages = new List<(string Message, string Title, bool IsError)>();
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            providerMock.Object,
            migrationMock.Object,
            folderPicker: _ => @"D:\BrokenDir",
            migrationPrompt: null,
            messageNotifier: (msg, title, isError) => notifiedMessages.Add((msg, title, isError)),
            fileSystemService: fileSystemMock.Object);

        // Act
        await sut.BrowseDataDirectoryAsync();
        await sut.BrowseDataDirectoryAsync();

        // Assert
        var notification = Assert.Single(notifiedMessages);
        Assert.True(notification.IsError);
        Assert.Contains("データ保存先の変更に失敗しました。", notification.Message);
        Assert.DoesNotContain("unexpected failure", notification.Message);
        migrationMock.Verify(m => m.ChangeDataDirectoryAsync(@"D:\BrokenDir", DataMigrationMode.None, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    /// <summary>
    /// ログ保存先フォルダを開く処理で英語生例外が発生した場合でも、生英語が通知文言へ露出せず日本語メッセージが表示されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void OpenLogFolderCommand_英語生例外発生時_生英語を露出せず日本語エラーメッセージを通知すること()
    {
        // Arrange
        var fileSystemMock = new Mock<AudioEffector.Application.Common.IFileSystemService>();
        fileSystemMock.Setup(fs => fs.CreateDirectory(It.IsAny<string>()));

        var notifiedMessages = new List<(string Message, string Title, bool IsError)>();
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            dataDirectoryProvider: null,
            dataDirectoryMigrationService: null,
            folderPicker: null,
            migrationPrompt: null,
            messageNotifier: (msg, title, isError) => notifiedMessages.Add((msg, title, isError)),
            folderOpener: _ => throw new UnauthorizedAccessException("Access to the path 'C:\\Logs' is denied."),
            fileSystemService: fileSystemMock.Object);

        // Act
        sut.OpenLogFolderCommand.Execute(null);

        // Assert
        var notification = Assert.Single(notifiedMessages);
        Assert.True(notification.IsError);
        Assert.Equal("ログフォルダを開くエラー", notification.Title);
        Assert.Contains("ログ保存先フォルダを開けませんでした。", notification.Message);
        Assert.Contains("アクセス権限", notification.Message);
        Assert.DoesNotContain("Access to the path", notification.Message);
    }

    private static byte[] CreateMinimalPngBytes()
    {
        return Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    }

    /// <summary>
    /// 出力デバイス一覧の初期化時に先頭へ「システム既定」が配置され、アクティブデバイスが続けて読み込まれることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AvailableOutputDevices_初期化時_先頭にシステム既定を配置しアクティブデバイス一覧を読み込むこと()
    {
        // Arrange
        var monitorMock = new Mock<AudioEffector.Application.Common.IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetActiveOutputDevices()).Returns(
        [
            new AudioEffector.Application.Common.AudioOutputDeviceInfo("dev-speakers", "Speakers"),
            new AudioEffector.Application.Common.AudioOutputDeviceInfo("dev-dac", "USB DAC")
        ]);

        // Act
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            outputDeviceMonitor: monitorMock.Object);

        // Assert
        Assert.Equal(3, sut.AvailableOutputDevices.Count);
        Assert.True(sut.AvailableOutputDevices[0].IsSystemDefault);
        Assert.Null(sut.AvailableOutputDevices[0].DeviceId);
        Assert.Equal("dev-speakers", sut.AvailableOutputDevices[1].DeviceId);
        Assert.Equal("USB DAC", sut.AvailableOutputDevices[2].DisplayName);
        Assert.Equal(sut.AvailableOutputDevices[0], sut.SelectedOutputDevice);
    }

    /// <summary>
    /// SelectedOutputDevice を変更したときに AppSettings へ即時永続化され、IAudioService.UpdateOutputDevice が呼び出されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedOutputDevice_変更時_設定へ即時永続化しIAudioServiceへ通知すること()
    {
        // Arrange
        var monitorMock = new Mock<AudioEffector.Application.Common.IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetActiveOutputDevices()).Returns(
        [
            new AudioEffector.Application.Common.AudioOutputDeviceInfo("dev-dac", "USB DAC")
        ]);

        AppSettings persisted = AppSettings.Default;
        _settingsServiceMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((fn, _) => persisted = fn(persisted))
            .Returns(Task.CompletedTask);

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            outputDeviceMonitor: monitorMock.Object);

        // Act: USB DAC を選択
        sut.SelectedOutputDevice = sut.AvailableOutputDevices[1];

        // Assert
        Assert.Equal("dev-dac", persisted.Playback.OutputDeviceId);
        Assert.Equal("USB DAC", persisted.Playback.OutputDeviceName);
        _audioServiceMock.Verify(a => a.UpdateOutputDevice("dev-dac"), Times.Once);

        // Act: システム既定に戻す
        sut.SelectedOutputDevice = sut.AvailableOutputDevices[0];

        // Assert
        Assert.Null(persisted.Playback.OutputDeviceId);
        Assert.Null(persisted.Playback.OutputDeviceName);
        _audioServiceMock.Verify(a => a.UpdateOutputDevice(null), Times.Once);
    }

    /// <summary>
    /// 保存済み出力デバイスが未接続の場合に「（未接続）」付き項目として表示され、
    /// 再検出コマンドで再接続されたデバイスを一覧へ反映できることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void RefreshOutputDevicesCommand_未接続表示および再検出時のデバイス一覧更新が正しく動作すること()
    {
        // Arrange
        var activeDevices = new List<AudioEffector.Application.Common.AudioOutputDeviceInfo>
        {
            new("dev-speakers", "Speakers")
        };

        var monitorMock = new Mock<AudioEffector.Application.Common.IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetActiveOutputDevices()).Returns(() => activeDevices);

        _settingsServiceMock
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(AppSettings.Default.WithPlayback(p => p.WithOutputDevice("dev-dac", "USB DAC")));

        // Act 1: 初期化（USB DAC 未接続）
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            outputDeviceMonitor: monitorMock.Object);

        // Assert 1: 未接続項目が選択状態になっていること
        Assert.NotNull(sut.SelectedOutputDevice);
        Assert.True(sut.SelectedOutputDevice!.IsDisconnected);
        Assert.Equal("dev-dac", sut.SelectedOutputDevice.DeviceId);
        Assert.Equal("USB DAC（未接続）", sut.SelectedOutputDevice.DisplayName);

        // Act 2: USB DAC が接続された後に再検出コマンドを実行
        activeDevices.Add(new AudioEffector.Application.Common.AudioOutputDeviceInfo("dev-dac", "USB DAC"));
        sut.RefreshOutputDevicesCommand.Execute(null);

        // Assert 2: 通常のアクティブ項目として再選択されること
        Assert.NotNull(sut.SelectedOutputDevice);
        Assert.False(sut.SelectedOutputDevice!.IsDisconnected);
        Assert.Equal("dev-dac", sut.SelectedOutputDevice.DeviceId);
        Assert.Equal("USB DAC", sut.SelectedOutputDevice.DisplayName);
    }

    /// <summary>
    /// 未接続項目から別デバイスへ切り替えた後、再検出せずに未接続項目を再選択した場合でも
    /// 元の未接続デバイス名が保持され別デバイス名で上書きされないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedOutputDevice_未接続項目から別デバイス切替後に未接続項目を再選択時_元のデバイス名が維持されること()
    {
        // Arrange
        var monitorMock = new Mock<AudioEffector.Application.Common.IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetActiveOutputDevices()).Returns(
        [
            new AudioEffector.Application.Common.AudioOutputDeviceInfo("dev-speakers", "Speakers")
        ]);

        AppSettings persisted = AppSettings.Default.WithPlayback(p => p.WithOutputDevice("dev-dac", "USB DAC"));
        _settingsServiceMock
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => persisted);
        _settingsServiceMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((fn, _) => persisted = fn(persisted))
            .Returns(Task.CompletedTask);

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            outputDeviceMonitor: monitorMock.Object);

        var speakersOption = sut.AvailableOutputDevices.Single(o => o.DeviceId == "dev-speakers");
        var disconnectedDacOption = sut.AvailableOutputDevices.Single(o => o.IsDisconnected);

        // Act: Speakers へ切替 → 再検出せず未接続項目（USB DAC）を再選択
        sut.SelectedOutputDevice = speakersOption;
        Assert.Equal("Speakers", persisted.Playback.OutputDeviceName);

        sut.SelectedOutputDevice = disconnectedDacOption;

        // Assert: Speakers ではなく元の "USB DAC" が保持されること
        Assert.Equal("dev-dac", persisted.Playback.OutputDeviceId);
        Assert.Equal("USB DAC", persisted.Playback.OutputDeviceName);
    }

    /// <summary>
    /// EnableGlobalShortcuts の切替が UI 設定へ即時永続化され、IGlobalHotkeyManager の登録・解除および競合警告・トースト通知と連動することを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void EnableGlobalShortcuts_有効化および無効化時_永続化とホットキー登録解除および警告案内が正しく動作すること()
    {
        // Arrange
        var uiSettingsService = new InMemoryUiSettingsService(new UiSettings
        {
            EnableGlobalShortcuts = false,
            PlayPauseShortcut = AudioEffector.Presentation.Views.ShortcutKeyHelper.CreateConfig(System.Windows.Input.Key.P, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift),
            MuteShortcut = AudioEffector.Presentation.Views.ShortcutKeyHelper.CreateConfig(System.Windows.Input.Key.M, System.Windows.Input.ModifierKeys.None),
        });
        var hotkeyManagerMock = new Mock<AudioEffector.Application.Common.IGlobalHotkeyManager>();
        hotkeyManagerMock.SetupGet(m => m.IsAttached).Returns(true);
        hotkeyManagerMock
            .Setup(m => m.RegisterHotkeys(It.IsAny<IEnumerable<AudioEffector.Application.Common.GlobalHotkeyRegistrationRequest>>()))
            .Returns(new AudioEffector.Application.Common.GlobalHotkeyRegistrationSummary(
                Registered:
                [
                    new AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry(
                        AudioEffector.Application.Common.GlobalHotkeyAction.PlayPause,
                        "再生 / 一時停止",
                        "Ctrl + Shift + P",
                        AudioEffector.Application.Common.GlobalHotkeySkipReason.None)
                ],
                Skipped:
                [
                    new AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry(
                        AudioEffector.Application.Common.GlobalHotkeyAction.Mute,
                        "ミュート切り替え",
                        "M",
                        AudioEffector.Application.Common.GlobalHotkeySkipReason.SingleKeyNotAllowed)
                ],
                Failed: Array.Empty<AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry>()));
        var toastServiceMock = new Mock<AudioEffector.Presentation.Services.IToastService>();

        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            toastService: toastServiceMock.Object,
            uiSettingsService: uiSettingsService,
            globalHotkeyManager: hotkeyManagerMock.Object);

        // Act 1: 有効化
        Assert.False(sut.EnableGlobalShortcuts);
        sut.EnableGlobalShortcuts = true;

        // Assert 1
        Assert.True(uiSettingsService.LoadSettings().EnableGlobalShortcuts);
        Assert.True(sut.HasGlobalShortcutStatusMessage);
        Assert.Contains("ミュート切り替え", sut.GlobalShortcutStatusMessage);
        hotkeyManagerMock.Verify(
            m => m.RegisterHotkeys(It.IsAny<IEnumerable<AudioEffector.Application.Common.GlobalHotkeyRegistrationRequest>>()),
            Times.Once);
        toastServiceMock.Verify(t => t.ShowWarning(It.IsAny<string>()), Times.Once);

        // Act 2: 無効化
        sut.EnableGlobalShortcuts = false;

        // Assert 2
        Assert.False(uiSettingsService.LoadSettings().EnableGlobalShortcuts);
        Assert.False(sut.HasGlobalShortcutStatusMessage);
        Assert.Equal(string.Empty, sut.GlobalShortcutStatusMessage);
        hotkeyManagerMock.Verify(m => m.UnregisterAll(), Times.Once);
    }

    /// <summary>
    /// Suspend 中のショートカット変更で既存警告が消去されず Resume 後の RegistrationSummaryChanged で最新警告へ更新されること、
    /// 設定画面再表示時に LastSummary が初期表示されること、および DetachExternalSubscriptions で購読解除されることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void EnableGlobalShortcuts_Suspend中変更とResume後同期および再表示時の初期警告復元が正しく動作すること()
    {
        // Arrange
        var initialWarningSummary = new AudioEffector.Application.Common.GlobalHotkeyRegistrationSummary(
            Registered: Array.Empty<AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry>(),
            Skipped:
            [
                new AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry(
                    AudioEffector.Application.Common.GlobalHotkeyAction.Mute,
                    "ミュート切り替え",
                    "M",
                    AudioEffector.Application.Common.GlobalHotkeySkipReason.SingleKeyNotAllowed)
            ],
            Failed: Array.Empty<AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry>());

        var resumedConflictSummary = new AudioEffector.Application.Common.GlobalHotkeyRegistrationSummary(
            Registered: Array.Empty<AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry>(),
            Skipped: Array.Empty<AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry>(),
            Failed:
            [
                new AudioEffector.Application.Common.GlobalHotkeyRegistrationEntry(
                    AudioEffector.Application.Common.GlobalHotkeyAction.PlayPause,
                    "再生 / 一時停止",
                    "Ctrl + Shift + P",
                    AudioEffector.Application.Common.GlobalHotkeySkipReason.RegistrationConflict)
            ]);

        bool isSuspended = false;
        var hotkeyManagerMock = new Mock<AudioEffector.Application.Common.IGlobalHotkeyManager>();
        hotkeyManagerMock.SetupGet(m => m.IsAttached).Returns(true);
        hotkeyManagerMock.SetupGet(m => m.IsSuspended).Returns(() => isSuspended);
        hotkeyManagerMock.SetupGet(m => m.LastSummary).Returns(initialWarningSummary);
        hotkeyManagerMock
            .Setup(m => m.RegisterHotkeys(It.IsAny<IEnumerable<AudioEffector.Application.Common.GlobalHotkeyRegistrationRequest>>()))
            .Returns(() => isSuspended ? AudioEffector.Application.Common.GlobalHotkeyRegistrationSummary.Empty : resumedConflictSummary);

        var uiSettingsService = new InMemoryUiSettingsService(new UiSettings { EnableGlobalShortcuts = true });

        // Act 1: EnableGlobalShortcuts == true で再表示した際に既存警告が初期表示されること
        var sut = new SettingsViewModel(
            _settingsServiceMock.Object,
            _audioServiceMock.Object,
            uiSettingsService: uiSettingsService,
            globalHotkeyManager: hotkeyManagerMock.Object);

        Assert.True(sut.HasGlobalShortcutStatusMessage);
        Assert.Contains("ミュート切り替え", sut.GlobalShortcutStatusMessage);

        // Act 2: Suspend 中（ShortcutInputBox フォーカス中）にショートカットを変更しても既存警告が消えないこと
        isSuspended = true;
        sut.PlayPauseShortcut = AudioEffector.Presentation.Views.ShortcutKeyHelper.CreateConfig(
            System.Windows.Input.Key.P,
            System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift);
        Assert.Contains("ミュート切り替え", sut.GlobalShortcutStatusMessage);

        // Act 3: Resume() 後の RegistrationSummaryChanged で最新警告へ更新されること
        isSuspended = false;
        hotkeyManagerMock.Raise(m => m.RegistrationSummaryChanged += null, resumedConflictSummary);
        Assert.Contains("再生 / 一時停止", sut.GlobalShortcutStatusMessage);
        Assert.Contains("競合", sut.GlobalShortcutStatusMessage);

        // Act 4: DetachExternalSubscriptions 後はイベント通知を受け取らないこと
        sut.DetachExternalSubscriptions();
        hotkeyManagerMock.Raise(m => m.RegistrationSummaryChanged += null, AudioEffector.Application.Common.GlobalHotkeyRegistrationSummary.Empty);
        Assert.Contains("再生 / 一時停止", sut.GlobalShortcutStatusMessage);
    }
}
