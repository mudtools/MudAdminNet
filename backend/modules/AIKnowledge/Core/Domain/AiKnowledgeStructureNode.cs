using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 知识文档结构树节点：一棵树归属一个 (knowledge_id, document_id)，
/// 由标题层级与版面段落构建；无标题文档退化为单层。
/// </summary>
public sealed class AiKnowledgeStructureNode : AuditableEntity
{
    /// <summary>标题列宽；与 <c>ai_knowledge_structure_node.title</c> 对齐。</summary>
    public const int MaxTitleLength = 512;

    /// <summary>路径列宽（如 <c>1.2.3</c>）；与 <c>path</c> 对齐。</summary>
    public const int MaxPathLength = 256;

    /// <summary>摘要列宽；与 <c>summary</c> 对齐。</summary>
    public const int MaxSummaryLength = 1_024;

    /// <summary>节点类型列宽；与 <c>node_type</c> 对齐。</summary>
    public const int MaxNodeTypeLength = 16;

    /// <summary>分段引用 JSON 列宽；与 <c>chunk_refs_json</c> 对齐。</summary>
    public const int MaxChunkRefsLength = 8_000;

    /// <summary>树类别列宽；与 <c>tree_kind</c> 对齐。</summary>
    public const int MaxTreeKindLength = 16;

    /// <summary>结构树类别：主结构树，导航检索默认读取。</summary>
    public const string TreeKindStructural = "structural";

    /// <summary>树类别：RAPTOR 语义树（P2 变体，与主结构树隔离）。</summary>
    public const string TreeKindRaptor = "raptor";

    /// <summary>节点类型：根。</summary>
    public const string TypeRoot = "root";

    /// <summary>节点类型：章。</summary>
    public const string TypeSection = "section";

    /// <summary>节点类型：节。</summary>
    public const string TypeSubsection = "subsection";

    /// <summary>节点类型：段落。</summary>
    public const string TypeParagraph = "paragraph";

    /// <summary>节点类型：页（仅页码边界落点）。</summary>
    public const string TypePage = "page";

    /// <summary>分段主键。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>父节点主键；根节点为 <c>null</c>。</summary>
    public long? ParentId { get; set; }

    /// <summary>节点类型（见类型常量）。</summary>
    public string NodeType { get; set; } = TypeRoot;

    /// <summary>节点标题；无标题时取首段截断文本。</summary>
    public string Title { get; set; } = "";

    /// <summary>层级（根为 0，逐层递增）。</summary>
    public int Level { get; set; }

    /// <summary>同级顺序号（从 1 开始）。</summary>
    public int OrderNo { get; set; }

    /// <summary>结构路径（点分序号），导航下钻按它定位。</summary>
    public string Path { get; set; } = "";

    /// <summary>页码（PDF/PPTX 场景有值）。</summary>
    public int? PageNo { get; set; }

    /// <summary>该节点覆盖的分段主键清单（JSON 数组，升序）。</summary>
    public string? ChunkRefsJson { get; set; }

    /// <summary>节点摘要（Wiki 章节摘要优先，缺省为空）。</summary>
    public string? Summary { get; set; }

    /// <summary>树类别：structural 主结构树 / raptor 语义树；默认 structural。</summary>
    public string TreeKind { get; set; } = TreeKindStructural;

    /// <summary>新建结构节点并做列宽规范化。</summary>
    public static AiKnowledgeStructureNode Create(long knowledgeId, long documentId, long? parentId,
        string nodeType, string title, int level, int orderNo, string path, int? pageNo,
        IReadOnlyList<long>? chunkRefs = null, string? summary = null,
        string treeKind = TreeKindStructural)
    {
        return new AiKnowledgeStructureNode
        {
            KnowledgeId = knowledgeId,
            DocumentId = documentId,
            ParentId = parentId,
            NodeType = nodeType,
            Title = Truncate(title, MaxTitleLength),
            Level = Math.Max(0, level),
            OrderNo = Math.Max(1, orderNo),
            Path = Truncate(path, MaxPathLength),
            PageNo = pageNo,
            ChunkRefsJson = chunkRefs is { Count: > 0 }
                ? System.Text.Json.JsonSerializer.Serialize(chunkRefs.Distinct().Order(), JsonDefaults.Storage)
                : null,
            Summary = string.IsNullOrWhiteSpace(summary) ? null : Truncate(summary, MaxSummaryLength),
            TreeKind = string.IsNullOrWhiteSpace(treeKind) ? TreeKindStructural : Truncate(treeKind, MaxTreeKindLength)
        };
    }

    /// <summary>
    /// 回填分段引用：构建期先按文档顺序累积、最后一次性写入，口径与 <see cref="Create"/> 完全一致。
    /// </summary>
    public void SetChunkRefs(IReadOnlyList<long> chunkRefs)
    {
        ChunkRefsJson = chunkRefs is { Count: > 0 }
            ? System.Text.Json.JsonSerializer.Serialize(chunkRefs.Distinct().Order(), JsonDefaults.Storage)
            : null;
    }

    /// <summary>解析分段引用；空或非法返回空集合。</summary>
    public IReadOnlyList<long> GetChunkRefs()
    {
        if (string.IsNullOrWhiteSpace(ChunkRefsJson))
        {
            return [];
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<long>>(ChunkRefsJson, JsonDefaults.Storage) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];
}
