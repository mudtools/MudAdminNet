using System.Diagnostics;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 事件收录端口装饰器：在模型/工具调用边界追加细粒度执行事件，
/// 与节点起止等调度器事件互补，不改变端口语义。
/// <para>
/// 收录口径：模型调用只记元信息（不含原始响应正文），工具调用只记摘要；
/// 正文仍由节点输出承载，避免同一事实在事件表与画布双写。
/// </para>
/// </summary>
internal static class AiEventRecordingPorts
{
    /// <summary>包装整组端口：检索/配额/脱敏原样透传，模型/智能体/工具加事件埋点。</summary>
    public static AiNodePorts Wrap(AiNodePorts ports, IAiExecutionEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(sink);

        return new AiNodePorts(
            new AiEventRecordingModelInvoker(ports.Model, sink),
            new AiEventRecordingAgentRunner(ports.Agent, sink),
            new AiEventRecordingToolInvoker(ports.Tool, sink),
            ports.Retrieval,
            ports.Quota,
            ports.Mask,
            ports.CitationBinder);
    }

    private sealed class AiEventRecordingModelInvoker(IAiNodeModelInvoker inner, IAiExecutionEventSink sink)
        : IAiNodeModelInvoker
    {
        /// <inheritdoc />
        public async Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
        {
            var watch = Stopwatch.StartNew();
            var result = await inner.InvokeAsync(request, ct).ConfigureAwait(false);
            watch.Stop();

            await sink.ModelCalledAsync(new AiModelCallEvent(request.Call.RunId, request.Call.NodeId,
                request.Call.NodeType, request.ModelKey, result.ModelKey, result.InputTokens, result.OutputTokens,
                result.DegradedFrom, ToolCalls: 0, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            return result;
        }

        /// <inheritdoc />
        public IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            CancellationToken ct = default)
            => inner.OpenStreamAsync(request, ct);
    }

    private sealed class AiEventRecordingAgentRunner(IAiNodeAgentRunner inner, IAiExecutionEventSink sink)
        : IAiNodeAgentRunner
    {
        /// <inheritdoc />
        public async Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default)
        {
            var watch = Stopwatch.StartNew();
            var result = await inner.RunAsync(request, ct).ConfigureAwait(false);
            watch.Stop();

            // 智能体是多轮循环：按「一次智能体调用」记一条模型事件，工具轮数单独承载。
            await sink.ModelCalledAsync(new AiModelCallEvent(request.Call.RunId, request.Call.NodeId,
                request.Call.NodeType, request.ModelKey, result.ModelKey, result.InputTokens, result.OutputTokens,
                result.DegradedFrom, result.ToolCalls, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            return result;
        }

        /// <inheritdoc />
        public IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request,
            CancellationToken ct = default)
            => inner.RunStreamAsync(request, ct);
    }

    private sealed class AiEventRecordingToolInvoker(IAiToolInvoker inner, IAiExecutionEventSink sink)
        : IAiToolInvoker
    {
        /// <inheritdoc />
        public async Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default)
        {
            var watch = Stopwatch.StartNew();

            // 成功率指标在调用边界记录：成功计 success；异常按 failed 计后原样上抛，
            // 事件仍由节点失败路径统一追记，指标不改变原有异常语义。
            AiToolInvokeResult result;
            try
            {
                result = await inner.InvokeAsync(request, ct).ConfigureAwait(false);
            }
            catch
            {
                AiOrchestrationMetrics.OnToolInvoked(request.Name, success: false);
                throw;
            }

            watch.Stop();
            AiOrchestrationMetrics.OnToolInvoked(request.Name, success: true);

            // 成功调用落「调用 + 结果摘要」两条事件；失败由节点失败路径统一记 error 事件，
            // 不在装饰器内二次追记，避免事件写入异常掩盖工具原始异常。
            await sink.ToolInvokedAsync(new AiToolCallEvent(request.Call.RunId, request.Call.NodeId,
                request.Name, request.ArgumentsJson?.Length ?? 0, result.Content.Length, Failed: false,
                watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            return result;
        }

        /// <inheritdoc />
        public async Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
            CancellationToken ct = default)
        {
            var watch = Stopwatch.StartNew();

            // 确认执行异常按 failed 记事件后原样上抛；成功路径与工具调用同样只记摘要不记正文
            AiToolInvokeResult result;
            try
            {
                result = await inner.ConfirmAsync(proposalId, nodeCall, ct).ConfigureAwait(false);
            }
            catch
            {
                watch.Stop();
                await sink.ProposalConfirmedAsync(new AiProposalConfirmedEvent(nodeCall.RunId, nodeCall.NodeId,
                    proposalId, Success: false, null, (long)watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
                throw;
            }

            watch.Stop();
            await sink.ProposalConfirmedAsync(new AiProposalConfirmedEvent(nodeCall.RunId, nodeCall.NodeId,
                proposalId, Success: true, null, (long)watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            return result;
        }
    }
}
