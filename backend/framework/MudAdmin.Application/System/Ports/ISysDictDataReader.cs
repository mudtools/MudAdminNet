using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 字典数据读侧端口（缓存回填/字典服务共用）。
/// 与写侧仓储分离的理由：读侧直出 VO、不参与聚合状态变更与事务；
/// 由 Infrastructure.ReadModels 实现（FreeSql 投影，按 dict_sort/dict_code 升序）。
/// </summary>
public interface ISysDictDataReader
{
    /// <summary>按字典类型读取数据列表（未命中缓存时的回源查询/变更后的缓存回填）</summary>
    Task<IReadOnlyList<SysDictDataVo>> GetByTypeAsync(string dictType, CancellationToken ct = default);
}
