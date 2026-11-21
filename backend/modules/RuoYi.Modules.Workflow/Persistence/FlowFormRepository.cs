using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Persistence;

/// <summary>
/// 流程表单仓储实现（对应源 FlowFormDao / FormServiceImpl）：
/// 事务随工作单元传递；查询由 del_flag 全局过滤器排除已删行，写侧显式过滤用于稳定语义。
/// </summary>
public sealed class FlowFormRepository(IFreeSql fsql, TimeProvider timeProvider) : IFlowFormRepository
{
    public async Task<FlowForm?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);

    public async Task<IReadOnlyList<FlowForm>> GetPublishedAsync(CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.IsPublish == FlowForm.Published && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<bool> SaveContentAsync(long id, string? formContent, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowForm>()
            .Set(a => a.FormContent, formContent)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }
}
