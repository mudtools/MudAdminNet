using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 已办任务表单加载 Handler（源 TaskServiceImpl.hisLoad）：
/// 与 load 同一表单解析规则，data 取历史任务变量里的 formData；源端此处不执行 formLoad 监听器。
/// </summary>
public sealed class GetHisTaskFormQueryHandler(
    IFreeSql fsql,
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetHisTaskFormQuery, FlowExecuteVo>
{
    public async ValueTask<FlowExecuteVo> Handle(GetHisTaskFormQuery query, CancellationToken cancellationToken)
    {
        var hisTask = await runtime.GetHisTaskAsync(query.HisTaskId, cancellationToken)
                      ?? throw new ServiceException("历史任务不存在!");
        await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope, hisTask.InstanceId,
            "workflow:task:list", "历史任务不存在!", cancellationToken);
        var definition = await definitions.GetAsync(hisTask.DefinitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var node = (await definitions.GetNodesAsync(definition.Id, cancellationToken))
                   .FirstOrDefault(item => item.NodeCode == hisTask.NodeCode)
                   ?? throw new DomainException($"当前节点[{hisTask.NodeCode}]不存在");

        // 历史任务行绑定快照即当时生效绑定（不受后续定义绑定调整影响）
        var binding = WorkflowFormBinding.FromStorage(hisTask.FormBinding);
        var form = binding.IsOnline && binding.FormId is { } formId
            ? await forms.GetAsync(formId, cancellationToken)
            : null;
        var version = form is null
            ? null
            : await WorkflowFormSubmissionService.ResolveInstanceVersionAsync(forms, formDataRepository, form,
                hisTask.InstanceId, cancellationToken)
              ?? throw new ServiceException("表单版本不存在");
        return new FlowExecuteVo
        {
            Form = form is null ? null : DesignerDefaults.MapForm(form, version),
            Data = WorkflowVariables.ReadFormData(hisTask.Variable),
            NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind,
            FieldPermissions = WorkflowFormFieldPermissionConfig.Parse(node)
        };
    }
}
