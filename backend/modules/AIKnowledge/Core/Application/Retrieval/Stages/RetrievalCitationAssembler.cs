using System.Text;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed class RetrievalCitationAssembler(
    IAiKnowledgeRetrievalReadStore readStore,
    IOptions<AiRagOptions> ragOptions)
{
    public async Task<CitationCandidate[]> ResolveCandidatesAsync(IReadOnlyList<AiVectorMatch> best,
        CancellationToken timeoutToken)
    {
        var rows = await readStore.ListReadyCitationRowsAsync(best.Select(a => a.ChunkId).ToArray(),
            timeoutToken);
        if (rows.Count == 0)
        {
            return [];
        }
        var rowMap = rows.ToDictionary(a => a.ChunkId);
        return best.Where(a => rowMap.ContainsKey(a.ChunkId))
            .Select(a => new CitationCandidate(rowMap[a.ChunkId], a.Score))
            .ToArray();
    }

    public async Task<AiKnowledgeRetrievalResult> AssembleAsync(RetrievalPlan plan,
        IReadOnlyList<CitationCandidate> ordered, IRetrievalTraceSink trace, CancellationToken timeoutToken)
    {
        var citable = ordered.Where(a => !string.IsNullOrWhiteSpace(a.Row.Content)).ToArray();
        if (citable.Length < ordered.Count)
        {
            trace.AddStage("citation_empty_content", ordered.Count, citable.Length,
                "空正文语义占位块已跳过，不作为引用");
        }

        var promoted = citable
            .Select(a => new PromotedKnowledgeCandidate(a.Row, a.Score, a.Row.Content, 1))
            .ToArray();
        var groupedRows = citable.Where(a => !string.IsNullOrEmpty(a.Row.ParentKey))
            .Select(a => a.Row)
            .ToArray();
        if (groupedRows.Length > 0)
        {
            IReadOnlyDictionary<(long DocumentId, string ParentKey), string> parents;
            try
            {
                parents = await readStore.ListParentContentsAsync(
                    groupedRows.Select(a => a.DocumentId).Distinct().ToArray(),
                    groupedRows.Select(a => a.ParentKey!).Distinct().ToArray(), timeoutToken);
            }
            catch (Exception) when (!timeoutToken.IsCancellationRequested)
            {
                parents = new Dictionary<(long DocumentId, string ParentKey), string>();
                trace.AddStage("retrieval_by_children", ordered.Count, ordered.Count,
                    "父行读取失败，退回子块正文");
            }

            if (parents.Count > 0)
            {
                promoted = RetrievalByChildren.Promote(citable.Select(a => (a.Row, a.Score)).ToArray(),
                        parents)
                    .ToArray();
                trace.AddStage("retrieval_by_children", ordered.Count, promoted.Length,
                    promoted.Any(a => a.ChildCount > 1) ? "命中子块已提升为父块" : null);
            }
        }

        var rag = ragOptions.Value;
        var request = plan.Request;
        var budget = Math.Clamp(request.MaxContextChars, 500, 200_000);
        // 请求级预算优先（graph 检索节点按 FR-G.2 显式放大），为空回落全局选项；<=0 视为不限制。
        var tokenBudget = request.CitationTokenBudget ?? rag.CitationContextTokenBudget;
        var context = new StringBuilder("<knowledge_context>");
        var citations = new List<AiChatCitation>();
        var contextBlocks = new List<AiKnowledgeContextBlock>();
        var citationNo = 0;
        var contextTokens = 0L;
        var tokenTrimmed = false;
        foreach (var candidate in promoted)
        {
            var (row, score, feed) = (candidate.Row, candidate.Score, candidate.Feed);
            var index = ++citationNo;
            if (tokenBudget > 0 && citations.Count > 0
                && contextTokens + row.TokenCount > tokenBudget)
            {
                citationNo--;
                tokenTrimmed = true;
                break;
            }
            var prefix = $"[ID:{index}] 知识库：{row.KnowledgeName}；文件：{row.FileName}\n";
            var remaining = budget - context.Length;
            var feedLength = Math.Min(feed.Length, remaining - prefix.Length - 30);
            if (feedLength <= 0)
            {
                citationNo--;
                break;
            }
            var body = feed[..feedLength];
            var bodyText = row.PrefixText.Length > 0
                           && row.Content.StartsWith(row.PrefixText, StringComparison.Ordinal)
                ? row.Content[row.PrefixText.Length..]
                : row.Content;
            var snippet = bodyText.Length <= body.Length ? bodyText : bodyText[..body.Length];
            context.Append(prefix).Append(body).Append('\n');
            contextTokens += row.TokenCount;
            contextBlocks.Add(new AiKnowledgeContextBlock(citations.Count, body));
            var highlights = AiSnippetHighlighter.Compute(
                snippet, AiKnowledgeKeywordSearch.Tokenize(request.Question));
            citations.Add(new AiChatCitation(row.KnowledgeId, row.KnowledgeName, row.DocumentId,
                row.FileName, row.ChunkId, row.ChunkNo, snippet, score, row.DocumentCode,
                row.StartPosition, row.EndPosition, row.Heading, row.Page,
                row.Top, row.Left, highlights.Count == 0 ? null : highlights));
        }
        trace.AddStage("context", promoted.Length, citations.Count,
            citations.Count < promoted.Length ? (tokenTrimmed ? "token预算裁剪" : "字符预算裁剪") : null);
        if (citations.Count > 0)
        {
            context.Append("</knowledge_context>");
            AiKnowledgeMetrics.ContextTokens.Record(contextTokens);
        }
        return citations.Count == 0
            ? RetrievalResultFactory.Empty()
            : new AiKnowledgeRetrievalResult([new AiChatHistoryMessage("system", context.ToString())], citations,
                contextBlocks);
    }
}
