using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Automation;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Automation;

/// <summary>
/// AI 自动运行运行时（docs/需求说明-05-AI.md）：常驻宿主服务，轮询领取 Pending、
/// 回收超时租约、按并发上限调度执行引擎。触发端与运行端跨进程，故只经数据库表汇合，不用进程内 Channel。
/// <para>
/// 范式与 <c>CustomJobSyncService</c> 一致：<c>ExecuteAsync</c> + <c>while (!ct.IsCancellationRequested)</c> +
/// 异常只记日志不抛出 + <c>Task.Delay</c>；任何一轮异常都不终止宿主。
/// </para>
/// </summary>
public sealed partial class AiAgentRuntime(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<AiOptions> options,
    ILogger<AiAgentRuntime> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var automation = options.Value.Automation;
        if (!automation.Enabled)
        {
            Log.LogDisabled(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(automation, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // 单轮失败不影响常驻：下一轮继续
                Log.LogTickFailed(logger, ex);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, automation.PollSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>单轮：回收超时租约 → 领取一批 Pending → 每个作用域内并发执行。</summary>
    internal async Task TickAsync(AiAutomationOptions automation, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // 先回收：实例掉线留下的 Running 租约过期后回到 Pending（可重试）或转 Failed
        await using (var reclaimScope = scopeFactory.CreateAsyncScope())
        {
            var runStore = reclaimScope.ServiceProvider.GetRequiredService<IAiAgentRunStore>();
            var jobRepository = reclaimScope.ServiceProvider.GetRequiredService<ISysJobRepository>();
            var deliverer = reclaimScope.ServiceProvider.GetRequiredService<AiAgentRunDeliverer>();
            var expired = await runStore.ListExpiredLeasesAsync(now, MaxReclaimBatch, ct);
            var maxAttempts = Math.Max(1, automation.MaxAttempts);

            var reclaimed = 0;
            foreach (var row in expired)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                // 重试与否取决于各任务自己的 job_params.retryOnFailure：
                // 全局一刀切会让声明了重试的任务永远收敛不了，不声明的任务又被误重跑
                var task = await ResolveTaskOptionsAsync(jobRepository, row.JobId, ct);
                var retryOnFailure = task?.RetryOnFailure == true;
                if (await runStore.ReclaimExpiredLeaseAsync(row.Id, retryOnFailure, maxAttempts, now, ct))
                {
                    reclaimed++;
                    // 回到 Pending 的记录会被重新领取执行；转 Failed 的终态必须按失败路径投递告警
                    var canRetry = retryOnFailure && row.Attempts < maxAttempts;
                    if (!canRetry)
                    {
                        await deliverer.DeliverAsync(row, SysAiAgentRun.StatusFailed,
                            AiAgentRunErrorCodes.Interrupted, SysAiAgentRun.InterruptedMessage, null, ct);
                    }
                }
            }

            if (reclaimed > 0)
            {
                Log.LogLeaseReclaimed(logger, reclaimed);
            }

            // 编排运行同口径回收（FR-B.5）：执行端失联留下的 Running 租约过期即归位 Failed。
            // 编排没有「回 Pending 自动重跑」语义（重跑会重复写副作用），只保留已完成输出并告警。
            var workflowRuns = reclaimScope.ServiceProvider.GetRequiredService<IAiWorkflowRunStore>();
            foreach (var expiredRun in await workflowRuns.ListExpiredRunningAsync(now, MaxReclaimBatch, ct))
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                if (await workflowRuns.CompleteAsync(expiredRun.Id, AiWorkflowRunStatuses.Failed,
                        AiOrchestrationRunCodes.LeaseExpired, "编排运行租约过期，执行端失联（FR-B.5）",
                        expiredRun.UsedNodes, expiredRun.UsedTokens, null, now, ct))
                {
                    Log.LogOrchestrationLeaseReclaimed(logger, expiredRun.Id);
                }
            }
        }

        // 并发上限按「正在运行数」扣减：上一批未跑完时不再领取新记录，避免轮询周期叠乘并发
        var available = Math.Max(0, Math.Max(1, automation.MaxConcurrentRuns) - Volatile.Read(ref _running));
        if (available == 0)
        {
            return;
        }

        IReadOnlyList<AiAgentRunSnapshot> pending;
        await using (var takeScope = scopeFactory.CreateAsyncScope())
        {
            var runStore = takeScope.ServiceProvider.GetRequiredService<IAiAgentRunStore>();
            pending = await runStore.TakePendingAsync(now, Math.Max(0, automation.PickupDelaySeconds),
                Math.Max(5, automation.LeaseSeconds), available, ct);
        }

        foreach (var run in pending)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            // 每条运行独立作用域：后台线程无 HTTP 上下文，身份由引擎显式合成
            Interlocked.Increment(ref _running);
            _ = Task.Run(async () =>
            {
                try
                {
                    await using var runScope = scopeFactory.CreateAsyncScope();
                    var engine = runScope.ServiceProvider.GetRequiredService<AiAgentRunEngine>();
                    await engine.ExecuteAsync(run, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Log.LogRunExecutionFailed(logger, ex, run.Id);
                }
                finally
                {
                    Interlocked.Decrement(ref _running);
                }
            }, CancellationToken.None);
        }
    }

    /// <summary>单轮最多回收条数（与存储层单次领取上限同量级，避免一轮长时间占住循环）</summary>
    private const int MaxReclaimBatch = 16;

    /// <summary>读取任务当前声明的运行策略；任务已删除时返回 null（按不可重试处理）。</summary>
    private static async Task<AiAgentRunTaskOptions?> ResolveTaskOptionsAsync(
        ISysJobRepository jobRepository, long jobId, CancellationToken ct)
    {
        var job = await jobRepository.GetAsync(jobId, ct);
        return AiAgentRunTaskOptions.Parse(job?.JobParams);
    }

    private int _running;

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "Ai:Automation:Enabled=false，自动运行运行时未启动（仅触发端仍会拒绝投递）")]
        public static partial void LogDisabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "自动运行运行时单轮执行失败（下轮继续）")]
        public static partial void LogTickFailed(ILogger logger, Exception ex);

        [LoggerMessage(Level = LogLevel.Warning, Message = "已回收 {Count} 条超时租约")]
        public static partial void LogLeaseReclaimed(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "编排运行 {RunId} 租约过期且执行端失联，已归位 Failed（FR-B.5）")]
        public static partial void LogOrchestrationLeaseReclaimed(ILogger logger, long runId);

        [LoggerMessage(Level = LogLevel.Error, Message = "自动运行 {RunId} 执行异常（该记录保持原状待回收）")]
        public static partial void LogRunExecutionFailed(ILogger logger, Exception ex, long runId);
    }
}
