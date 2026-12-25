namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 回放端口包装（①②）：为确定性重放/离线评测提供模型替换与工具结果注入，不改变节点语义。
/// <para>
/// 冻结的工具结果按「节点 id → 生产轨迹输出正文」注入，命中即不触达真实工具；
/// <paramref name="offlineTools"/> 为 true 时未命中的工具调用一律返回
/// <see cref="FrozenToolSkipContent"/>（写动作在回放中跳过/模拟），绝不透传真实执行。
/// </para>
/// </summary>
public static class AiReplayPorts
{
    /// <summary>
    /// 离线回放未注入工具结果时的稳定占位内容：标识该次工具调用被跳过，
    /// 保证同一输入的回放产出可逐字对比，同时避免任何对外副作用。
    /// </summary>
    public const string FrozenToolSkipContent = "[offline] 工具结果未注入，已跳过真实执行";

    /// <summary>
    /// 包装端口（默认透传未注入工具）：<paramref name="modelKeyOverride"/> 非空时替换全部模型/智能体请求的模型键；
    /// <paramref name="toolResultsByNodeId"/> 命中节点 id 时直接返回合成工具结果（不触达真实工具）。
    /// </summary>
    public static AiNodePorts Wrap(AiNodePorts ports, string? modelKeyOverride,
        IReadOnlyDictionary<string, string>? toolResultsByNodeId)
        => Wrap(ports, modelKeyOverride, toolResultsByNodeId, offlineTools: false);

    /// <summary>
    /// 包装端口：<paramref name="offlineTools"/> 为 true 时未命中冻结表的工具调用返回
    /// <see cref="FrozenToolSkipContent"/>，不再透传真实工具（离线只读）。
    /// </summary>
    public static AiNodePorts Wrap(AiNodePorts ports, string? modelKeyOverride,
        IReadOnlyDictionary<string, string>? toolResultsByNodeId, bool offlineTools)
    {
        ArgumentNullException.ThrowIfNull(ports);

        return new AiNodePorts(
            new AiReplayModelInvoker(ports.Model, modelKeyOverride),
            new AiReplayAgentRunner(ports.Agent, modelKeyOverride),
            new AiReplayToolInvoker(ports.Tool, toolResultsByNodeId, offlineTools),
            ports.Retrieval,
            ports.Quota,
            ports.Mask);
    }

    private sealed class AiReplayModelInvoker(IAiNodeModelInvoker inner, string? modelKeyOverride)
        : IAiNodeModelInvoker
    {
        /// <inheritdoc />
        public Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
            => inner.InvokeAsync(WithModel(request), ct);

        /// <inheritdoc />
        public IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            CancellationToken ct = default)
            => inner.OpenStreamAsync(WithModel(request), ct);

        private AiNodeModelRequest WithModel(AiNodeModelRequest request)
            => string.IsNullOrEmpty(modelKeyOverride) ? request : request with { ModelKey = modelKeyOverride };
    }

    private sealed class AiReplayAgentRunner(IAiNodeAgentRunner inner, string? modelKeyOverride)
        : IAiNodeAgentRunner
    {
        /// <inheritdoc />
        public Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default)
            => inner.RunAsync(WithModel(request), ct);

        /// <inheritdoc />
        public IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request,
            CancellationToken ct = default)
            => inner.RunStreamAsync(WithModel(request), ct);

        private AiNodeAgentRequest WithModel(AiNodeAgentRequest request)
            => string.IsNullOrEmpty(modelKeyOverride) ? request : request with { ModelKey = modelKeyOverride };
    }

    private sealed class AiReplayToolInvoker(IAiToolInvoker inner,
        IReadOnlyDictionary<string, string>? toolResultsByNodeId, bool offlineTools) : IAiToolInvoker
    {
        /// <inheritdoc />
        public Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default)
        {
            if (toolResultsByNodeId is not null
                && toolResultsByNodeId.TryGetValue(request.Call.NodeId, out var injected))
            {
                return Task.FromResult(new AiToolInvokeResult(injected));
            }

            // 离线模式：未注入即视为被跳过的写/对外动作，返回稳定占位而不触达真实工具
            return offlineTools
                ? Task.FromResult(new AiToolInvokeResult(FrozenToolSkipContent))
                : inner.InvokeAsync(request, ct);
        }

        /// <inheritdoc />
        public Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
            CancellationToken ct = default)
        {
            // 回放不触发任何对外/写副作用：提案一律按已确认的冻结口径跳过
            return offlineTools
                ? Task.FromResult(new AiToolInvokeResult(FrozenToolSkipContent))
                : inner.ConfirmAsync(proposalId, nodeCall, ct);
        }
    }
}
