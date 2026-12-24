using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.AiKnowledge.Application.Indexing.Proofread;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 单个校对发布任务执行入口：在独立作用域内解析增量编排器并执行。
/// 事件驱动的派发服务与兜底任务共用此入口，避免两处各写一遍作用域解析与失败隔离样板。
/// </summary>
public sealed class AiKnowledgeOcrProofreadRunner(IServiceScopeFactory scopeFactory)
{
    /// <summary>执行单个校对发布任务。</summary>
    /// <returns>是否已被本运行收口；false 表示已被其它消费者接管、已取代或重试耗尽。</returns>
    public async Task<bool> RunAsync(long taskId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var indexer = scope.ServiceProvider.GetRequiredService<AiKnowledgeOcrProofreadIndexer>();
        return await indexer.IndexAsync(taskId, ct);
    }
}
