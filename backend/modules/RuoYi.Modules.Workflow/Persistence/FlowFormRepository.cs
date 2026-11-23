using System.Globalization;

using RuoYi.Api.Contracts.Querying;
using RuoYi.Infrastructure.Abstractions.ReadModels;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Persistence;

/// <summary>
/// 流程表单仓储实现（对应源 FlowFormDao / FormServiceImpl）：
/// 事务随工作单元传递；查询由 del_flag 全局过滤器排除已删行，写侧显式过滤用于稳定语义。
/// 分页排序必须经 <see cref="OrderByMapper"/> 白名单，禁止前端字符串直接作为列名。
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

    public async Task<IReadOnlyList<FlowForm>> GetVersionsAsync(string formCode, CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.FormCode == formCode && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<(int Total, IReadOnlyList<FlowForm> Rows)> GetPageAsync(FlowFormQueryBo query, PageQuery page,
        CancellationToken ct = default)
    {
        var select = fsql.Select<FlowForm>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .WhereIf(!string.IsNullOrWhiteSpace(query.FormCode), a => a.FormCode!.Contains(query.FormCode!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.FormName), a => a.FormName!.Contains(query.FormName!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.FormCode!.Contains(query.Keyword!) ||
                a.FormName!.Contains(query.Keyword!))
            .WhereIf(query.FormType.HasValue, a => a.FormType == query.FormType!.Value)
            .WhereIf(query.IsPublish.HasValue, a => a.IsPublish == query.IsPublish!.Value);

        var pageRequest = PageRequest.Of(page);
        var total = (int)await select.CountAsync(ct);

        select = select.OrderByDescending(a => a.UpdateTime).OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowForm>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize).ToListAsync(ct);
        return (total, rows);
    }

    public async Task<bool> FormCodeExistsAsync(string formCode, string version, long? excludeId,
        CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.FormCode == formCode && a.Version == version
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .WhereIf(excludeId.HasValue, a => a.Id != excludeId!.Value)
            .AnyAsync(ct);

    public async Task AddAsync(FlowForm form, CancellationToken ct = default)
        => await fsql.Insert(form).ExecuteAffrowsAsync(ct);

    public async Task<bool> UpdateAsync(FlowForm form, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowForm>()
            .Set(a => a.FormName, form.FormName)
            .Set(a => a.FormType, form.FormType)
            .Set(a => a.FormPath, form.FormPath)
            .Set(a => a.Ext, form.Ext)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == form.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<bool> SaveContentAsync(long id, string? formContent, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowForm>()
            .Set(a => a.FormContent, formContent)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<bool> UpdatePublishStateAsync(long id, int state, CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowForm>()
            .Set(a => a.IsPublish, state)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    public async Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct = default)
        => await fsql.Update<FlowForm>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => ids.Contains(a.Id) && a.IsPublish == FlowForm.Draft)
            .ExecuteAffrowsAsync(ct);

    public async Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct = default)
    {
        var alive = new[] { WorkflowPublishStatus.Published, WorkflowPublishStatus.Expired };
        var referencedByDefinition = await fsql.Select<FlowDefinition>()
            .Where(a => a.FormCustom == WorkflowFormRules.FormCustomY
                        && a.FormPath == formId.ToString(CultureInfo.InvariantCulture)
                        && alive.Contains(a.IsPublish)
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(ct);
        if (referencedByDefinition)
        {
            return true;
        }

        var definitionIds = await fsql.Select<FlowDefinition>()
            .Where(a => alive.Contains(a.IsPublish) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, ct);
        return definitionIds.Count > 0
               && await fsql.Select<FlowNode>()
                   .Where(a => a.FormCustom == WorkflowFormRules.FormCustomY
                               && a.FormPath == formId.ToString(CultureInfo.InvariantCulture)
                               && definitionIds.Contains(a.DefinitionId)
                               && (a.DelFlag == null || a.DelFlag != "1"))
                   .AnyAsync(ct);
    }

    public async Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct = default)
    {
        var definitionIds = await fsql.Select<FlowDefinition>()
            .Where(a => a.FormCustom == WorkflowFormRules.FormCustomY
                        && a.FormPath == formId.ToString(CultureInfo.InvariantCulture)
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, ct);
        if (definitionIds.Count == 0)
        {
            return false;
        }
        return await fsql.Select<FlowInstance>()
            .Where(a => definitionIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(ct);
    }
}
