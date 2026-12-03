namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 知识库关键词全文索引初始化（启动期幂等执行，不要求手工建索引）。
/// <para>
/// 实现按 <c>Ai:Rag:HybridSearchMode</c> 与数据库类型创建：SQLite FTS5 external-content 表与同步触发器、
/// PostgreSQL pg_trgm 扩展与 GIN 索引；其他数据库或索引不可用时保持 LIKE 降级。
/// 失败只返回 false 并记录告警，由检索仓储在查询时自动回退 LIKE。
/// </para>
/// </summary>
public interface IAiKnowledgeSearchIndexInitializer
{
    /// <summary>幂等创建全文索引；返回 false 表示当前数据库无法启用（已记录告警）。</summary>
    Task<bool> EnsureAsync(CancellationToken ct = default);
}
