using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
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
    : IQueryHandler<GetFlowFormFieldsQuery, IReadOnlyList<WorkflowFieldDescriptor>>
{
    public async ValueTask<IReadOnlyList<WorkflowFieldDescriptor>> Handle(GetFlowFormFieldsQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        var version = query.VersionId is { } versionId
            ? await forms.GetVersionAsync(versionId, cancellationToken)
            : await forms.GetWorkingVersionAsync(form.Id, cancellationToken);
        if (version is not null && version.FormId != form.Id)
        {
            throw new DomainException("表单版本不属于该表单");
        }
        return WorkflowFormFieldDescriptorBuilder.Build(version?.FormContent);
    }
}

/// <summary>按表头与版本主键读取设计内容，拒绝跨表单版本。</summary>
public sealed class GetFlowFormVersionDesignQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormVersionDesignQuery, WorkflowFormDesignVo>
{
    public async ValueTask<WorkflowFormDesignVo> Handle(GetFlowFormVersionDesignQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.FormId, cancellationToken) ?? throw new ServiceException("表单不存在");
        var version = await forms.GetVersionAsync(query.VersionId, cancellationToken)
                      ?? throw new ServiceException("表单版本不存在");
        if (version.FormId != form.Id)
        {
            throw new DomainException("表单版本不属于该表单");
        }
        return WorkflowFormDesignMapper.Map(form, version);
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
/// 可发起流程 Handler：已发布且激活、能解析出在线或业务表单绑定，并按当前用户发起范围过滤。
/// 解析顺序与发起一致：申请节点绑定为真源，业务表单不反查表单库元数据。
/// </summary>
public sealed class GetStartableFormDefinitionsQueryHandler(
    IFreeSql fsql,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
    : IQueryHandler<GetStartableFormDefinitionsQuery, IReadOnlyList<StartableDefinitionVo>>
{
    /// <summary>「常用流程」统计窗口（天）</summary>
    private const int UsageWindowDays = 90;

    public async ValueTask<IReadOnlyList<StartableDefinitionVo>> Handle(GetStartableFormDefinitionsQuery query,
        CancellationToken cancellationToken)
    {
        var authorized = await WorkflowStartableFormResolver.GetAuthorizedAsync(fsql, startAuthorizer,
            cancellationToken);
        if (authorized.Count == 0)
        {
            return [];
        }

        var formIds = authorized.Where(item => item.Binding.IsOnline)
            .Select(item => item.Binding.FormId!.Value).Distinct().ToArray();
        var versionIds = authorized.Where(item => item.Binding.IsOnline)
            .Select(item => item.Binding.FormVersionId!.Value).Distinct().ToArray();
        var forms = formIds.Length == 0
            ? []
            : await fsql.Select<FlowForm>()
                .Where(a => formIds.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(cancellationToken);
        var formMap = forms
            .Where(form => form.FormType == FlowForm.TypeInternal)
            .ToDictionary(form => form.Id);
        var versions = versionIds.Length == 0
            ? []
            : await fsql.Select<FlowFormVersionRecord>()
                .Where(version => versionIds.Contains(version.Id)
                                  && version.IsPublish != FlowFormVersionRecord.Draft)
                .ToListAsync(cancellationToken);
        var versionMap = versions.ToDictionary(version => version.Id);

        // 分类树顺序（四级排序）作为分组稳定次序；未分类/失效分类置底。
        var categoryOrder = (await FlowCategoryProjection.Build(fsql, null, null, null)
                .Where(a => a.DelFlag == null || a.DelFlag != "1")
                .ToListAsync(cancellationToken))
            .Select((category, index) => new { category.CategoryId, Index = index })
            .ToDictionary(item => item.CategoryId, item => item.Index);

        var usageMap = await LoadUsageAsync(fsql, currentUser.UserId,
            timeProvider.GetUtcNow().UtcDateTime.AddDays(-UsageWindowDays), cancellationToken);

        var list = authorized
            .Where(item => item.Binding.IsBusiness
                           || (formMap.ContainsKey(item.Binding.FormId!.Value)
                               && item.Binding.FormVersionId is { } versionId
                               && versionMap.TryGetValue(versionId, out var version)
                               && version.FormId == item.Binding.FormId))
            .Select(item =>
            {
                var form = item.Binding.IsOnline ? formMap[item.Binding.FormId!.Value] : null;
                var usage = usageMap.GetValueOrDefault(item.Definition.Id);
                return new StartableDefinitionVo
                {
                    DefinitionId = item.Definition.Id,
                    FlowCode = item.Definition.FlowCode,
                    FlowName = item.Definition.FlowName,
                    Category = item.Definition.Category,
                    Version = item.Definition.Version,
                    Icon = item.Definition.Icon,
                    Color = item.Definition.Color,
                    Description = item.Definition.Description,
                    FormId = item.Binding.IsOnline ? item.Binding.FormId : null,
                    FormVersionId = item.Binding.IsOnline ? item.Binding.FormVersionId!.Value : 0,
                    FormBinding = item.Binding.IsOnline ? WorkflowFormBindingMapper.ToDto(item.Binding) : null,
                    DesignRevision = item.Definition.DesignRevision.ToString(CultureInfo.InvariantCulture),
                    FormType = item.Binding.IsOnline ? FlowForm.TypeInternal : FlowForm.TypeBusiness,
                    FormPath = item.Binding.IsBusiness ? item.Binding.Route : null,
                    FormName = form?.FormName,
                    FieldPermissions = item.Permissions.Count > 0 ? item.Permissions : null,
                    UsageCount = usage.Count,
                    LastStartAt = usage.LastStartAt
                };
            })
            .ToList();

        return list
            .OrderBy(item => ResolveCategoryRank(item.Category, categoryOrder))
            .ThenBy(item => item.FlowName, StringComparer.Ordinal)
            .ThenBy(item => item.DefinitionId)
            .ToList();
    }

    private static int ResolveCategoryRank(string? category, IReadOnlyDictionary<long, int> order)
        => !string.IsNullOrWhiteSpace(category)
           && long.TryParse(category, NumberStyles.Integer, CultureInfo.InvariantCulture, out var categoryId)
           && order.TryGetValue(categoryId, out var rank)
            ? rank
            : int.MaxValue;

    /// <summary>当前用户在统计窗口内的发起次数与最近发起时间（一次 GROUP BY，不在内存展开明细）</summary>
    private static async Task<IReadOnlyDictionary<long, (int Count, DateTime? LastStartAt)>> LoadUsageAsync(
        IFreeSql fsql, long? userId, DateTime sinceUtc, CancellationToken ct)
    {
        if (userId is not { } id)
        {
            return new Dictionary<long, (int Count, DateTime? LastStartAt)>();
        }

        var rows = await fsql.Select<FlowInstance>()
            .Where(item => item.CreateBy == id && item.CreateTime != null && item.CreateTime >= sinceUtc)
            .GroupBy(item => item.DefinitionId)
            .ToListAsync(g => new
            {
                DefinitionId = g.Key,
                Count = g.Count(),
                LastStartAt = g.Max(g.Value.CreateTime)
            }, ct);
        return rows.ToDictionary(row => row.DefinitionId, row => (row.Count, row.LastStartAt));
    }
}

/// <summary>按指定已发布定义读取发起表单，内容取流程绑定的精确表单版本，并返回同源发起上下文。</summary>
public sealed class GetStartableDefinitionFormQueryHandler(
    IFreeSql fsql,
    IFlowFormRepository forms,
    IWorkflowStartAuthorizer startAuthorizer)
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
            ?? throw new DomainException("流程不存在或当前不可发起");
        await startAuthorizer.EnsureCanStartAsync(definition.Id, cancellationToken);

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
            throw new DomainException("该流程绑定业务表单");
        }

        var form = await forms.GetAsync(binding.FormId!.Value, cancellationToken)
                   ?? throw new DomainException("流程绑定的表单不存在");
        if (form.FormType != FlowForm.TypeInternal)
        {
            throw new DomainException("流程绑定的是业务表单");
        }

        var version = await forms.GetVersionAsync(binding.FormVersionId!.Value, cancellationToken)
                      ?? throw new DomainException("流程绑定的精确表单版本不存在");
        if (version.FormId != form.Id || version.IsPublish == FlowFormVersionRecord.Draft)
        {
            throw new DomainException("流程绑定的精确表单版本尚未发布");
        }

        var permissions = new Dictionary<string, string>(
            WorkflowFormFieldPermissionConfig.Parse(applyNode), StringComparer.OrdinalIgnoreCase);
        var vo = DesignerDefaults.MapForm(form, version);
        vo.StartContext = new StartableFormContextVo
        {
            DesignRevision = definition.DesignRevision.ToString(CultureInfo.InvariantCulture),
            FormVersionId = binding.FormVersionId!.Value,
            FieldPermissions = permissions.Count > 0 ? permissions : null
        };
        return vo;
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
public sealed class GetRemoteFormOptionSourcesQueryHandler(
    IEnumerable<IRemoteOptionSource> sources,
    IFreeSql fsql,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser)
    : IQueryHandler<GetRemoteFormOptionSourcesQuery, IReadOnlyList<RemoteOptionSourceInfo>>
{
    public async ValueTask<IReadOnlyList<RemoteOptionSourceInfo>> Handle(GetRemoteFormOptionSourcesQuery query,
        CancellationToken cancellationToken)
    {
        var allowed = await WorkflowRemoteOptionScope.GetAllowedSourceKeysAsync(fsql, startAuthorizer,
            currentUser, cancellationToken);
        var infos = sources.SelectMany(source => source.Sources)
            .GroupBy(info => info.SourceKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(info => info.SourceKey, StringComparer.OrdinalIgnoreCase)
            .AsEnumerable();
        if (allowed is not null)
        {
            infos = infos.Where(info => allowed.Contains(info.SourceKey));
        }
        return infos.ToList();
    }
}

/// <summary>远程数据源选项 Handler：只转发 sourceKey 与查询参数，地址与凭据留在服务端配置</summary>
public sealed class GetRemoteFormOptionsQueryHandler(
    IEnumerable<IRemoteOptionSource> sources,
    IFreeSql fsql,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser)
    : IQueryHandler<GetRemoteFormOptionsQuery, IReadOnlyList<RemoteOptionItem>>
{
    public async ValueTask<IReadOnlyList<RemoteOptionItem>> Handle(GetRemoteFormOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var allowed = await WorkflowRemoteOptionScope.GetAllowedSourceKeysAsync(fsql, startAuthorizer,
            currentUser, cancellationToken);
        if (allowed is not null && !allowed.Contains(query.SourceKey))
        {
            throw new DomainException("无权读取该表单数据源");
        }
        var source = sources.FirstOrDefault(item => item.IsRegistered(query.SourceKey))
                     ?? throw new DomainException($"表单数据源[{query.SourceKey}]未登记");
        return await source.FetchAsync(query.SourceKey, query.Parameters, cancellationToken);
    }
}
