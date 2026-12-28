using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using MudAdmin.Api.Contracts.Context;

namespace MudAdmin.Api.Ai;

/// <summary>
/// MCP 有状态会话表：initialize 创建独立传输、服务端与 DI 作用域，后续请求按会话和登录用户复用。
/// 空闲会话自动回收，DELETE 等待进行中的请求结束后再释放资源。
/// </summary>
public sealed class McpSessionStore(
    IServiceScopeFactory scopeFactory,
    McpToolsetFactory toolsetFactory,
    ILoggerFactory loggerFactory)
    : IAsyncDisposable
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    public const string SessionHeader = "Mcp-Session-Id";
    public const int MaxSessionsPerUser = 8;
    public const int MaxSessionsTotal = 256;

    private readonly ConcurrentDictionary<string, SessionEntry> _sessions = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private int _disposed;

    public async Task<SessionEntry> Create(LoginUser user, CancellationToken ct = default)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            ThrowIfDisposed();
            await SweepCoreAsync();
            if (_sessions.Count(entry => entry.Value.UserId == user.UserId) >= MaxSessionsPerUser
                || _sessions.Count >= MaxSessionsTotal)
            {
                throw new McpSessionLimitException();
            }

            var id = Guid.NewGuid().ToString("N");
            var transport = new StreamableHttpServerTransport(loggerFactory)
            {
                Stateless = false,
                SessionId = id,
            };
            var scope = scopeFactory.CreateScope();
            var lifetime = new CancellationTokenSource();
            Task? runTask = null;
            try
            {
                var options = toolsetFactory.Create(scope.ServiceProvider, user);
                var server = McpServer.Create(transport, options, loggerFactory, scope.ServiceProvider);
                runTask = server.RunAsync(lifetime.Token);
                var entry = new SessionEntry(id, user.UserId!.Value, transport, server, lifetime, scope, runTask);
                _sessions[id] = entry;
                return entry;
            }
            catch
            {
                await lifetime.CancelAsync();
                try
                {
                    try
                    {
                        await transport.DisposeAsync();
                    }
                    catch (Exception)
                    {
                    }
                    if (runTask is not null)
                    {
                        try
                        {
                            await runTask;
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                finally
                {
                    lifetime.Dispose();
                    scope.Dispose();
                }
                throw;
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public SessionEntry? Get(string? sessionId, long userId)
        => string.IsNullOrWhiteSpace(sessionId)
            ? null
            : _sessions.TryGetValue(sessionId.Trim(), out var entry) && entry.UserId == userId ? entry : null;

    public async Task<bool> RemoveAsync(string? sessionId, long userId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }
        await _lifecycleGate.WaitAsync();
        try
        {
            var key = sessionId.Trim();
            if (!_sessions.TryGetValue(key, out var entry) || entry.UserId != userId
                || !_sessions.TryRemove(key, out _))
            {
                return false;
            }
            await entry.DisposeAsync();
            return true;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task SweepAsync()
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            await SweepCoreAsync();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task SweepCoreAsync()
    {
        var now = Environment.TickCount64;
        foreach (var (id, entry) in _sessions)
        {
            if (now - entry.LastAccessTicks <= (long)IdleTimeout.TotalMilliseconds
                || !_sessions.TryRemove(id, out var expired))
            {
                continue;
            }
            await expired.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        await _lifecycleGate.WaitAsync();
        try
        {
            var entries = _sessions.Values.ToArray();
            _sessions.Clear();
            foreach (var entry in entries)
            {
                await entry.DisposeAsync();
            }
        }
        finally
        {
            _lifecycleGate.Release();
            _lifecycleGate.Dispose();
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }

    public sealed class SessionEntry(
        string id,
        long userId,
        StreamableHttpServerTransport transport,
        McpServer server,
        CancellationTokenSource lifetime,
        IServiceScope scope,
        Task runTask) : IAsyncDisposable
    {
        private long _lastAccessTicks = Environment.TickCount64;
        private int _disposeStarted;

        public string Id { get; } = id;
        public long UserId { get; } = userId;
        public StreamableHttpServerTransport Transport { get; } = transport;
        public McpServer Server { get; } = server;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public bool IsDisposed => Volatile.Read(ref _disposeStarted) != 0;

        public long LastAccessTicks
        {
            get => Interlocked.Read(ref _lastAccessTicks);
            set => Interlocked.Exchange(ref _lastAccessTicks, value);
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
            {
                return;
            }
            await Gate.WaitAsync();
            try
            {
                await lifetime.CancelAsync();
                try
                {
                    try
                    {
                        await Transport.DisposeAsync();
                    }
                    catch (Exception)
                    {
                    }
                    try
                    {
                        await runTask;
                    }
                    catch (Exception)
                    {
                    }
                }
                finally
                {
                    lifetime.Dispose();
                    scope.Dispose();
                }
            }
            finally
            {
                // 已取得会话引用的并发请求可能仍在等待 Gate，待其退出后由 GC 回收该信号量。
                Gate.Release();
            }
        }
    }
}

public sealed class McpSessionLimitException : Exception
{
    public McpSessionLimitException()
        : base("MCP 会话数量已达上限，请先删除空闲会话")
    {
    }
}
