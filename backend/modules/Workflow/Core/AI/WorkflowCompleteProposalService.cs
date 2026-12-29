using Mediator;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.AI;

/// <summary>
/// 审批提案预检（docs/需求说明-03-工作流.md）：
/// 只校验「任务归属 / 动作合法 / 退回意见必填 / 目标节点在 nextNodes 内」并产出待确认载荷，绝不办理任务。
/// 越权与不存在同语义返回 <c>task_not_found</code>；businessId 多命中不猜，返回候选摘要。
/// </summary>
public sealed class WorkflowCompleteProposalService(IMediator mediator)
{
    private const string NotFoundMessage = "待办不存在、已办理或当前用户无权查看";

    /// <summary>组装预检请求</summary>
    public async Task<WorkflowCompleteProposalResult> PrepareAsync(WorkflowCompleteProposalRequest request,
        CancellationToken ct = default)
    {
        var action = NormalizeAction(request.Action);
        if (action is null)
        {
            return Fail(request, WorkflowProposalCodes.InvalidArguments, "action 仅支持 approve（通过）或 reject（退回）");
        }

        if (request.TaskId is null && string.IsNullOrWhiteSpace(request.BusinessId))
        {
            return Fail(request, WorkflowProposalCodes.InvalidArguments, "taskId 与 businessId 至少提供一个");
        }

        var (task, failureCode, failureMessage) = await ResolveTaskAsync(request, ct);
        if (failureCode is not null)
        {
            return Fail(request, failureCode, failureMessage!);
        }

        var issues = new List<WorkflowProposalIssue>();
        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (action == WorkflowSkipType.Reject && comment is null)
        {
            issues.Add(new WorkflowProposalIssue(WorkflowProposalCodes.InvalidArguments, "退回必须填写审批意见"));
        }

        string? targetNodeCode = null;
        string? targetNodeName = null;
        if (!string.IsNullOrWhiteSpace(request.TargetNodeCode))
        {
            var nextNodes = await mediator.Send(new GetNextNodeListQuery(task!.Id, null), ct);
            var match = nextNodes.FirstOrDefault(node => string.Equals(node.NodeCode,
                request.TargetNodeCode!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                issues.Add(new WorkflowProposalIssue(WorkflowProposalCodes.InvalidArguments,
                    $"目标节点 {request.TargetNodeCode} 不在该待办可选的下一节点内，请改为 nextNodes 中的节点编码"));
            }
            else
            {
                targetNodeCode = match.NodeCode;
                targetNodeName = match.NodeName;
            }
        }

        if (issues.Count > 0)
        {
            return new WorkflowCompleteProposalResult(false, issues, task!.Id, task.FlowName ?? string.Empty,
                task.BusinessTitle ?? string.Empty, action, ActionLabel(action), comment, targetNodeCode,
                targetNodeName, null);
        }

        return new WorkflowCompleteProposalResult(true, [], task!.Id, task.FlowName ?? string.Empty,
            task.BusinessTitle ?? string.Empty, action, ActionLabel(action), comment, targetNodeCode,
            targetNodeName, new WorkflowCompleteActionPayload(task.Id, action, comment, targetNodeCode));
    }

    /// <summary>解析待办：taskId 精确取，businessId 按候选数给唯一命中或多命中提示。</summary>
    private async Task<(FlowTaskVo? Task, string? FailureCode, string? FailureMessage)> ResolveTaskAsync(
        WorkflowCompleteProposalRequest request, CancellationToken ct)
    {
        if (request.TaskId is { } taskId)
        {
            FlowTaskVo? task;
            try
            {
                task = await mediator.Send(new GetFlowTaskQuery(taskId), ct);
            }
            catch (DomainException)
            {
                // 详情处理器对越权与不存在统一抛 DomainException，预检层按不存在语义收口
                return (null, WorkflowProposalCodes.TaskNotFound, NotFoundMessage);
            }

            return task is null
                ? (null, WorkflowProposalCodes.TaskNotFound, NotFoundMessage)
                : (task, null, null);
        }

        var candidates = await mediator.Send(new GetWorkflowPendingTaskCandidatesQuery(request.BusinessId!), ct);
        if (candidates.Count == 0)
        {
            return (null, WorkflowProposalCodes.TaskNotFound, "businessId 未匹配到当前用户的待办");
        }

        if (candidates.Count > 1)
        {
            var summary = string.Join("；", candidates.Select(item =>
                $"taskId={item.TaskId}，{item.BusinessTitle}（{item.FlowName}/{item.NodeName}）"));
            return (null, WorkflowProposalCodes.MultipleTasksFound,
                $"businessId 命中多条待办，请让用户明确后再提案：{summary}");
        }

        FlowTaskVo? unique;
        try
        {
            unique = await mediator.Send(new GetFlowTaskQuery(candidates[0].TaskId), ct);
        }
        catch (DomainException)
        {
            return (null, WorkflowProposalCodes.TaskNotFound, NotFoundMessage);
        }

        return unique is null
            ? (null, WorkflowProposalCodes.TaskNotFound, NotFoundMessage)
            : (unique, null, null);
    }

    private static WorkflowCompleteProposalResult Fail(WorkflowCompleteProposalRequest request, string code,
        string message)
        => new(false, [new WorkflowProposalIssue(code, message)], 0, string.Empty, string.Empty,
            NormalizeAction(request.Action) ?? string.Empty, string.Empty, request.Comment?.Trim(),
            request.TargetNodeCode, null, null);

    private static string? NormalizeAction(string? action) => action?.Trim().ToLowerInvariant() switch
    {
        "approve" => WorkflowSkipType.Pass,
        "reject" => WorkflowSkipType.Reject,
        _ => null
    };

    private static string ActionLabel(string action) => action == WorkflowSkipType.Reject ? "退回" : "通过";
}
