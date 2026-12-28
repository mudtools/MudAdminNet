using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 事件收录端口装饰器：在模型/工具调用边界追加细粒度执行事件，
/// 与节点起止等调度器事件互补，不改变端口语义。
/// <para>
/// 非回放 sink 保持既有元信息/摘要口径；IAiReplayEventSink 额外接收经 Mask 脱敏并截断的
/// replay 载荷（非流式与流式均产出 model_call，工具成功与异常均产出 tool_result）。
/// </para>
/// </summary>
internal static class AiEventRecordingPorts
{
    private const int DefaultPayloadMaxBytes = 65536;

    /// <summary>包装整组端口：检索/配额/脱敏/引用绑定原样透传，模型/智能体/工具加事件埋点。</summary>
    public static AiNodePorts Wrap(AiNodePorts ports, IAiExecutionEventSink sink,
        int payloadMaxBytes = DefaultPayloadMaxBytes)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(sink);

        var maxBytes = payloadMaxBytes > 0 ? payloadMaxBytes : DefaultPayloadMaxBytes;
        var counters = new ReplayCallCounter();
        return new AiNodePorts(
            new AiEventRecordingModelInvoker(ports.Model, ports.Mask, sink, counters, maxBytes),
            new AiEventRecordingAgentRunner(ports.Agent, ports.Mask, sink, counters, maxBytes),
            new AiEventRecordingToolInvoker(ports.Tool, ports.Mask, sink, counters, maxBytes),
            ports.Retrieval,
            ports.Quota,
            ports.Mask,
            ports.CitationBinder);
    }

    private static string Sha256Hex(string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string ModelRequestDigest(string systemInstruction, IReadOnlyList<AiNodeChatMessage> messages)
        => Sha256Hex(systemInstruction + "\n"
                     + string.Join("\n", messages.Select(static m => $"{m.Role}:{m.Content}")));

    private static async Task<(string Content, string FullDigest, bool Truncated)> MaskAndTruncateAsync(
        IAiNodeContentMaskPort mask, string content, int maxBytes, CancellationToken ct)
    {
        var masked = await mask.MaskAsync(content, ct).ConfigureAwait(false) ?? string.Empty;
        return (TruncateUtf8(masked, maxBytes), Sha256Hex(masked),
            Encoding.UTF8.GetByteCount(masked) > maxBytes);
    }

    /// <summary>按 Rune 边界截断到 maxBytes 个 UTF-8 字节：绝不切出半个中文字符或半个代理对。</summary>
    internal static string TruncateUtf8(string text, int maxBytes)
    {
        if (maxBytes <= 0)
        {
            return string.Empty;
        }

        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        var builder = new StringBuilder(Math.Min(text.Length, maxBytes));
        var bytes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > maxBytes)
            {
                break;
            }

            builder.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }

        return builder.ToString();
    }

    private static string ErrorCodeOf(Exception exception) => exception switch
    {
        AiWorkflowExecutionException workflowException => workflowException.Code,
        AiChatException chatException => chatException.ErrorCode,
        AiReplayRecordMissingException => AiOrchestrationRunCodes.ReplayRecordMissing,
        _ => AiOrchestrationRunCodes.NodeFailed
    };

    private sealed class ReplayCallCounter
    {
        private readonly object _gate = new();
        private readonly Dictionary<(long RunId, string NodeId, string Kind), int> _counts = new();

        public int Next(long runId, string nodeId, string kind)
        {
            lock (_gate)
            {
                var key = (runId, nodeId, kind);
                _counts.TryGetValue(key, out var next);
                _counts[key] = next + 1;
                return next;
            }
        }
    }

    private sealed class AiEventRecordingModelInvoker(
        IAiNodeModelInvoker inner, IAiNodeContentMaskPort mask, IAiExecutionEventSink sink,
        ReplayCallCounter counters, int maxBytes) : IAiNodeModelInvoker
    {
        private const string Kind = AiReplayCallKinds.Model;

        public async Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
        {
            var callIndex = counters.Next(request.Call.RunId, request.Call.NodeId, Kind);
            var requestDigest = ModelRequestDigest(request.SystemInstruction, request.Messages);
            var watch = Stopwatch.StartNew();
            var result = await inner.InvokeAsync(request, ct).ConfigureAwait(false);
            watch.Stop();

            if (sink is IAiReplayEventSink replaySink)
            {
                var (content, digest, truncated) = await MaskAndTruncateAsync(mask, result.Content, maxBytes, ct)
                    .ConfigureAwait(false);
                await replaySink.ModelReplayAsync(new AiModelReplayEvent(request.Call.NodeId, request.Call.NodeType,
                    request.ModelKey, result.ModelKey, result.InputTokens, result.OutputTokens, result.DegradedFrom,
                    ToolCalls: 0, watch.ElapsedMilliseconds, callIndex, Kind, result.ModelKey, requestDigest,
                    content, digest, truncated), ct).ConfigureAwait(false);
            }
            else
            {
                await sink.ModelCalledAsync(new AiModelCallEvent(request.Call.RunId, request.Call.NodeId,
                    request.Call.NodeType, request.ModelKey, result.ModelKey, result.InputTokens, result.OutputTokens,
                    result.DegradedFrom, ToolCalls: 0, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            }

            return result;
        }

        public IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            CancellationToken ct = default)
        {
            var callIndex = counters.Next(request.Call.RunId, request.Call.NodeId, Kind);
            var requestDigest = ModelRequestDigest(request.SystemInstruction, request.Messages);
            return StreamCoreAsync(request, callIndex, requestDigest, ct);
        }

        private async IAsyncEnumerable<AiNodeStreamFrame> StreamCoreAsync(AiNodeModelRequest request,
            int callIndex, string requestDigest,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var watch = Stopwatch.StartNew();
            var full = new StringBuilder();
            AiNodeUsage? usage = null;
            await foreach (var frame in inner.OpenStreamAsync(request, ct).WithCancellation(ct)
                               .ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(frame.Delta))
                {
                    full.Append(frame.Delta);
                }

                if (frame.Usage is not null)
                {
                    usage = frame.Usage;
                }

                yield return frame;
            }

            watch.Stop();
            if (sink is IAiReplayEventSink replaySink)
            {
                var (content, digest, truncated) = await MaskAndTruncateAsync(mask, full.ToString(), maxBytes, ct)
                    .ConfigureAwait(false);
                await replaySink.ModelReplayAsync(new AiModelReplayEvent(request.Call.NodeId, request.Call.NodeType,
                    request.ModelKey, request.ModelKey, usage?.InputTokens ?? 0, usage?.OutputTokens ?? 0, null,
                    ToolCalls: 0, watch.ElapsedMilliseconds, callIndex, Kind, request.ModelKey, requestDigest,
                    content, digest, truncated), ct).ConfigureAwait(false);
            }
            else
            {
                await sink.ModelCalledAsync(new AiModelCallEvent(request.Call.RunId, request.Call.NodeId,
                    request.Call.NodeType, request.ModelKey, request.ModelKey, usage?.InputTokens ?? 0,
                    usage?.OutputTokens ?? 0, null, ToolCalls: 0, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            }
        }
    }

    private sealed class AiEventRecordingAgentRunner(
        IAiNodeAgentRunner inner, IAiNodeContentMaskPort mask, IAiExecutionEventSink sink,
        ReplayCallCounter counters, int maxBytes) : IAiNodeAgentRunner
    {
        private const string Kind = AiReplayCallKinds.Agent;

        public async Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default)
        {
            var callIndex = counters.Next(request.Call.RunId, request.Call.NodeId, Kind);
            var requestDigest = ModelRequestDigest(request.SystemInstruction, request.Messages);
            var watch = Stopwatch.StartNew();
            var result = await inner.RunAsync(request, ct).ConfigureAwait(false);
            watch.Stop();

            if (sink is IAiReplayEventSink replaySink)
            {
                var (content, digest, truncated) = await MaskAndTruncateAsync(mask, result.Content, maxBytes, ct)
                    .ConfigureAwait(false);
                await replaySink.ModelReplayAsync(new AiModelReplayEvent(request.Call.NodeId, request.Call.NodeType,
                    request.ModelKey, result.ModelKey, result.InputTokens, result.OutputTokens, result.DegradedFrom,
                    result.ToolCalls, watch.ElapsedMilliseconds, callIndex, Kind, result.ModelKey, requestDigest,
                    content, digest, truncated), ct).ConfigureAwait(false);
            }
            else
            {
                await sink.ModelCalledAsync(new AiModelCallEvent(request.Call.RunId, request.Call.NodeId,
                    request.Call.NodeType, request.ModelKey, result.ModelKey, result.InputTokens, result.OutputTokens,
                    result.DegradedFrom, result.ToolCalls, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            }

            return result;
        }

        public IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request,
            CancellationToken ct = default)
        {
            var callIndex = counters.Next(request.Call.RunId, request.Call.NodeId, Kind);
            var requestDigest = ModelRequestDigest(request.SystemInstruction, request.Messages);
            return StreamCoreAsync(request, callIndex, requestDigest, ct);
        }

        private async IAsyncEnumerable<AiNodeStreamFrame> StreamCoreAsync(AiNodeAgentRequest request,
            int callIndex, string requestDigest,
            [EnumeratorCancellation] CancellationToken ct)
        {
            var watch = Stopwatch.StartNew();
            var full = new StringBuilder();
            AiNodeUsage? usage = null;
            await foreach (var frame in inner.RunStreamAsync(request, ct).WithCancellation(ct)
                               .ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(frame.Delta))
                {
                    full.Append(frame.Delta);
                }

                if (frame.Usage is not null)
                {
                    usage = frame.Usage;
                }

                yield return frame;
            }

            watch.Stop();
            if (sink is IAiReplayEventSink replaySink)
            {
                var (content, digest, truncated) = await MaskAndTruncateAsync(mask, full.ToString(), maxBytes, ct)
                    .ConfigureAwait(false);
                await replaySink.ModelReplayAsync(new AiModelReplayEvent(request.Call.NodeId, request.Call.NodeType,
                    request.ModelKey, request.ModelKey, usage?.InputTokens ?? 0, usage?.OutputTokens ?? 0, null,
                    ToolCalls: 0, watch.ElapsedMilliseconds, callIndex, Kind, request.ModelKey, requestDigest,
                    content, digest, truncated), ct).ConfigureAwait(false);
            }
            else
            {
                await sink.ModelCalledAsync(new AiModelCallEvent(request.Call.RunId, request.Call.NodeId,
                    request.Call.NodeType, request.ModelKey, request.ModelKey, usage?.InputTokens ?? 0,
                    usage?.OutputTokens ?? 0, null, ToolCalls: 0, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            }
        }
    }

    private sealed class AiEventRecordingToolInvoker(
        IAiToolInvoker inner, IAiNodeContentMaskPort mask, IAiExecutionEventSink sink,
        ReplayCallCounter counters, int maxBytes) : IAiToolInvoker
    {
        private const string Kind = AiReplayCallKinds.Tool;

        public async Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default)
        {
            var callIndex = counters.Next(request.Call.RunId, request.Call.NodeId, Kind);
            var argumentsDigest = Sha256Hex(request.ArgumentsJson ?? string.Empty);
            var watch = Stopwatch.StartNew();

            AiToolInvokeResult result;
            try
            {
                result = await inner.InvokeAsync(request, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                AiOrchestrationMetrics.OnToolInvoked(request.Name, success: false);
                throw;
            }
            catch (Exception exception)
            {
                watch.Stop();
                AiOrchestrationMetrics.OnToolInvoked(request.Name, success: false);
                // 先尽力落失败 tool_result 再原样抛工具异常；落库/脱敏异常绝不覆盖工具原始异常。
                try
                {
                    await EmitToolFailureAsync(request, callIndex, argumentsDigest, exception, watch.ElapsedMilliseconds, ct)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // 忽略事件写入异常：原始工具异常仍是唯一失败语义
                }

                throw;
            }

            watch.Stop();
            AiOrchestrationMetrics.OnToolInvoked(request.Name, success: true);

            if (sink is IAiReplayEventSink replaySink)
            {
                var (content, digest, truncated) = await MaskAndTruncateAsync(mask, result.Content, maxBytes, ct)
                    .ConfigureAwait(false);
                await replaySink.ToolReplayAsync(new AiToolReplayEvent(request.Call.NodeId, request.Name,
                    request.ArgumentsJson?.Length ?? 0, result.Content.Length, Failed: false, watch.ElapsedMilliseconds,
                    callIndex, argumentsDigest, content, digest, ErrorCode: null, truncated), ct).ConfigureAwait(false);
            }
            else
            {
                await sink.ToolInvokedAsync(new AiToolCallEvent(request.Call.RunId, request.Call.NodeId,
                    request.Name, request.ArgumentsJson?.Length ?? 0, result.Content.Length, Failed: false,
                    watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            }

            return result;
        }

        public async Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
            CancellationToken ct = default)
        {
            var watch = Stopwatch.StartNew();

            AiToolInvokeResult result;
            try
            {
                result = await inner.ConfirmAsync(proposalId, nodeCall, ct).ConfigureAwait(false);
            }
            catch
            {
                watch.Stop();
                await sink.ProposalConfirmedAsync(new AiProposalConfirmedEvent(nodeCall.RunId, nodeCall.NodeId,
                    proposalId, Success: false, null, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
                throw;
            }

            watch.Stop();
            await sink.ProposalConfirmedAsync(new AiProposalConfirmedEvent(nodeCall.RunId, nodeCall.NodeId,
                proposalId, Success: true, null, watch.ElapsedMilliseconds), ct).ConfigureAwait(false);
            return result;
        }

        private async Task EmitToolFailureAsync(AiToolInvokeRequest request, int callIndex, string argumentsDigest,
            Exception exception, long durationMs, CancellationToken ct)
        {
            var errorCode = ErrorCodeOf(exception);
            if (sink is IAiReplayEventSink replaySink)
            {
                var (content, digest, truncated) = await MaskAndTruncateAsync(mask, exception.Message, maxBytes, ct)
                    .ConfigureAwait(false);
                await replaySink.ToolReplayAsync(new AiToolReplayEvent(request.Call.NodeId, request.Name,
                    request.ArgumentsJson?.Length ?? 0, content.Length, Failed: true, durationMs,
                    callIndex, argumentsDigest, content, digest, errorCode, truncated), ct).ConfigureAwait(false);
            }
            else
            {
                await sink.ToolInvokedAsync(new AiToolCallEvent(request.Call.RunId, request.Call.NodeId,
                    request.Name, request.ArgumentsJson?.Length ?? 0, exception.Message.Length, Failed: true,
                    durationMs), ct).ConfigureAwait(false);
            }
        }
    }
}
