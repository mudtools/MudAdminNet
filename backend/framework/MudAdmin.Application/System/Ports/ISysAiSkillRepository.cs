using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>技能资产仓储端口：名称全局唯一（含逻辑删除墓碑），删除为逻辑删除。</summary>
public interface ISysAiSkillRepository
{
    Task<SysAiSkill?> GetAsync(long id, CancellationToken ct = default);

    Task<SysAiSkill?> GetForUpdateAsync(long id, CancellationToken ct = default);

    /// <summary>按名称读取（默认未删除，<paramref name="includeDeleted"/> 用于墓碑判重）。</summary>
    Task<SysAiSkill?> GetByNameAsync(string name, bool includeDeleted = false, CancellationToken ct = default);

    /// <summary>名称是否已被占用（<b>包含已逻辑删除的墓碑</b>；名称永久保留）。</summary>
    Task<bool> ExistsByNameAsync(string name, CancellationToken ct = default);

    Task<IReadOnlyList<SysAiSkill>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>按 ID 批量读取（含已删除，供 bind-info 识别已删除技能）。</summary>
    Task<IReadOnlyList<SysAiSkill>> GetByIdsIncludingDeletedAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    Task AddAsync(SysAiSkill entity, CancellationToken ct = default);

    Task<bool> UpdateAsync(SysAiSkill entity, CancellationToken ct = default);

    /// <summary>逻辑删除落库（调用方负责写入 <see cref="SysAiSkill.DeleteTime"/>；返回受影响行数）。</summary>
    Task<int> SoftDeleteAsync(SysAiSkill entity, CancellationToken ct = default);

    /// <summary>逻辑删除技能下全部未删除版本行（同一 delete_time）。</summary>
    Task<int> SoftDeleteVersionsAsync(long skillId, DateTime deletedAt, CancellationToken ct = default);
}
