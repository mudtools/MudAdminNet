using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MudAdmin.Ai;

/// <summary>
/// 外部 MCP 工具来源（docs §5.8：MCP 客户端能力）：
/// 通过 MCP C# SDK 以 Streamable HTTP 连接 <see cref="AiOptions.McpServers"/> 配置的服务，
/// 拉取 <see cref="McpClientTool"/>（本质是 <see cref="AIFunction"/>）合并进 Agent 的工具集。
/// 可靠性：结果缓存 10 分钟；连接/列举失败只告警并回退旧缓存（或空列表），绝不影响本地对话。
/// </summary>
public sealed record AiMcpServerTools(string ServerName, IReadOnlyList<AIFunction> Tools);

public interface IMcpClientToolSource
{
    /// <summary>获取外部 MCP 工具（未配置/不可用返回空列表）</summary>
    ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default);

    /// <summary>按服务标识获取工具，供已发布智能体快照精确裁剪工具集。</summary>
    ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default);
}

/// <inheritdoc />
public sealed partial class McpClientToolSource(
    IOptionsMonitor<AiOptions> options,
    IHttpClientFactory httpClientFactory,
    ILoggerFactory loggerFactory) : IMcpClientToolSource, IAsyncDisposable
{
    /// <summary>命名 HttpClient</summary>
    public const string HttpClientName = "mcp-client";

    /// <summary>工具清单缓存时长</summary>
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

    private readonly ILogger _logger = loggerFactory.CreateLogger<McpClientToolSource>();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, McpClient> _clients = new(StringComparer.Ordinal);

    private IReadOnlyList<AiMcpServerTools>? _cache;
    private DateTimeOffset _expiresAt;
    private string _fingerprint = string.Empty;

    public async ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
    {
        var groups = await GetToolsByServerAsync(ct);
        return groups.SelectMany(group => group.Tools).ToArray();
    }

    public async ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default)
    {
        var servers = options.CurrentValue.McpServers
            .Where(server => !string.IsNullOrWhiteSpace(server.Endpoint))
            .ToList();
        if (servers.Count == 0)
        {
            return [];
        }

        var fingerprint = BuildFingerprint(servers);
        if (_cache is not null && _fingerprint == fingerprint && DateTimeOffset.UtcNow < _expiresAt)
        {
            return _cache;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_cache is not null && _fingerprint == fingerprint && DateTimeOffset.UtcNow < _expiresAt)
            {
                return _cache;
            }

            if (_fingerprint != fingerprint)
            {
                await DisposeClientsAsync();
                _fingerprint = fingerprint;
            }

            var groups = new List<AiMcpServerTools>();
            foreach (var server in servers)
            {
                try
                {
                    var client = await GetOrConnectAsync(server, ct);
                    var serverTools = await client.ListToolsAsync(cancellationToken: ct);
                    groups.Add(new AiMcpServerTools(server.Name, serverTools.Cast<AIFunction>().ToArray()));
                    Log.LogInformation1(_logger, server.Name, serverTools.Count);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // 调用方未取消时的取消异常来自 HttpClient 超时，按远端不可用降级；调用方取消照常上抛
                    Log.LogWarning2(_logger, ex, server.Name, server.Endpoint);
                }
            }

            _cache = groups;
            _expiresAt = DateTimeOffset.UtcNow.Add(CacheTtl);
            return groups;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<McpClient> GetOrConnectAsync(AiMcpServerOptions server, CancellationToken ct)
    {
        var key = server.Endpoint.Trim();
        if (_clients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var httpClient = httpClientFactory.CreateClient(HttpClientName);
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Name = server.Name,
                Endpoint = new Uri(key),
                AdditionalHeaders = server.Headers,
            },
            httpClient,
            loggerFactory,
            ownsHttpClient: false);

        var client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new Implementation { Name = "mudadmin-net", Version = "1.0.0" }
        }, loggerFactory, ct);

        _clients[key] = client;
        return client;
    }

    private static string BuildFingerprint(IEnumerable<AiMcpServerOptions> servers)
        => string.Join(';', servers.Select(server =>
            $"{server.Name}|{server.Endpoint}|{string.Join(',', server.Headers.Select(h => $"{h.Key}={h.Value}"))}"));

    private async Task DisposeClientsAsync()
    {
        foreach (var client in _clients.Values)
        {
            try
            {
                await client.DisposeAsync();
            }
            catch (Exception ex)
            {
                Log.LogDebug3(_logger, ex);
            }
        }
        _clients.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        await DisposeClientsAsync();
        _gate.Dispose();
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "已加载外部 MCP 工具：server={Server} count={Count}")]
        public static partial void LogInformation1(ILogger logger, string server, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "外部 MCP 服务不可用，已跳过：server={Server} endpoint={Endpoint}")]
        public static partial void LogWarning2(ILogger logger, Exception exception, string server, string endpoint);

        [LoggerMessage(Level = LogLevel.Debug, Message = "关闭 MCP 客户端失败")]
        public static partial void LogDebug3(ILogger logger, Exception exception);

    }
}
