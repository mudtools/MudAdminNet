using System.Globalization;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.ReadModels;

/// <summary>表单库分页 Handler：排序白名单由仓储层经 OrderByMapper 收敛，并批量回填引用数</summary>
public sealed class GetFlowFormPageQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormPageQuery, PageResult<FlowFormVo>>
{
    public async ValueTask<PageResult<FlowFormVo>> Handle(GetFlowFormPageQuery query,
        CancellationToken cancellationToken)
    {
        var (total, rows) = await forms.GetPageAsync(query.Query, query.Page, cancellationToken);
        var counts = await forms.CountReferencesAsync(rows.Select(row => row.Id).ToList(), cancellationToken);
        var list = rows.Select(row =>
        {
            var vo = DesignerDefaults.MapForm(row);
            vo.ReferenceCount = counts.GetValueOrDefault(row.Id);
            return vo;
        }).ToList();
        return PageResult.Build(list, total);
    }
}

/// <summary>表单详情 Handler</summary>
public sealed class GetFlowFormQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormQuery, FlowFormVo?>
{
    public async ValueTask<FlowFormVo?> Handle(GetFlowFormQuery query, CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken);
        return form is null ? null : DesignerDefaults.MapForm(form);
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

/// <summary>表单版本历史 Handler：同编码全部版本按更新时间倒序，并回填各版本引用数</summary>
public sealed class GetFlowFormVersionHistoryQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormVersionHistoryQuery, IReadOnlyList<FlowFormVersionVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormVersionVo>> Handle(GetFlowFormVersionHistoryQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        if (string.IsNullOrWhiteSpace(form.FormCode))
        {
            return [];
        }
        var versions = await forms.GetVersionsAsync(form.FormCode, cancellationToken);
        var counts = await forms.CountReferencesAsync(versions.Select(item => item.Id).ToList(), cancellationToken);
        return versions
            .OrderByDescending(item => item.UpdateTime ?? item.CreateTime)
            .ThenByDescending(item => item.Id)
            .Select(item => new FlowFormVersionVo
            {
                Id = item.Id,
                Version = item.Version,
                FormName = item.FormName,
                IsPublish = item.IsPublish,
                ReferenceCount = counts.GetValueOrDefault(item.Id),
                UpdateTime = item.UpdateTime ?? item.CreateTime
            })
            .ToList();
    }
}

/// <summary>表单字段元数据 Handler（解析 rule，供字段权限下拉）</summary>
public sealed class GetFlowFormFieldsQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormFieldsQuery, IReadOnlyList<FlowFormFieldVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormFieldVo>> Handle(GetFlowFormFieldsQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        return WorkflowFormRuleValidator.ExtractFields(form.FormContent);
    }
}

/// <summary>已发布表单 Handler（设计器/选择场景）</summary>
public sealed class GetPublishedFlowFormQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetPublishedFlowFormQuery, IReadOnlyList<FlowFormVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormVo>> Handle(GetPublishedFlowFormQuery query,
        CancellationToken cancellationToken)
        => (await forms.GetPublishedAsync(cancellationToken)).Select(DesignerDefaults.MapForm).ToList();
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
                skips.Where(skip => skip.DefinitionId == definition.Id).ToList(),
                definition);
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
        IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips, FlowDefinition definition)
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
        var binding = WorkflowFormBinding.ResolveForStart(applyNode, definition);
        return (binding.IsOnline ? binding.FormId : null, permissions);
    }
}

/// <summary>
/// 版本升级预览 Handler：列出引用当前表单的定义与实例数，并给出同编码已发布的目标版本；
/// 有实例的定义标记为 copy（复制新版本改绑），无实例的 inplace（原地改绑）。
/// </summary>
public sealed class GetFlowFormUpgradePreviewQueryHandler(
    IFlowFormRepository forms,
    IFlowDefinitionRepository definitions)
    : IQueryHandler<GetFlowFormUpgradePreviewQuery, FlowFormUpgradePreviewVo>
{
    public async ValueTask<FlowFormUpgradePreviewVo> Handle(GetFlowFormUpgradePreviewQuery query,
        CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        if (form.FormType != FlowForm.TypeInternal)
        {
            throw new ServiceException("外挂表单不支持版本升级");
        }
        if (string.IsNullOrWhiteSpace(form.FormCode))
        {
            throw new ServiceException("表单编码为空，无法升级");
        }

        var versions = await forms.GetVersionsAsync(form.FormCode, cancellationToken);
        var targets = versions
            .Where(item => item.Id != form.Id
                           && item.FormType == FlowForm.TypeInternal
                           && item.IsPublish == FlowForm.Published)
            .OrderByDescending(item => item.UpdateTime ?? item.CreateTime)
            .ThenByDescending(item => item.Id)
            .Select(item => new FlowFormUpgradeTargetVo
            {
                Id = item.Id,
                Version = item.Version,
                FormName = item.FormName,
                UpdateTime = item.UpdateTime ?? item.CreateTime
            })
            .ToList();

        var references = await forms.GetReferencesAsync(form.Id, cancellationToken);
        var counts = await definitions.CountInstancesAsync(
            references.Definitions.Select(item => item.DefinitionId).ToList(), cancellationToken);

        return new FlowFormUpgradePreviewVo
        {
            FormId = form.Id,
            FormCode = form.FormCode,
            FormName = form.FormName,
            Version = form.Version,
            IsPublish = form.IsPublish,
            Targets = targets,
            Definitions = references.Definitions.Select(item =>
            {
                var instanceCount = counts.GetValueOrDefault(item.DefinitionId);
                return new FlowFormUpgradeDefinitionVo
                {
                    DefinitionId = item.DefinitionId,
                    FlowCode = item.FlowCode,
                    FlowName = item.FlowName,
                    Version = item.Version,
                    IsPublish = item.IsPublish,
                    InstanceCount = instanceCount,
                    NodeCodes = item.NodeCodes.ToList(),
                    Strategy = instanceCount > 0 ? FlowFormUpgradeStrategies.Copy : FlowFormUpgradeStrategies.InPlace
                };
            }).ToList()
        };
    }
}

/// <summary>
/// 实例只读表单 Handler（"我发起的"/实例详情）：仅发起人、历史办理人、抄送人可查看；
/// 字段权限取当前待办节点，已结束实例不限制字段。
/// </summary>
public sealed class GetInstanceFormQueryHandler(
    IFreeSql fsql,
    IFlowDefinitionRepository definitions,
    ICurrentUser currentUser)
    : IQueryHandler<GetInstanceFormQuery, FlowExecuteVo>
{
    public async ValueTask<FlowExecuteVo> Handle(GetInstanceFormQuery query, CancellationToken cancellationToken)
    {
        var instance = await fsql.Select<FlowInstance>()
                           .Where(a => a.Id == query.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
                           .FirstAsync(cancellationToken)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        await EnsureParticipantAsync(instance, cancellationToken);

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

        var binding = WorkflowFormBinding.ResolveForStart(applyNode, definition);
        if (!binding.IsOnline && node is not null && !ReferenceEquals(node, applyNode))
        {
            binding = WorkflowFormBinding.ResolveForStart(node, definition);
        }
        FlowForm? form = null;
        if (binding.IsOnline && binding.FormId is { } formId)
        {
            form = await fsql.Select<FlowForm>()
                .Where(a => a.Id == formId && (a.DelFlag == null || a.DelFlag != "1"))
                .FirstAsync(cancellationToken);
        }

        var permissions = WorkflowStatus.Finished.Contains(instance.FlowStatus)
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(WorkflowFormFieldPermissionConfig.Parse(node),
                StringComparer.OrdinalIgnoreCase);

        return new FlowExecuteVo
        {
            Form = form is null ? null : DesignerDefaults.MapForm(form),
            Data = WorkflowVariables.ReadFormData(instance.Variable),
            NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind,
            FieldPermissions = permissions
        };
    }

    private async Task EnsureParticipantAsync(FlowInstance instance, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId?.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(userId))
        {
            throw new DomainException("未登录，不能查看流程表单");
        }
        if (instance.CreateBy == currentUser.UserId)
        {
            return;
        }

        var taskIds = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, cancellationToken);
        var hisTaskIds = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, cancellationToken);
        var associated = taskIds.Concat(hisTaskIds).ToArray();
        if (associated.Length == 0)
        {
            throw new DomainException("无权查看该流程表单");
        }

        var participant = await fsql.Select<FlowUser>()
            .Where(a => associated.Contains(a.Associated)
                        && a.ProcessedBy == userId
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(cancellationToken);
        if (!participant)
        {
            throw new DomainException("无权查看该流程表单");
        }
    }
}
