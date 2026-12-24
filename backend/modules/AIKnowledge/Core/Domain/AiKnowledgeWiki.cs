using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 知识 Wiki 摘要：文档级与章节级摘要 + 关键词，供概览、导航提示与结构树节点摘要复用。
/// </summary>
public sealed class AiKnowledgeWiki : AuditableEntity
{
    /// <summary>标题列宽；与 <c>ai_knowledge_wiki.title</c> 对齐。</summary>
    public const int MaxTitleLength = 512;

    /// <summary>摘要列宽；与 <c>summary</c> 对齐。</summary>
    public const int MaxSummaryLength = 2_048;

    /// <summary>关键词 JSON 列宽；与 <c>keywords_json</c> 对齐。</summary>
    public const int MaxKeywordsLength = 1_024;

    /// <summary>作用域列宽（document/section）；与 <c>scope</c> 对齐。</summary>
    public const int MaxScopeLength = 16;

    /// <summary>作用域：整篇文档。</summary>
    public const string ScopeDocument = "document";

    /// <summary>作用域：章节。</summary>
    public const string ScopeSection = "section";

    /// <summary>Wiki 行主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>作用域（document/section）。</summary>
    public string Scope { get; set; } = ScopeDocument;

    /// <summary>作用域引用：文档级为 0，章节级为结构节点主键。</summary>
    public long RefId { get; set; }

    /// <summary>标题（文档名或章节标题）。</summary>
    public string Title { get; set; } = "";

    /// <summary>摘要文本。</summary>
    public string? Summary { get; set; }

    /// <summary>关键词清单（JSON 数组）。</summary>
    public string? KeywordsJson { get; set; }

    /// <summary>新建 Wiki 行并做列宽规范化。</summary>
    public static AiKnowledgeWiki Create(long knowledgeId, long documentId, string scope, long refId,
        string title, string? summary, IReadOnlyList<string>? keywords)
    {
        return new AiKnowledgeWiki
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            Scope = scope,
            RefId = Math.Max(0, refId),
            Title = Truncate(title, MaxTitleLength),
            Summary = string.IsNullOrWhiteSpace(summary) ? null : Truncate(summary, MaxSummaryLength),
            KeywordsJson = keywords is { Count: > 0 }
                ? System.Text.Json.JsonSerializer.Serialize(keywords.Where(item => !string.IsNullOrWhiteSpace(item))
                    .Select(item => item.Trim()).Distinct().Take(20).ToArray(), JsonDefaults.Storage)
                : null
        };
    }

    /// <summary>解析关键词；空或非法返回空集合。</summary>
    public IReadOnlyList<string> GetKeywords()
    {
        if (string.IsNullOrWhiteSpace(KeywordsJson))
        {
            return [];
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<string>>(KeywordsJson, JsonDefaults.Storage) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];
}
