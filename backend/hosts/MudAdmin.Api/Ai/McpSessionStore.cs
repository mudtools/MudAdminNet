using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MudAdmin.Api.Ai;

/// <summary>
/// MCP 有状态会话表（Streamable HTTP 的 <c>Mcp-Session-Id</c>）：
/// initialize 时创建「传输 + McpServer + 串行门」，后续请求按会话 id 复用同一传输；
/// 空闲超过 <see cref="IdleTimeout"/> 自动回收，DELETE 立即销毁。
/// 说明：会话保存在进程内，多实例部署时同一会话需粘在同一节点（工具为只读查询，跨节点重建无副作用）。
/// </summary>
public sealed class McpSessionStore(IServiceScopeFactory scopeFactory, ILoggerFactory loggerFactory)
    : IAsyncDisposable
{
    /// <summary>会话空闲回收时长</summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);

    /// <summary>会话响应头名（MCP 规范）</summary>
    public const string SessionHeader = "Mcp-Session-Id";

    private readonly ConcurrentDictionary<string, SessionEntry> _sessions = new(StringComparer.Ordinal);

    /// <summary>创建会话（initialize 后由端点把 <see cref="SessionEntry.Id"/> 回写响应头）</summary>
    public SessionEntry Create(McpServerOptions options)
    {
        var id = Guid.NewGuid().ToString("N");
        var transport = new StreamableHttpServerTransport(loggerFactory)
        {
            Stateless = false,
            SessionId = id,
        };

        // 会话必须持有自己的 DI 作用域：SDK 在后台循环里解析服务，若复用某个请求的容器，
        // 请求结束即被释放，后续 tools/call 会解析失败
        var scope = scopeFactory.CreateScope();
        var lifetime = new CancellationTokenSource();
        var server = McpServer.Create(transport, options, loggerFactory, scope.ServiceProvider);
        _ = server.RunAsync(lifetime.Token);

        var entry = new SessionEntry(id, transport, server, lifetime, scope);
        _sessions[id] = entry;
        return entry;
    }

    /// <summary>按会话 id 取会话（不存在或已回收返回 null）</summary>
    public SessionEntry? Get(string? sessionId)
        => string.IsNullOrWhiteSpace(sessionId)
            ? null
            : _sessions.TryGetValue(sessionId.Trim(), out var entry) ? entry : null;

    /// <summary>销毁会话（DELETE / 到期回收）</summary>
    public async Task<bool> RemoveAsync(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_sessions.TryRemove(sessionId.Trim(), out var entry))
        {
            return false;
        }

        await entry.DisposeAsync();
        return true;
    }

    /// <summary>回收空闲会话（每次请求前轻量扫描）</summary>
    public async Task SweepAsync()
    {
        var now = Environment.TickCount64;
        foreach (var (id, entry) in _sessions)
        {
            if (now - entry.LastAccessTicks <= (long)IdleTimeout.TotalMilliseconds)
            {
                continue;
            }
            if (_sessions.TryRemove(id, out var expired))
            {
                await expired.DisposeAsync();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var entry in _sessions.Values)
        {
            await entry.DisposeAsync();
        }
        _sessions.Clear();
    }

    /// <summary>单个会话：传输 + 服务端 + 串行门（同一会话的 POST 不可并发写响应）</summary>
    public sealed class SessionEntry(
        string id,
        StreamableHttpServerTransport transport,
        McpServer server,
        CancellationTokenSource lifetime,
        IServiceScope scope) : IAsyncDisposable
    {
        private long _lastAccessTicks = Environment.TickCount64;

        /// <summary>会话 id</summary>
        public string Id { get; } = id;

        /// <summary>SDK 传输</summary>
        public StreamableHttpServerTransport Transport { get; } = transport;

        /// <summary>SDK 服务端</summary>
        public McpServer Server { get; } = server;

        /// <summary>会话串行门</summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>最近一次访问（毫秒计时，用于空闲回收）</summary>
        public long LastAccessTicks
        {
            get => Interlocked.Read(ref _lastAccessTicks);
            set => Interlocked.Exchange(ref _lastAccessTicks, value);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await lifetime.CancelAsync();
                await Transport.DisposeAsync();
            }
            catch (Exception)
            {
                // 会话销毁以清理为目的，异常不外抛
            }
            finally
            {
                Gate.Dispose();
                lifetime.Dispose();
                scope.Dispose();
            }
        }
    }
}
