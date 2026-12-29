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
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 待办任务表单加载 Handler（源 TaskServiceImpl.load）：
/// 节点 form_custom=Y 优先、节点未设置时回落定义级；读取前执行节点/定义的 formLoad 监听器；
/// data 取实例变量里的 formData。
/// </summary>
public sealed class GetTaskFormQueryHandler(
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    WorkflowListenerDispatcher listeners,
    WorkflowTaskAccessGuard taskGuard,
    ICurrentUser currentUser)
    : IQueryHandler<GetTaskFormQuery, FlowExecuteVo>
{
    public async ValueTask<FlowExecuteVo> Handle(GetTaskFormQuery query, CancellationToken cancellationToken)
    {
        // 先校验当前办理人，再触发可能产生副作用的 formLoad 监听器。
        var (task, instance, _) = await taskGuard.EnsureAsync(query.TaskId, cancellationToken);
        var definition = await definitions.GetAsync(instance.DefinitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var node = (await definitions.GetNodesAsync(definition.Id, cancellationToken))
                   .FirstOrDefault(item => item.NodeCode == task.NodeCode)
                   ?? throw new DomainException($"当前节点[{task.NodeCode}]不存在");

        // 任务行绑定快照即生效绑定（发起时已把定义级默认落到开始节点）。
        // 固化版本缺失时先拒绝，不能先触发监听器再返回不完整数据。
        var binding = WorkflowFormBinding.FromStorage(task.FormBinding);
        var form = binding.IsOnline && binding.FormId is { } formId
            ? await forms.GetAsync(formId, cancellationToken)
            : null;
        var version = form is null
            ? null
            : await WorkflowFormSubmissionService.ResolveInstanceVersionAsync(forms, formDataRepository, form,
                task.InstanceId, cancellationToken)
              ?? throw new ServiceException("表单版本不存在");

        if (binding.IsOnline)
        {
            await listeners.NotifyAsync(WorkflowListenerTypes.FormLoad, new WorkflowListenerContext
            {
                Definition = definition,
                Instance = instance,
                Node = node,
                Task = task,
                Variables = WorkflowVariables.ToMap(instance.Variable),
                Approvers = new Dictionary<long, List<long>>(),
                Handler = currentUser.UserId?.ToString(CultureInfo.CurrentCulture)
            }, cancellationToken);
        }
        return new FlowExecuteVo
        {
            Form = form is null ? null : DesignerDefaults.MapForm(form, version),
            Data = WorkflowVariables.ReadFormData(instance.Variable),
            NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind,
            FieldPermissions = WorkflowFormFieldPermissionConfig.Parse(node)
        };
    }
}
