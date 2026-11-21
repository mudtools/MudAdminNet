using System.Globalization;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.ReadModels;

/// <summary>表单库分页 Handler：排序白名单由仓储层经 OrderByMapper 收敛</summary>
public sealed class GetFlowFormPageQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormPageQuery, PageResult<FlowFormVo>>
{
    public async ValueTask<PageResult<FlowFormVo>> Handle(GetFlowFormPageQuery query,
        CancellationToken cancellationToken)
    {
        var (total, rows) = await forms.GetPageAsync(query.Query, query.Page, cancellationToken);
        return PageResult.Build(rows.Select(DesignerDefaults.MapForm).ToList(), total);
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

        var candidates = new List<(FlowDefinition Definition, long FormId)>();
        foreach (var definition in definitions)
        {
            var formId = ResolveStartFormId(
                nodes.Where(node => node.DefinitionId == definition.Id).ToList(),
                skips.Where(skip => skip.DefinitionId == definition.Id).ToList(),
                definition);
            if (formId is not null)
            {
                candidates.Add((definition, formId.Value));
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
                FormName = formMap[item.FormId].FormName
            })
            .ToList();
    }

    /// <summary>定义级绑定优先；申请节点显式绑定次之（设计器会把定义级标记写到申请节点）</summary>
    private static long? ResolveStartFormId(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        FlowDefinition definition)
    {
        if (string.Equals(definition.FormCustom, WorkflowFormRules.FormCustomY, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(definition.FormPath, out var definitionFormId) && definitionFormId > 0)
        {
            return definitionFormId;
        }
        if (nodes.Count == 0)
        {
            return null;
        }
        FlowNode applyNode;
        try
        {
            applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        }
        catch (DomainException)
        {
            return null;
        }
        return string.Equals(applyNode.FormCustom, WorkflowFormRules.FormCustomY, StringComparison.OrdinalIgnoreCase)
               && long.TryParse(applyNode.FormPath, out var nodeFormId) && nodeFormId > 0
            ? nodeFormId
            : null;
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

        var formId = WorkflowFormRules.ResolveFormId(applyNode?.FormCustom, applyNode?.FormPath,
            definition.FormCustom, definition.FormPath);
        if (formId is null && node is not null)
        {
            formId = WorkflowFormRules.ResolveFormId(node.FormCustom, node.FormPath,
                definition.FormCustom, definition.FormPath);
        }
        FlowForm? form = null;
        if (formId is not null)
        {
            form = await fsql.Select<FlowForm>()
                .Where(a => a.Id == formId.Value && (a.DelFlag == null || a.DelFlag != "1"))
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
