using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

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
            : await WorkflowFormSubmissionService.ResolveInstanceVersionAsync(forms, formDataRepository, form, instance.Id,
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
