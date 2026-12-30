using System.Threading.Channels;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 展示型流观察者：把调度器事件映射为 <see cref="AiChatStreamChunk"/>，
/// 帧口径与既有 config 链路一致（phase/phaseText/pendingAction/done），供 <c>/ai/chat/stream</c> 复用同一协议。
/// <para>
/// 本观察者属于「展示型」：写入失败只放弃该帧（不得把通道故障放大为业务失败）；
/// 持久化由 <c>AiWorkflowRunRecorder</c> 独立承担，两者经管线组合、互不影响。
/// </para>
/// </summary>
internal sealed class AiOrchestrationStreamObserver(
    ChannelWriter<AiChatStreamChunk> writer,
    string sessionId,
    long agentId,
    long agentVersionId,
    string? modelKey) : IAiRunObserver
{
    /// <inheritdoc />
    public bool AcceptsStreaming => true;
    /// <summary>节点开始：仅进度相位，不重复正文。</summary>
    public ValueTask NodeStartedAsync(AiCompiledNode node, CancellationToken ct = default)
        => Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiExecutionEventTypes.NodeStarted, PhaseText: node.Name, NodeId: node.NodeId));

    /// <summary>节点完成：正文统一在终态帧一次性下发；流式节点不重复下发聚合正文，仅发无展示文案的完成相位供画布点亮节点。</summary>
    public ValueTask NodeFinishedAsync(AiCompiledNode node, AiNodeExecutionData data, int cursor,
        CancellationToken ct = default)
        => Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiExecutionEventTypes.NodeFinished, NodeId: node.NodeId));

    /// <summary>
    /// 节点增量帧：仅对符合「唯一直接下游均为 Message 终止节点」的顶层 Agent/LLM 节点转发，
    /// 文本增量作为无相位增量帧（追加到终答正文），推理增量走 <c>reasoning</c> 相位。
    /// </summary>
    public ValueTask NodeStreamingAsync(AiCompiledNode node, AiNodeStreamFrame frame,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(frame.Delta))
        {
            return Write(new AiChatStreamChunk(sessionId, frame.Delta, false, modelKey,
                AgentId: agentId, AgentVersionId: agentVersionId));
        }

        if (!string.IsNullOrEmpty(frame.ReasoningDelta))
        {
            return Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
                AgentId: agentId, AgentVersionId: agentVersionId,
                Phase: "reasoning", ReasoningDelta: frame.ReasoningDelta));
        }

        // Done/Usage 仅承载用量快照：由运行级 done 帧收口，不在此处下发
        return ValueTask.CompletedTask;
    }

    /// <summary>节点失败：错误相位帧，随后由运行级收敛给出终态。</summary>
    public ValueTask NodeFailedAsync(AiCompiledNode node, string code, string message, bool failFast,
        CancellationToken ct = default)
        => Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiExecutionEventTypes.Error, PhaseText: $"{code}: {message}", NodeId: node.NodeId));

    /// <summary>分支命中：相位文本为命中的后继节点。</summary>
    public ValueTask BranchMatchedAsync(AiCompiledNode node, string? nextNodeId, string? condition,
        CancellationToken ct = default)
        => Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiExecutionEventTypes.BranchMatched, PhaseText: nextNodeId));

    /// <summary>变量赋值：相位文本为赋值变量名清单。</summary>
    public ValueTask VariablesAssignedAsync(AiCompiledNode node, IReadOnlyList<AiVariableAssignment> assignments,
        CancellationToken ct = default)
        => Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiExecutionEventTypes.VariableAssigned,
            PhaseText: string.Join(",", assignments.Select(static item => item.Name))));

    /// <summary>检查点写入：纯持久化动作，不产生前端帧。</summary>
    public ValueTask<long> CheckpointWrittenAsync(AiRunCheckpoint checkpoint, CancellationToken ct = default)
        => ValueTask.FromResult(0L);

    /// <summary>
    /// 挂起帧：<c>phase=waiting_user</c> + <see cref="AiChatStreamChunk.PendingAction"/>，
    /// 携带 runId/节点 id、表单 schema 与提案明细（标题/格式/详情），断线重连可按 runId 拉取同一待办快照。
    /// </summary>
    public ValueTask SuspendedAsync(AiNodeSuspend suspend, AiRunCheckpoint checkpoint,
        CancellationToken ct = default)
    {
        return Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiChatStreamPhases.WaitingUser, PhaseText: suspend.Summary,
            PendingAction: suspend.ToStreamPendingAction()));
    }

    /// <summary>运行级错误：错误相位帧（终态帧仍由调用方收口）。</summary>
    public ValueTask FaultedAsync(string code, string message, CancellationToken ct = default)
        => Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiExecutionEventTypes.Error, PhaseText: $"{code}: {message}"));

    /// <summary>外部叫停：显式「已取消」相位，前端据此展示终态原因（终态帧仍由调用方收口）。</summary>
    public ValueTask RunCancelledAsync(string errorCode, CancellationToken ct = default)
        => Write(new AiChatStreamChunk(sessionId, string.Empty, false, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            Phase: AiExecutionEventTypes.RunCancelled, PhaseText: "运行已取消"));

    /// <summary>
    /// 终态帧：先下发终答正文（<c>answer_final</c>）与引用，再下发 <c>done</c> 元信息帧。
    /// 正文为空（无终态输出/被剪枝）时只发 done 帧。
    /// </summary>
    public async ValueTask WriteFinalAsync(string content, IReadOnlyList<AiChatCitation>? citations,
        int inputTokens, int outputTokens, TimeSpan duration, DateTime completedAt,
        CancellationToken ct = default)
    {
        // 顺序必须严格：先终答帧后 done 元信息帧；await 保证前一帧进入通道后再写下一帧。
        if (!string.IsNullOrEmpty(content))
        {
            await Write(new AiChatStreamChunk(sessionId, content, false, modelKey,
                AgentId: agentId, AgentVersionId: agentVersionId,
                Citations: citations, Phase: "answer_final")).ConfigureAwait(false);
        }

        await Write(new AiChatStreamChunk(sessionId, string.Empty, true, modelKey,
            AgentId: agentId, AgentVersionId: agentVersionId,
            CompletedAt: completedAt,
            InputTokens: inputTokens, OutputTokens: outputTokens, DurationMs: (int)duration.TotalMilliseconds))
            .ConfigureAwait(false);
    }

    private ValueTask Write(AiChatStreamChunk chunk)
    {
        // 展示型：通道已结束/消费端断开时静默丢弃，绝不反向影响运行收敛
        try
        {
            writer.TryWrite(chunk);
        }
        catch (Exception)
        {
            // 忽略：由消费端取消路径统一收敛
        }

        return ValueTask.CompletedTask;
    }
}
