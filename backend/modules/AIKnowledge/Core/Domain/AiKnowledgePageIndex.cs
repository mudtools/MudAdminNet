using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 知识文档页面索引：按 PDF 页 / PPTX 幻灯片 / Excel 工作表 / 段落窗口生成，
/// 面向长文档快速定位；页码为 1 起的展示序号。
/// </summary>
public sealed class AiKnowledgePageIndex : AuditableEntity
{
    /// <summary>标题列宽；与 <c>ai_knowledge_page_index.title</c> 对齐。</summary>
    public const int MaxTitleLength = 512;

    /// <summary>摘要列宽；与 <c>summary</c> 对齐。</summary>
    public const int MaxSummaryLength = 1_024;

    /// <summary>锚点分段 JSON 列宽；与 <c>anchor_chunk_ids_json</c> 对齐。</summary>
    public const int MaxAnchorChunkIdsLength = 8_000;

    /// <summary>索引行主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>页码 / 幻灯片号 / 工作表序号（从 1 开始）。</summary>
    public int PageNo { get; set; }

    /// <summary>页面标题（取该页首个标题，缺省为空）。</summary>
    public string Title { get; set; } = "";

    /// <summary>页面摘要（截断正文或 Wiki 摘要）。</summary>
    public string? Summary { get; set; }

    /// <summary>该页锚点分段主键清单（JSON 数组，升序）。</summary>
    public string? AnchorChunkIdsJson { get; set; }

    /// <summary>新建页面索引行并做列宽规范化。</summary>
    public static AiKnowledgePageIndex Create(long knowledgeId, long documentId, int pageNo,
        IReadOnlyList<long>? anchorChunkIds, string? title = null, string? summary = null)
    {
        return new AiKnowledgePageIndex
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            PageNo = Math.Max(1, pageNo),
            Title = Truncate(title, MaxTitleLength),
            Summary = string.IsNullOrWhiteSpace(summary) ? null : Truncate(summary, MaxSummaryLength),
            AnchorChunkIdsJson = anchorChunkIds is { Count: > 0 }
                ? System.Text.Json.JsonSerializer.Serialize(anchorChunkIds.Distinct().Order(), JsonDefaults.Storage)
                : null
        };
    }

    /// <summary>解析锚点分段；空或非法返回空集合。</summary>
    public IReadOnlyList<long> GetAnchorChunkIds()
    {
        if (string.IsNullOrWhiteSpace(AnchorChunkIdsJson))
        {
            return [];
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<long>>(AnchorChunkIdsJson, JsonDefaults.Storage) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private static string Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) ? "" : value.Length <= maxLength ? value : value[..maxLength];
}
