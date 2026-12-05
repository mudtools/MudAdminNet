using System.Globalization;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai;

public sealed record AiMcpServerTools(string ServerId, string ServerName, IReadOnlyList<AIFunction> Tools);

public interface IMcpClientToolSource
{
    ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default);

    ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default);
}

public sealed partial class McpClientToolSource(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    ILoggerFactory loggerFactory,
    IOptionsMonitor<AiOptions>? options = null) : IMcpClientToolSource, IAsyncDisposable
{
    public const string HttpClientName = "mcp-client";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

    private readonly ILogger _logger = loggerFactory.CreateLogger<McpClientToolSource>();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, McpClient> _clients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, McpServerCacheEntry> _cache = new(StringComparer.Ordinal);

    public async ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
    {
        var groups = await GetToolsByServerAsync(ct);
        return groups.SelectMany(group => group.Tools).ToArray();
    }

    public async ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            List<AiMcpServerConnection> servers;
            using (var scope = scopeFactory.CreateScope())
            {
                var directory = scope.ServiceProvider.GetRequiredService<IAiMcpServerDirectory>();
                servers = (await directory.ListEnabledAsync(ct)).ToList();
            }

            var activeKeys = servers.Select(server => CacheKey(server.Id, server.Version)).ToHashSet(StringComparer.Ordinal);
            await RemoveStaleClientsAsync(activeKeys);

            var groups = new List<AiMcpServerTools>(servers.Count);
            foreach (var server in servers)
            {
                var key = CacheKey(server.Id, server.Version);
                if (_cache.TryGetValue(key, out var cached)
                    && DateTimeOffset.UtcNow < cached.ExpiresAt)
                {
                    groups.Add(new AiMcpServerTools(server.Id.ToString(CultureInfo.InvariantCulture), server.Name, cached.Tools));
                    continue;
                }

                try
                {
                    var client = await GetOrConnectAsync(server, key, ct);
                    var discovered = await client.ListToolsAsync(cancellationToken: ct);
                    var tools = discovered.Cast<AIFunction>().ToArray();
                    _cache[key] = new McpServerCacheEntry(server.Version, tools, DateTimeOffset.UtcNow.Add(CacheTtl));
                    groups.Add(new AiMcpServerTools(server.Id.ToString(CultureInfo.InvariantCulture), server.Name, tools));
                    Log.LogInformation1(_logger, server.Id, server.Name, tools.Length);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Log.LogWarning2(_logger, ex, server.Id, server.Name);
                    if (_cache.TryGetValue(key, out var fallback))
                    {
                        groups.Add(new AiMcpServerTools(server.Id.ToString(CultureInfo.InvariantCulture), server.Name, fallback.Tools));
                    }
                }
            }

            return groups;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RemoveStaleClientsAsync(HashSet<string> activeKeys)
    {
        foreach (var key in _clients.Keys.Concat(_cache.Keys).Distinct(StringComparer.Ordinal)
                     .Where(key => !activeKeys.Contains(key)).ToArray())
        {
            _cache.Remove(key);
            if (!_clients.Remove(key, out var staleClient))
            {
                continue;
            }
            try
            {
                await staleClient.DisposeAsync();
            }
            catch (Exception ex)
            {
                Log.LogDebug3(_logger, ex);
            }
        }
    }

    private async Task<McpClient> GetOrConnectAsync(AiMcpServerConnection server, string key,
        CancellationToken ct)
    {
        if (_clients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var httpClient = httpClientFactory.CreateClient(HttpClientName);
        var transport = CreateTransport(server, httpClient);

        var client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new Implementation { Name = "mudadmin-net", Version = "1.0.0" }
        }, loggerFactory, ct);

        _clients[key] = client;
        return client;
    }

    /// <summary>
    /// 按传输类型创建客户端传输：stdio 走子进程（命令白名单 + 不继承宿主环境变量），
    /// HTTP 走 SDK 的 <see cref="HttpTransportMode"/>（auto/streamable_http/sse），不另写 SSE 实现。
    /// </summary>
    private IClientTransport CreateTransport(AiMcpServerConnection server, HttpClient httpClient)
    {
        if (string.Equals(server.TransportType, SysAiMcpServer.TransportStdio, StringComparison.OrdinalIgnoreCase))
        {
            return CreateStdioTransport(server);
        }

        var httpOptions = new HttpClientTransportOptions
        {
            Name = server.Name,
            Endpoint = new Uri(server.Endpoint),
            TransportMode = server.TransportType switch
            {
                SysAiMcpServer.TransportStreamableHttp => HttpTransportMode.StreamableHttp,
                SysAiMcpServer.TransportSse => HttpTransportMode.Sse,
                _ => HttpTransportMode.AutoDetect
            },
            AdditionalHeaders = server.Headers.ToDictionary(header => header.Key,
                header => header.Value, StringComparer.OrdinalIgnoreCase)
        };
        return new HttpClientTransport(httpOptions, httpClient, loggerFactory, ownsHttpClient: false);
    }

    /// <summary>stdio 传输：命令必须在白名单内，且强制不继承宿主环境变量。</summary>
    private StdioClientTransport CreateStdioTransport(AiMcpServerConnection server)
    {
        var stdio = options?.CurrentValue.Mcp.Stdio;
        if (stdio is null || !stdio.Enabled)
        {
            throw new InvalidOperationException("MCP stdio 传输未启用");
        }
        if (string.IsNullOrWhiteSpace(server.Command)
            || !stdio.AllowedCommands.Any(command =>
                string.Equals(command, server.Command, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"MCP 启动命令不在白名单内：{server.Command}");
        }

        return new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = server.Name,
            Command = server.Command,
            Arguments = server.Arguments?.ToList(),
            EnvironmentVariables = server.Environment?.ToDictionary(pair => pair.Key, pair => pair.Value,
                StringComparer.Ordinal),
            InheritEnvironmentVariables = false
        }, loggerFactory);
    }

    private static string CacheKey(long serverId, int configVersion) => $"{serverId}:{configVersion}";

    public async ValueTask DisposeAsync()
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
        _cache.Clear();
        _gate.Dispose();
    }

    private sealed record McpServerCacheEntry(int ConfigVersion, IReadOnlyList<AIFunction> Tools,
        DateTimeOffset ExpiresAt);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "已加载外部 MCP 工具：serverId={ServerId} server={Server} count={Count}")]
        public static partial void LogInformation1(ILogger logger, long serverId, string server, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "外部 MCP 服务不可用：serverId={ServerId} server={Server}")]
        public static partial void LogWarning2(ILogger logger, Exception exception, long serverId, string server);

        [LoggerMessage(Level = LogLevel.Debug, Message = "关闭 MCP 客户端失败")]
        public static partial void LogDebug3(ILogger logger, Exception exception);
    }
}
