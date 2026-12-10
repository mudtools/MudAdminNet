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

    /// <summary>当前存活 stdio 客户端键（用于 Ai:Mcp:Stdio:MaxProcesses 限流）</summary>
    private readonly HashSet<string> _stdioClientKeys = new(StringComparer.Ordinal);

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

            var activeKeys = servers.Select(CacheKey).ToHashSet(StringComparer.Ordinal);
            await RemoveStaleClientsAsync(activeKeys);

            var groups = new List<AiMcpServerTools>(servers.Count);
            foreach (var server in servers)
            {
                var key = CacheKey(server);
                if (_cache.TryGetValue(key, out var cached)
                    && DateTimeOffset.UtcNow < cached.ExpiresAt)
                {
                    groups.Add(new AiMcpServerTools(server.Id.ToString(CultureInfo.InvariantCulture), server.Name, cached.Tools));
                    continue;
                }

                try
                {
                    // stdio 发现阶段受 Ai:Mcp:Stdio:TimeoutSeconds 约束，避免子进程卡死拖垮整轮工具装配
                    using var timeout = CreateStdioTimeout(server, ct);
                    var token = timeout?.Token ?? ct;
                    var client = await GetOrConnectAsync(server, key, token);
                    var discovered = await client.ListToolsAsync(cancellationToken: token);
                    var tools = FilterEnabled(server, discovered.Cast<AIFunction>().ToArray());
                    _cache[key] = new McpServerCacheEntry(server.Version, tools, DateTimeOffset.UtcNow.Add(CacheTtl));
                    groups.Add(new AiMcpServerTools(server.Id.ToString(CultureInfo.InvariantCulture), server.Name, tools));
                    Log.LogInformation1(_logger, server.Id, server.Name, tools.Count);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    Log.LogWarning2(_logger, ex, server.Id, server.Name);
                    await DisposeClientAsync(key);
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

    /// <summary>按勾选清单过滤 MCP 工具（空/ null = 全量暴露）；未勾选的工具不进入目录与调用面。</summary>
    private static IReadOnlyList<AIFunction> FilterEnabled(AiMcpServerConnection server, IReadOnlyList<AIFunction> tools)
    {
        var enabled = server.EnabledTools;
        if (enabled is not { Count: > 0 })
        {
            return tools;
        }
        var selected = enabled.ToHashSet(StringComparer.Ordinal);
        return tools.Where(tool => selected.Contains(tool.Name)).ToArray();
    }

    private async Task RemoveStaleClientsAsync(HashSet<string> activeKeys)
    {
        foreach (var key in _clients.Keys.Concat(_cache.Keys).Distinct(StringComparer.Ordinal)
                     .Where(key => !activeKeys.Contains(key)).ToArray())
        {
            _cache.Remove(key);
            await DisposeClientAsync(key);
        }
    }

    /// <summary>关闭并移除缓存客户端；stdio 客户端同时释放子进程，失败只记调试日志。</summary>
    private async Task DisposeClientAsync(string key)
    {
        _stdioClientKeys.Remove(key);
        if (!_clients.Remove(key, out var client))
        {
            return;
        }
        try
        {
            await client.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.LogDebug3(_logger, ex);
        }
    }

    /// <summary>stdio 发现超时：取值受限，避免配置失误造成无限等待。</summary>
    private CancellationTokenSource? CreateStdioTimeout(AiMcpServerConnection server, CancellationToken ct)
    {
        if (!IsStdio(server))
        {
            return null;
        }

        var seconds = Math.Clamp(options?.CurrentValue.Mcp.Stdio.TimeoutSeconds ?? 60, 5, 600);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }

    private static bool IsStdio(AiMcpServerConnection server)
        => string.Equals(server.TransportType, SysAiMcpServer.TransportStdio, StringComparison.OrdinalIgnoreCase);

    private async Task<McpClient> GetOrConnectAsync(AiMcpServerConnection server, string key,
        CancellationToken ct)
    {
        if (_clients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var stdio = IsStdio(server);
        if (stdio)
        {
            var maxProcesses = Math.Max(1, options?.CurrentValue.Mcp.Stdio.MaxProcesses ?? 4);
            if (_stdioClientKeys.Count >= maxProcesses)
            {
                throw new InvalidOperationException(
                    $"MCP stdio 进程数已达上限（{maxProcesses}），请停用不再使用的 stdio 服务");
            }
        }

        var httpClient = httpClientFactory.CreateClient(HttpClientName);
        var transport = CreateTransport(server, httpClient);

        var client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new Implementation { Name = "mudadmin-net", Version = "1.0.0" }
        }, loggerFactory, ct);

        _clients[key] = client;
        if (stdio)
        {
            _stdioClientKeys.Add(key);
        }
        return client;
    }

    /// <summary>
    /// 按传输类型创建客户端传输：stdio 走子进程（命令白名单 + 不继承宿主环境变量），
    /// HTTP 走 SDK 的 <see cref="HttpTransportMode"/>（auto/streamable_http/sse），不另写 SSE 实现。
    /// </summary>
    internal IClientTransport CreateTransport(AiMcpServerConnection server, HttpClient httpClient)
    {
        if (IsStdio(server))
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
            EnvironmentVariables = server.Environment?.ToDictionary(pair => pair.Key, pair => (string?)pair.Value,
                StringComparer.Ordinal),
            InheritEnvironmentVariables = false
        }, loggerFactory);
    }

    /// <summary>缓存键含勾选工具清单：改动勾选后无需等版本号即可生效。</summary>
    private static string CacheKey(AiMcpServerConnection server)
        => $"{server.Id}:{server.Version}:{(server.EnabledTools is { Count: > 0 } list ? string.Join(',', list) : "*")}";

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
        _stdioClientKeys.Clear();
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
