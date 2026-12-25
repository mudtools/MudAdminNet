using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// Wiki 摘要编译：文档级一条 + 章节级若干条，统一走 <see cref="IAiKnowledgeWikiSummarizer"/> 端口。
/// 模型不可用或单条失败时不抛异常、不阻断编译：产出行保留标题，摘要/关键词置空。
/// </summary>
public sealed partial class WikiSummarizer(
    IEnumerable<IAiKnowledgeWikiSummarizer> summarizers,
    ILogger<WikiSummarizer> logger)
{
    /// <summary>单篇文档摘要内容的字符预算：超出直接截断（端口内部还有第二道预算）。</summary>
    public const int MaxContentChars = 6_000;

    /// <summary>章节级摘要的最大条数：超限的章节不再调用模型，避免长文档编译失控。</summary>
    public const int MaxSections = 24;

    public async Task<IReadOnlyList<AiKnowledgeWiki>> SummarizeAsync(long knowledgeId, long documentId,
        long ownerUserId, string documentTitle, IReadOnlyList<AiKnowledgeStructureNode> nodes,
        IReadOnlyList<AiKnowledgeCompileChunkView> chunks, bool wikiSummaryEnabled, CancellationToken ct = default)
    {
        if (!wikiSummaryEnabled)
        {
            return [];
        }

        var summarizer = summarizers.FirstOrDefault();
        if (summarizer is null)
        {
            Log.ModelUnavailable(logger);
            return [];
        }

        var contents = chunks.ToDictionary(chunk => chunk.ChunkId, chunk => chunk.Content);
        var rows = new List<AiKnowledgeWiki>
        {
            await SummarizeOneAsync(summarizer, knowledgeId, documentId, ownerUserId,
                AiKnowledgeWiki.ScopeDocument, 0, documentTitle,
                string.Concat(chunks.Select(chunk => chunk.Content)), sectionTitle: null, ct)
        };

        foreach (var node in nodes.Where(node => node.NodeType is not AiKnowledgeStructureNode.TypeRoot)
                     .Take(MaxSections))
        {
            var content = string.Concat(node.GetChunkRefs()
                .Where(contents.ContainsKey)
                .Select(id => contents[id]));
            rows.Add(await SummarizeOneAsync(summarizer, knowledgeId, documentId, ownerUserId,
                AiKnowledgeWiki.ScopeSection, node.Id, node.Title, content, node.Title, ct));
        }

        return rows;
    }

    private async Task<AiKnowledgeWiki> SummarizeOneAsync(IAiKnowledgeWikiSummarizer summarizer,
        long knowledgeId, long documentId, long ownerUserId, string scope, long refId, string title,
        string content, string? sectionTitle, CancellationToken ct)
    {
        AiKnowledgeWikiResult? result = null;
        try
        {
            result = await summarizer.SummarizeAsync(
                new AiKnowledgeWikiRequest(ownerUserId, title, Truncate(content), sectionTitle), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 端口异常按「该条降级」处理：保留标题行、摘要/关键词置空，编译整体仍完成。
            Log.WikiSummarizeFailed(logger, exception, knowledgeId, documentId, scope, refId);
        }

        return AiKnowledgeWiki.Create(knowledgeId, documentId, scope, refId, title,
            result?.Summary, SplitKeywords(result?.Keywords));
    }

    /// <summary>
    /// 端口按契约回传逗号分隔的关键词串（模型口径），这里拆成清单后落库，
    /// 使 <c>keywords_json</c> 始终是按词聚合的数组而不是单条长串。
    /// </summary>
    private static string[]? SplitKeywords(string? keywords)
    {
        if (string.IsNullOrWhiteSpace(keywords))
        {
            return null;
        }

        var items = keywords.Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Trim())
            .Where(item => item.Length > 0)
            .Take(20)
            .ToArray();
        return items.Length == 0 ? null : items;
    }

    private static string Truncate(string content)
        => content.Length <= MaxContentChars ? content : content[..MaxContentChars];

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识 Wiki 摘要端口未注册实现，本次编译不产出 Wiki 行")]
        public static partial void ModelUnavailable(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识 Wiki 摘要单条降级：knowledgeId={KnowledgeId}, documentId={DocumentId}, scope={Scope}, refId={RefId}")]
        public static partial void WikiSummarizeFailed(ILogger logger, Exception exception,
            long knowledgeId, long documentId, string scope, long refId);
    }
}
