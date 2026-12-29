using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 消息节点：模板渲染 + 脱敏；terminal=true 时其输出即整轮回答。
/// <para>
/// grounding=true 时汇总上游检索节点的引用，交 <see cref="IAiCitationBinder"/> 回库校验可见性
/// 并把 <c>[ID:n]</c> 重写为正式脚标 <c>[k]</c>，保证 <c>[k] ⇔ citations[k-1]</c>。
/// </para>
/// </summary>
public sealed class MessageNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Message;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var template = context.Node.StringParam("template")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "Message 节点缺少 template");

        var content = await context.RenderAsync(template, ct).ConfigureAwait(false);
        var terminal = AiNodeParams.BoolParam(context.Node, "terminal") == true;

        if (AiNodeParams.BoolParam(context.Node, "grounding") != true)
        {
            return new AiNodeExecutionData(content, Terminal: terminal);
        }

        var injected = CollectUpstreamRetrievalCitations(context);
        if (injected.Count == 0 || context.Run.Ports.CitationBinder is not { } binder)
        {
            // 无引用可绑定或未装配知识模块：保持原文，避免把内部标记泄露给用户
            return new AiNodeExecutionData(content, Citations: injected, Terminal: terminal);
        }

        var bound = await binder.BindAsync(
            new AiCitationBindRequest(content, context.Run.UserId, injected), ct).ConfigureAwait(false);
        return new AiNodeExecutionData(bound.Answer, Citations: bound.Citations, Terminal: terminal);
    }

    /// <summary>
    /// 汇总上游检索节点引用：先沿入边回溯全部祖先，再按画布写入顺序（执行完成序）收集，
    /// 使 <c>[ID:n]</c> 序号与注入模型上下文的顺序一致。
    /// </summary>
    private static List<AiChatCitation> CollectUpstreamRetrievalCitations(AiNodeExecutionContext context)
    {
        if (context.Workflow is null)
        {
            return [];
        }

        var ancestors = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var edge in context.Incoming)
        {
            queue.Enqueue(edge.From);
        }

        while (queue.Count > 0)
        {
            var nodeId = queue.Dequeue();
            if (!ancestors.Add(nodeId) || !context.Workflow.NodesById.TryGetValue(nodeId, out var node))
            {
                continue;
            }

            if (context.Workflow.Incoming.TryGetValue(nodeId, out var incoming))
            {
                foreach (var edge in incoming)
                {
                    queue.Enqueue(edge.From);
                }
            }
        }

        var citations = new List<AiChatCitation>();
        foreach (var pair in context.Canvas.Outputs)
        {
            if (!ancestors.Contains(pair.Key)
                || pair.Value.Citations is not { Count: > 0 }
                || !context.Workflow.NodesById.TryGetValue(pair.Key, out var node)
                || node.Type != AiNodeTypes.Retrieval)
            {
                continue;
            }

            citations.AddRange(pair.Value.Citations!);
        }

        return citations;
    }
}
