using System.Globalization;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Persistence;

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

    /// <summary>已发布在线表单（is_publish=1 且 form_type=0，按主键升序；外挂表单只做登记，不进在线表单链路）</summary>
    public async Task<IReadOnlyList<FlowForm>> GetPublishedAsync(CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.IsPublish == FlowForm.Published
                        && a.FormType == FlowForm.TypeInternal
                        && (a.DelFlag == null || a.DelFlag != "1"))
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
        long[]? categoryIds = null;
        if (query.CategoryId.HasValue)
        {
            // 选中分类时连同后代分类一起筛选（左侧树点击父节点应看到整棵子树的表单）
            var descendants = await fsql.Select<FlowFormCategory>()
                .Where(a => a.CategoryId == query.CategoryId!.Value
                            || (a.Ancestors != null && a.Ancestors.Contains(query.CategoryId.Value.ToString(CultureInfo.InvariantCulture))))
                .ToListAsync(ct);
            categoryIds = descendants
                .Where(item => item.CategoryId == query.CategoryId.Value
                               || FlowCategory.ParseAncestors(item.Ancestors).Contains(query.CategoryId.Value))
                .Select(item => item.CategoryId)
                .ToArray();
        }

        var select = fsql.Select<FlowForm>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .WhereIf(categoryIds is not null, a => categoryIds!.Contains(a.CategoryId ?? 0))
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
            .Set(a => a.CategoryId, form.CategoryId)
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

    /// <summary>删除草稿：物理删除，释放 (form_code, version) 唯一键以便重建同版本</summary>
    public async Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct = default)
        => await fsql.Delete<FlowForm>()
            .Where(a => ids.Contains(a.Id) && a.IsPublish == FlowForm.Draft)
            .ExecuteAffrowsAsync(ct);

    public async Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct = default)
        => (await GetReferencesAsync(formId, ct)).HasPublishedReference;

    public async Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct = default)
        => (await GetReferencesAsync(formId, ct)).HasInstanceReference;

    /// <summary>
    /// 引用口径（删除/失效检查与引用清单共用）：
    /// 定义级 form_custom=Y + form_path=id，或任一节点的同字段绑定；实例数按被引用定义统计。
    /// </summary>
    public async Task<FlowFormReferenceInfo> GetReferencesAsync(long formId, CancellationToken ct = default)
    {
        var formPath = formId.ToString(CultureInfo.InvariantCulture);
        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .ToListAsync(ct);
        var nodeBindings = await fsql.Select<FlowNode>()
            .Where(a => a.FormCustom == WorkflowFormRules.FormCustomY
                        && a.FormPath == formPath
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);

        var definitionLevel = definitions
            .Where(definition => definition.FormCustom == WorkflowFormRules.FormCustomY
                                 && definition.FormPath == formPath)
            .Select(definition => definition.Id)
            .ToHashSet();
        var referencedIds = definitionLevel
            .Union(nodeBindings.Select(binding => binding.DefinitionId))
            .ToList();

        var instanceCount = referencedIds.Count == 0
            ? 0
            : (int)await fsql.Select<FlowInstance>()
                .Where(a => referencedIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
                .CountAsync(ct);

        var nodeMap = nodeBindings
            .GroupBy(binding => binding.DefinitionId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<string>)group.Select(binding => binding.NodeCode).Distinct()
                    .OrderBy(code => code, StringComparer.Ordinal).ToList());

        var references = definitions
            .Where(definition => referencedIds.Contains(definition.Id))
            .OrderByDescending(definition => definition.UpdateTime)
            .Select(definition => new FlowFormReferenceDefinition(
                definition.Id,
                definition.FlowCode,
                definition.FlowName,
                definition.Version,
                definition.IsPublish,
                nodeMap.GetValueOrDefault(definition.Id, [])))
            .ToList();

        return new FlowFormReferenceInfo(references, instanceCount);
    }

    public async Task<IReadOnlyDictionary<long, int>> CountReferencesAsync(IReadOnlyCollection<long> formIds,
        CancellationToken ct = default)
    {
        var result = formIds.Distinct().ToDictionary(id => id, _ => 0);
        if (result.Count == 0)
        {
            return result;
        }
        var paths = result.Keys.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .ToListAsync(ct);
        var nodeBindings = await fsql.Select<FlowNode>()
            .Where(a => a.FormCustom == WorkflowFormRules.FormCustomY
                        && paths.Contains(a.FormPath)
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);

        var byPath = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
        foreach (var definition in definitions.Where(definition =>
                     definition.FormCustom == WorkflowFormRules.FormCustomY
                     && definition.FormPath is not null
                     && paths.Contains(definition.FormPath)))
        {
            if (!byPath.TryGetValue(definition.FormPath!, out var ids))
            {
                byPath[definition.FormPath!] = ids = [];
            }
            ids.Add(definition.Id);
        }
        foreach (var binding in nodeBindings.Where(binding => binding.FormPath is not null))
        {
            if (!byPath.TryGetValue(binding.FormPath!, out var ids))
            {
                byPath[binding.FormPath!] = ids = [];
            }
            ids.Add(binding.DefinitionId);
        }
        foreach (var (id, value) in result.ToList())
        {
            var path = id.ToString(CultureInfo.InvariantCulture);
            if (byPath.TryGetValue(path, out var ids))
            {
                result[id] = ids.Count;
            }
        }
        return result;
    }
}
