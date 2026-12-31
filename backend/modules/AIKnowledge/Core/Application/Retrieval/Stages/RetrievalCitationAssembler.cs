using System.Text;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

public sealed class RetrievalCitationAssembler(
    IAiKnowledgeRetrievalReadStore readStore,
    IOptions<AiRagOptions> ragOptions)
{
    public async Task<CitationCandidate[]> ResolveCandidatesAsync(IReadOnlyList<AiVectorMatch> best,
        IRetrievalTraceSink trace, CancellationToken timeoutToken)
    {
        var rows = await readStore.ListReadyCitationRowsAsync(best.Select(a => a.ChunkId).ToArray(),
            timeoutToken);
        if (rows.Count == 0)
        {
            return [];
        }
        var rowMap = rows.ToDictionary(a => a.ChunkId);
        var matches = best.Where(a => rowMap.ContainsKey(a.ChunkId)).ToArray();
        var candidates = matches.Select(a => new CitationCandidate(rowMap[a.ChunkId], a.Score)).ToList();
        var rag = ragOptions.Value;

        // 零长度语义占位块：开启 filter_empty 时剔除纯向量命中，仅保留关键词命中作补充候选。
        var (kept, filteredCount) = AiKnowledgePlaceholderPolicy.FilterRecallCandidates(
            candidates, matches.ToDictionary(a => a.ChunkId), rag.FilterEmptyPlaceholderChunks);
        candidates = kept.ToList();
        for (var i = 0; i < filteredCount; i++)
        {
            AiKnowledgeMetrics.OnPlaceholderFiltered("filter_empty");
        }
        trace.AddStage("placeholder_filter", matches.Length, candidates.Count, filteredCount > 0
            ? $"filter_empty 剔除 {filteredCount} 个纯向量占位块（仅保留关键词命中）"
            : null);

        var placeholderCount = candidates.Count(a => AiKnowledgePlaceholderPolicy.IsPlaceholder(a.Row));
        if (placeholderCount > 0)
        {
            candidates = candidates
                .Select(a => AiKnowledgePlaceholderPolicy.IsPlaceholder(a.Row)
                    ? a with { Score = a.Score * AiKnowledgePlaceholderPolicy.ScorePenalty }
                    : a)
                .ToList();
        }
        trace.AddStage("placeholder_weight", candidates.Count, candidates.Count, placeholderCount > 0
            ? $"{placeholderCount} 个占位块按 ×{AiKnowledgePlaceholderPolicy.ScorePenalty:0.#} 降权"
            : null);

        var (dropped, sources) = AiKnowledgePlaceholderPolicy.ApplyShareCap(
            candidates, AiKnowledgePlaceholderPolicy.MaxShare);
        for (var i = 0; i < dropped; i++)
        {
            AiKnowledgeMetrics.OnPlaceholderFiltered("share_cap");
        }
        trace.AddStage("placeholder_cap", candidates.Count + dropped, candidates.Count, dropped > 0
            ? $"占比护栏丢弃 {dropped} 个占位块；保留来源：{sources}"
            : null);

        return candidates.ToArray();
    }

    public async Task<AiKnowledgeRetrievalResult> AssembleAsync(RetrievalPlan plan,
        IReadOnlyList<CitationCandidate> ordered, IRetrievalTraceSink trace, CancellationToken timeoutToken)
    {
        var skippedPlaceholders = ordered.Where(a => string.IsNullOrWhiteSpace(a.Row.Content)).ToArray();
        if (skippedPlaceholders.Length > 0)
        {
            // 占位来源在 trace 中可区分：优先按显式内容类别，无来源时回落类别名。
            var sources = skippedPlaceholders
                .GroupBy(a => string.IsNullOrWhiteSpace(a.Row.SemanticSource) ? a.Row.ContentKind : a.Row.SemanticSource!)
                .Select(g => $"{g.Key}×{g.Count()}");
            trace.AddStage("citation_empty_content", ordered.Count, ordered.Count - skippedPlaceholders.Length,
                $"空正文语义占位块已跳过（{string.Join("，", sources)}），不作为引用");
        }
        var citable = ordered.Where(a => !string.IsNullOrWhiteSpace(a.Row.Content)).ToArray();

        var promoted = citable
            .Select(a => new PromotedKnowledgeCandidate(a.Row, a.Score, a.Row.Content, 1, a.Row.TokenCount))
            .ToArray();
        var groupedRows = citable.Where(a => !string.IsNullOrEmpty(a.Row.ParentKey))
            .Select(a => a.Row)
            .ToArray();
        if (groupedRows.Length > 0)
        {
            IReadOnlyDictionary<(long DocumentId, string ParentKey), ParentChunkContext> parents;
            try
            {
                parents = await readStore.ListParentContentsAsync(
                    groupedRows.Select(a => a.DocumentId).Distinct().ToArray(),
                    groupedRows.Select(a => a.ParentKey!).Distinct().ToArray(), timeoutToken);
            }
            catch (Exception) when (!timeoutToken.IsCancellationRequested)
            {
                parents = new Dictionary<(long DocumentId, string ParentKey), ParentChunkContext>();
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
        // 请求级预算优先（graph 检索节点按 显式放大），为空回落全局选项；<=0 视为不限制。
        var configuredTokenBudget = request.CitationTokenBudget ?? rag.CitationContextTokenBudget;
        // 提升后喂模型的是父块全文，预算必须同时受 CitationTokenBudget 与 MaxContextTokens 双重硬约束。
        var tokenBudget = rag.MaxContextTokens > 0 && configuredTokenBudget > 0
            ? Math.Min(configuredTokenBudget, rag.MaxContextTokens)
            : configuredTokenBudget > 0
                ? configuredTokenBudget
                : rag.MaxContextTokens;
        var context = new StringBuilder("<knowledge_context>");
        var citations = new List<AiChatCitation>();
        var contextBlocks = new List<AiKnowledgeContextBlock>();
        var citationNo = 0;
        var contextTokens = 0L;
        var tokenTrimmed = false;
        var firstOversized = false;
        foreach (var candidate in promoted)
        {
            var (row, score, feed) = (candidate.Row, candidate.Score, candidate.Feed);
            var index = ++citationNo;
            // 首条保底：不因单条超限把证据清空；但超限必须留痕，禁止静默撑爆上下文。
            if (tokenBudget > 0 && citations.Count > 0
                && contextTokens + candidate.FeedTokenCount > tokenBudget)
            {
                citationNo--;
                tokenTrimmed = true;
                break;
            }

            if (tokenBudget > 0 && citations.Count == 0 && candidate.FeedTokenCount > tokenBudget)
            {
                firstOversized = true;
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
            // 与模型实际收到的 <knowledge_context> 正文严格一致：按 Feed（提升后的父块）计量。
            contextTokens += candidate.FeedTokenCount;
            contextBlocks.Add(new AiKnowledgeContextBlock(citations.Count, body));
            var highlights = AiSnippetHighlighter.Compute(
                snippet, AiKnowledgeKeywordSearch.Tokenize(request.Question));
            citations.Add(new AiChatCitation(row.KnowledgeId, row.KnowledgeName, row.DocumentId,
                row.FileName, row.ChunkId, row.ChunkNo, snippet, score, row.DocumentCode,
                row.StartPosition, row.EndPosition, row.Heading, row.Page,
                row.Top, row.Left, highlights.Count == 0 ? null : highlights));
        }
        trace.AddStage("context", promoted.Length, citations.Count,
            citations.Count < promoted.Length
                ? (tokenTrimmed ? $"token预算裁剪（{contextTokens} token）" : "字符预算裁剪")
                : firstOversized
                    ? "首条父块上下文超过 token 预算，按保底策略保留 1 条"
                    : null);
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
