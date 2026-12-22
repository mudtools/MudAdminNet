using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Push;

/// <summary>
/// SSE 推送会话管理器（docs/需求说明-01-系统基础设施.md），仅宿主持有（SSE 依赖 HttpContext 响应流），经 IPushSessionManager 端口暴露给业务侧。
/// <list type="bullet">
/// <item>会话按 (userId, connectionId) 登记在当前节点：同一标签页重连幂等替换旧连接（旧连接收 kicked），不同标签页各自 connectionId 并存互不踢线；</item>
/// <item>所有移除一律实例比对（TryRemove）：旧请求的收尾摘不掉重连后的新会话；关闭只发信号（SseClient.CloseAsync），由控制器收口结束 HTTP 请求，不跨线程 Dispose 响应流；</item>
/// <item>启动时订阅 Redis 主题 global:message 与 session-revoked，主题不可用时降级为本节点投递；后台心跳（默认 60s 注释帧）维护活性，写失败即摘除失效连接并周期复验会话有效性。</item>
/// </list>
/// </summary>
public sealed partial class SseSessionManager : IPushSessionManager, IHostedService, IConnectionSwappedHandler, IDisposable
{
    private const string TopicName = "global:message";
    private const string KickedPayload = """{"reason":"kicked"}""";
    private const string RevokedPayload = """{"reason":"revoked"}""";
    private const string TooManyPayload = """{"reason":"too-many-connections"}""";

    /// <summary>userId → (connectionId → client)：两级字典让"按用户广播"与"按连接精确定位"都不需要线性扫描</summary>
    private readonly ConcurrentDictionary<long, ConcurrentDictionary<string, SseClient>> _sessions = new();

    private readonly IPubSubBus _bus;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly PushOptions _options;
    private readonly bool _redisConfigured;
    private readonly ILogger<SseSessionManager> _logger;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly TimeSpan _heartbeatInterval;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>心跳循环任务（StopAsync 需观察它，避免 fire-and-forget 丢异常）</summary>
    private Task? _heartbeat;

    /// <summary>主题通道是否就绪：未就绪时发布直接走本节点投递，不触发 Redis 异常</summary>
    private volatile bool _busReady;

    public SseSessionManager(IPubSubBus bus, IOptions<PushOptions> options, IOptions<RedisOptions> redisOptions,
        IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<SseSessionManager> logger)
    {
        _bus = bus;
        _options = options.Value;
        _redisConfigured = redisOptions.Value.IsConfigured;
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;
        _heartbeatInterval = TimeSpan.FromSeconds(Math.Max(1, _options.HeartbeatIntervalSeconds));
        _jsonOptions = JsonDefaults.Web;
    }

    /// <summary>推送开关（<c>Message:Enabled</c>，唯一事实来源：宿主注册与端点拦截共用）</summary>
    public bool Enabled => _options.Enabled;

    /// <summary>全局消息主题</summary>
    internal string Topic { get; } = TopicName;

    /// <summary>已启动信号（测试/冒烟用：确保订阅完成后才发布）</summary>
    internal Task Started => _started.Task;

    /// <summary>当前节点在线连接数（测试/排障用）</summary>
    internal int ConnectionCount => _sessions.Values.Sum(perUser => perUser.Count);

    // 连接登记与注销

    /// <summary>
    /// 建立 SSE 连接（由 <see cref="Controllers.Push.SseController"/> 调用）。
    /// 顺序固定为"先入表、再关旧"：反序会在关闭期间出现"键已删、新未入"的空窗，期间推送被静默丢弃。
    /// </summary>
    public async Task ConnectAsync(SseClient client, CancellationToken ct = default)
    {
        var perUser = _sessions.GetOrAdd(client.UserId,
            static _ => new ConcurrentDictionary<string, SseClient>(StringComparer.Ordinal));

        // 同一 connectionId 视为同一标签页的重连：登记新实例后立即关闭旧实例（旧实例收 kicked）。
        // AddOrUpdate 的更新委托按桶加锁执行，闭包捕获的是"本次替换掉的实例"，并发重连也不会漏关。
        SseClient? previous = null;
        perUser.AddOrUpdate(client.ConnectionId, client, (_, existing) =>
        {
            previous = existing;
            return client;
        });
        if (previous is not null && !ReferenceEquals(previous, client))
        {
            await previous.CloseAsync(PushFrame.KickedEvent, KickedPayload);
            Log.LogDebug1(_logger, client.UserId, client.ConnectionId);
        }

        await EnforceConnectionLimitAsync(client, perUser);
        await client.SendCommentAsync("connected");
        Log.LogDebug2(_logger, client.UserId, client.ConnectionId);
    }

    /// <summary>
    /// 注销连接（控制器收尾唯一入口）：按实例比对移除，旧请求的收尾不会摘掉重连后的新会话。
    /// </summary>
    public Task DisconnectAsync(SseClient client, CancellationToken ct = default)
    {
        if (TryRemove(client.UserId, client.ConnectionId, client))
        {
            client.Close();
            Log.LogDebug3(_logger, client.UserId, client.ConnectionId);
        }

        return Task.CompletedTask;
    }

    // IPushSessionManager

    public async Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default)
    {
        if (payload is null || !_sessions.TryGetValue(userId, out var perUser))
        {
            return;
        }

        // 一条消息只序列化一次，多连接复用；写帧使用连接自身令牌，业务请求取消不会误杀连接
        var json = Serialize(payload);
        foreach (var client in perUser.Values.ToArray())
        {
            if (!await client.SendMessageAsync(json, payload.MessageId))
            {
                TryRemove(userId, client.ConnectionId, client);
            }
        }
    }

    public async Task SendMessageAsync(PushPayload payload, CancellationToken ct = default)
    {
        if (payload is null)
        {
            return;
        }

        var json = Serialize(payload);
        foreach (var (userId, perUser) in _sessions)
        {
            foreach (var client in perUser.Values.ToArray())
            {
                if (!await client.SendMessageAsync(json, payload.MessageId))
                {
                    TryRemove(userId, client.ConnectionId, client);
                }
            }
        }
    }

    /// <summary>
    /// 发布到全局主题（各节点订阅后回分发到本地会话；UserIds 为空即广播）。
    /// 推送是旁路能力：主题不可用或发布失败时降级为本节点投递，异常不向业务侧抛（消息已落库，不允许半成功变全失败）。
    /// </summary>
    public async Task PublishMessageAsync(PushDto dto, CancellationToken ct = default)
    {
        if (dto?.Payload is null)
        {
            return;
        }

        if (!_busReady)
        {
            await DeliverLocallyAsync(dto);
            return;
        }

        try
        {
            await _bus.PublishAsync(Topic, Serialize(dto), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning4(_logger, ex, Topic, dto.UserIds?.Count ?? 0);
            await DeliverLocallyAsync(dto);
        }
    }

    public Task PublishAllAsync(PushPayload payload, CancellationToken ct = default)
        => PublishMessageAsync(PushDto.Broadcast(payload), ct);

    /// <summary>
    /// 会话撤销联动：按 (userId, token) 关闭该令牌下的全部连接（同一浏览器多个标签页一并关闭）。
    /// 只按令牌精确匹配，不按字典键前缀匹配（避免令牌前缀误伤与键格式耦合）。
    /// </summary>
    public async Task CloseByTokenAsync(long userId, string token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || !_sessions.TryGetValue(userId, out var perUser))
        {
            return;
        }

        foreach (var client in perUser.Values.ToArray())
        {
            if (!string.Equals(client.Token, token, StringComparison.Ordinal))
            {
                continue;
            }

            // 先摘除再关闭：关闭期间该连接不会再收到新的推送
            if (TryRemove(userId, client.ConnectionId, client))
            {
                await client.CloseAsync(PushFrame.RevokedEvent, RevokedPayload);
            }
        }

        Log.LogDebug5(_logger, userId);
    }

    // IHostedService

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // 首次安装前部署配置里没有缓存连接串：直接按"仅本节点推送"降级，不去触发 Redis 连接，
        // 避免用异常堆栈污染启动日志（安装向导写入配置并重启后自动恢复跨节点广播）。
        if (!_redisConfigured)
        {
            Log.LogInformation6(_logger);
        }
        else
        {
            try
            {
                await SubscribeBusAsync();
                Log.LogInformation7(_logger, Topic, _heartbeatInterval.TotalSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 缓存不可用不得阻断宿主启动（否则安装页面本身无法访问）：推送降级为仅本节点内存投递
                Log.LogWarning8(_logger, ex);
            }
        }

        _heartbeat = HeartbeatLoopAsync(_shutdown.Token);
        _started.TrySetResult();
    }

    public Task OnConnectionSwappedAsync(CancellationToken ct)
    {
        _busReady = false;
        return SubscribeBusAsync();
    }

    private async Task SubscribeBusAsync()
    {
        // 订阅全局主题：发送与订阅同实例，本节点发布也会经此回送。
        await _bus.SubscribeAsync(Topic, OnTopicMessageAsync, _shutdown.Token);
        // 订阅会话撤销主题：强踢/登出/停用经 Redis 广播到全部节点，按令牌关闭本地 SSE 连接
        await _bus.SubscribeAsync(TokenConstants.SessionRevokedTopic, OnSessionRevokedAsync, _shutdown.Token);
        // 订阅字典变更主题：字典写操作后广播到全部节点，转发给在线端失效内存缓存
        await _bus.SubscribeAsync(CacheConstants.SysDictChangedTopic, OnDictChangedAsync, _shutdown.Token);
        _busReady = true;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _shutdown.CancelAsync();

        // 优雅关闭：先发出关闭信号让各请求自行结束，再清表；不跨线程 Dispose 响应流
        var closes = new List<Task>();
        foreach (var (_, perUser) in _sessions)
        {
            foreach (var client in perUser.Values)
            {
                closes.Add(client.CloseAsync(null, null));
            }
        }

        _sessions.Clear();
        try
        {
            await Task.WhenAll(closes).WaitAsync(cancellationToken);
            if (_heartbeat is not null)
            {
                await _heartbeat.WaitAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            Log.LogDebug9(_logger, ex);
        }
    }

    /// <summary>宿主停止后由 DI 容器释放订阅与心跳共用的关闭令牌。</summary>
    public void Dispose() => _shutdown.Dispose();

    // 主题回调

    private async Task OnTopicMessageAsync(string payload, CancellationToken ct)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<PushDto>(payload, _jsonOptions);
            if (dto?.Payload is null)
            {
                return;
            }

            await DeliverLocallyAsync(dto);
        }
        catch (Exception ex)
        {
            Log.LogWarning10(_logger, ex);
        }
    }

    private async Task OnSessionRevokedAsync(string payload, CancellationToken ct)
    {
        try
        {
            var revoked = JsonSerializer.Deserialize<SessionRevoked>(payload, _jsonOptions);
            if (revoked is null)
            {
                return;
            }

            await CloseByTokenAsync(revoked.UserId, revoked.Token, ct);
        }
        catch (Exception ex)
        {
            Log.LogWarning11(_logger, ex);
        }
    }

    /// <summary>
    /// 字典变更转发：把 dict:changed 负载原样推给本节点全部连接。
    /// 校验版本号非空即视为合法帧，避免把控制帧/脏数据扩散到前端。
    /// </summary>
    private async Task OnDictChangedAsync(string payload, CancellationToken ct)
    {
        try
        {
            var changed = JsonSerializer.Deserialize<DictChangedEvent>(payload, _jsonOptions);
            if (changed is null || string.IsNullOrEmpty(changed.Version) || changed.Types is null)
            {
                return;
            }

            foreach (var (userId, perUser) in _sessions)
            {
                foreach (var client in perUser.Values.ToArray())
                {
                    if (!await client.SendEventAsync(PushFrame.DictChangedEvent, payload))
                    {
                        TryRemove(userId, client.ConnectionId, client);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.LogWarning15(_logger, ex);
        }
    }

    /// <summary>本节点投递（主题回分发与发布降级共用同一条路径）</summary>
    private async Task DeliverLocallyAsync(PushDto dto)
    {
        if (dto.UserIds is { Count: > 0 })
        {
            foreach (var userId in dto.UserIds)
            {
                await SendMessageAsync(userId, dto.Payload);
            }

            return;
        }

        await SendMessageAsync(dto.Payload);
    }

    // 心跳与复验

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(_heartbeatInterval, _timeProvider);
            var nextRevalidate = _timeProvider.GetUtcNow();
            while (await timer.WaitForNextTickAsync(ct))
            {
                foreach (var (userId, perUser) in _sessions)
                {
                    foreach (var client in perUser.Values.ToArray())
                    {
                        if (!await client.SendCommentAsync("heartbeat"))
                        {
                            TryRemove(userId, client.ConnectionId, client);
                        }
                    }
                }

                if (!_options.RevalidateOnHeartbeat)
                {
                    continue;
                }

                var now = _timeProvider.GetUtcNow();
                if (now < nextRevalidate)
                {
                    continue;
                }

                nextRevalidate = now + TimeSpan.FromSeconds(Math.Max(1, _options.RevalidateIntervalSeconds));
                await RevalidateSessionsAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // 宿主停机：正常退出（此处必须捕获，否则 fire-and-forget 任务会变成未观察异常）
        }
    }

    /// <summary>
    /// 心跳复验会话有效性（覆盖广播丢失、节点重启错过订阅窗口、令牌自然过期三类场景）。
    /// 依赖 Scoped 的 <see cref="ITokenService"/>，必须经 <see cref="IServiceScopeFactory"/> 建作用域，
    /// 且用 <c>await using</c>（同步 Dispose 会抛 InvalidOperationException）。
    /// 复验失败（缓存抖动）不得关闭连接：本次跳过、下一拍重试。
    /// </summary>
    private async Task RevalidateSessionsAsync(CancellationToken ct)
    {
        var snapshot = _sessions
            .SelectMany(pair => pair.Value.Values.Select(client => (pair.Key, Client: client)))
            .ToArray();
        if (snapshot.Length == 0)
        {
            return;
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        foreach (var (userId, client) in snapshot)
        {
            if (client.IsClosed)
            {
                continue;
            }

            try
            {
                var session = await tokens.LoadSessionAsync(client.Token, ct);
                if (session is null || session.UserId != userId)
                {
                    if (TryRemove(userId, client.ConnectionId, client))
                    {
                        await client.CloseAsync(PushFrame.RevokedEvent, RevokedPayload);
                        Log.LogInformation12(_logger, userId);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning13(_logger, ex, userId);
            }
        }
    }

    // 会话表操作（唯一的移除通道：一律实例比对）

    /// <summary>
    /// 连接数上限（<c>PushOptions.MaxConnectionsPerUser</c>，0 = 不限）：超限时关闭该用户最早建立的连接。
    /// 淘汰而非拒绝，避免多开窗口的用户永久失去推送。
    /// </summary>
    private async Task EnforceConnectionLimitAsync(SseClient current, ConcurrentDictionary<string, SseClient> perUser)
    {
        var limit = _options.MaxConnectionsPerUser;
        if (limit <= 0)
        {
            return;
        }

        while (perUser.Count > limit)
        {
            var oldest = perUser.Values
                .Where(client => !ReferenceEquals(client, current))
                .OrderBy(client => client.CreatedAt)
                .FirstOrDefault();
            if (oldest is null)
            {
                return;
            }

            if (!TryRemove(current.UserId, oldest.ConnectionId, oldest))
            {
                continue;
            }

            await oldest.CloseAsync(PushFrame.KickedEvent, TooManyPayload);
            Log.LogInformation14(_logger, current.UserId, limit);
        }
    }

    /// <summary>
    /// 按实例移除会话：<c>TryRemove(KeyValuePair)</c> 保证"值仍是期望实例"才删除，
    /// 用户字典的清空同样用 KeyValuePair 重载，消除"判空→删除"之间的 ABA。
    /// </summary>
    private bool TryRemove(long userId, string connectionId, SseClient expected)
    {
        if (!_sessions.TryGetValue(userId, out var perUser))
        {
            return false;
        }

        if (!perUser.TryRemove(new KeyValuePair<string, SseClient>(connectionId, expected)))
        {
            return false;
        }

        if (perUser.IsEmpty)
        {
            _sessions.TryRemove(new KeyValuePair<long, ConcurrentDictionary<string, SseClient>>(userId, perUser));
        }

        return true;
    }

    private string Serialize<T>(T value) => JsonSerializer.Serialize(value, _jsonOptions);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "SSE 连接被同标识重连替换：userId={UserId} connection={Connection}")]
        public static partial void LogDebug1(ILogger logger, long userId, string connection);

        [LoggerMessage(Level = LogLevel.Debug, Message = "SSE 连接建立：userId={UserId} connection={Connection}")]
        public static partial void LogDebug2(ILogger logger, long userId, string connection);

        [LoggerMessage(Level = LogLevel.Debug, Message = "SSE 连接断开：userId={UserId} connection={Connection}")]
        public static partial void LogDebug3(ILogger logger, long userId, string connection);

        [LoggerMessage(Level = LogLevel.Warning, Message = "推送主题发布失败，已降级为本节点投递：topic={Topic} users={Count}")]
        public static partial void LogWarning4(ILogger logger, Exception exception, string topic, int count);

        [LoggerMessage(Level = LogLevel.Debug, Message = "SSE 会话撤销联动完成：userId={UserId}")]
        public static partial void LogDebug5(ILogger logger, long userId);

        [LoggerMessage(Level = LogLevel.Information, Message = "尚未配置缓存连接（首次安装前），SSE 推送降级为仅本节点投递")]
        public static partial void LogInformation6(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "SSE 推送通道就绪：topic={Topic} heartbeat={Seconds}s")]
        public static partial void LogInformation7(ILogger logger, string topic, double seconds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SSE 推送通道未就绪（缓存不可用），已降级为仅本节点投递")]
        public static partial void LogWarning8(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "SSE 关闭等待超时，已强制退出")]
        public static partial void LogDebug9(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "推送主题消息处理失败")]
        public static partial void LogWarning10(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "会话撤销消息处理失败")]
        public static partial void LogWarning11(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "SSE 连接会话已失效，已关闭：userId={UserId}")]
        public static partial void LogInformation12(ILogger logger, long userId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SSE 会话复验失败，保留连接等待下一拍：userId={UserId}")]
        public static partial void LogWarning13(ILogger logger, Exception exception, long userId);

        [LoggerMessage(Level = LogLevel.Information, Message = "SSE 连接数超限，已关闭最早连接：userId={UserId} limit={Limit}")]
        public static partial void LogInformation14(ILogger logger, long userId, int limit);

        [LoggerMessage(Level = LogLevel.Warning, Message = "字典变更消息转发失败")]
        public static partial void LogWarning15(ILogger logger, Exception exception);

    }
}
