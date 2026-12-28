using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Expressions;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 单个节点的执行上下文：节点定义 + 画布快照 + 端口 + 边集合 + 模板渲染。
/// 处理器只依赖本对象，不接触调度器内部结构。
/// </summary>
public sealed partial class AiNodeExecutionContext(
    AiCompiledNode node,
    AiCanvasState canvas,
    AiWorkflowRunContext run,
    IReadOnlyList<AiCompiledEdge> incoming,
    IReadOnlyList<AiCompiledEdge> outgoing,
    JsonElement? resumePayload = null,
    bool allowStreaming = false,
    AiCompiledWorkflow? workflow = null,
    ILogger? logger = null)
{
    private static readonly IReadOnlyDictionary<string, AiNodeOutput> EmptyAliases =
        new Dictionary<string, AiNodeOutput>(StringComparer.Ordinal);

    private readonly AiVariableTemplateRenderer _templates = new(run.Clock);
    private readonly ILogger? _logger = logger;

    /// <summary>当前编译节点。</summary>
    public AiCompiledNode Node { get; } = node ?? throw new ArgumentNullException(nameof(node));

    /// <summary>本分支持有的画布（并行时为独立副本）。</summary>
    public AiCanvasState Canvas { get; } = canvas ?? throw new ArgumentNullException(nameof(canvas));

    /// <summary>运行级输入与端口。</summary>
    public AiWorkflowRunContext Run { get; } = run ?? throw new ArgumentNullException(nameof(run));

    /// <summary>入边（含条件边与其 condition）。</summary>
    public IReadOnlyList<AiCompiledEdge> Incoming { get; } =
        incoming ?? throw new ArgumentNullException(nameof(incoming));

    /// <summary>出边。</summary>
    public IReadOnlyList<AiCompiledEdge> Outgoing { get; } =
        outgoing ?? throw new ArgumentNullException(nameof(outgoing));

    /// <summary>当前编译图（供节点回溯上游来源，如 grounding 汇总检索引用）；未传入时为 null。</summary>
    public AiCompiledWorkflow? Workflow { get; } = workflow;

    /// <summary>
    /// 允许延迟流式：调度器判定本节点唯一直接下游均为 Message 终止节点且存在展示型观察者时为 true。
    /// 仅在该模式下处理器才走流式端口并转发增量帧；其余情形保持非流式，语义与路径不变。
    /// </summary>
    public bool AllowStreaming { get; } = allowStreaming;

    /// <summary>节点端口调用身份（透传给模型/工具/配额端口）。</summary>
    public AiNodeCallContext Call => new(Run.RunId, Run.RunKey, Run.AgentId, Run.AgentVersionId,
        Run.SessionId, Node.NodeId, Node.Type, Run.Source);

    /// <summary>把节点增量帧转发给展示型观察者（无观察者或未启用流式时为无操作）。</summary>
    public ValueTask ForwardAsync(AiNodeStreamFrame frame, CancellationToken ct = default)
        => Run.Observer is null ? ValueTask.CompletedTask : Run.Observer.NodeStreamingAsync(Node, frame, ct);

    /// <summary>
    /// 人工挂起恢复时注入的用户提交载荷：非恢复执行为 null。
    /// 形状由挂起节点声明：<c>user_fillup</c> 为表单字段对象，<c>approval</c> 为审批结论对象。
    /// </summary>
    public JsonElement? ResumePayload { get; } = resumePayload;

    /// <summary>本轮用户提问。</summary>
    public string Query => Run.Query;

    /// <summary>本轮用户附件引用。</summary>
    public IReadOnlyList<AiNodeAttachmentRef>? Attachments => Run.Attachments;

    /// <summary>
    /// inputMap 别名视图：仅本节点可见，模板可用 <c>{{别名.字段}}</c> 引用指定上游输出；
    /// 未声明或上游无输出时为空表。
    /// </summary>
    public IReadOnlyDictionary<string, AiNodeOutput> UpstreamInputs { get; } = BuildAliasOutputs(node, canvas);

    /// <summary>取值委托：供表达式求值器与模板引擎使用。</summary>
    public AiValueResolver Resolve => path => AiCanvasValueResolver.Resolve(Canvas, Run, path, UpstreamInputs);

    /// <summary>
    /// 上游输出：显式 <c>dataFrom</c> 优先；否则在单入边时取该上游。
    /// 汇合（fan_in）节点多上游且未声明 dataFrom 时应返回 null，由处理器自行聚合。
    /// </summary>
    public AiNodeOutput? UpstreamOutput
    {
        get
        {
            foreach (var edge in Incoming)
            {
                if (!string.IsNullOrEmpty(edge.DataFrom)
                    && Canvas.Outputs.TryGetValue(AiCanvasValueResolver.OutputKey(edge.DataFrom), out var selected))
                {
                    return selected;
                }
            }

            if (Incoming.Count == 1
                && Canvas.Outputs.TryGetValue(AiCanvasValueResolver.OutputKey(Incoming[0].From), out var single))
            {
                return single;
            }

            // inputMap 唯一映射等价于单一数据来源；多映射时由处理器经 UpstreamInputs 自行聚合。
            return UpstreamInputs.Count == 1 ? UpstreamInputs.Values.FirstOrDefault() : null;
        }
    }

    /// <summary>渲染模板并脱敏；未知变量按模板引擎口径保留占位并告警。</summary>
    public async Task<string> RenderAsync(string? template, CancellationToken ct = default)
    {
        var rendered = _templates.Render(template, Resolve);
        if (_logger is not null && rendered.Warnings.Count > 0)
        {
            Log.TemplateRenderWarnings(_logger, Node.NodeId, Run.RunKey, string.Join("; ", rendered.Warnings));
        }

        return await Run.Ports.Mask.MaskAsync(rendered.Text, ct).ConfigureAwait(false);
    }

    /// <summary>对已渲染文本做内容脱敏。</summary>
    public Task<string> MaskAsync(string content, CancellationToken ct = default)
        => Run.Ports.Mask.MaskAsync(content, ct);

    /// <summary>构造本轮可见历史消息（不含本轮提问），最多 <paramref name="window"/> 条。</summary>
    public IReadOnlyList<AiNodeChatMessage> BuildHistory(int window)
    {
        if (window <= 0 || Run.History.Count == 0)
        {
            return [];
        }

        var history = Run.History;
        var start = Math.Max(0, history.Count - window);
        var messages = new List<AiNodeChatMessage>(history.Count - start);
        for (var index = start; index < history.Count; index++)
        {
            messages.Add(new AiNodeChatMessage(history[index].Role, history[index].Content));
        }

        return messages;
    }

    /// <summary>解析本节点 inputMap：别名 → 上游输出；上游尚未产出时忽略该条目。</summary>
    private static IReadOnlyDictionary<string, AiNodeOutput> BuildAliasOutputs(AiCompiledNode node,
        AiCanvasState canvas)
    {
        if (node.Params is not { ValueKind: JsonValueKind.Object } parameters
            || !parameters.TryGetProperty("inputMap", out var map)
            || map.ValueKind != JsonValueKind.Object)
        {
            return EmptyAliases;
        }

        var aliases = new Dictionary<string, AiNodeOutput>(StringComparer.Ordinal);
        foreach (var entry in map.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.String
                || !canvas.Outputs.TryGetValue(entry.Value.GetString() ?? string.Empty, out var output))
            {
                continue;
            }

            aliases[entry.Name] = output;
        }

        return aliases;
    }

    /// <summary>按字符数粗估输入 token（与既有 tokenizer 口径同量级的保守回退）。</summary>
    public static int EstimateInputTokens(int characters) => Math.Max(1, characters / 4 + 1);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "节点模板渲染存在告警（保留原占位并脱敏返回）：nodeId={NodeId}, runKey={RunKey}, warnings={Warnings}")]
        public static partial void TemplateRenderWarnings(ILogger logger, string nodeId, string runKey, string warnings);
    }
}
