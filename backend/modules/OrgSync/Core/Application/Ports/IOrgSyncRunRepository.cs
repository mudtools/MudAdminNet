using MudAdmin.Modules.OrgSync.Domain;

namespace MudAdmin.Modules.OrgSync.Application.Ports;

/// <summary>运行与明细仓储端口。</summary>
public interface IOrgSyncRunRepository
{
    /// <summary>新增运行记录，返回主键</summary>
    Task<long> AddAsync(OrgSyncRun run, CancellationToken ct = default);

    /// <summary>修改运行记录</summary>
    Task UpdateAsync(OrgSyncRun run, CancellationToken ct = default);

    /// <summary>按主键加载</summary>
    Task<OrgSyncRun?> GetByIdAsync(long id, CancellationToken ct = default);

    /// <summary>运行历史（管理端分页）</summary>
    Task<IReadOnlyList<OrgSyncRun>> ListAsync(long? sourceId, int pageNum, int pageSize,
        CancellationToken ct = default);

    /// <summary>批量写明细</summary>
    Task AddLogsAsync(IReadOnlyCollection<OrgSyncItemLog> logs, CancellationToken ct = default);

    /// <summary>按运行 id 列明细</summary>
    Task<IReadOnlyList<OrgSyncItemLog>> ListLogsAsync(long runId, CancellationToken ct = default);
}
