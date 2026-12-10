using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 用户记忆存储端口（sys_ai_agent_memory；实现见 Persistence.FreeSql）：
/// 所有方法以 <c>userId</c> 为前置过滤，越权与不存在同语义。
/// </summary>
public interface IAiAgentMemoryStore
{
    /// <summary>
    /// 当前用户记忆分页（有效项优先，再按重要度倒序、创建时间倒序）：
    /// 可按类型、关键词（正文或关键词包含）、状态（active/expired/disabled，空=全部）过滤。
    /// </summary>
    Task<PageResult<AiMemoryItem>> ListAsync(long userId, int pageNum, int pageSize, string? memoryType,
        string? keyword, string? status, CancellationToken ct = default);

    /// <summary>
    /// 加载可用于召回的记忆（启用、未过期、归属全局或指定智能体），
    /// 按重要度倒序取最多 <paramref name="limit"/> 条；包含向量原文供进程内余弦计算。
    /// </summary>
    Task<IReadOnlyList<SysAiAgentMemory>> LoadActiveAsync(long userId, long? agentId, int limit,
        DateTime nowUtc, CancellationToken ct = default);

    /// <summary>按归属用户读取单条记忆（不存在/越权返回 null）</summary>
    Task<SysAiAgentMemory?> FindAsync(long userId, long id, CancellationToken ct = default);

    /// <summary>
    /// 按「用户 + 智能体归属 + 类型 + 关键词」查找近似重复记忆（用于更新而非新增）。
    /// <paramref name="agentId"/> 与目标记忆同口径：全局记忆（null）只在全局记忆里去重，
    /// 不与某智能体专属记忆互相合并（否则会把一条记忆改挂到别的智能体名下）。
    /// </summary>
    Task<SysAiAgentMemory?> FindDuplicateAsync(long userId, long? agentId, string memoryType, string? keywords,
        DateTime nowUtc, CancellationToken ct = default);

    /// <summary>新增记忆（主键由审计 AOP 生成后回填）</summary>
    Task AddAsync(SysAiAgentMemory memory, CancellationToken ct = default);

    /// <summary>更新记忆（正文/关键词/重要度/过期时间/向量）</summary>
    Task UpdateAsync(SysAiAgentMemory memory, CancellationToken ct = default);

    /// <summary>逻辑删除记忆（不存在或不属于该用户返回 false）</summary>
    Task<bool> DeleteAsync(long userId, long id, CancellationToken ct = default);

    /// <summary>批量逻辑删除记忆（仅本人）；返回真正删除的记忆主键，供向量同步只删本人点。</summary>
    Task<IReadOnlyList<long>> DeleteManyAsync(long userId, IReadOnlyList<long> ids, CancellationToken ct = default);

    /// <summary>当前用户启用且未过期的记忆总数</summary>
    Task<int> CountActiveAsync(long userId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>
    /// 批量记录召回命中（HitCount + 1、LastHitTime = nowUtc；仅本人记忆）。
    /// 召回旁路调用：失败只影响热度统计，不影响已产出的召回结果。
    /// </summary>
    Task RecordHitsAsync(long userId, IReadOnlyList<long> ids, DateTime nowUtc, CancellationToken ct = default);
}
