using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>OSS 对象仓储端口（对应源 SysOssMapper；sys_oss 物理删除）</summary>
public interface ISysOssRepository
{
    /// <summary>按主键加载</summary>
    Task<SysOss?> GetAsync(long ossId, CancellationToken ct = default);

    /// <summary>按主键批量加载</summary>
    Task<IReadOnlyList<SysOss>> GetByIdsAsync(IReadOnlyCollection<long> ossIds, CancellationToken ct = default);

    /// <summary>新增对象记录</summary>
    Task AddAsync(SysOss entity, CancellationToken ct = default);

    /// <summary>批量删除（返回受影响行数）</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ossIds, CancellationToken ct = default);
}
