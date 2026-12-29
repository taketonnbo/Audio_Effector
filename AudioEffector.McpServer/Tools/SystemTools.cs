using System.ComponentModel;
using System.Globalization;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Repositories;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.McpServer.Configuration;
using AudioEffector.McpServer.DependencyInjection;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using McpAppOptions = AudioEffector.McpServer.Configuration.McpServerOptions;

namespace AudioEffector.McpServer.Tools;

/// <summary>
/// MCP サーバの接続疎通および稼働状態を確認するためのリファレンスツール群です。
/// </summary>
[McpServerToolType]
public sealed class SystemTools
{
    /// <summary>
    /// WPF 本体との IPC 接続が疎通可能な状態値。
    /// </summary>
    public const string WPF_IPC_STATUS_CONNECTED = "connected";

    /// <summary>
    /// WPF 本体との IPC 接続が未接続または疎通不可の状態値。
    /// </summary>
    public const string WPF_IPC_STATUS_DISCONNECTED = "disconnected";

    /// <summary>
    /// IPC プローブ未構成時の WPF 連携状態値。
    /// </summary>
    public const string WPF_IPC_STATUS_NOT_CONFIGURED = "not_configured";

    private static readonly Action<ILogger, Exception?> LogIpcProbeFailedDelegate =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(3001, "WpfIpcProbeFailed"),
            "WPF IPC 接続状態の確認中に例外が発生したため、disconnected として扱います。");

    private readonly McpAppOptions _options;
    private readonly IDataDirectoryProvider _dataDirectoryProvider;
    private readonly ITrackRepository _trackRepository;
    private readonly ILogger<SystemTools> _logger;
    private readonly IIpcReadinessProbe? _ipcReadinessProbe;
    private readonly string _serverVersion;

    /// <summary>
    /// <see cref="SystemTools"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="options">MCP サーバ起動オプション。</param>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ。</param>
    /// <param name="trackRepository">楽曲リポジトリ。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <param name="ipcReadinessProbe">WPF 本体との IPC 疎通確認プローブ（未構成時は <see langword="null"/>）。</param>
    public SystemTools(
        McpAppOptions options,
        IDataDirectoryProvider dataDirectoryProvider,
        ITrackRepository trackRepository,
        ILogger<SystemTools> logger,
        IIpcReadinessProbe? ipcReadinessProbe = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataDirectoryProvider);
        ArgumentNullException.ThrowIfNull(trackRepository);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _dataDirectoryProvider = dataDirectoryProvider;
        _trackRepository = trackRepository;
        _logger = logger;
        _ipcReadinessProbe = ipcReadinessProbe;
        _serverVersion = McpServiceCollectionExtensions.GetServerVersion(typeof(SystemTools).Assembly);
    }

    /// <summary>
    /// MCP サーバの稼働状態と接続疎通を確認します。
    /// </summary>
    /// <param name="message">エコー確認用の任意メッセージ（省略可）。</param>
    /// <returns>疎通結果を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "ping")]
    [Description("MCP サーバの稼働状態と接続疎通を確認します。")]
    public CallToolResult Ping(
        [Description("エコー確認用の任意メッセージ（省略可）")] string? message = null)
    {
        try
        {
            var response = new PingResponse(
                Status: "ok",
                ServerName: McpServiceCollectionExtensions.SERVER_NAME,
                Version: _serverVersion,
                Transport: GetTransportName(_options.Transport),
                Echo: message,
                TimestampUtc: DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// MCP サーバの構成情報・ライブラリ登録楽曲件数・WPF 本体との連携状態を取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>サーバ情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_server_info")]
    [Description("MCP サーバの構成情報・ライブラリ登録楽曲件数・WPF 本体との連携状態を取得します。")]
    public async Task<CallToolResult> GetServerInfoAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            int trackCount = _trackRepository is JsonTrackRepository jsonTrackRepository
                ? await jsonTrackRepository.GetVerifiedAvailableCountAsync(cancellationToken).ConfigureAwait(false)
                : (await _trackRepository.GetAvailableAsync(cancellationToken).ConfigureAwait(false)).Count;
            string wpfIpcStatus = await GetWpfIpcStatusAsync(cancellationToken).ConfigureAwait(false);
            var response = new ServerInfoResponse(
                ServerName: McpServiceCollectionExtensions.SERVER_NAME,
                Version: _serverVersion,
                Transport: GetTransportName(_options.Transport),
                DataDirectory: _dataDirectoryProvider.DataDirectory,
                LibraryTrackCount: trackCount,
                WpfIpcStatus: wpfIpcStatus);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    private static string GetTransportName(McpTransportMode transport)
    {
        return transport switch
        {
            McpTransportMode.Stdio => "stdio",
            McpTransportMode.Http => "http",
            _ => transport.ToString().ToLowerInvariant(),
        };
    }

    private async Task<string> GetWpfIpcStatusAsync(CancellationToken cancellationToken)
    {
        if (_ipcReadinessProbe is null)
        {
            return WPF_IPC_STATUS_NOT_CONFIGURED;
        }

        try
        {
            bool isReady = await _ipcReadinessProbe.IsReadyAsync(cancellationToken).ConfigureAwait(false);
            return isReady ? WPF_IPC_STATUS_CONNECTED : WPF_IPC_STATUS_DISCONNECTED;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogIpcProbeFailedDelegate(_logger, ex);
            return WPF_IPC_STATUS_DISCONNECTED;
        }
    }
}
