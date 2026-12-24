using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Modules.AiKnowledge.Events;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 校对发布请求派发服务（事件驱动）：消费发布/恢复机器结果写入本进程的请求队列，逐个交给增量编排器执行。
/// 单读者串行处理，避免并发争抢模型与向量资源；同一任务重复入队由任务抢占 CAS 幂等去重。
/// <para>
/// 只在会执行调度的宿主注册：执行端恒注册，Api 仅在其自行执行任务的形态注册。
/// 分离部署未装配消息传输时跨进程事件不可达，此时退化为 Quartz 兜底扫描（60s）。
/// </para>
/// </summary>
public sealed partial class AiKnowledgeOcrProofreadDispatcher(
    AiKnowledgeOcrProofreadRunner runner,
    AiKnowledgeOcrProofreadRequestChannel channel,
    ILogger<AiKnowledgeOcrProofreadDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var taskId in channel.ReadAllAsync(stoppingToken))
        {
            await DispatchAsync(taskId, stoppingToken);
        }
    }

    /// <summary>派发单个任务：失败被隔离，不影响后续队列消费。</summary>
    internal async Task DispatchAsync(long taskId, CancellationToken ct)
    {
        try
        {
            // 返回 false 表示未抢占到任务（已被其它消费者接管、已取代或重试耗尽），属正常幂等结果。
            await runner.RunAsync(taskId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.DispatchFailed(logger, ex, taskId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "校对发布派发失败：taskId={TaskId}")]
        public static partial void DispatchFailed(ILogger logger, Exception exception, long taskId);
    }
}
