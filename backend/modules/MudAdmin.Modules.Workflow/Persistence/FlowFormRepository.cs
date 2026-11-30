using System.Globalization;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 流程表单仓储实现（对应源 FlowFormDao / FormServiceImpl）：
/// 表头（flow_form）与版本（flow_form_version）分表读写，工作版本 = 最新草稿 → 当前发布版本；
/// 事务随工作单元传递；查询由 del_flag 显式排除已删行。
/// 分页排序必须经 <see cref="OrderByMapper"/> 白名单，禁止前端字符串直接作为列名。
/// </summary>
public sealed class FlowFormRepository(IFreeSql fsql, TimeProvider timeProvider,
    ITransactionState transactionState) : IFlowFormRepository
{
    public async Task<FlowForm?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);

    public async Task<FlowForm?> GetForUpdateAsync(long id, CancellationToken ct = default)
    {
        if (!transactionState.IsActive)
        {
            throw new InvalidOperationException("锁定表单必须在事务内执行");
        }
        if (fsql.Ado.DataType == DataType.Sqlite)
        {
            await fsql.Update<FlowForm>().Where(a => a.Id == id)
                .SetRaw("update_time = update_time").ExecuteAffrowsAsync(ct);
        }
        return await fsql.Select<FlowForm>()
            .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
            .ForUpdate()
            .FirstAsync(ct);
    }

    public async Task<FlowFormVersionRecord?> GetVersionAsync(long versionId, CancellationToken ct = default)
        => await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.Id == versionId)
            .FirstAsync(ct);

    public async Task<IReadOnlyList<FlowFormVersionRecord>> GetVersionsAsync(long formId,
        CancellationToken ct = default)
        => await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.FormId == formId)
            .OrderBy(a => a.Version)
            .ToListAsync(ct);

    public async Task<FlowFormVersionRecord?> GetCurrentVersionAsync(FlowForm form, CancellationToken ct = default)
        => form.CurrentVersionId is { } versionId ? await GetVersionAsync(versionId, ct) : null;

    public async Task<FlowFormVersionRecord?> GetWorkingVersionAsync(long formId, CancellationToken ct = default)
    {
        var draft = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.FormId == formId && a.IsPublish == FlowFormVersionRecord.Draft)
            .OrderByDescending(a => a.Version)
            .FirstAsync(ct);
        if (draft is not null)
        {
            return draft;
        }
        var form = await GetAsync(formId, ct);
        return form is null ? null : await GetCurrentVersionAsync(form, ct);
    }

    public async Task<IReadOnlyDictionary<long, FlowFormVersionRecord>> GetWorkingVersionMapAsync(
        IReadOnlyCollection<long> formIds, CancellationToken ct = default)
    {
        if (formIds.Count == 0)
        {
            return new Dictionary<long, FlowFormVersionRecord>();
        }
        var ids = formIds.Distinct().ToArray();
        var versions = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => ids.Contains(a.FormId))
            .OrderBy(a => a.Version)
            .ToListAsync(ct);
        var forms = await fsql.Select<FlowForm>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(ct);
        var result = new Dictionary<long, FlowFormVersionRecord>();
        foreach (var group in versions.GroupBy(version => version.FormId))
        {
            var draft = group.Where(version => version.IsPublish == FlowFormVersionRecord.Draft)
                .MaxBy(version => version.Version);
            if (draft is not null)
            {
                result[group.Key] = draft;
                continue;
            }
            var currentId = forms.FirstOrDefault(form => form.Id == group.Key)?.CurrentVersionId;
            var current = group.FirstOrDefault(version => version.Id == currentId)
                          ?? group.MaxBy(version => version.Version);
            if (current is not null)
            {
                result[group.Key] = current;
            }
        }
        return result;
    }

    public async Task<IReadOnlyDictionary<long, FlowFormVersionRecord>> GetVersionMapAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default)
    {
        if (versionIds.Count == 0)
        {
            return new Dictionary<long, FlowFormVersionRecord>();
        }
        var ids = versionIds.Distinct().ToArray();
        var versions = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(ct);
        return versions.ToDictionary(version => version.Id);
    }

    /// <summary>已发布在线表单（is_publish=1 且 form_type=0，按主键升序；业务表单只做登记，不进在线表单链路）</summary>
    public async Task<IReadOnlyList<FlowForm>> GetPublishedAsync(CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.IsPublish == FlowForm.Published
                        && a.FormType == FlowForm.TypeInternal
                        && (a.DelFlag == null || a.DelFlag != "1"))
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

    public async Task<bool> FormCodeExistsAsync(string formCode, long? excludeId, CancellationToken ct = default)
        => await fsql.Select<FlowForm>()
            .Where(a => a.FormCode == formCode && (a.DelFlag == null || a.DelFlag != "1"))
            .WhereIf(excludeId.HasValue, a => a.Id != excludeId!.Value)
            .AnyAsync(ct);

    public async Task AddAsync(FlowForm form, FlowFormVersionRecord version, CancellationToken ct = default)
    {
        await fsql.Insert(form).ExecuteAffrowsAsync(ct);
        version.FormId = form.Id;
        await fsql.Insert(version).ExecuteAffrowsAsync(ct);
    }

    public async Task AddVersionAsync(FlowFormVersionRecord version, CancellationToken ct = default)
        => await fsql.Insert(version).ExecuteAffrowsAsync(ct);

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

    public async Task<bool> SaveVersionContentAsync(FlowFormVersionRecord version, string? formContent,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowFormVersionRecord>()
            .Set(a => a.FormContent, formContent)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == version.Id
                        && a.FormId == version.FormId
                        && a.IsPublish == FlowFormVersionRecord.Draft
                        && a.UpdateTime == version.UpdateTime)
            .ExecuteAffrowsAsync(ct);
        return affected > 0;
    }

    /// <summary>
    /// 发布版本：先对目标草稿和表头快照做 CAS，再使旧发布版本失效。
    /// 任一 CAS 失败都抛冲突异常，由命令事务回滚，避免返回 false 却已写入部分数据。
    /// </summary>
    public async Task<bool> PublishAsync(FlowForm form, FlowFormVersionRecord version,
        FlowFormPublishExpected expected, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var published = await fsql.Update<FlowFormVersionRecord>()
            .Set(a => a.IsPublish, FlowFormVersionRecord.Published)
            .Set(a => a.PublishedAt, version.PublishedAt)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == version.Id
                        && a.FormId == form.Id
                        && a.IsPublish == FlowFormVersionRecord.Draft
                        && a.UpdateTime == version.UpdateTime)
            .ExecuteAffrowsAsync(ct);
        if (published == 0)
        {
            throw new ConcurrencyConflictException("表单草稿已被其他操作修改，请刷新后重试");
        }

        var updated = await fsql.Update<FlowForm>()
            .Set(a => a.IsPublish, form.IsPublish)
            .Set(a => a.CurrentVersionId, form.CurrentVersionId)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == form.Id
                        && (a.DelFlag == null || a.DelFlag != "1")
                        && a.IsPublish == expected.IsPublish
                        && a.CurrentVersionId == expected.CurrentVersionId
                        && a.UpdateTime == expected.UpdateTime)
            .ExecuteAffrowsAsync(ct);
        if (updated == 0)
        {
            throw new ConcurrencyConflictException("表单已被其他操作修改，请刷新后重试");
        }

        await fsql.Update<FlowFormVersionRecord>()
            .Set(a => a.IsPublish, FlowFormVersionRecord.Invalid)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.FormId == form.Id
                        && a.IsPublish == FlowFormVersionRecord.Published
                        && a.Id != version.Id)
            .ExecuteAffrowsAsync(ct);
        return true;
    }

    public async Task<bool> InvalidateAsync(FlowForm form, FlowFormVersionRecord? currentVersion,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (currentVersion is null)
        {
            throw new ConcurrencyConflictException("表单当前版本不存在，请刷新后重试");
        }

        // 表头先按发布态、当前版本与更新时间做 CAS；任一步失败均抛冲突并由命令事务回滚。
        var affected = await fsql.Update<FlowForm>()
            .Set(a => a.IsPublish, form.IsPublish)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == form.Id
                        && (a.DelFlag == null || a.DelFlag != "1")
                        && a.IsPublish == FlowForm.Published
                        && a.CurrentVersionId == form.CurrentVersionId
                        && a.UpdateTime == form.UpdateTime)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("表单已被其他操作修改，请刷新后重试");
        }

        var invalidated = await fsql.Update<FlowFormVersionRecord>()
            .Set(a => a.IsPublish, FlowFormVersionRecord.Invalid)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == currentVersion.Id
                        && a.FormId == form.Id
                        && a.IsPublish == FlowFormVersionRecord.Published
                        && a.UpdateTime == currentVersion.UpdateTime)
            .ExecuteAffrowsAsync(ct);
        if (invalidated == 0)
        {
            throw new ConcurrencyConflictException("表单版本已被其他操作修改，请刷新后重试");
        }
        return true;
    }

    /// <summary>删除草稿表单：物理删除版本行与表头（释放 form_code 唯一键以便重建）</summary>
    public async Task<int> DeleteDraftsAsync(long[] ids, CancellationToken ct = default)
    {
        var targets = await fsql.Select<FlowForm>()
            .Where(a => ids.Contains(a.Id) && a.IsPublish == FlowForm.Draft)
            .ToListAsync(ct);
        if (targets.Count == 0)
        {
            return 0;
        }
        var targetIds = targets.Select(form => form.Id).ToArray();
        await fsql.Delete<FlowFormVersionRecord>()
            .Where(a => targetIds.Contains(a.FormId))
            .ExecuteAffrowsAsync(ct);
        return await fsql.Delete<FlowForm>()
            .Where(a => targetIds.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<int> DeleteDraftVersionsAsync(long formId, CancellationToken ct = default)
        => await fsql.Delete<FlowFormVersionRecord>()
            .Where(a => a.FormId == formId && a.IsPublish == FlowFormVersionRecord.Draft)
            .ExecuteAffrowsAsync(ct);

    public async Task<bool> HasPublishedReferenceAsync(long formId, CancellationToken ct = default)
        => (await GetReferencesAsync(formId, ct)).HasPublishedReference;

    public async Task<bool> HasInstanceReferenceAsync(long formId, CancellationToken ct = default)
        => (await GetReferencesAsync(formId, ct)).HasInstanceReference;

    /// <summary>
    /// 引用口径（删除/失效检查与引用清单共用）：定义任一节点的 form_binding 指向该在线表单；
    /// 定义级默认绑定即开始节点绑定，因此只看节点即可覆盖；实例数按被引用定义统计。
    /// </summary>
    public async Task<FlowFormReferenceInfo> GetReferencesAsync(long formId, CancellationToken ct = default)
    {
        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .ToListAsync(ct);
        var nodeBindings = (await fsql.Select<FlowNode>()
                .Where(a => a.DelFlag == null || a.DelFlag != "1")
                .ToListAsync(ct))
            .Where(node => BindsOnlineForm(node.FormBinding, formId))
            .ToList();

        var referencedIds = nodeBindings.Select(binding => binding.DefinitionId).Distinct().ToList();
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
        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .ToListAsync(ct);
        var byForm = new Dictionary<long, HashSet<long>>();
        foreach (var node in nodes)
        {
            var binding = WorkflowFormBinding.FromStorage(node.FormBinding);
            if (!binding.IsOnline || binding.FormId is not { } formId || !result.ContainsKey(formId))
            {
                continue;
            }
            if (!byForm.TryGetValue(formId, out var ids))
            {
                byForm[formId] = ids = [];
            }
            ids.Add(node.DefinitionId);
        }
        foreach (var (id, ids) in byForm)
        {
            result[id] = ids.Count;
        }
        return result;
    }

    private static bool BindsOnlineForm(string? formBinding, long formId)
    {
        var binding = WorkflowFormBinding.FromStorage(formBinding);
        return binding.IsOnline && binding.FormId == formId;
    }
}
