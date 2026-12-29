using System.Text;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 检索节点：直接消费既有混合检索管线（不引入第二套检索实现），
/// 命中片段拼接为内容，引用透传供下游 grounding/模板引用。
/// <para>
/// 引用上下文预算：节点参数 <c>citationTokenBudget</c> 缺省 30k，按 token→字符同量级换算
/// 放大 <c>MaxContextChars</c>，保证放大预算后字符上限不会先于 token 上限裁剪。
/// </para>
/// </summary>
public sealed class RetrievalNodeHandler : IAiNodeHandler
{
    /// <summary>graph 检索节点默认引用上下文 token 预算。</summary>
    public const int DefaultCitationTokenBudget = 30_000;

    /// <summary>token→字符换算系数：与节点输入估算口径同量级（字符数/4≈token）。</summary>
    private const int CharsPerToken = 4;

    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Retrieval;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var node = context.Node;
        var knowledgeIds = AiNodeParams.LongArrayParam(node, "knowledgeIds")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "Retrieval 节点缺少 knowledgeIds");
        if (knowledgeIds.Count == 0)
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "Retrieval 节点知识库为空");
        }

        var question = await context.RenderAsync(node.StringParam("queryTemplate") ?? context.Query, ct)
            .ConfigureAwait(false);

        var config = context.Run.KnowledgeConfig;
        var topK = node.IntParam("topK") ?? config.TopK;
        var threshold = AiNodeParams.DoubleParam(node, "threshold") ?? config.Threshold;
        var rerank = node.StringParam("rerankModelKey") ?? config.RerankModelKey;
        if (topK != config.TopK || Math.Abs(threshold - config.Threshold) > 1e-9 || rerank != config.RerankModelKey)
        {
            config = config with { TopK = topK, Threshold = threshold, RerankModelKey = rerank };
        }

        var citationBudget = node.IntParam("citationTokenBudget") ?? DefaultCitationTokenBudget;
        var maxContextChars = citationBudget > 0
            ? Math.Clamp(citationBudget * CharsPerToken, 500, 200_000)
            : 200_000;
        var retrieval = context.Run.Ports.Retrieval
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "检索端口未装配，无法执行 Retrieval 节点");
        var result = await retrieval.RetrieveAsync(new AiKnowledgeRetrievalRequest(
            context.Run.UserId, context.Run.AgentId, context.Run.AgentVersionId, question,
            knowledgeIds, config, MaxContextChars: maxContextChars,
            CitationTokenBudget: citationBudget), ct).ConfigureAwait(false);

        return new AiNodeExecutionData(BuildContent(result.ContextMessages),
            Citations: result.Citations);
    }

    private static string BuildContent(IReadOnlyList<AiChatHistoryMessage> messages)
    {
        if (messages.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var message in messages)
        {
            if (builder.Length > 0)
            {
                builder.AppendLine();
                builder.AppendLine();
            }

            builder.Append(message.Content);
        }

        return builder.ToString();
    }
}
