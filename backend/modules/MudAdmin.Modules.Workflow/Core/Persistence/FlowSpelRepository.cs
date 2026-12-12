using MudAdmin.SharedKernel.Domain;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>流程 SpEL 表达式仓储实现（对应源 FlwSpelMapper；事务随工作单元传递，逻辑删除改 del_flag）</summary>
public sealed class FlowSpelRepository(IFreeSql fsql) : IFlowSpelRepository
{
    public async Task<FlowSpel?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<FlowSpel>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<bool> ExistsViewSpelAsync(string viewSpel, long? excludeId = null, CancellationToken ct = default)
    {
        var select = fsql.Select<FlowSpel>().Where(a => a.ViewSpel == viewSpel);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(FlowSpel entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(FlowSpel entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowSpel>()
            .Set(a => a.ComponentName, entity.ComponentName)
            .Set(a => a.MethodName, entity.MethodName)
            .Set(a => a.MethodParams, entity.MethodParams)
            .Set(a => a.ViewSpel, entity.ViewSpel)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.Id == entity.Id)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowSpel>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }
}
