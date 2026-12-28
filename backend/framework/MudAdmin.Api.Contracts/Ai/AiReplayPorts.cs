namespace MudAdmin.Api.Contracts.Ai;

/// <summary>录制回放端口类别（与事件类型 model_call / tool_result 对应，Agent 归入 model 或单列）。</summary>
public static class AiReplayCallKinds
{
    public const string Model = "model";
    public const string Agent = "agent";
    public const string Tool = "tool";
}

/// <summary>
/// 由来源运行事件载荷解析出的单条录制调用记录。
/// 回放按 (NodeId, Kind) 分组、组内按 CallIndex 升序顺序消费；Truncated=true 或序号缺失即抛
/// <see cref="AiReplayRecordMissingException"/>，绝不回落真实端口。
/// </summary>
public sealed record AiReplayRecordedCall(
    string NodeId,
    string Kind,
    int CallIndex,
    string? ToolName,
    string? ModelKey,
    string Content,
    string? ErrorCode = null,
    bool Truncated = false);

/// <summary>录制载荷缺失或已截断异常；由编排运行器与评测适配器捕获并收敛为 REPLAY_RECORD_MISSING 错误码。</summary>
public sealed class AiReplayRecordMissingException(string message) : Exception(message)
{
    public const string ErrorCodeValue = "REPLAY_RECORD_MISSING";
}

/// <summary>
/// 回放命中「失败录制」异常：源运行该次调用以错误码失败，录制载荷已带出 <see cref="ErrorCode"/>。
/// 回放必须按同一错误码抛错收敛，而不是把错误正文当成功结果继续执行——否则失败运行的回放结论
/// （节点失败、后续分支不再执行）会与源运行漂移，违背确定性回放语义。
/// </summary>
public sealed class AiReplayRecordedFailureException(string errorCode, string message) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
}

/// <summary>
/// 回放端口包装：live 模式替换模型键并透传全部真实端口（含 CitationBinder）；
/// recorded 模式只查内存录制索引返回记录正文，绝不触达真实模型/智能体/工具（含写动作与 ConfirmAsync）。
/// </summary>
public static class AiReplayPorts
{
    public static AiNodePorts WrapLive(AiNodePorts ports, string? modelKeyOverride)
    {
        ArgumentNullException.ThrowIfNull(ports);

        return new AiNodePorts(
            new AiReplayModelInvoker(ports.Model, modelKeyOverride),
            new AiReplayAgentRunner(ports.Agent, modelKeyOverride),
            ports.Tool,
            ports.Retrieval,
            ports.Quota,
            ports.Mask,
            ports.CitationBinder);
    }

    public static AiNodePorts WrapRecorded(AiNodePorts ports, IReadOnlyList<AiReplayRecordedCall> records)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(records);

        var index = new AiReplayRecordCursor(records);
        return new AiNodePorts(
            new AiRecordedModelInvoker(index, AiReplayCallKinds.Model),
            new AiRecordedAgentRunner(index),
            new AiRecordedToolInvoker(index),
            // FR-15.6：Retrieval 与 Mask/CitationBinder/Quota 同属「非外部副作用端口」，recorded 模式按契约透传。
            ports.Retrieval,
            ports.Quota,
            ports.Mask,
            ports.CitationBinder);
    }

    private sealed class AiReplayRecordCursor
    {
        private readonly Dictionary<(string NodeId, string Kind), AiReplayRecordedCall[]> _groups;
        private readonly Dictionary<(string NodeId, string Kind), int> _positions = new();
        private readonly Lock _gate = new();

        public AiReplayRecordCursor(IReadOnlyList<AiReplayRecordedCall> records)
        {
            _groups = records
                .GroupBy(static item => (item.NodeId, item.Kind))
                .ToDictionary(static group => group.Key, static group =>
                    group.OrderBy(static item => item.CallIndex).ToArray());
        }

        public AiReplayRecordedCall Next(string nodeId, string kind, string? toolName)
        {
            var key = (nodeId, kind);
            int position;
            AiReplayRecordedCall[] items;
            lock (_gate)
            {
                _positions.TryGetValue(key, out position);
                if (!_groups.TryGetValue(key, out items!) || position >= items.Length)
                {
                    AiOrchestrationMetrics.OnReplayRecordedCall(kind, "miss");
                    throw new AiReplayRecordMissingException(
                        $"回放缺少录制记录：nodeId={nodeId}, kind={kind}, index={position}");
                }
                _positions[key] = position + 1;
            }

            var item = items[position];
            if (item.Truncated)
            {
                AiOrchestrationMetrics.OnReplayRecordedCall(kind, "truncated");
                throw new AiReplayRecordMissingException(
                    $"回放录制记录已截断不可精确回放：nodeId={nodeId}, kind={kind}, index={item.CallIndex}");
            }

            if (kind == AiReplayCallKinds.Tool
                && toolName is not null
                && !string.IsNullOrEmpty(item.ToolName)
                && !string.Equals(item.ToolName, toolName, StringComparison.Ordinal))
            {
                AiOrchestrationMetrics.OnReplayRecordedCall(kind, "miss");
                throw new AiReplayRecordMissingException(
                    $"回放工具序列不一致：nodeId={nodeId}, 期望={item.ToolName}, 实际={toolName}");
            }

            AiOrchestrationMetrics.OnReplayRecordedCall(kind, "hit");
            return item;
        }
    }

    private sealed class AiReplayModelInvoker(IAiNodeModelInvoker inner, string? modelKeyOverride)
        : IAiNodeModelInvoker
    {
        public Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
            => inner.InvokeAsync(WithModel(request), ct);

        public IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            CancellationToken ct = default)
            => inner.OpenStreamAsync(WithModel(request), ct);

        private AiNodeModelRequest WithModel(AiNodeModelRequest request)
            => string.IsNullOrEmpty(modelKeyOverride) ? request : request with { ModelKey = modelKeyOverride };
    }

    private sealed class AiReplayAgentRunner(IAiNodeAgentRunner inner, string? modelKeyOverride)
        : IAiNodeAgentRunner
    {
        public Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default)
            => inner.RunAsync(WithModel(request), ct);

        public IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request,
            CancellationToken ct = default)
            => inner.RunStreamAsync(WithModel(request), ct);

        private AiNodeAgentRequest WithModel(AiNodeAgentRequest request)
            => string.IsNullOrEmpty(modelKeyOverride) ? request : request with { ModelKey = modelKeyOverride };
    }

    /// <summary>
    /// 失败录制记录必须按原错误码抛错：错误正文不是可消费的成功结果。
    /// </summary>
    private static void ThrowIfRecordedFailure(AiReplayRecordedCall record)
    {
        if (!string.IsNullOrEmpty(record.ErrorCode))
        {
            throw new AiReplayRecordedFailureException(record.ErrorCode, record.Content);
        }
    }

    private sealed class AiRecordedModelInvoker(AiReplayRecordCursor cursor, string kind) : IAiNodeModelInvoker
    {
        public Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
        {
            var record = cursor.Next(request.Call.NodeId, kind, null);
            ThrowIfRecordedFailure(record);
            return Task.FromResult(new AiNodeModelResult(record.Content, null, 0, 0,
                record.ModelKey ?? request.ModelKey, null, false));
        }

        public async IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            var record = cursor.Next(request.Call.NodeId, kind, null);
            ThrowIfRecordedFailure(record);
            await Task.CompletedTask.ConfigureAwait(false);
            yield return new AiNodeStreamFrame(record.Content, null, true, new AiNodeUsage(0, 0));
        }
    }

    private sealed class AiRecordedAgentRunner(AiReplayRecordCursor cursor) : IAiNodeAgentRunner
    {
        public Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default)
        {
            var record = cursor.Next(request.Call.NodeId, AiReplayCallKinds.Agent, null);
            ThrowIfRecordedFailure(record);
            return Task.FromResult(new AiNodeAgentResult(record.Content, null, 0, 0, 0,
                record.ModelKey ?? request.ModelKey, null, null, false));
        }

        public async IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            var record = cursor.Next(request.Call.NodeId, AiReplayCallKinds.Agent, null);
            ThrowIfRecordedFailure(record);
            await Task.CompletedTask.ConfigureAwait(false);
            yield return new AiNodeStreamFrame(record.Content, null, true, new AiNodeUsage(0, 0));
        }
    }

    private sealed class AiRecordedToolInvoker(AiReplayRecordCursor cursor) : IAiToolInvoker
    {
        public Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default)
        {
            var record = cursor.Next(request.Call.NodeId, AiReplayCallKinds.Tool, request.Name);
            ThrowIfRecordedFailure(record);
            return Task.FromResult(new AiToolInvokeResult(record.Content));
        }

        public Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
            CancellationToken ct = default)
        {
            var record = cursor.Next(nodeCall.NodeId, AiReplayCallKinds.Tool, null);
            ThrowIfRecordedFailure(record);
            return Task.FromResult(new AiToolInvokeResult(record.Content));
        }
    }
}
