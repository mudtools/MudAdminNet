using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Modules.AiKnowledge.Events;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 索引请求派发服务（事件驱动）：消费上传/导入/重跑写入本进程的索引请求队列，逐篇交给索引器执行。
/// 单读者串行处理，避免多文档并发争抢模型与向量资源；同一文档重复入队由租约 Claim 幂等去重。
/// <para>
/// 只在会执行调度的宿主注册：执行端恒注册，Api 仅在其自行执行任务的形态注册。
/// 分离部署未装配消息传输时跨进程事件不可达，此时退化为 Quartz 兜底扫描（60s）。
/// </para>
/// </summary>
public sealed partial class AiKnowledgeIndexDispatcher(
    AiKnowledgeIndexRunner runner,
    AiKnowledgeIndexRequestChannel channel,
    ILogger<AiKnowledgeIndexDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var documentId in channel.ReadAllAsync(stoppingToken))
        {
            await DispatchAsync(documentId, stoppingToken);
        }
    }

    /// <summary>派发单篇文档：失败被隔离，不影响后续队列消费。</summary>
    internal async Task DispatchAsync(long documentId, CancellationToken ct)
    {
        try
        {
            // 返回 false 表示未抢占到租约（已被其它消费者接管、已取消或重试耗尽），属正常幂等结果。
            await runner.RunAsync(documentId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogDispatchFailed(logger, ex, documentId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档索引派发失败：documentId={DocumentId}")]
        public static partial void LogDispatchFailed(ILogger logger, Exception exception, long documentId);
    }
}
