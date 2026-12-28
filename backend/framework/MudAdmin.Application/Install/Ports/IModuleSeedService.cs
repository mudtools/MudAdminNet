using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.Install.Ports;

/// <summary>模块种子管理（运行期缺补与登记查询）。</summary>
public interface IModuleSeedService
{
    /// <summary>同步核心与已启用模块的声明式种子（只补缺），并登记 <c>sys_module_seed</c>。</summary>
    Task<ModuleSeedSyncResultVo> SyncAsync(CancellationToken cancellationToken);

    /// <summary>查询模块种子登记列表。</summary>
    Task<IReadOnlyList<ModuleSeedVo>> ListAsync(CancellationToken cancellationToken);
}
