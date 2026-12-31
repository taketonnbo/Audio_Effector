using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Application;

/// <summary>
/// アプリケーション層のサービス登録拡張メソッドを提供するクラス
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// アプリケーション層の各サービスおよびEventBusをDIコンテナに登録します
    /// </summary>
    /// <param name="services">登録対象のサービスコレクション</param>
    /// <returns>サービス登録後のサービスコレクション</returns>
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // イベントバス・共通 Undo / Redo 履歴（全体共有）
        services.AddSingleton<IEventBus, InMemoryEventBus>();
        services.AddSingleton<IUndoRedoService, UndoRedoService>();

        // 各アプリケーションサービス
        services.AddSingleton<AudioApplicationService>();
        services.AddSingleton<LibraryApplicationService>();
        services.AddSingleton<PlaylistApplicationService>();
        services.AddSingleton<EqualizerApplicationService>();
        services.AddSingleton<EqualizerAutoSwitchService>();
        services.AddSingleton<DataTransferApplicationService>();
        services.AddSingleton(sp => sp.GetRequiredService<DataTransferApplicationService>().StorageClientFactory);
        services.AddSingleton<SettingsApplicationService>();
        services.AddSingleton<ISettingsService>(sp => sp.GetRequiredService<SettingsApplicationService>());
        services.AddSingleton<IDataDirectoryMigrationService, DataDirectoryMigrationService>();
        services.AddSingleton<LyricsApplicationService>();
        services.AddSingleton<LyricsForcedAligner>();
        services.AddSingleton<LrcGenerationApplicationService>();
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<LibraryStatsApplicationService>();
        services.AddSingleton(sp => new SmartTagsApplicationService(
            sp.GetRequiredService<Domain.Repositories.ITagRepository>(),
            sp.GetRequiredService<PlaylistApplicationService>()));

        return services;
    }
}
