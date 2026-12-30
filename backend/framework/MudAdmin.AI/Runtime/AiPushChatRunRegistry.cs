using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Runtime;

/// <summary>
/// 交互对话运行态注册表（进程内单例）：<see cref="IAiChatRunController"/> 的唯一实现。
/// <para>
/// 只保存内存句柄（runId → 状态/取消源/追加队列），不落库；结束即 TryRemove，进程重启自然失效。
/// 单飞与幂等由句柄 CAS + 字典 TryAdd/TryRemove 保证。长任务 Push 运行态仍走
/// <see cref="AiPushTurnRuntime"/>，两者不互转（docs/PRD 架构风险 R-1）。
/// </para>
/// </summary>
internal sealed partial class AiPushChatRunRegistry : IAiChatRunController
{
    private readonly ConcurrentDictionary<long, AiChatRunHandle> _handles = new();
    private readonly AiChatRunControlOptions _control;

    public AiPushChatRunRegistry(IIdGenerator idGenerator, ICurrentUser currentUser,
        TimeProvider timeProvider, IOptions<AiOptions> options, ILogger<AiPushChatRunRegistry> logger)
    {
        IdGenerator = idGenerator;
        CurrentUser = currentUser;
        TimeProvider = timeProvider;
        _control = options.Value.Chat;
        Logger = logger;
    }

    private IIdGenerator IdGenerator { get; }
    private ICurrentUser CurrentUser { get; }
    private TimeProvider TimeProvider { get; }
    private ILogger<AiPushChatRunRegistry> Logger { get; }

    /// <summary>总闸：关闭时不登记，控制端点一律拒绝。</summary>
    internal bool IsEnabled => _control.Enabled;

    /// <summary>
    /// 登记一次交互运行：服务端生成 runId，归属用户在登记时捕获（请求线程上下文）。
    /// </summary>
    internal AiChatRunHandle? AttachNew(string? sessionId)
    {
        if (!_control.Enabled)
        {
            return null;
        }

        var owner = CurrentUser.UserId ?? 0;
        var handle = new AiChatRunHandle(IdGenerator.NextId(), sessionId ?? string.Empty, owner, _control, TimeProvider);
        if (!_handles.TryAdd(handle.RunId, handle))
        {
            return _handles[handle.RunId];
        }

        AiChatMetrics.OnRunActive();
        AiChatMetrics.OnRunRunning();
        if (Logger.IsEnabled(LogLevel.Debug))
        {
            Log.LogChatRunRegistered(Logger, handle.RunId, handle.Status);
        }

        return handle;
    }

    /// <summary>按 runId 取回既有句柄（规划阶段经请求上下文关联，不新增构造依赖）。</summary>
    internal AiChatRunHandle? AttachExisting(long runId)
        => _handles.TryGetValue(runId, out var handle) ? handle : null;

    /// <inheritdoc />
    public Task BindSessionAsync(long runId, string sessionId)
    {
        if (_handles.TryGetValue(runId, out var handle) && !string.IsNullOrWhiteSpace(sessionId))
        {
            handle.SetSessionId(sessionId);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<AiChatRunSnapshot?> BeginAsync(string? sessionId, CancellationToken ct = default)
    {
        var handle = AttachNew(sessionId);
        return Task.FromResult<AiChatRunSnapshot?>(handle is null
            ? null
            : new AiChatRunSnapshot(handle.RunId, handle.SessionId, handle.Status, handle.AppendedCount,
                handle.StartedAt, handle.LastActivityAt));
    }

    /// <inheritdoc />
    public IDisposable? Bind(long runId)
        => _handles.TryGetValue(runId, out var handle) ? AiChatRunFlow.Bind(handle) : null;

    /// <inheritdoc />
    public Task FinishAsync(long runId, string status, CancellationToken ct = default)
    {
        Finish(runId, status);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<AiChatRunControlAck> StopAsync(long runId, string mode, CancellationToken ct = default)
    {
        if (!_control.Enabled)
        {
            return NotRunning(AiPushErrorCodes.NotRunning);
        }

        if (!_handles.TryGetValue(runId, out var handle))
        {
            return NotFound();
        }

        var normalized = AiPushStopModes.Normalize(mode);
        // 重复停止按幂等键冲突处理（优先级高于可接收状态，保证前端幂等提示稳定为 conflict）
        if (handle.IsStopRequested)
        {
            return new AiChatRunControlAck(false, handle.Status, AiChatRunErrorCodes.Conflict);
        }

        if (!AiPushStopModes.All.Contains(normalized, StringComparer.Ordinal))
        {
            return new AiChatRunControlAck(false, handle.Status, AiChatRunErrorCodes.InvalidMode);
        }

        if (!AiChatRunStatuses.SignalAcceptedStatuses.Contains(handle.Status))
        {
            return new AiChatRunControlAck(false, handle.Status, AiChatRunErrorCodes.NotRunning);
        }

        if (!handle.RequestStop(normalized))
        {
            // 并发窗口内被其他请求抢先：同样按冲突返回
            return new AiChatRunControlAck(false, handle.Status, AiChatRunErrorCodes.Conflict);
        }

        AiChatMetrics.OnRunStopped(normalized);
        if (Logger.IsEnabled(LogLevel.Debug))
        {
            Log.LogChatRunStopRequested(Logger, runId, normalized);
        }

        return new AiChatRunControlAck(true, handle.Status, null);
    }

    /// <inheritdoc />
    public Task<AiChatRunControlAck> AppendAsync(long runId, string content, CancellationToken ct = default)
    {
        if (!_control.Enabled || !_handles.TryGetValue(runId, out var handle))
        {
            return Task.FromResult(NotFound());
        }

        if (!AiChatRunStatuses.SignalAcceptedStatuses.Contains(handle.Status))
        {
            return Task.FromResult(new AiChatRunControlAck(false, handle.Status,
                AiChatRunErrorCodes.NotRunning));
        }

        if (!handle.TryEnqueueInput(content, out var errorCode))
        {
            return Task.FromResult(new AiChatRunControlAck(false, handle.Status, errorCode));
        }

        AiChatMetrics.OnRunAppended();
        return Task.FromResult(new AiChatRunControlAck(true, handle.Status, null));
    }

    /// <inheritdoc />
    public Task<AiChatRunSnapshot?> GetAsync(long runId, CancellationToken ct = default)
    {
        if (!_handles.TryGetValue(runId, out var handle))
        {
            return Task.FromResult<AiChatRunSnapshot?>(null);
        }

        return Task.FromResult<AiChatRunSnapshot?>(new AiChatRunSnapshot(
            handle.RunId, handle.SessionId, handle.Status, handle.AppendedCount,
            handle.StartedAt, handle.LastActivityAt));
    }

    /// <inheritdoc />
    public Task<bool> IsOwnerAsync(long runId, long userId, CancellationToken ct = default)
    {
        return Task.FromResult(userId > 0
            && _handles.TryGetValue(runId, out var handle)
            && handle.OwnerUserId == userId);
    }

    /// <summary>运行结束统一移除（幂等）：释放取消源并从注册表摘除。</summary>
    internal void Finish(long runId, string status)
    {
        if (!_handles.TryRemove(runId, out var handle))
        {
            return;
        }

        handle.SetStatus(status);
        handle.Dispose();
        AiChatMetrics.OnRunCompleted();
    }

    private static AiChatRunControlAck NotFound()
        => new(false, AiChatRunErrorCodes.NotFound, AiChatRunErrorCodes.NotFound);

    private static AiChatRunControlAck NotRunning(string errorCode)
        => new(false, errorCode, errorCode);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "交互运行已登记：runId={RunId}，状态={Status}")]
        public static partial void LogChatRunRegistered(ILogger logger, long runId, string status);

        [LoggerMessage(Level = LogLevel.Debug, Message = "交互运行收到停止信号：runId={RunId}，模式={Mode}")]
        public static partial void LogChatRunStopRequested(ILogger logger, long runId, string mode);
    }
}
