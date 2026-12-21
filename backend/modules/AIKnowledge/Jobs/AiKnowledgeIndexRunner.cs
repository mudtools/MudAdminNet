using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.AiKnowledge.Application.Indexing;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 单篇索引执行入口：在独立作用域内解析索引器并执行。
/// 事件驱动的派发服务与兜底任务共用此入口，避免两处各写一遍作用域解析与失败隔离样板。
/// </summary>
public sealed class AiKnowledgeIndexRunner(IServiceScopeFactory scopeFactory)
{
    /// <summary>执行单篇索引。</summary>
    /// <returns>是否抢占到租约并完成索引；false 表示已被其它消费者接管、已取消或重试耗尽。</returns>
    public async Task<bool> RunAsync(long documentId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var indexer = scope.ServiceProvider.GetRequiredService<AiKnowledgeIndexer>();
        return await indexer.IndexAsync(documentId, ct);
    }
}
