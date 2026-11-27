using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 智能体资产仓储。发布方法只执行 CAS SQL，事务由 ITransactionalCommand 管道统一包裹；
/// 父聚合 Version 先递增作为发布互斥哨兵，保证并发发布最多一个成功。
/// </summary>
public interface ISysAiAgentRepository
{
    Task<SysAiAgent?> GetAsync(long id, CancellationToken ct = default);
    Task<SysAiAgent?> GetByKeyAsync(string agentKey, CancellationToken ct = default);
    Task<bool> ExistsByKeyAsync(string agentKey, long? excludeId = null, CancellationToken ct = default);
    Task AddAsync(SysAiAgent entity, CancellationToken ct = default);
    Task<bool> UpdateAsync(SysAiAgent entity, CancellationToken ct = default);
    Task<bool> DeleteAsync(SysAiAgent entity, CancellationToken ct = default);
    Task<bool> HasReferencingVersionsAsync(long agentId, CancellationToken ct = default);

    Task<SysAiAgentVersion?> GetVersionAsync(long id, CancellationToken ct = default);
    Task<SysAiAgentVersion?> GetDraftAsync(long agentId, CancellationToken ct = default);
    Task<SysAiAgentVersion?> GetPublishedAsync(long agentId, CancellationToken ct = default);
    Task<int> GetNextVersionNoAsync(long agentId, CancellationToken ct = default);
    Task AddVersionAsync(SysAiAgentVersion entity, CancellationToken ct = default);
    Task<bool> UpdateVersionAsync(SysAiAgentVersion entity, CancellationToken ct = default);

    /// <summary>原子归档旧已发布版本并发布指定草稿；任一 CAS 未命中即返回 false，由事务回滚。</summary>
    Task<bool> PublishAsync(SysAiAgent agent, SysAiAgentVersion version,
        SysAiAgentVersion? previousPublished, DateTime publishedAtUtc, CancellationToken ct = default);

    /// <summary>父聚合与目标已发布版本双 CAS 归档；任一未命中即由事务回滚。</summary>
    Task<bool> ArchiveAsync(SysAiAgent agent, SysAiAgentVersion version, CancellationToken ct = default);

    /// <summary>父聚合与草稿双 CAS 后删除草稿并清理知识引用；任一未命中即由事务回滚。</summary>
    Task<bool> DiscardDraftAsync(SysAiAgent agent, SysAiAgentVersion version, CancellationToken ct = default);

    Task ReplaceKnowledgeRefsAsync(long agentVersionId, IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default);
    Task<IReadOnlyList<long>> GetKnowledgeIdsAsync(long agentVersionId, CancellationToken ct = default);

    /// <summary>供知识模块删除前校验；历史草稿、已发布与归档快照引用均参与保护。</summary>
    Task<bool> IsKnowledgeReferencedAsync(long knowledgeId, CancellationToken ct = default);
}
