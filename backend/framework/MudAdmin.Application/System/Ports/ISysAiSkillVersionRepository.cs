using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>技能版本快照仓储端口：只追加、逻辑删除、存储回收标记；版本号在同一技能内递增且不复用。</summary>
public interface ISysAiSkillVersionRepository
{
    Task<SysAiSkillVersion?> GetAsync(long id, CancellationToken ct = default);

    Task<SysAiSkillVersion?> GetForUpdateAsync(long id, CancellationToken ct = default);

    /// <summary>按 ID 批量读取（仅未删除）。</summary>
    Task<IReadOnlyList<SysAiSkillVersion>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>按 ID 批量读取（含已删除，供 bind-info 识别已删除版本）。</summary>
    Task<IReadOnlyList<SysAiSkillVersion>> GetByIdsIncludingDeletedAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>技能下最新未删除版本（version_no 最大）；无则 null。</summary>
    Task<SysAiSkillVersion?> GetLatestAsync(long skillId, CancellationToken ct = default);

    /// <summary>下一个版本号：max(version_no)+1（含逻辑删除墓碑，保证唯一键不冲突）。</summary>
    Task<int> GetNextVersionNoAsync(long skillId, CancellationToken ct = default);

    /// <summary>技能下全部未删除版本（版本降序）。</summary>
    Task<IReadOnlyList<SysAiSkillVersion>> ListBySkillIdAsync(long skillId, CancellationToken ct = default);

    /// <summary>按技能 + 内容指纹查找未删除版本（幂等命中判定）。</summary>
    Task<SysAiSkillVersion?> FindBySkillAndShaAsync(long skillId, string sha256,
        CancellationToken ct = default);

    /// <summary>已逻辑删除、超过宽限期且尚未回收存储（<c>recycle_time</c> 为空）的版本行。</summary>
    Task<IReadOnlyList<SysAiSkillVersion>> ListDeletedBeforeAsync(DateTime cutoff, int batchSize,
        CancellationToken ct = default);

    /// <summary>全部启用技能的最新未删除版本（工具授权目录用）。</summary>
    Task<IReadOnlyList<SysAiSkillVersion>> ListEnabledLatestAsync(CancellationToken ct = default);

    /// <summary>按版本 ID 批量读取启用技能下的未删除版本（父技能必须启用且未删除）。</summary>
    Task<IReadOnlyList<SysAiSkillVersion>> ListEnabledByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    Task AddAsync(SysAiSkillVersion entity, CancellationToken ct = default);

    /// <summary>逻辑删除落库（返回受影响行数）。</summary>
    Task<int> SoftDeleteAsync(SysAiSkillVersion entity, CancellationToken ct = default);

    /// <summary>写入存储回收标记（目标行已逻辑删除，实现绕过 del_flag 过滤器）。</summary>
    Task<int> MarkRecycledAsync(SysAiSkillVersion entity, CancellationToken ct = default);
}
