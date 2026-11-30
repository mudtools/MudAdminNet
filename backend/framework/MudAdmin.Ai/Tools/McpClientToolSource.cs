using System.Globalization;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using MudAdmin.Api.Contracts.Ai;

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
    ILoggerFactory loggerFactory) : IMcpClientToolSource, IAsyncDisposable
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
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Name = server.Name,
                Endpoint = new Uri(server.Endpoint),
                AdditionalHeaders = server.Headers.ToDictionary(header => header.Key,
                    header => header.Value, StringComparer.OrdinalIgnoreCase),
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
