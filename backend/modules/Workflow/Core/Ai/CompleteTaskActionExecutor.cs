using Mediator;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Ai;

/// <summary>
/// 审批提案执行器：只消费预检载荷并复用既有办理命令链（事务/授权/事件/乐观锁），不重复实现业务规则。
/// 提案主键作为幂等键传入，保证同一提案重试只产生一次办理写入。
/// </summary>
public sealed class CompleteTaskActionExecutor(IMediator mediator) : IAiToolProposalActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business(AiWorkflowToolNames.CompleteTaskProposal);

    async Task<AiToolActionResult> IAiToolActionExecutor.ExecuteAsync(string payloadJson,
        CancellationToken ct)
        => throw new ServiceException("审批提案缺少提案主键，无法执行");

    /// <inheritdoc />
    public async Task<AiToolActionResult> ExecuteAsync(long proposalId, string payloadJson,
        CancellationToken ct = default)
    {
        var payload = WorkflowCompletePayload.Deserialize(payloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");

        var completed = await mediator.Send(new CompleteFlowTaskCommand(new FlowCompleteBo
        {
            TaskId = payload.TaskId,
            SkipType = payload.SkipType,
            Message = payload.Message,
            TargetNodeCode = payload.TargetNodeCode
        }, ExpectedVersion: null,
            IdempotencyKey: proposalId.ToString(CultureInfo.InvariantCulture)), ct);

        return completed
            ? new AiToolActionResult(true, $"待办已办理（任务 {payload.TaskId}）")
            : new AiToolActionResult(false, "待办办理失败，任务状态可能已变化");
    }
}
