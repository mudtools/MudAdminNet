using MudAdmin.Modules.OrgSync.Domain;

namespace MudAdmin.Modules.OrgSync.Application.Ports;

/// <summary>三方绑定仓储端口。</summary>
public interface IOrgSyncBindingRepository
{
    /// <summary>按源 + 类型 + 外部 id 加载</summary>
    Task<OrgSyncBinding?> GetAsync(string source, string externalType, string externalId,
        CancellationToken ct = default);

    /// <summary>按 union_id 批量查询（跨源同人归并）</summary>
    Task<IReadOnlyList<OrgSyncBinding>> ListByUnionIdsAsync(string source, IReadOnlyCollection<string> unionIds,
        CancellationToken ct = default);

    /// <summary>按源列出全部有效绑定（全量同步对照）</summary>
    Task<IReadOnlyList<OrgSyncBinding>> ListBySourceAsync(string source, CancellationToken ct = default);

    /// <summary>按源 + 类型 + 外部 id 批量加载（批命令回写绑定时避免逐条查库）</summary>
    Task<IReadOnlyList<OrgSyncBinding>> ListByExternalIdsAsync(string source, string externalType,
        IReadOnlyCollection<string> externalIds, CancellationToken ct = default);

    /// <summary>按本地用户 id 列绑定（账号策略查重）</summary>
    Task<IReadOnlyList<OrgSyncBinding>> ListByLocalUserIdAsync(long localUserId, CancellationToken ct = default);

    /// <summary>新增绑定</summary>
    Task AddAsync(OrgSyncBinding entity, CancellationToken ct = default);

    /// <summary>修改绑定</summary>
    Task UpdateAsync(OrgSyncBinding entity, CancellationToken ct = default);
}
