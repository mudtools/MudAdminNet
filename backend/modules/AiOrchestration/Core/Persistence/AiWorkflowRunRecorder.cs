using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Replay;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 检查点/事件持久化观察者：把调度器回调落到 sys_ai_workflow_checkpoint 与
/// sys_ai_execution_event，并在节点边界续租；挂起时同步把运行置为 WaitingForUser 并释放租约。
/// <para>
/// 本观察者属于「持久化型」：落库失败即上抛，由编排层收敛为运行失败——不允许出现
/// 「节点副作用已提交但没有检查点」的静默裂口。SSE 等展示型观察者应独立组合，不混入本类。
/// </para>
/// <para>实例按运行创建（<paramref name="runId"/> 注入），非共享单例。</para>
/// </summary>
public sealed partial class AiWorkflowRunRecorder(
    IAiWorkflowCheckpointStore checkpoints,
    IAiWorkflowRunStore runs,
    IExecutionEventStore events,
    TimeProvider clock,
    ILogger<AiWorkflowRunRecorder> logger,
    long runId,
    int leaseSeconds) : IAiRunObserver, IAiExecutionEventSink, IAiReplayEventSink
{
    /// <summary>运行租约时长（秒）：与编排选项同值，由编排层透传。</summary>
    public int LeaseSeconds { get; } = leaseSeconds > 0 ? leaseSeconds : 120;

    /// <inheritdoc />
    public ValueTask NodeStartedAsync(AiCompiledNode node, CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.NodeStarted, node.NodeId, null,
            Payload(new { node.NodeId, node.Type, node.Name }), ct);

    /// <inheritdoc />
    public async ValueTask NodeFinishedAsync(AiCompiledNode node, AiNodeExecutionData data, int cursor,
        CancellationToken ct = default)
    {
        await AppendAsync(AiExecutionEventTypes.NodeFinished, node.NodeId, null,
            Payload(new
            {
                node.NodeId,
                Cursor = cursor,
                Content = data.Content,
                ModelKey = data.ModelKey,
                InputTokens = data.InputTokens,
                OutputTokens = data.OutputTokens,
                Terminal = data.Terminal,
                // 分支门的命中结果必须落事件：回放冻结按节点输出重放时以此复现路由。
                NextNodeId = data.NextNodeId,
                PendingAction = data.PendingAction
            }), ct).ConfigureAwait(false);

        await RenewLeaseAsync(node.NodeId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask NodeFailedAsync(AiCompiledNode node, string code, string message, bool failFast,
        CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.Error, node.NodeId, null,
            Payload(new { node.NodeId, Code = code, Message = message, FailFast = failFast }), ct);

    /// <inheritdoc />
    public ValueTask BranchMatchedAsync(AiCompiledNode node, string? nextNodeId, string? condition,
        CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.BranchMatched, node.NodeId, null,
            Payload(new { node.NodeId, NextNodeId = nextNodeId, Condition = condition }), ct);

    /// <inheritdoc />
    public ValueTask VariablesAssignedAsync(AiCompiledNode node, IReadOnlyList<AiVariableAssignment> assignments,
        CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.VariableAssigned, node.NodeId, null,
            Payload(new
            {
                node.NodeId,
                Assignments = assignments.Select(static item => new { item.Name, Value = item.Value }).ToList()
            }), ct);

    /// <inheritdoc />
    public async ValueTask<long> CheckpointWrittenAsync(AiRunCheckpoint checkpoint, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);

        var entity = new SysAiWorkflowCheckpoint
        {
            RunId = checkpoint.RunId,
            NodeId = checkpoint.NodeId.Length > SysAiWorkflowCheckpoint.NodeIdMaxLength
                ? checkpoint.NodeId[..SysAiWorkflowCheckpoint.NodeIdMaxLength]
                : checkpoint.NodeId,
            Cursor = checkpoint.Cursor,
            StateJson = checkpoint.Canvas.ToJson(),
            DslHash = checkpoint.DslHash,
            WorkflowSchemaVersion = checkpoint.WorkflowSchemaVersion,
            CompilerVersion = checkpoint.CompilerVersion,
        };

        var id = await checkpoints.AppendAsync(entity, ct).ConfigureAwait(false);
        await AppendAsync(AiExecutionEventTypes.Checkpoint, checkpoint.NodeId, null,
            Payload(new { CheckpointId = id, checkpoint.NodeId, checkpoint.Cursor, checkpoint.DslHash }), ct)
            .ConfigureAwait(false);

        await RenewLeaseAsync(checkpoint.NodeId, ct).ConfigureAwait(false);
        return id;
    }

    /// <inheritdoc />
    public async ValueTask SuspendedAsync(AiNodeSuspend suspend, AiRunCheckpoint checkpoint,
        CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var usedTokens = checkpoint.Canvas.InputTokens + checkpoint.Canvas.OutputTokens;
        var failedJson = checkpoint.Canvas.FailedNodes.Count == 0
            ? null
            : JsonSerializer.Serialize(checkpoint.Canvas.FailedNodes, JsonDefaults.Storage);

        // 挂起收口与检查点同生共死：CAS 失败（已被回收/收口）只记录，不再回写事件造成歧义。
        var suspended = await runs.SuspendAsync(checkpoint.RunId, suspend.NodeId, checkpoint.Id,
            checkpoint.Canvas.UsedNodes, usedTokens, failedJson, now, ct).ConfigureAwait(false);
        if (!suspended)
        {
            Log.LogSuspendConflict(logger, checkpoint.RunId, suspend.NodeId);
            return;
        }

        await AppendAsync(suspend.ActionKind == AiOrchestrationRunCodes.ApprovalAction
                ? AiExecutionEventTypes.Approval
                : AiExecutionEventTypes.Interrupt,
            suspend.NodeId, null,
            Payload(new
            {
                suspend.RunId,
                suspend.RunKey,
                suspend.NodeId,
                suspend.NodeType,
                suspend.ActionKind,
                suspend.FormSchemaJson,
                suspend.RequiredFields,
                suspend.Summary
            }), ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask FaultedAsync(string code, string message, CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.Error, null, null, Payload(new { Code = code, Message = message }), ct);

    /// <inheritdoc />
    public ValueTask RunCancelledAsync(string errorCode, CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.RunCancelled, null, null,
            Payload(new { Code = errorCode, Message = "运行已被叫停" }), ct);

    /// <inheritdoc />
    public ValueTask NodeRetryAsync(AiNodeRetryNotice notice, CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.NodeRetry, notice.NodeId, null,
            Payload(new { notice.NodeId, notice.Attempt, notice.ErrorCode, notice.DelayMs }), ct);

    /// <inheritdoc />
    public ValueTask ModelReplayAsync(AiModelReplayEvent model, CancellationToken ct = default)
        => AppendAsync(AiExecutionEventTypes.ModelCall, model.NodeId, null,
            Payload(new
            {
                model.NodeId,
                model.NodeType,
                RequestedModelKey = model.RequestedModelKey,
                ActualModelKey = model.ActualModelKey,
                model.InputTokens,
                model.OutputTokens,
                model.DegradedFrom,
                model.ToolCalls,
                model.DurationMs,
                Replay = new
                {
                    model.CallIndex,
                    model.ModelKey,
                    model.Source,
                    model.RequestDigest,
                    model.ResponseContent,
                    model.ResponseDigest,
                    model.Truncated,
                    // 失败调用同样携带错误码与脱敏错误消息：回放据此按原错误码收敛，而不是把错误正文当成功结果
                    Failed = model.Failed,
                    ErrorCode = model.ErrorCode
                }
            }), ct);

    /// <inheritdoc />
    public ValueTask ToolReplayAsync(AiToolReplayEvent tool, CancellationToken ct = default)
    {
        async ValueTask AppendPairAsync()
        {
            await AppendAsync(AiExecutionEventTypes.ToolInvoke, tool.NodeId, null,
                Payload(new { tool.NodeId, tool.ToolName, tool.ArgumentsChars }), ct).ConfigureAwait(false);
            await AppendAsync(AiExecutionEventTypes.ToolResult, tool.NodeId, null,
                Payload(new
                {
                    tool.NodeId,
                    tool.ToolName,
                    tool.ResultChars,
                    tool.Failed,
                    tool.DurationMs,
                    Replay = new
                    {
                        tool.CallIndex,
                        tool.ToolName,
                        tool.ArgumentsDigest,
                        tool.Content,
                        tool.ContentDigest,
                        tool.ErrorCode,
                        tool.Truncated
                    }
                }), ct).ConfigureAwait(false);
        }

        return AppendPairAsync();
    }

    ///<inheritdoc />
    ValueTask IAiExecutionEventSink.ModelCalledAsync(AiModelCallEvent call, CancellationToken ct)
        => AppendAsync(AiExecutionEventTypes.ModelCall, call.NodeId, null,
            Payload(new
            {
                call.NodeId,
                call.NodeType,
                RequestedModelKey = call.RequestedModelKey,
                ActualModelKey = call.ActualModelKey,
                call.InputTokens,
                call.OutputTokens,
                call.DegradedFrom,
                call.ToolCalls,
                call.DurationMs
            }), ct);

    ///<inheritdoc />
    ValueTask IAiExecutionEventSink.ToolInvokedAsync(AiToolCallEvent call, CancellationToken ct)
    {
        // 一次工具直调落两条事件：调用（入参摘要）与结果（正文摘要）；正文本体仍以节点输出为准。
        async ValueTask AppendPairAsync()
        {
            await AppendAsync(AiExecutionEventTypes.ToolInvoke, call.NodeId, null,
                Payload(new { call.NodeId, call.ToolName, call.ArgumentsChars }), ct).ConfigureAwait(false);
            await AppendAsync(AiExecutionEventTypes.ToolResult, call.NodeId, null,
                Payload(new { call.NodeId, call.ToolName, call.ResultChars, call.Failed, call.DurationMs }), ct)
                .ConfigureAwait(false);
        }

        return AppendPairAsync();
    }

    ///<inheritdoc />
    ValueTask IAiExecutionEventSink.ProposalConfirmedAsync(AiProposalConfirmedEvent proposal, CancellationToken ct)
        => AppendAsync(AiExecutionEventTypes.ProposalConfirmed, proposal.NodeId, null,
            Payload(new
            {
                proposal.NodeId,
                proposal.ProposalId,
                proposal.Success,
                proposal.BillCode,
                proposal.DurationMs
            }), ct);

    private async ValueTask AppendAsync(string eventType, string? nodeId, long? parentEventId, string payloadJson,
        CancellationToken ct)
    {
        await events.AppendAsync(new AiExecutionEventWrite(runId, eventType, nodeId, parentEventId, payloadJson), ct)
            .ConfigureAwait(false);
    }

    private static string Payload(object value) => JsonSerializer.Serialize(value, JsonDefaults.Storage);

    /// <summary>检查点/完成边界续租：失败仅告警，不改变运行收敛（回收扫描仍以更宽的租约为准）。</summary>
    private async ValueTask RenewLeaseAsync(string nodeId, CancellationToken ct)
    {
        try
        {
            await runs.RenewLeaseAsync(runId, clock.GetUtcNow().UtcDateTime, TimeSpan.FromSeconds(LeaseSeconds), ct)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Log.LogLeaseRenewFailed(logger, exception, runId, nodeId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "编排运行挂起收口冲突（已被回收或终态收口）：runId={RunId} nodeId={NodeId}")]
        public static partial void LogSuspendConflict(ILogger logger, long runId, string nodeId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "编排运行租约续期异常（不影响本次收敛）：runId={RunId} nodeId={NodeId}")]
        public static partial void LogLeaseRenewFailed(ILogger logger, Exception exception, long runId, string nodeId);
    }
}
