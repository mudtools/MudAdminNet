using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>打印模板仓储实现；事务随工作单元传递，名称唯一由存活行校验收敛</summary>
public sealed class FlowPrintTemplateRepository(IFreeSql fsql) : IFlowPrintTemplateRepository
{
    private static ISelect<FlowPrintTemplate> LiveTemplates(IFreeSql fsql)
        => fsql.Select<FlowPrintTemplate>().Where(a => a.DelFlag == null || a.DelFlag != "1");

    public async Task<FlowPrintTemplate?> GetAsync(long id, CancellationToken ct = default)
        => await LiveTemplates(fsql).Where(a => a.Id == id).FirstAsync(ct);

    public async Task<bool> NameExistsAsync(long formId, long formVersionId, string name, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = LiveTemplates(fsql)
            .Where(a => a.FormId == formId && a.FormVersionId == formVersionId && a.Name == name);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<bool> FormExistsAsync(long formId, CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.Id == formId && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(ct);

    public async Task<bool> FormVersionBelongsToAsync(long formId, long formVersionId, CancellationToken ct = default)
        => await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.Id == formVersionId && a.FormId == formId)
            .AnyAsync(ct);

    public async Task AddAsync(FlowPrintTemplate entity, CancellationToken ct = default)
    {
        // 同名已删行保留在表内会撞唯一索引，新增前物理清理（与连接器/触发器同策略）
        await fsql.Delete<FlowPrintTemplate>().DisableGlobalFilter()
            .Where(a => a.FormId == entity.FormId && a.FormVersionId == entity.FormVersionId
                        && a.Name == entity.Name && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(FlowPrintTemplate entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowPrintTemplate>()
            .Set(a => a.Name, entity.Name)
            .Set(a => a.FormId, entity.FormId)
            .Set(a => a.FormVersionId, entity.FormVersionId)
            .Set(a => a.Engine, entity.Engine)
            .Set(a => a.TemplateOssId, entity.TemplateOssId)
            .Set(a => a.FieldMapping, entity.FieldMapping)
            .Set(a => a.Enabled, entity.Enabled)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.UpdateTime, DateTime.UtcNow)
            .Where(a => a.Id == entity.Id && (a.DelFlag == null || a.DelFlag != "1"))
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

        return await fsql.Update<FlowPrintTemplate>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<FlowFormData?> GetFormDataAsync(long dataId, CancellationToken ct = default)
        => await fsql.Select<FlowFormData>().Where(a => a.Id == dataId).FirstAsync(ct);
}
