using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>客户端仓储端口（对应源 SysClientMapper；sys_client 有 del_flag，逻辑删除）</summary>
public interface ISysClientRepository
{
    /// <summary>按主键加载</summary>
    Task<SysClient?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>客户端 key 是否已存在（源 checkClickKeyUnique）</summary>
    Task<bool> ExistsByClientKeyAsync(string clientKey, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增客户端</summary>
    Task AddAsync(SysClient entity, CancellationToken ct = default);

    /// <summary>修改客户端（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateAsync(SysClient entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
