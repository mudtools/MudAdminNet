using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Events;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 编译请求派发服务（事件驱动）：消费索引完成钩子与管理端重编写入本进程的编译请求队列，
/// 逐篇交给编译编排执行。单读者串行处理，避免并发重编争抢写者位与模型资源；
/// 同一文档重复入队天然幂等（digest 命中直接复用）。
/// <para>
/// 只在会执行调度的宿主注册：执行端恒注册，Api 仅在其自行执行任务的形态注册。
/// 编译是索引的只读旁路：失败只落编译状态，不回滚、不阻断索引。
/// </para>
/// </summary>
public sealed partial class AiKnowledgeCompileDispatcher(
    IServiceScopeFactory scopeFactory,
    AiKnowledgeCompileRequestChannel channel,
    ILogger<AiKnowledgeCompileDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var request in channel.ReadAllAsync(stoppingToken))
        {
            await DispatchAsync(request, stoppingToken);
        }
    }

    /// <summary>派发单次编译：失败被隔离，不影响后续队列消费。</summary>
    internal async Task DispatchAsync(AiKnowledgeCompileRequest request, CancellationToken ct)
    {
        try
        {
            // 编译编排依赖 Scoped 存储与端口，单读者派发须在独立作用域内解析（与索引执行入口同口径）。
            await using var scope = scopeFactory.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetRequiredService<AiKnowledgeCompileExecutor>();
            var result = await executor.CompileAsync(request, ct);
            Log.Dispatched(logger, request.KnowledgeId, request.DocumentId, result.Outcome);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 编排内部已兜底并落编译状态；此处只防御端口实现等未预期异常。
            Log.DispatchFailed(logger, ex, request.KnowledgeId, request.DocumentId);
        }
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
    }
}
