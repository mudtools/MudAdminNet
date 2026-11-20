using RuoYi.Api.Contracts.Commands;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>保存表单内容（源 POST /warm-flow/form-content；已发布表单不可改内容）</summary>
public sealed record SaveFormContentCommand(FlowFormContentBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 通用表单办理（源 POST /warm-flow/execute/handle）：
/// 表单数据以流程变量 <c>formData</c> 写入实例与历史任务，随后按 skipType 流转；
/// 返回办理后的实例（源端返回 Instance）。
/// </summary>
public sealed record ExecuteFlowFormCommand(long TaskId, string? SkipType, string? Message, string? NodeCode,
    IReadOnlyDictionary<string, object?>? FormData) : ICommand<object?>, ITransactionalCommand;

/// <summary>保存表单内容处理器：领域方法做发布态校验，仓储只落库内容</summary>
public sealed class SaveFormContentCommandHandler(IFlowFormRepository forms)
    : ICommandHandler<SaveFormContentCommand, object?>
{
    public async ValueTask<object?> Handle(SaveFormContentCommand command, CancellationToken cancellationToken)
    {
        var id = command.Body.Id ?? throw new ServiceException("表单id不能为空");
        var form = await forms.GetAsync(id, cancellationToken) ?? throw new ServiceException("表单不存在");
        form.SaveContent(command.Body.FormContent);
        await forms.SaveContentAsync(id, form.FormContent, cancellationToken);
        return null;
    }
}

/// <summary>通用表单办理处理器：表单数据落 formData 变量后复用引擎办理语义</summary>
public sealed class ExecuteFlowFormCommandHandler(WarmFlowEngine engine, IFlowEngineRepository runtime)
    : ICommandHandler<ExecuteFlowFormCommand, object?>
{
    public async ValueTask<object?> Handle(ExecuteFlowFormCommand command, CancellationToken cancellationToken)
    {
        var task = await runtime.GetTaskAsync(command.TaskId, cancellationToken)
                   ?? throw new DomainException("任务不存在或已办理!");

        Dictionary<string, object?>? variables = null;
        if (command.FormData is not null)
        {
            variables = new Dictionary<string, object?>
            {
                [WorkflowVariables.FORM_DATA] = command.FormData
            };
        }

        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = command.TaskId,
            SkipType = command.SkipType,
            Message = command.Message,
            TargetNodeCode = command.NodeCode,
            Variables = variables
        }, cancellationToken);

        return await runtime.GetInstanceAsync(task.InstanceId, cancellationToken);
    }
}
