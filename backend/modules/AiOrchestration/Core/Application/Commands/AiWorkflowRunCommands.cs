using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Application.Commands;

/// <summary>
/// 叫停编排运行（PRD FR-1.7）：把 Running/WaitingForUser CAS 迁移到 Cancelled、释放租约；
/// 非活动状态（Pending/终态）原样返回当前 status 不报错。
/// </summary>
public sealed record CancelAiWorkflowRunCommand(long RunId) : ICommand<AiOrchestrationCancelResult>;

/// <summary>
/// 叫停命令处理：CAS 是唯一权威迁移；挂起中的运行没有执行端会写 <c>run_cancelled</c>，
/// 由命令侧补写一次；Running 状态的 <c>run_cancelled</c> 由执行端在节点边界检测后写入，避免双写。
/// </summary>
public sealed class CancelAiWorkflowRunCommandHandler(
    IAiWorkflowRunStore runs,
    IExecutionEventStore events,
    TimeProvider clock) : ICommandHandler<CancelAiWorkflowRunCommand, AiOrchestrationCancelResult>
{
    public async ValueTask<AiOrchestrationCancelResult> Handle(CancelAiWorkflowRunCommand command,
        CancellationToken cancellationToken)
    {
        var run = await runs.GetAsync(command.RunId, cancellationToken).ConfigureAwait(false)
            ?? throw new AiChatException(AiChatErrorCodes.WorkflowRunNotFound, $"编排运行不存在：{command.RunId}");

        // Pending 尚未开跑、各终态均不可取消：返回当前状态，不产生任何副作用。
        if (run.Status is not (AiWorkflowRunStatuses.Running or AiWorkflowRunStatuses.WaitingForUser))
        {
            return new AiOrchestrationCancelResult(false, run.Id, run.Status, run.ErrorCode);
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (!await runs.TryCancelAsync(run.Id, nowUtc, cancellationToken).ConfigureAwait(false))
        {
            // 并发窗口内已被其他叫停请求 CAS 成功：按持久化现状返回，不重复写事件。
            var current = await runs.GetAsync(run.Id, cancellationToken).ConfigureAwait(false);
            return new AiOrchestrationCancelResult(false, run.Id,
                current?.Status ?? AiWorkflowRunStatuses.Cancelled,
                current?.ErrorCode ?? AiOrchestrationRunCodes.ExecutionCancelled);
        }

        // WaitingForUser 没有存活执行端，命令侧补写 run_cancelled；Running 留给执行端边界检测时写。
        if (run.Status == AiWorkflowRunStatuses.WaitingForUser)
        {
            var payload = JsonSerializer.Serialize(new
            {
                run.Id,
                run.RunKey,
                run.CurrentNodeId,
                Code = AiOrchestrationRunCodes.ExecutionCancelled
            }, JsonDefaults.Storage);
            await events.AppendAsync(new AiExecutionEventWrite(run.Id, AiExecutionEventTypes.RunCancelled,
                run.CurrentNodeId, null, payload), cancellationToken).ConfigureAwait(false);
        }

        return new AiOrchestrationCancelResult(true, run.Id, AiWorkflowRunStatuses.Cancelled,
            AiOrchestrationRunCodes.ExecutionCancelled);
    }
}
