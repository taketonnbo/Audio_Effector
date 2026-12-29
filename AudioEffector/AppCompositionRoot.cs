using System;
using AudioEffector.Application;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Infrastructure;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Infrastructure.Windows;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AudioEffector;

/// <summary>
/// Presentation 層（ViewModel）から Infrastructure 層具象クラスへの直接依存を排除しつつ、
/// 非 DI 構成・部分スタブ構成（単体テスト等）でのサービス解決を補完する Composition Root ヘルパー
/// </summary>
internal static class AppCompositionRoot
{
    private static readonly Type[] PropagatedServiceTypes =
    [
        typeof(IDataDirectoryProvider),
        typeof(IJsonFileLockHelper),
        typeof(IFileSystemService),
        typeof(IStartupManager),
        typeof(IGlobalHotkeyManager),
        typeof(IUiDispatcher),
        typeof(ISettingsRepository),
        typeof(ISettingsService),
        typeof(IUiSettingsService),
        typeof(IAudioEngine),
        typeof(IAudioService),
        typeof(ITrackRepository),
        typeof(ITrackScanCacheStore),
        typeof(IFavoriteRepository),
        typeof(IPlaylistRepository),
        typeof(IListeningStatsRepository),
        typeof(IRecentTrackRepository),
        typeof(ITagRepository),
        typeof(IMetadataExtractor),
        typeof(IAlbumArtLoader),
        typeof(IAlbumArtDiskCache),
        typeof(IEventBus),
        typeof(IAudioTranscodeService),
        typeof(IDeviceTransferGateway),
        typeof(ILrcParser),
        typeof(ILyricsProvider),
        typeof(ITextEncodingService),
        typeof(ILocalSpeechModelManager),
        typeof(IAudioAlignmentEngine),
        typeof(IDataDirectoryMigrationService),
        typeof(ILogConfigurationManager),
        typeof(LibraryApplicationService),
        typeof(ListeningStatsApplicationService),
        typeof(LyricsApplicationService),
        typeof(LrcGenerationApplicationService),
        typeof(SmartTagsApplicationService),
        typeof(LibraryStatsApplicationService),
        typeof(IToastService),
        typeof(IDialogService)
    ];

    /// <summary>
    /// 既存の <see cref="IServiceProvider"/>（任意）に登録済みのサービスを優先継承し、
    /// 未登録の基盤・アプリケーションサービスのみを補完したフォールバック用 <see cref="ServiceProvider"/> を生成します。
    /// </summary>
    /// <param name="existingProvider">既存のサービスプロバイダー（未構成時は <see langword="null"/>）</param>
    /// <returns>呼び出し元が所有・破棄すべき <see cref="ServiceProvider"/></returns>
    internal static ServiceProvider CreateFallbackServiceProvider(IServiceProvider? existingProvider)
    {
        var services = new ServiceCollection();
        var existingDataDirectoryProvider = existingProvider?.GetService<IDataDirectoryProvider>();

        services.AddInfrastructureServices(existingDataDirectoryProvider?.DataDirectory);
        services.AddApplicationServices();
        services.Replace(ServiceDescriptor.Singleton<IUiDispatcher, WpfUiDispatcher>());
        // 部分スタブ構成（単体テストで ISettingsService のみモック登録し IUiSettingsService 未登録の場合）では
        // 実 %APPDATA% の ui_settings.json への意図しない読み書きを防ぐためインメモリ実装へフォールバックする
        bool isMockedSettingsOnly = existingProvider != null
            && existingProvider.GetService<IUiSettingsService>() == null
            && existingProvider.GetService<ISettingsService>() is { } existingSettings
            && existingSettings is not SettingsApplicationService;
        if (isMockedSettingsOnly)
        {
            services.TryAddSingleton<IUiSettingsService>(_ => new InMemoryUiSettingsService());
        }
        else
        {
            services.TryAddSingleton<IUiSettingsService, UiSettingsService>();
        }
        services.TryAddSingleton<IDialogService, DialogService>();
        services.TryAddSingleton<IToastService, ToastService>();

        if (existingProvider != null)
        {
            foreach (Type serviceType in PropagatedServiceTypes)
            {
                object? existingInstance = existingProvider.GetService(serviceType);
                if (existingInstance != null)
                {
                    services.Replace(ServiceDescriptor.Singleton(serviceType, existingInstance));
                }
            }
        }

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// 非 DI 構成・部分スタブ構成向けに、コンテナ全体を構築せず軽量に既定の <see cref="IMetadataExtractor"/> を生成します。
    /// </summary>
    /// <returns>既定の <see cref="IMetadataExtractor"/> インスタンス</returns>
    internal static IMetadataExtractor CreateDefaultMetadataExtractor()
        => new TagLibMetadataExtractor();

    /// <summary>
    /// 非 DI 構成・部分スタブ構成向けに、コンテナ全体を構築せず軽量に既定の <see cref="IStartupManager"/> を生成します。
    /// </summary>
    /// <returns>既定の <see cref="IStartupManager"/> インスタンス</returns>
    internal static IStartupManager CreateDefaultStartupManager()
        => new WindowsStartupManager();
}
