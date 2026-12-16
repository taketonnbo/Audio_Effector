using System;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.Presentation.Settings;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Settings;

/// <summary>
/// <see cref="SettingsSyncRunner"/> が WPF STA スレッド（<see cref="DispatcherSynchronizationContext"/> 環境）上で
/// 実体 <see cref="SettingsApplicationService"/> をデッドロックなしで同期実行できることを検証する回帰テストです
/// </summary>
[Trait("Category", "Integration")]
public sealed class SettingsSyncRunnerTests
{
    /// <summary>
    /// DispatcherSynchronizationContext が設定された STA スレッド上で LoadSettings / UpdateSettings /
    /// LoadSystemSettings / UpdateSystemSettings を呼び出してもデッドロックせず永続化・再読込できることを検証します
    /// </summary>
    [Fact]
    public void RunInStaThread_DispatcherSynchronizationContext上でSettingsSyncRunner実行時_デッドロックせず永続化できること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AE_SyncRunner_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string settingsPath = Path.Combine(tempDir, "settings.json");
            var provider = new DataDirectoryProvider(tempDir);
            var lockHelper = JsonFileLockHelper.Default;
            using var repository = new JsonSettingsRepository(settingsPath, lockHelper);
            using var settingsService = new SettingsApplicationService(repository, provider, lockHelper);

            AppSettings? loadedApp = null;
            SystemAppSettings? loadedSystem = null;
            bool isDispatcherSyncContext = false;

            // Act
            WpfStaTestHelper.RunInStaThread(() =>
            {
                isDispatcherSyncContext = SynchronizationContext.Current is DispatcherSynchronizationContext;
                SettingsSyncRunner.UpdateSettings(
                    settingsService,
                    s => s.WithPlayback(p => p.WithVolume(0.42f)));
                SettingsSyncRunner.UpdateSystemSettings(
                    settingsService,
                    s => s.WithStartMinimized(true));

                loadedApp = SettingsSyncRunner.LoadSettings(settingsService);
                loadedSystem = SettingsSyncRunner.LoadSystemSettings(settingsService);
            });

            // Assert
            Assert.True(isDispatcherSyncContext);
            Assert.NotNull(loadedApp);
            Assert.NotNull(loadedSystem);
            Assert.Equal(0.42f, loadedApp!.Playback.Volume.Value, precision: 2);
            Assert.True(loadedSystem!.StartMinimized);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
