namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// Agentic 知识检索工具名（<c>search_knowledge</c> / <c>read_chunk</c> / <c>list_documents</c> /
/// <c>navigate_tree</c> / <c>graph_explore</c> / <c>traverse_ontology</c> / <c>grep_chunks</c> /
/// <c>search_metadata</c>）：契约层唯一真相。
/// <para>
/// 授权目录、工具描述符、运行轨迹聚合与前端契约共用本组常量，避免各处字面量漂移导致
/// 「工具已发出但轨迹识别不到」的静默错位。
/// </para>
/// </summary>
public static class AiRetrievalToolNames
{
    /// <summary>多步检索（一轮 = 一次调用；精读/列举不计轮次）</summary>
    public const string SearchKnowledge = "search_knowledge";

    /// <summary>按分段主键精读知识正文</summary>
    public const string ReadChunk = "read_chunk";

    /// <summary>列出当前用户可见的知识文档</summary>
    public const string ListDocuments = "list_documents";

    /// <summary>结构树逐层下钻导航（原 get_document_outline 升级而来）</summary>
    public const string NavigateTree = "navigate_tree";

    /// <summary>图谱邻接遍历：从实体出发按关系做有界跳数扩展</summary>
    public const string GraphExplore = "graph_explore";

    /// <summary>本体三元组按需检索（主语-谓语-宾语）</summary>
    public const string TraverseOntology = "traverse_ontology";

    /// <summary>按正则/关键词在可见分段中全文定位</summary>
    public const string GrepChunks = "grep_chunks";

    /// <summary>按元数据 schema 结构化过滤文档/片段</summary>
    public const string SearchMetadata = "search_metadata";

    /// <summary>全部检索工具名（轨迹聚合与护栏匹配用，区分大小写精确匹配）</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        SearchKnowledge,
        ReadChunk,
        ListDocuments,
        NavigateTree,
        GraphExplore,
        TraverseOntology,
        GrepChunks,
        SearchMetadata
    };
}
