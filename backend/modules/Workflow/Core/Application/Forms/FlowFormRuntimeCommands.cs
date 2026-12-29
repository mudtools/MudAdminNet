using FluentValidation;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>
/// 在线表单发起（POST /workflow/form/start）：校验表单 → 生成业务 id → 启动实例 → 完成申请任务。
/// 复用 <see cref="WorkflowEngine.StartAsync"/>，不新写引擎逻辑。
/// </summary>
public sealed record StartOnlineFormFlowCommand(OnlineFormStartBo Body, string? IdempotencyKey = null)
    : ICommand<FlowStartVo>;

/// <summary>
/// 在线表单发起处理器：锁定定义并校验修订号 → 生成业务 id → 启动实例 → 完成申请任务。
/// 业务 id 由服务端生成，避免前端传重复值造成实例冲突；发起时固化绑定版本到单据投影。
/// </summary>
public sealed class StartOnlineFormFlowCommandHandler(
    IWorkflowInstanceFacade facade,
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    WorkflowDefinitionStartGuard definitionGuard,
    WorkflowFormAttachmentGuard attachmentGuard,
    IIdGenerator idGenerator,
    WorkflowFormStartService formStarts,
    FlowStartWriteCoordinator starts)
    : ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>
{
    public async ValueTask<FlowStartVo> Handle(StartOnlineFormFlowCommand command,
        CancellationToken cancellationToken)
        => await starts.ExecuteAsync(command.IdempotencyKey, "formStart",
            command.Body.DefinitionId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            command.Body, async ct => await StartCoreAsync(command.Body, ct), cancellationToken);

    private async ValueTask<FlowStartVo> StartCoreAsync(OnlineFormStartBo body, CancellationToken cancellationToken)
    {
        var definitionId = body.DefinitionId ?? throw new DomainException("流程定义id不能为空");
        var definition = await definitionGuard.EnsureAsync(definitionId, body.ExpectedRevision, cancellationToken);

        var nodes = await definitions.GetNodesAsync(definition.Id, cancellationToken);
        var skips = await definitions.GetSkipsAsync(definition.Id, cancellationToken);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);

        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (!binding.IsOnline || binding.FormId is not { })
        {
            throw new DomainException(binding.IsBusiness
                ? "该流程绑定的是业务表单，请使用业务页面发起"
                : "该流程未绑定在线表单，请使用业务页面发起");
        }
        var preparation = await formStarts.PrepareAsync(definition, applyNode,
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                [WorkflowVariables.FormData] = body.FormData
            }, ct: cancellationToken)
            ?? throw new DomainException("该流程未绑定在线表单，请使用业务页面发起");

        // 可读业务单号：{form_code}-{雪花}，同时作为实例 business_id 与单据投影主键关联字段
        var businessId = $"{preparation.Form.FormCode}-{idGenerator.NextId().ToString(CultureInfo.InvariantCulture)}";
        var variables = preparation.Variables;
        // 流程附件（fileId）必须真实存在且由发起人上传，避免提交他人 ossId
        await attachmentGuard.ValidateAttachmentsAsync(body.FileId, cancellationToken);
        var instanceId = await facade.StartPreparedAsync(new FlowStartBo
        {
            DefinitionId = definition.Id,
            ExpectedRevision = body.ExpectedRevision,
            BusinessId = businessId,
            BusinessTitle = body.BusinessTitle,
            Variables = variables
        }, preparation, cancellationToken);

        var tasks = await runtime.GetTasksAsync(instanceId, cancellationToken);
        var applyTask = tasks.OrderBy(task => task.CreateTime).FirstOrDefault();
        if (applyTask is not null)
        {
            await facade.CompleteAsync(new FlowCompleteBo
            {
                TaskId = applyTask.Id,
                SkipType = WorkflowSkipType.Pass,
                FileId = body.FileId,
                FlowCopyList = body.FlowCopyList
            }, cancellationToken);
        }

        await formStarts.ProjectAsync(definition, instanceId, businessId, preparation, cancellationToken);

        // 申请任务已完成并迁出 flow_task：重新拉取运行中任务，返回真实可办理的待办 id。
        // 不能回传已完成的申请任务 id（调用方据此打开办理弹窗/跳转待办会命中「任务不存在或已办理」）。
        var pendingTasks = await runtime.GetTasksAsync(instanceId, cancellationToken);
        var pendingTask = pendingTasks.OrderBy(task => task.Id).FirstOrDefault();

        return new FlowStartVo
        {
            ProcessInstanceId = instanceId,
            TaskId = pendingTask?.Id
        };
    }
}

/// <summary>
/// 通用表单办理（源 POST /workflow/designer/execute/handle）：
/// 表单数据以流程变量 <c>formData</c> 写入实例与历史任务，随后按 skipType 流转；
/// 返回办理后的实例（源端返回 Instance）。
/// </summary>
public sealed record ExecuteFlowFormCommand(long TaskId, string? SkipType, string? Message, string? NodeCode,
    FlowExecuteHandleBo Body, int? ExpectedVersion = null, string? IdempotencyKey = null)
    : ICommand<object?>;

/// <summary>
/// 通用表单办理处理器：授权守卫 → 表单准备（权限/联动/公式/取号/校验/附件）→ 引擎办理 → 单据投影。
/// 事务与幂等由 <see cref="FlowTaskWriteCoordinator"/> 承载；表单管线细节全部收在
/// <see cref="WorkflowFormSubmissionService"/>，处理器只做顺序编排。
/// </summary>
public sealed class ExecuteFlowFormCommandHandler(
    IWorkflowInstanceFacade facade,
    IFlowEngineRepository runtime,
    WorkflowTaskAccessGuard taskGuard,
    WorkflowFormSubmissionService submission,
    FlowTaskWriteCoordinator writes)
    : ICommandHandler<ExecuteFlowFormCommand, object?>
{
    public async ValueTask<object?> Handle(ExecuteFlowFormCommand command, CancellationToken cancellationToken)
        => await writes.ExecuteAsync<object?>(command.TaskId, command.ExpectedVersion, command.IdempotencyKey,
            "executeForm", new
            {
                command.SkipType,
                command.Message,
                command.NodeCode,
                command.Body
            }, async ct => await ExecuteCoreAsync(command, ct), cancellationToken);

    private async ValueTask<object?> ExecuteCoreAsync(ExecuteFlowFormCommand command, CancellationToken cancellationToken)
    {
        // 先做只读授权与运行态守卫，确保非办理人不会触发取号、附件查询、公式或投影写入
        var (task, instance, _) = await taskGuard.EnsureAsync(command.TaskId, cancellationToken);
        var body = command.Body ?? new FlowExecuteHandleBo();
        var preparation = await submission.PrepareAsync(task, instance, body, cancellationToken);

        await facade.CompleteAsync(new FlowCompleteBo
        {
            TaskId = command.TaskId,
            SkipType = command.SkipType,
            Message = command.Message,
            TargetNodeCode = command.NodeCode,
            Variables = preparation.Variables,
            FileId = body.FileId,
            FlowCopyList = body.FlowCopyList,
            AssigneeMap = body.AssigneeMap,
            MessageType = body.MessageType,
            Notice = body.Notice
        }, cancellationToken);

        var updated = await runtime.GetInstanceAsync(task.InstanceId, cancellationToken);
        if (updated is not null)
        {
            await submission.ProjectAsync(preparation, updated, cancellationToken);
        }
        return updated;
    }
}

/// <summary>在线表单发起校验：定义必填、标题必填（实例列表按标题展示）</summary>
public sealed class StartOnlineFormFlowCommandValidator : AbstractValidator<StartOnlineFormFlowCommand>
{
    public StartOnlineFormFlowCommandValidator()
    {
        RuleFor(x => x.Body.DefinitionId).NotNull().GreaterThan(0).WithMessage("流程定义id不能为空");
        RuleFor(x => x.Body.ExpectedRevision).NotEmpty().WithMessage("期望设计修订号不能为空");
        RuleFor(x => x.Body.BusinessTitle).NotEmpty().WithMessage("流程标题不能为空");
        RuleFor(x => x.Body.BusinessTitle).MaximumLength(1000).WithMessage("流程标题不能超过1000个字符");
    }
}
