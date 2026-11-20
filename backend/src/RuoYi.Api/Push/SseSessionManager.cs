using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Push;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Api.Push;

/// <summary>
/// SSE 推送会话管理器（对应源 SseEmitterSessionManager + MessageTopicListener，docs §5.9/1.10）：
/// - 会话按 (userId, token) 登记在当前节点；同 token 新连接替换旧连接（旧连接收 "kicked"）；
/// - 启动时订阅 Redis 主题（global:message），本节点与其他节点发布的消息统一经此回分发到本地会话；
/// - 后台心跳（默认 60s 注释帧）维护连接活性，写失败即摘除失效连接。
/// 仅宿主持有（SSE 依赖 HttpContext 响应流），以 <see cref="IPushSessionManager"/> 端口暴露给业务侧。
/// </summary>
public sealed class SseSessionManager : IPushSessionManager, IHostedService
{
    private readonly ConcurrentDictionary<long, ConcurrentDictionary<string, SseClient>> _sessions = new();
    private readonly IPubSubBus _bus;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SseSessionManager> _logger;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly TimeSpan _heartbeatInterval;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SseSessionManager(IPubSubBus bus, IOptions<PushOptions> options, IConfiguration configuration,
        ILogger<SseSessionManager> logger)
    {
        _bus = bus;
        _configuration = configuration;
        _logger = logger;
        Topic = string.IsNullOrWhiteSpace(options.Value.Topic) ? "global:message" : options.Value.Topic;
        _heartbeatInterval = TimeSpan.FromSeconds(Math.Max(1, options.Value.HeartbeatIntervalSeconds));
        _jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }

    /// <summary>
    /// 建立指定用户的 SSE 连接（由 SseController 调用）。
    /// 同 token 再次连接时替换旧连接：旧连接收到 event:message data:"kicked" 后关闭（对应源 sendKickedMessage）。
    /// </summary>
    public async Task ConnectAsync(long userId, string token, SseClient client, CancellationToken ct)
    {
        var perUser = _sessions.GetOrAdd(userId, static _ => new ConcurrentDictionary<string, SseClient>());
        if (perUser.TryGetValue(token, out var old))
        {
            await SendQuietlyAsync(old, "message", "kicked", ct);
            old.Dispose();
        }
        perUser[token] = client;
        await client.SendCommentAsync("connected", ct);
        _logger.LogDebug("SSE 连接建立：userId={UserId}", userId);
    }

    /// <summary>断开指定用户的 SSE 连接（对应源 disconnect：注释 disconnected 后关闭）</summary>
    public async Task DisconnectAsync(long userId, string token, CancellationToken ct = default)
    {
        if (_sessions.TryGetValue(userId, out var perUser) &&
            perUser.TryRemove(token, out var client))
        {
            await SendQuietlyAsync(client, null, "disconnected", ct);
            client.Dispose();
            if (perUser.IsEmpty)
            {
                _sessions.TryRemove(userId, out _);
            }
            _logger.LogDebug("SSE 连接断开：userId={UserId}", userId);
        }
    }

    // —— IPushSessionManager ——

    public async Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default)
    {
        if (payload is null || !_sessions.TryGetValue(userId, out var perUser))
        {
            return;
        }

        var json = Serialize(payload);
        foreach (var (token, client) in perUser.ToArray())
        {
            if (!await SendQuietlyAsync(client, "message", json, ct))
            {
                perUser.TryRemove(token, out _);
                client.Dispose();
            }
        }
        if (perUser.IsEmpty)
        {
            _sessions.TryRemove(userId, out _);
        }
    }

    public async Task SendMessageAsync(PushPayload payload, CancellationToken ct = default)
    {
        if (payload is null)
        {
            return;
        }
        foreach (var userId in _sessions.Keys.ToArray())
        {
            await SendMessageAsync(userId, payload, ct);
        }
    }

    /// <summary>发布到全局主题（各节点订阅后回分发到本地会话；UserIds 为空即广播）</summary>
    public Task PublishMessageAsync(PushDto dto, CancellationToken ct = default)
        => _bus.PublishAsync(Topic, Serialize(dto), ct);

    public Task PublishAllAsync(PushPayload payload, CancellationToken ct = default)
        => PublishMessageAsync(PushDto.Broadcast(payload), ct);

    /// <summary>会话撤销联动：按 (userId, token) 关闭匹配连接（对应源强踢/登出后 SSE 立即失效）</summary>
    public async Task CloseByTokenAsync(long userId, string token, CancellationToken ct = default)
    {
        if (_sessions.TryGetValue(userId, out var perUser) && perUser.TryRemove(token, out var client))
        {
            await SendQuietlyAsync(client, "message", "revoked", ct);
            client.Dispose();
            if (perUser.IsEmpty)
            {
                _sessions.TryRemove(userId, out _);
            }
            _logger.LogDebug("SSE 连接因会话撤销关闭：userId={UserId}", userId);
        }
    }

    // —— IHostedService ——

    public async Task StartAsync(CancellationToken ct)
    {
        // 首次安装前部署配置里没有缓存连接串：直接按"仅本节点推送"降级，不去触发 Redis 连接，
        // 避免用异常堆栈污染启动日志（安装向导写入配置并重启后自动恢复跨节点广播）。
        if (string.IsNullOrWhiteSpace(_configuration["Redis:Configuration"]))
        {
            _logger.LogInformation("尚未配置缓存连接（首次安装前），SSE 推送降级为仅本节点推送");
        }
        else
        {
            try
            {
                // 订阅全局主题（对应源 MessageTopicListener）：发送与订阅同实例，本节点发布也会经此回送（源端同语义）
                await _bus.SubscribeAsync(Topic, OnTopicMessageAsync, _shutdown.Token);
                // 订阅会话撤销主题：强踢/登出/停用经 Redis 广播到全部节点，按令牌关闭本地 SSE 连接
                await _bus.SubscribeAsync(TokenConstants.SESSION_REVOKED_TOPIC, OnSessionRevokedAsync, _shutdown.Token);
                _logger.LogInformation("SSE 推送通道就绪：topic={Topic} heartbeat={Seconds}s", Topic,
                    _heartbeatInterval.TotalSeconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 缓存不可用不得阻断宿主启动（否则安装页面本身无法访问）：推送降级为仅本节点内存投递
                _logger.LogWarning(ex, "SSE 推送通道未就绪（缓存不可用），已降级为仅本节点推送");
            }
        }

        _ = HeartbeatLoopAsync(_shutdown.Token);
        _started.TrySetResult();
    }

    public Task StopAsync(CancellationToken ct)
    {
        _shutdown.Cancel();
        foreach (var (_, perUser) in _sessions)
        {
            foreach (var client in perUser.Values)
            {
                try
                {
                    client.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "关闭 SSE 连接异常");
                }
            }
        }
        _sessions.Clear();
        return Task.CompletedTask;
    }

    /// <summary>全局消息主题（对应源 MessageConstants.MESSAGE_TOPIC）</summary>
    internal string Topic { get; } = "global:message";

    /// <summary>已启动信号（测试/冒烟用：确保订阅完成后才发布）</summary>
    internal Task Started => _started.Task;

    private async Task OnTopicMessageAsync(string payload, CancellationToken ct)
    {
        try
        {
            var dto = JsonSerializer.Deserialize<PushDto>(payload, _jsonOptions);
            if (dto?.Payload is null)
            {
                return;
            }
            if (dto.UserIds is { Count: > 0 })
            {
                foreach (var userId in dto.UserIds)
                {
                    await SendMessageAsync(userId, dto.Payload, ct);
                }
            }
            else
            {
                await SendMessageAsync(dto.Payload, ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "推送主题消息处理失败");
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
            _logger.LogWarning(ex, "会话撤销消息处理失败");
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_heartbeatInterval);
        while (await timer.WaitForNextTickAsync(ct))
        {
            var dead = new List<(long userId, string token, SseClient client)>();
            foreach (var (userId, perUser) in _sessions)
            {
                foreach (var (token, client) in perUser)
                {
                    if (!await SendQuietlyAsync(client, null, "heartbeat", ct))
                    {
                        dead.Add((userId, token, client));
                    }
                }
            }
            foreach (var (userId, token, client) in dead)
            {
                if (_sessions.TryGetValue(userId, out var perUser) && perUser.TryRemove(token, out _))
                {
                    client.Dispose();
                }
            }
        }
    }

    /// <summary>尽力发送；eventName 为 null 时输出注释帧。失败（客户端断开）返回 false 不抛异常。</summary>
    private static async Task<bool> SendQuietlyAsync(SseClient client, string? eventName, string data,
        CancellationToken ct)
    {
        try
        {
            if (eventName is null)
            {
                await client.SendCommentAsync(data, ct);
            }
            else
            {
                await client.SendEventAsync(eventName, data, ct);
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private string Serialize<T>(T value) => JsonSerializer.Serialize(value, _jsonOptions);
}