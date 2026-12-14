using MudAdmin.Modules.OrgSync.Domain;

namespace MudAdmin.Modules.OrgSync.Application.Ports;

/// <summary>同步源仓储端口。</summary>
public interface IOrgSyncSourceRepository
{
    /// <summary>按主键加载（不叠加数据权限）</summary>
    Task<OrgSyncSource?> GetByIdAsync(long id, CancellationToken ct = default);

    /// <summary>按带源标识加载</summary>
    Task<OrgSyncSource?> GetBySourceAsync(string source, CancellationToken ct = default);

    /// <summary>列表（可按启用状态过滤，供管理端与调度使用）</summary>
    Task<IReadOnlyList<OrgSyncSource>> ListAsync(bool? enabledOnly = null, CancellationToken ct = default);

    /// <summary>新增同步源</summary>
    Task AddAsync(OrgSyncSource entity, CancellationToken ct = default);

    /// <summary>修改同步源</summary>
    Task UpdateAsync(OrgSyncSource entity, CancellationToken ct = default);

    /// <summary>删除同步源（级联绑定由实现方处理）</summary>
    Task DeleteAsync(long id, CancellationToken ct = default);
}
