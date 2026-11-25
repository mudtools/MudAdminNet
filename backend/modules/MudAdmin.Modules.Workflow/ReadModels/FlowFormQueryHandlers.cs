using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>表单库分页 Handler：排序白名单由仓储层经 OrderByMapper 收敛，并批量回填工作版本与引用数</summary>
public sealed class GetFlowFormPageQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormPageQuery, PageResult<FlowFormVo>>
{
    public async ValueTask<PageResult<FlowFormVo>> Handle(GetFlowFormPageQuery query,
        CancellationToken cancellationToken)
    {
        var (total, rows) = await forms.GetPageAsync(query.Query, query.Page, cancellationToken);
        var ids = rows.Select(row => row.Id).ToList();
        var versionMap = await forms.GetWorkingVersionMapAsync(ids, cancellationToken);
        var counts = await forms.CountReferencesAsync(ids, cancellationToken);
        var list = rows.Select(row =>
        {
            var vo = DesignerDefaults.MapForm(row, versionMap.GetValueOrDefault(row.Id));
            vo.ReferenceCount = counts.GetValueOrDefault(row.Id);
            return vo;
        }).ToList();
        return PageResult.Build(list, total);
    }
}

/// <summary>表单详情 Handler（返回表头 + 工作版本：草稿优先，其次当前发布版本）</summary>
public sealed class GetFlowFormQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormQuery, FlowFormVo?>
{
    public async ValueTask<FlowFormVo?> Handle(GetFlowFormQuery query, CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken);
        if (form is null)
        {
            return null;
        }
        var version = await forms.GetWorkingVersionAsync(form.Id, cancellationToken);
        return DesignerDefaults.MapForm(form, version);
    }
}

/// <summary>表单引用清单 Handler（与删除/失效的 Has* 同口径）</summary>
public sealed class GetFlowFormReferencesQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormReferencesQuery, FlowFormReferencesVo>
{
    public async ValueTask<FlowFormReferencesVo> Handle(GetFlowFormReferencesQuery query,
        CancellationToken cancellationToken)
    {
        var info = await forms.GetReferencesAsync(query.Id, cancellationToken);
        return new FlowFormReferencesVo
        {
            HasPublishedReference = info.HasPublishedReference,
            HasInstanceReference = info.HasInstanceReference,
            InstanceCount = info.InstanceCount,
            Definitions = info.Definitions.Select(definition => new FlowFormReferenceDefinitionVo
            {
                DefinitionId = definition.DefinitionId,
                FlowCode = definition.FlowCode,
                FlowName = definition.FlowName,
                Version = definition.Version,
                IsPublish = definition.IsPublish,
                NodeCodes = definition.NodeCodes.ToList()
            }).ToList()
        };
    }
}

/// <summary>表单版本历史 Handler：表头全部版本按更新时间倒序；引用数为表头口径（绑定点指向表头）</summary>
public sealed class GetFlowFormVersionHistoryQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormVersionHistoryQuery, IReadOnlyList<FlowFormVersionVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormVersionVo>> Handle(GetFlowFormVersionHistoryQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        var versions = await forms.GetVersionsAsync(form.Id, cancellationToken);
        var referenceCount = (await forms.CountReferencesAsync([form.Id], cancellationToken))
            .GetValueOrDefault(form.Id);
        return versions
            .OrderByDescending(item => item.UpdateTime ?? item.CreateTime)
            .ThenByDescending(item => item.Id)
            .Select(item => new FlowFormVersionVo
            {
                Id = item.Id,
                Version = FlowFormVersion.Format(item.Version),
                FormName = form.FormName,
                IsPublish = item.IsPublish,
                ReferenceCount = referenceCount,
                PublishedAt = item.PublishedAt,
                UpdateTime = item.UpdateTime ?? item.CreateTime
            })
            .ToList();
    }
}

/// <summary>表单字段元数据 Handler（解析工作版本 rule，供字段权限下拉）</summary>
public sealed class GetFlowFormFieldsQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormFieldsQuery, IReadOnlyList<FlowFormFieldVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormFieldVo>> Handle(GetFlowFormFieldsQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        var version = await forms.GetWorkingVersionAsync(form.Id, cancellationToken);
        return WorkflowFormRuleValidator.ExtractFields(version?.FormContent);
    }
}

/// <summary>已发布表单 Handler（设计器/选择场景；内容取当前发布版本，不受草稿影响）</summary>
public sealed class GetPublishedFlowFormQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetPublishedFlowFormQuery, IReadOnlyList<FlowFormVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormVo>> Handle(GetPublishedFlowFormQuery query,
        CancellationToken cancellationToken)
    {
        var published = await forms.GetPublishedAsync(cancellationToken);
        var list = new List<FlowFormVo>(published.Count);
        foreach (var form in published)
        {
            var version = await forms.GetCurrentVersionAsync(form, cancellationToken);
            list.Add(DesignerDefaults.MapForm(form, version));
        }
        return list;
    }
}

/// <summary>
/// 可发起流程 Handler：已发布且激活、能解析出已发布内置表单的定义。
/// 解析顺序与发起一致：定义级绑定优先，申请节点显式绑定次之。
/// </summary>
public sealed class GetStartableFormDefinitionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetStartableFormDefinitionsQuery, IReadOnlyList<StartableDefinitionVo>>
{
    public async ValueTask<IReadOnlyList<StartableDefinitionVo>> Handle(GetStartableFormDefinitionsQuery query,
        CancellationToken cancellationToken)
    {
        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => a.IsPublish == WorkflowPublishStatus.Published
                        && a.ActivityStatus == WorkflowActivityStatus.Active
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.UpdateTime)
            .ToListAsync(cancellationToken);
        if (definitions.Count == 0)
        {
            return [];
        }

        var definitionIds = definitions.Select(item => item.Id).ToArray();
        var nodes = await fsql.Select<FlowNode>()
            .Where(a => definitionIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => definitionIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(cancellationToken);

        var candidates = new List<(FlowDefinition Definition, long FormId, Dictionary<string, string> Permissions)>();
        foreach (var definition in definitions)
        {
            var (formId, permissions) = ResolveStartForm(
                nodes.Where(node => node.DefinitionId == definition.Id).ToList(),
                skips.Where(skip => skip.DefinitionId == definition.Id).ToList());
            if (formId is not null)
            {
                candidates.Add((definition, formId.Value, permissions));
            }
        }
        if (candidates.Count == 0)
        {
            return [];
        }

        var formIds = candidates.Select(item => item.FormId).Distinct().ToArray();
        var forms = await fsql.Select<FlowForm>()
            .Where(a => formIds.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(cancellationToken);
        var formMap = forms
            .Where(form => form.IsPublish == FlowForm.Published && form.FormType == FlowForm.TypeInternal)
            .ToDictionary(form => form.Id);
        var categoryMap = await fsql.Select<FlowFormCategory>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .ToListAsync(a => new { a.CategoryId, a.CategoryName }, cancellationToken);
        var categoryNames = categoryMap.ToDictionary(item => item.CategoryId, item => item.CategoryName);

        return candidates
            .Where(item => formMap.ContainsKey(item.FormId))
            .Select(item => new StartableDefinitionVo
            {
                DefinitionId = item.Definition.Id,
                FlowCode = item.Definition.FlowCode,
                FlowName = item.Definition.FlowName,
                Category = item.Definition.Category,
                Version = item.Definition.Version,
                FormId = item.FormId,
                FormName = formMap[item.FormId].FormName,
                FormCategoryId = formMap[item.FormId].CategoryId,
                FormCategoryName = formMap[item.FormId].CategoryId is { } categoryId
                    ? categoryNames.GetValueOrDefault(categoryId)
                    : null,
                FieldPermissions = item.Permissions.Count > 0 ? item.Permissions : null
            })
            .ToList();
    }

    /// <summary>
    /// 与发起同一解析入口（节点 → 定义级），保证列表展示的表单就是发起时校验的表单；
    /// 同时返回申请节点字段权限，供发起页按同一契约渲染。
    /// </summary>
    private static (long? FormId, Dictionary<string, string> Permissions) ResolveStartForm(
        IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var permissions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (nodes.Count == 0)
        {
            return (null, permissions);
        }
        FlowNode applyNode;
        try
        {
            applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        }
        catch (DomainException)
        {
            return (null, permissions);
        }
        foreach (var (field, mode) in WorkflowFormFieldPermissionConfig.Parse(applyNode))
        {
            permissions[field] = mode;
        }
        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        return (binding.IsOnline ? binding.FormId : null, permissions);
    }
}

/// <summary>按指定已发布定义读取发起表单，内容始终取表单当前发布版本。</summary>
public sealed class GetStartableDefinitionFormQueryHandler(
    IFreeSql fsql,
    IFlowFormRepository forms)
    : IQueryHandler<GetStartableDefinitionFormQuery, FlowFormVo>
{
    public async ValueTask<FlowFormVo> Handle(GetStartableDefinitionFormQuery query,
        CancellationToken cancellationToken)
    {
        var definition = await fsql.Select<FlowDefinition>()
            .Where(item => item.Id == query.DefinitionId
                           && item.IsPublish == WorkflowPublishStatus.Published
                           && item.ActivityStatus == WorkflowActivityStatus.Active
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .FirstAsync(cancellationToken)
            ?? throw new ServiceException("流程不存在或当前不可发起");
        var nodes = await fsql.Select<FlowNode>()
            .Where(item => item.DefinitionId == definition.Id
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(item => item.DefinitionId == definition.Id
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(cancellationToken);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (!binding.IsOnline)
        {
            throw new ServiceException("该流程未绑定在线表单");
        }

        var form = await forms.GetAsync(binding.FormId!.Value, cancellationToken)
                   ?? throw new ServiceException("流程绑定的表单不存在");
        if (form.IsPublish != FlowForm.Published || form.FormType != FlowForm.TypeInternal)
        {
            throw new ServiceException("流程绑定的表单未发布");
        }

        var version = await forms.GetCurrentVersionAsync(form, cancellationToken)
                      ?? throw new ServiceException("流程绑定的表单没有发布版本");
        return DesignerDefaults.MapForm(form, version);
    }
}

/// <summary>
/// 实例只读表单 Handler（"我发起的"/实例详情）：仅发起人、历史办理人、抄送人可查看；
/// 字段权限取当前待办节点，已结束实例不限制字段；表单结构按实例固化版本渲染。
/// </summary>
public sealed class GetInstanceFormQueryHandler(
    IFreeSql fsql,
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetInstanceFormQuery, FlowExecuteVo>
{
    public async ValueTask<FlowExecuteVo> Handle(GetInstanceFormQuery query, CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", "无权查看该流程表单", cancellationToken);

        var definition = await definitions.GetAsync(instance.DefinitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, cancellationToken);
        var skips = await definitions.GetSkipsAsync(definition.Id, cancellationToken);
        var applyNode = nodes.Count == 0 ? null : WorkflowPath.ResolveApplyNode(nodes, skips);
        var node = applyNode;

        if (instance.NodeCode is { Length: > 0 } currentNodeCode)
        {
            node = nodes.FirstOrDefault(item => item.NodeCode == currentNodeCode) ?? node;
        }

        // 实例表单以发起快照和单据投影为准；快照缺失时只使用已固化的投影绑定，
        // 不回退到定义当前节点，避免历史实例被套用后来调整的表单。
        var binding = WorkflowFormBinding.FromStorage(instance.FormBinding);
        var projection = await formDataRepository.GetByInstanceAsync(instance.Id, cancellationToken);
        var frozenFormId = binding.IsOnline ? binding.FormId : projection?.FormId;
        FlowForm? form = frozenFormId is { } formId
            ? await forms.GetAsync(formId, cancellationToken)
            : null;
        var version = form is null
            ? null
            : await ExecuteFlowFormCommandHandler.ResolveInstanceVersionAsync(forms, formDataRepository, form, instance.Id,
                cancellationToken)
              ?? throw new ServiceException("表单版本不存在");

        var permissions = WorkflowStatus.Finished.Contains(instance.FlowStatus)
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(WorkflowFormFieldPermissionConfig.Parse(node),
                StringComparer.OrdinalIgnoreCase);

        return new FlowExecuteVo
        {
            Form = form is null ? null : DesignerDefaults.MapForm(form, version),
            Data = WorkflowVariables.ReadFormData(instance.Variable),
            NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind,
            FieldPermissions = permissions
        };
    }
}

/// <summary>已登记远程数据源 Handler：合并所有适配器的清单并按 sourceKey 去重</summary>
public sealed class GetRemoteFormOptionSourcesQueryHandler(IEnumerable<IRemoteOptionSource> sources)
    : IQueryHandler<GetRemoteFormOptionSourcesQuery, IReadOnlyList<RemoteOptionSourceInfo>>
{
    public ValueTask<IReadOnlyList<RemoteOptionSourceInfo>> Handle(GetRemoteFormOptionSourcesQuery query,
        CancellationToken cancellationToken)
        => ValueTask.FromResult<IReadOnlyList<RemoteOptionSourceInfo>>(
            sources.SelectMany(source => source.Sources)
                .GroupBy(info => info.SourceKey, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(info => info.SourceKey, StringComparer.OrdinalIgnoreCase)
                .ToList());
}

/// <summary>远程数据源选项 Handler：只转发 sourceKey 与查询参数，地址与凭据留在服务端配置</summary>
public sealed class GetRemoteFormOptionsQueryHandler(IEnumerable<IRemoteOptionSource> sources)
    : IQueryHandler<GetRemoteFormOptionsQuery, IReadOnlyList<RemoteOptionItem>>
{
    public async ValueTask<IReadOnlyList<RemoteOptionItem>> Handle(GetRemoteFormOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var source = sources.FirstOrDefault(item => item.IsRegistered(query.SourceKey))
                     ?? throw new DomainException($"表单数据源[{query.SourceKey}]未登记");
        return await source.FetchAsync(query.SourceKey, query.Parameters, cancellationToken);
    }
}
