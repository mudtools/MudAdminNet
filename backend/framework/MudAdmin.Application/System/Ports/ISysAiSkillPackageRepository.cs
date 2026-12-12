using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 技能包仓储端口（版本行模型）：同一名称下每个版本一行，名称 + 版本号唯一；
/// 唯一性与升版号计算均包含逻辑删除墓碑，保证"删过的名字重新上传"仍拿到正确的下一个版本号。
/// </summary>
public interface ISysAiSkillPackageRepository
{
    Task<SysAiSkillPackage?> GetAsync(long id, CancellationToken ct = default);

    Task<SysAiSkillPackage?> GetForUpdateAsync(long id, CancellationToken ct = default);

    /// <summary>按 ID 批量读取（含停用，供引用校验与运行时核对）。</summary>
    Task<IReadOnlyList<SysAiSkillPackage>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>同名最新版本行（<b>含逻辑删除墓碑</b>；无则 null），用于计算升版号。</summary>
    Task<SysAiSkillPackage?> GetLatestByNameAsync(string name, CancellationToken ct = default);

    /// <summary>同名同内容指纹的未删除版本行（幂等命中判定）。</summary>
    Task<SysAiSkillPackage?> FindByNameAndSha256Async(string name, string sha256, CancellationToken ct = default);

    /// <summary>同名全部版本行（默认仅未删除，版本降序）；<paramref name="includeDeleted"/> 供回收任务用。</summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListVersionsByNameAsync(string name, bool includeDeleted = false,
        CancellationToken ct = default);

    /// <summary>
    /// 已逻辑删除、超过回收宽限期且<b>尚未回收存储</b>（<c>recycle_time</c> 为空）的版本行。
    /// 已回收行不再返回，保证批次游标能推进到后续墓碑行。
    /// </summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListDeletedBeforeAsync(DateTime cutoff, int batchSize,
        CancellationToken ct = default);

    /// <summary>
    /// 未删除技能包全量（按名称、版本降序）；数据量为技能包总数（百级以内），
    /// 管理端列表的过滤 / 按名聚合 / 分页在读模型侧完成，保证“列表状态”口径一致。
    /// </summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListAsync(CancellationToken ct = default);

    /// <summary>全部启用技能包（工具目录 / 运行时注册）。</summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledAsync(CancellationToken ct = default);

    /// <summary>按 ID 批量读取启用技能包；不存在或停用的 ID 直接缺席。</summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    Task AddAsync(SysAiSkillPackage entity, CancellationToken ct = default);

    Task<bool> UpdateAsync(SysAiSkillPackage entity, CancellationToken ct = default);

    /// <summary>逻辑删除落库（调用方负责写入 <see cref="SysAiSkillPackage.DeleteTime"/>；返回受影响行数）。</summary>
    Task<int> SoftDeleteAsync(SysAiSkillPackage entity, CancellationToken ct = default);

    /// <summary>
    /// 写入存储回收标记（<see cref="SysAiSkillPackage.RecycleTime"/>）；目标行已逻辑删除，
    /// 实现必须绕过 del_flag 全局过滤器。返回受影响行数。
    /// </summary>
    Task<int> MarkRecycledAsync(SysAiSkillPackage entity, CancellationToken ct = default);
}
