using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Runtime;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// Push 运行边界协调：绑定句柄、安全边界心跳与纠偏消费、immediate 取消链接、收尾归位。
/// 引擎只在「模型/工具步骤完成之后」调用本类，避免在途事件枚举被信号打断。
/// </summary>
internal sealed partial class AiTurnPushCoordinator(ILogger<AiTurnPushCoordinator> logger)
{
    /// <summary>分级停止的对外文案（保留部分产物并结束本轮）。</summary>
    internal const string PushStoppedReply = "已按你的要求停止本轮运行";

    /// <summary>
    /// 绑定当前异步流上的 Push 运行句柄：仅长任务/自动运行轮次存在，
    /// 未启用时直接跳过，交互短问答不进入该路径。
    /// </summary>
    internal static async Task BindAsync(AiTurnAttemptPlan plan, IAiTurnEventSink sink, CancellationToken ct)
    {
        // 子智能体与父轮共享同一异步流环境：必须显式排除，否则会把父运行句柄串进子轮计划
        if (plan.Call.IsSubAgentThread)
        {
            return;
        }

        // 句柄由规划阶段随准备结果冻结，不在异步流之间隐式传递（AsyncLocal 跨 await 边界不向上传播）
        var handle = plan.AttemptScope.Push;
        var run = plan.AttemptScope.Run;
        if (handle is null && run is null)
        {
            return;
        }

        plan.AttemptScope.Sink = sink;
        if (handle is not null)
        {
            plan.AttemptScope.Push = handle;
            await handle.MarkActiveAsync(ct).ConfigureAwait(false);
        }
        else
        {
            // 交互运行句柄没有 DB 行，只刷新内存活跃时刻；输出端仍需绑定以补发 stopped 帧。
            await run!.MarkActiveAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 安全边界消费：心跳续租、按有效期应用纠偏、判定是否达到停止条件。
    /// <paramref name="pushStepCompleted"/> 为本轮已完成的模型/工具步骤数（graceful 需至少一步）。
    /// </summary>
    internal static async Task<(AiTurnAttemptPlan Plan, bool StopRequested)> ConsumeBoundaryAsync(
        AiTurnAttemptPlan plan, bool pushStepCompleted, CancellationToken ct)
    {
        var handle = plan.AttemptScope.Push;
        var run = plan.AttemptScope.Run;
        if (handle is null && run is null)
        {
            return (plan, false);
        }

        if (handle is not null)
        {
            await handle.HeartbeatAsync(ct).ConfigureAwait(false);
            var (preemptApplied, correction, preemptTimedOut) = await handle.ConsumePreemptAsync(ct).ConfigureAwait(false);
            var current = plan;
            if (preemptApplied && !string.IsNullOrEmpty(correction))
            {
                current = plan with
                {
                    Messages = [.. plan.Messages, new ChatMessage(ChatRole.User, BuildPreemptInstruction(correction))]
                };
                if (current.AttemptScope.Sink is { } appliedSink)
                {
                    await appliedSink.OnPhaseAsync(current, AiChatStreamPhases.PreemptApplied, "已应用运行纠偏", null, ct)
                        .ConfigureAwait(false);
                }
            }
            else if (preemptTimedOut)
            {
                if (current.AttemptScope.Sink is { } ignoredSink)
                {
                    await ignoredSink.OnPhaseAsync(current, AiChatStreamPhases.PreemptIgnored, "运行纠偏超时未生效，本轮已忽略",
                        null, ct).ConfigureAwait(false);
                }
            }

            // 循环的唯一出口即本判定（graceful：步骤后停；immediate：立即请求也在此收口）
            var stopRequested = handle.IsStopRequested && (handle.IsImmediateStop || pushStepCompleted);
            return (current, stopRequested);
        }

        // 交互运行句柄没有纠偏语义，只按同一口径判定分级停止
        var runStop = run!.IsStopRequested && (run.IsImmediateStop || pushStepCompleted);
        return (plan, runStop);
    }

    /// <summary>本轮收尾归位 Push 运行：仅顶层轮次绑定过句柄时执行；子轮不持有句柄，绝不在此结束父运行。</summary>
    internal async Task CompleteQuietlyAsync(AiTurnAttemptPlan? plan)
    {
        var handle = plan?.AttemptScope.Push;
        if (handle is null)
        {
            return;
        }

        try
        {
            await handle.CompleteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.LogPushCompleteFailed(logger, ex, handle.RunId);
        }
    }

    /// <summary>把 Push 句柄的 immediate 取消源链接进本次步骤令牌：信号在模型/工具调用在途时到达也能即时中断。</summary>
    internal static CancellationTokenSource? LinkStopCancellation(AiTurnAttemptScope scope, CancellationToken ct)
    {
        var stop = scope.Push?.ImmediateStopToken ?? scope.Run?.ImmediateStopToken;
        return stop is { CanBeCanceled: true }
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, stop.Value)
            : null;
    }

    /// <summary>
    /// 是否为运行态 immediate 停止导致的取消：请求令牌未取消而句柄取消源已触发。
    /// 仅用于把这类 OCE 与真实用户断开（请求令牌取消）区分开。
    /// </summary>
    internal static bool IsPushStopCancellation(AiTurnAttemptPlan plan, CancellationToken ct)
        => !ct.IsCancellationRequested
           && (plan.AttemptScope.Push?.IsImmediateStop == true
               || plan.AttemptScope.Run?.IsImmediateStop == true);

    /// <summary>构造纠偏注入指令：作为可信控制通道追加在历史之后，明确「以纠偏为准、不重复已完成步骤」。</summary>
    private static string BuildPreemptInstruction(string correction)
        => "【系统·运行纠偏】用户在本轮运行中提交了纠偏指令，请以其为准继续推进（历史保留，不要重复已完成的步骤）：\n"
           + correction;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Push 运行收尾归位失败（runId={RunId}），由租约回收兜底")]
        public static partial void LogPushCompleteFailed(ILogger logger, Exception exception, long runId);
    }
}
