using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 技能包仓储端口；名称唯一性包含逻辑删除墓碑。
/// 上传即新增（同名拒绝），内容更新走 <see cref="UpdateAsync"/> 并由用例递增 <see cref="SysAiSkillPackage.Version"/>。
/// </summary>
public interface ISysAiSkillPackageRepository
{
    Task<SysAiSkillPackage?> GetAsync(long id, CancellationToken ct = default);

    Task<SysAiSkillPackage?> GetForUpdateAsync(long id, CancellationToken ct = default);

    /// <summary>按 ID 批量读取（含停用，供引用校验与运行时版本核对）。</summary>
    Task<IReadOnlyList<SysAiSkillPackage>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>名称是否已存在（含逻辑删除墓碑；<paramref name="excludeId"/> 用于更新自身）。</summary>
    Task<bool> ExistsByNameAsync(string name, long? excludeId = null, CancellationToken ct = default);

    /// <summary>
    /// 未删除技能包（管理端列表，按 ID 升序）；<paramref name="name"/> 为模糊匹配，
    /// 状态与创建时间区间可选。
    /// </summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListAsync(string? name, string? status,
        DateTime? beginTime, DateTime? endTime, CancellationToken ct = default);

    /// <summary>全部启用技能包（工具目录 / 运行时注册）。</summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledAsync(CancellationToken ct = default);

    /// <summary>按 ID 批量读取启用技能包；不存在或停用的 ID 直接缺席。</summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default);

    /// <summary>
    /// 按「ID + 发布冻结版本」批量读取启用技能包：版本与当前版本不一致（技能包升版）的引用直接缺席。
    /// </summary>
    Task<IReadOnlyList<SysAiSkillPackage>> ListEnabledByRefsAsync(
        IReadOnlyCollection<AiSkillPackageRef> refs, CancellationToken ct = default);

    Task AddAsync(SysAiSkillPackage entity, CancellationToken ct = default);

    Task<bool> UpdateAsync(SysAiSkillPackage entity, CancellationToken ct = default);

    /// <summary>逻辑删除（返回受影响行数）。</summary>
    Task<int> DeleteAsync(long id, CancellationToken ct = default);
}
