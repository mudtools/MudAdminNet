using System.Collections.Concurrent;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Runtime;

/// <summary>
/// 纠偏载荷 JSON：消息正文 + 提交/过期时刻（重启恢复时按同一口径判过期）。
/// </summary>
internal sealed record AiPushPreemptPayload(string Message, DateTime RequestedAtUtc, DateTime ExpiresAtUtc);

/// <summary>
/// Push 运行运行时：turn 生命周期（登记/激活/收尾/回收）与 preempt/stop 信号传递。
/// <para>
/// 权威在数据库行（CAS 单飞幂等、租约过期归位），内存句柄只做低延迟信号与取消源；
/// 进程重启后 <see cref="AttachAsync"/> 按库恢复活动行：未消费纠偏载荷与 <c>stopping</c> 停止信号
/// 都会从库中回放（含 immediate 的取消令牌），仅并发时序投影（谁先请求）不保留；
/// 之后 run 仍可继续接收新信号。
/// </para>
/// </summary>
internal sealed partial class AiPushTurnRuntime(
    IAiPushTurnStore store,
    IIdGenerator idGenerator,
    IAiChatSessionStore chatSessionStore,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IOptions<AiOptions> options,
    ILogger<AiPushTurnRuntime> logger) : IAiPushTurnController
{
    private readonly ConcurrentDictionary<long, AiPushTurnHandle> _handles = new();

    /// <summary>总闸：关闭时端口一律拒绝，执行链路不登记。</summary>
    internal bool IsEnabled => options.Value.Push.Enabled;

    /// <inheritdoc />
    public async Task<AiPushTurnSignalResult> PreemptAsync(long runId, string message, CancellationToken ct = default)
    {
        if (!IsEnabled)
        {
            return NotRunning(AiPushErrorCodes.NotRunning);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var timeoutMs = Math.Max(1, options.Value.Push.PreemptTimeoutMs);
        var payload = new AiPushPreemptPayload(message ?? string.Empty, now, now.AddMilliseconds(timeoutMs));
        var outcome = await store.TryApplyPreemptAsync(runId, Serialize(payload), now, ct).ConfigureAwait(false);
        if (outcome.Applied)
        {
            if (_handles.TryGetValue(runId, out var handle))
            {
                handle.TryStagePreempt(Serialize(payload), payload.ExpiresAtUtc);
            }

            AiOrchestrationMetrics.OnPushPreempt(true, null);
            return new AiPushTurnSignalResult(true, outcome.Status, null);
        }

        AiOrchestrationMetrics.OnPushPreempt(false, outcome.ErrorCode);
        return new AiPushTurnSignalResult(false, outcome.Status, outcome.ErrorCode);
    }

    /// <inheritdoc />
    public async Task<AiPushTurnSignalResult> StopAsync(long runId, string mode, CancellationToken ct = default)
    {
        if (!IsEnabled)
        {
            return NotRunning(AiPushErrorCodes.NotRunning);
        }

        var normalized = AiPushStopModes.Normalize(mode);
        if (!AiPushStopModes.All.Contains(normalized, StringComparer.Ordinal))
        {
            return NotRunning(AiPushErrorCodes.InvalidMode);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var outcome = await store.TryApplyStopAsync(runId, normalized, now, ct).ConfigureAwait(false);
        if (outcome.Applied && _handles.TryGetValue(runId, out var handle))
        {
            handle.RequestStop(normalized);
        }

        AiOrchestrationMetrics.OnPushStop(outcome.Applied, outcome.Applied ? normalized : outcome.ErrorCode);
        return new AiPushTurnSignalResult(outcome.Applied, outcome.Status,
            outcome.Applied ? null : outcome.ErrorCode);
    }

    /// <inheritdoc />
    public async Task<AiPushTurnStateDto?> GetStateAsync(long runId, CancellationToken ct = default)
    {
        var row = await store.FindByRunIdAsync(runId, ct).ConfigureAwait(false);
        return row is null
            ? null
            : new AiPushTurnStateDto(row.RunId, row.SessionId, row.TurnNo, row.Status,
                row.PreemptPayloadJson, row.StopMode, row.UpdateTime ?? row.CreateTime ?? default);
    }

    /// <inheritdoc />
    public async Task<bool> IsOwnerAsync(long runId, long userId, CancellationToken ct = default)
    {
        if (userId <= 0)
        {
            return false;
        }

        var row = await store.FindByRunIdAsync(runId, ct).ConfigureAwait(false);
        if (row is null)
        {
            return false;
        }

        // 会话端口对「不存在 / 越权」同语义返回 null，此处不区分两者，避免把存在性变成探测信号
        var brief = await chatSessionStore.GetBriefAsync(userId, row.SessionId, ct).ConfigureAwait(false);
        return brief is not null;
    }

    /// <summary>
    /// 为顶层对话轮次登记 Push 运行：runId 由服务端生成（请求体不携带，前端只从结束帧回读）；
    /// 轮次号取会话已完成轮数 +1（会话不可见或未登录时按 1，不影响运行态语义）。
    /// </summary>
    internal async Task<AiPushTurnHandle> AttachNewAsync(string sessionId, CancellationToken ct = default)
    {
        var turnNo = await ResolveNextTurnNoAsync(sessionId, ct).ConfigureAwait(false);
        return await AttachAsync(idGenerator.NextId(), sessionId, turnNo, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 登记/恢复一次运行：库中已有活动行时按重启归位复用（幂等），否则新插 planning。
    /// 句柄由调用方（规划阶段）随准备结果带走，不依赖异步流上下文隐式传递。
    /// </summary>
    internal async Task<AiPushTurnHandle> AttachAsync(long runId, string sessionId, int turnNo,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (_handles.TryGetValue(runId, out var existing))
        {
            await RenewLeaseInternalAsync(runId, now, ct).ConfigureAwait(false);
            return existing;
        }

        var row = await store.FindByRunIdAsync(runId, ct).ConfigureAwait(false);
        if (row is not null && !string.Equals(row.Status, SysAiPushTurn.StatusIdle, StringComparison.Ordinal))
        {
            // 重启归位：沿用既有行与状态，仅续租并重建内存句柄
            var recovered = new AiPushTurnHandle(this, runId, row.Status);
            if (!string.IsNullOrEmpty(row.PreemptPayloadJson))
            {
                recovered.TryStagePreempt(row.PreemptPayloadJson, now.AddMilliseconds(
                    Math.Max(1, options.Value.Push.PreemptTimeoutMs)));
            }

            // 停止信号落库后不随进程丢失：stopping 行恢复为句柄停止态（immediate 同时恢复取消源），
            // 否则重启会让用户已提交的停止被静默吞掉、运行继续推进。
            if (string.Equals(row.Status, SysAiPushTurn.StatusStopping, StringComparison.Ordinal))
            {
                recovered.RequestStop(AiPushStopModes.Normalize(row.StopMode));
            }

            if (_handles.TryAdd(runId, recovered))
            {
                await store.RenewLeaseAsync(runId, now, options.Value.Push.LeaseSeconds, ct).ConfigureAwait(false);
                return recovered;
            }

            return _handles[runId];
        }

        var created = new SysAiPushTurn
        {
            Id = idGenerator.NextId(),
            RunId = runId,
            SessionId = sessionId,
            TurnNo = Math.Max(1, turnNo),
            Status = SysAiPushTurn.StatusPlanning,
            LeaseExpireAt = now.AddSeconds(Math.Max(1, options.Value.Push.LeaseSeconds))
        };
        if (!await store.TryStartAsync(created, ct).ConfigureAwait(false))
        {
            // 并发登记冲突：以库中既有行为准
            var concurrent = await store.FindByRunIdAsync(runId, ct).ConfigureAwait(false);
            if (concurrent is null)
            {
                throw new InvalidOperationException($"Push 运行登记冲突且库中无行：runId={runId}");
            }

            row = concurrent;
        }
        else
        {
            row = created;
        }

        var handle = new AiPushTurnHandle(this, runId, row!.Status);
        if (!_handles.TryAdd(runId, handle))
        {
            handle = _handles[runId];
        }

        if (logger.IsEnabled(LogLevel.Debug))
        {
            Log.LogPushRunRegistered(logger, runId, handle.Status);
        }

        return handle;
    }

    /// <summary>进入执行边界：planning → active 并续租。</summary>
    internal async Task MarkActiveAsync(long runId, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await store.MarkActiveAsync(runId, now, ct).ConfigureAwait(false);
        if (_handles.TryGetValue(runId, out var handle))
        {
            handle.SetStatus(SysAiPushTurn.StatusActive);
        }
    }

    /// <summary>安全边界心跳：仅 active/planning 续租，防止长任务被回收。</summary>
    internal async Task HeartbeatAsync(long runId, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await RenewLeaseInternalAsync(runId, now, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 消费纠偏信号：在安全边界注入并回写清空；过期信号按未应用降级（记录指标供提示）。
    /// </summary>
    /// <returns>是否应用、可注入的纠偏消息、是否存在「有信号但未被应用」的超时事实（供用户提示）。</returns>
    internal async Task<(bool Applied, string? Message, bool TimedOut)> ConsumePreemptAsync(long runId,
        CancellationToken ct = default)
    {
        if (!_handles.TryGetValue(runId, out var handle))
        {
            return (false, null, false);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var applied = handle.ConsumePreempt(now, out var json);
        if (json.Length == 0)
        {
            return (false, null, false);
        }

        var message = ParseMessage(json);
        await store.ClearPreemptAsync(runId, now, ct).ConfigureAwait(false);
        handle.ClearPreempt();
        if (!applied || message is null)
        {
            AiOrchestrationMetrics.OnPushPreempt(false, AiPushErrorCodes.Timeout);
            Log.LogPreemptNotApplied(logger, runId);
            return (false, null, true);
        }

        return (true, message, false);
    }

    /// <summary>本轮收尾：任意非 idle 状态归 idle 并释放内存句柄。</summary>
    internal async Task CompleteAsync(long runId, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await store.CompleteAsync(runId, now, ct).ConfigureAwait(false);
        if (_handles.TryRemove(runId, out var removed))
        {
            removed.Dispose();
        }
    }

    /// <summary>
    /// 下一轮序号：会话头部的已完成轮数 +1。交互链路读登录用户，自动运行执行端由运行引擎预先写入身份环境；
    /// 两者都取不到时按 1（首轮），仅影响展示口径，不改变运行态权威。
    /// </summary>
    private async Task<int> ResolveNextTurnNoAsync(string sessionId, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (userId is null or <= 0 || string.IsNullOrWhiteSpace(sessionId))
        {
            return 1;
        }

        var brief = await chatSessionStore.GetBriefAsync(userId.Value, sessionId, ct).ConfigureAwait(false);
        return Math.Max(1, (brief?.TurnCount ?? 0) + 1);
    }

    private async Task RenewLeaseInternalAsync(long runId, DateTime nowUtc, CancellationToken ct)
    {
        await store.RenewLeaseAsync(runId, nowUtc, options.Value.Push.LeaseSeconds, ct).ConfigureAwait(false);
    }

    private static string Serialize(AiPushPreemptPayload payload)
        => JsonSerializer.Serialize(payload, JsonDefaults.Storage);

    private string? ParseMessage(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<AiPushPreemptPayload>(json, JsonDefaults.Storage)?.Message;
        }
        catch (JsonException ex)
        {
            Log.LogPreemptPayloadParseFailed(logger, ex);
            return null;
        }
    }

    private static AiPushTurnSignalResult NotRunning(string errorCode)
        => new(false, SysAiPushTurn.StatusIdle, errorCode);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Push 运行已登记：runId={RunId}，状态={Status}")]
        public static partial void LogPushRunRegistered(ILogger logger, long runId, string status);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Push 纠偏信号超时未应用：runId={RunId}")]
        public static partial void LogPreemptNotApplied(ILogger logger, long runId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Push 纠偏载荷解析失败，按未应用处理")]
        public static partial void LogPreemptPayloadParseFailed(ILogger logger, Exception exception);
    }
}
