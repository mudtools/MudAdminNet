using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Expressions;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 单个节点的执行上下文：节点定义 + 画布快照 + 端口 + 边集合 + 模板渲染。
/// 处理器只依赖本对象，不接触调度器内部结构（FR-B.2）。
/// </summary>
public sealed class AiNodeExecutionContext(
    AiCompiledNode node,
    AiCanvasState canvas,
    AiWorkflowRunContext run,
    IReadOnlyList<AiCompiledEdge> incoming,
    IReadOnlyList<AiCompiledEdge> outgoing,
    JsonElement? resumePayload = null,
    bool allowStreaming = false,
    AiCompiledWorkflow? workflow = null)
{
    private readonly AiVariableTemplateRenderer _templates = new(run.Clock);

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
    /// 允许延迟流式（FR-G.1）：调度器判定本节点唯一直接下游均为 Message 终止节点且存在展示型观察者时为 true。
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
    /// 人工挂起恢复时注入的用户提交载荷（FR-B.2）：非恢复执行为 null。
    /// 形状由挂起节点声明：<c>user_fillup</c> 为表单字段对象，<c>approval</c> 为审批结论对象。
    /// </summary>
    public JsonElement? ResumePayload { get; } = resumePayload;

    /// <summary>本轮用户提问。</summary>
    public string Query => Run.Query;

    /// <summary>本轮用户附件引用。</summary>
    public IReadOnlyList<AiNodeAttachmentRef>? Attachments => Run.Attachments;

    /// <summary>取值委托：供表达式求值器与模板引擎使用。</summary>
    public AiValueResolver Resolve => path => AiCanvasValueResolver.Resolve(Canvas, Run, path);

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

            return null;
        }
    }

    /// <summary>渲染模板并脱敏；未知变量按模板引擎口径保留占位并告警。</summary>
    public async Task<string> RenderAsync(string? template, CancellationToken ct = default)
    {
        var rendered = _templates.Render(template, Resolve);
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

    /// <summary>按字符数粗估输入 token（与既有 tokenizer 口径同量级的保守回退）。</summary>
    public static int EstimateInputTokens(int characters) => Math.Max(1, characters / 4 + 1);
}
