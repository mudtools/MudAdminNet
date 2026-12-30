using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 编译任务派发服务（数据库租约轮询）：并发槽循环 ClaimNext → 独立 DI Scope 执行 → 释放；
/// 进程内唤醒 hint 只做低延迟加速，任务事实始终在 <c>ai_knowledge_compile_state</code>。
/// <para>
/// 只在会执行调度的宿主注册：执行端恒注册，Api 仅在其自行执行任务的形态注册；
/// 是否真正拉取由 <c>Ai:Rag:Compile:DispatchEnabled</c> 控制，无人消费时只等待不查询。
/// </para>
/// </summary>
public sealed partial class AiKnowledgeCompileDispatcher(
    IServiceScopeFactory scopeFactory,
    AiKnowledgeCompileWakeup wakeup,
    IOptionsMonitor<AiRagOptions> options,
    TimeProvider timeProvider,
    ILogger<AiKnowledgeCompileDispatcher> logger) : BackgroundService
{
    /// <summary>周期对账间隔（秒）：补登记漏入队、旧代次和开关变更后的目标。</summary>
    private const int ReconcileIntervalSeconds = 30;

    /// <summary>单轮对账补登记上限，避免大库一次性灌满队列。</summary>
    private const int ReconcileBatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var concurrency = Math.Clamp(options.CurrentValue.Compile.WorkerConcurrency, 1, 16);
        var workers = Enumerable.Range(0, concurrency)
            .Select(index => RunWorkerAsync(index, stoppingToken))
            .ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private async Task RunWorkerAsync(int index, CancellationToken ct)
    {
        var owner = $"{Environment.MachineName}:{Environment.ProcessId}:{index}";
        var lastReconcileAt = timeProvider.GetUtcNow().UtcDateTime.AddSeconds(-ReconcileIntervalSeconds);
        while (!ct.IsCancellationRequested)
        {
            var compile = options.CurrentValue.Compile;
            if (!compile.DispatchEnabled)
            {
                await WaitForWorkAsync(compile.PollIntervalSeconds, ct).ConfigureAwait(false);
                continue;
            }

            try
            {
                await DrainAsync(owner, ct).ConfigureAwait(false);

                var now = timeProvider.GetUtcNow().UtcDateTime;
                if (now - lastReconcileAt >= TimeSpan.FromSeconds(ReconcileIntervalSeconds))
                {
                    lastReconcileAt = now;
                    await ReconcileAsync(ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 数据库连接、端口实现等瞬时不可用：退避重试，绝不让后台循环终止宿主。
                Log.DispatchLoopFailed(logger, ex);
            }

            await WaitForWorkAsync(options.CurrentValue.Compile.PollIntervalSeconds, ct).ConfigureAwait(false);
        }
    }

    private async Task DrainAsync(string leaseOwner, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var compile = options.CurrentValue.Compile;
            AiKnowledgeCompileClaim? claim;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var queue = scope.ServiceProvider.GetRequiredService<IAiKnowledgeCompileQueueStore>();
                claim = await queue.ClaimNextAsync(leaseOwner, TimeSpan.FromSeconds(compile.LeaseSeconds),
                    compile.MaxAttempts, timeProvider.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
            }

            if (claim is null)
            {
                break;
            }

            await DispatchAsync(claim, leaseOwner, ct).ConfigureAwait(false);
        }
    }

    /// <summary>派发单次编译：失败被隔离，不影响后续排空与队列消费。</summary>
    internal async Task DispatchAsync(AiKnowledgeCompileClaim claim, string leaseOwner, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var queue = scope.ServiceProvider.GetRequiredService<IAiKnowledgeCompileQueueStore>();
            var executor = scope.ServiceProvider.GetRequiredService<AiKnowledgeCompileExecutor>();
            using var leaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var heartbeat = RunHeartbeatAsync(queue, claim, leaseOwner, leaseCts, ct);
            try
            {
                var result = await executor.CompileAsync(claim, leaseCts.Token).ConfigureAwait(false);
                Log.Dispatched(logger, claim.KnowledgeId, claim.DocumentId, result.Outcome);
            }
            finally
            {
                // 无论完成/失败/丢失租约都停止心跳；心跳自身忽略取消异常。
                leaseCts.Cancel();
                try
                {
                    await heartbeat.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 编排内部已兜底并落编译状态；此处只防御端口实现等未预期异常。
            Log.DispatchFailed(logger, ex, claim.KnowledgeId, claim.DocumentId);
        }
    }

    private async Task RunHeartbeatAsync(IAiKnowledgeCompileQueueStore queue, AiKnowledgeCompileClaim claim,
        string leaseOwner, CancellationTokenSource leaseCts, CancellationToken ct)
    {
        var leaseSeconds = options.CurrentValue.Compile.LeaseSeconds;
        var interval = TimeSpan.FromSeconds(Math.Max(1, leaseSeconds / 3.0));
        try
        {
            while (!ct.IsCancellationRequested && !leaseCts.IsCancellationRequested)
            {
                await Task.Delay(interval, leaseCts.Token).ConfigureAwait(false);
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var renewed = await queue.RenewLeaseAsync(claim.KnowledgeId, claim.DocumentId, claim.RunToken,
                    leaseOwner, now.AddSeconds(leaseSeconds), now, leaseCts.Token).ConfigureAwait(false);
                if (!renewed)
                {
                    // 租约已被接管或任务已收口：尽快取消本次昂贵抽取。
                    leaseCts.Cancel();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ReconcileAsync(CancellationToken ct)
    {
        try
        {
            var compile = options.CurrentValue.Compile;
            await using var scope = scopeFactory.CreateAsyncScope();
            var queue = scope.ServiceProvider.GetRequiredService<IAiKnowledgeCompileQueueStore>();
            var targets = await queue.ListReconcileTargetsAsync(ReconcileBatchSize, compile.Enabled, ct)
                .ConfigureAwait(false);
            if (targets.Count == 0)
            {
                return;
            }

            var intents = targets
                .Select(target => new CompileEnqueueIntent(target.KnowledgeId, target.DocumentId,
                    target.IndexGeneration, Force: false, Priority: AiKnowledgeCompileState.AutomaticPriority,
                    Source: CompileEnqueueIntent.SourceReconcile))
                .ToArray();
            var outcome = await queue.RequestManyAsync(intents, ct).ConfigureAwait(false);
            if (outcome.AcceptedCount > 0 || outcome.CoalescedCount > 0)
            {
                Log.Reconciled(logger, outcome.AcceptedCount, outcome.CoalescedCount);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.ReconcileFailed(logger, ex);
        }
    }

    private async Task WaitForWorkAsync(int pollIntervalSeconds, CancellationToken ct)
    {
        var signal = wakeup.WaitAsync(ct).AsTask();
        var delay = Task.Delay(TimeSpan.FromSeconds(Math.Max(1, pollIntervalSeconds)), ct);
        await Task.WhenAny(signal, delay).ConfigureAwait(false);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "知识编译派发完成：knowledgeId={KnowledgeId}, documentId={DocumentId}, outcome={Outcome}")]
        public static partial void Dispatched(ILogger logger, long knowledgeId, long documentId,
            AiKnowledgeCompileOutcome outcome);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译派发失败：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void DispatchFailed(ILogger logger, Exception exception, long knowledgeId,
            long documentId);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "知识编译周期对账补登记：accepted={AcceptedCount}, coalesced={CoalescedCount}")]
        public static partial void Reconciled(ILogger logger, int acceptedCount, int coalescedCount);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译周期对账失败（下一周期重试）")]
        public static partial void ReconcileFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译派发循环异常（退避后继续，不终止宿主）")]
        public static partial void DispatchLoopFailed(ILogger logger, Exception exception);
    }
}
