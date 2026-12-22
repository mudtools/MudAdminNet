namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// Agentic 知识检索工具名（<c>search_knowledge</c> / <c>read_chunk</c> / <c>list_documents</c> /
/// <c>get_document_outline</c>）：契约层唯一真相。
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

    /// <summary>读取知识文档大纲</summary>
    public const string GetDocumentOutline = "get_document_outline";

    /// <summary>全部检索工具名（轨迹聚合与护栏匹配用，区分大小写精确匹配）</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        SearchKnowledge,
        ReadChunk,
        ListDocuments,
        GetDocumentOutline
    };
}
