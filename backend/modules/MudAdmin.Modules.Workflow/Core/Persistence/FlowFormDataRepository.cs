using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 单据投影仓储实现：按实例 upsert（存在即更新数据列），并发重复插入由
/// <c>uk_flow_form_data_instance</c> 唯一索引兜底。状态与历史均由实例/历史任务派生，不在本仓储维护。
/// </summary>
public sealed class FlowFormDataRepository(IFreeSql fsql, TimeProvider timeProvider) : IFlowFormDataRepository
{
    public async Task<FlowFormData?> GetByInstanceAsync(long instanceId, CancellationToken ct = default)
        => await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);

    public async Task UpsertAsync(FlowFormData data, CancellationToken ct = default)
    {
        var updated = await fsql.Update<FlowFormData>()
            .Where(a => a.InstanceId == data.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .Set(a => a.DefinitionId, data.DefinitionId)
            .Set(a => a.BusinessId, data.BusinessId)
            .Set(a => a.BusinessTitle, data.BusinessTitle)
            .Set(a => a.Data, data.Data)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .ExecuteAffrowsAsync(ct);
        if (updated > 0)
        {
            return;
        }
        await fsql.Insert(data).ExecuteAffrowsAsync(ct);
    }
}
