namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 全库定位查询（<c>grep_chunks</c>）：在单库可见范围内做正则/关键词扫描，返回命中片段与位置。
/// 只读；正则长度/复杂度/超时护栏由实现侧强制，越权库直接拒绝。
/// </summary>
public sealed record AiKnowledgeGrepQuery(
    long UserId,
    long KnowledgeId,
    string Pattern,
    bool IsRegex,
    int Limit);

public sealed record AiKnowledgeGrepHit(
    long ChunkId,
    long DocumentId,
    long KnowledgeId,
    string FileName,
    string? DocumentCode,
    int ChunkNo,
    string? Heading,
    /// <summary>命中区间起点（块内字符下标，0 基）。</summary>
    int StartPosition,
    /// <summary>命中区间终点（不含）。</summary>
    int EndPosition,
    string Snippet);

/// <summary>
/// 定位结果：<see cref="Status"/> 取值 <c>ok</c> / <c>blocked</c>（参数或护栏拦截）；
/// <see cref="ScannedChunks"/> 为实际扫描的正文块数，用于判断覆盖率。
/// </summary>
public sealed record AiKnowledgeGrepResult(
    bool Compiled,
    string Status,
    string? Message,
    IReadOnlyList<AiKnowledgeGrepHit> Hits,
    int ScannedChunks);

/// <summary>
/// 元数据精筛查询（<c>search_metadata</c>）：条件键必须落在库声明 schema 内；
/// 无任何声明键可匹配时视为未应用（<see cref="AiKnowledgeMetadataSearchResult.Applied"/> = false），不放宽检索范围。
/// </summary>
public sealed record AiKnowledgeMetadataSearchQuery(
    long UserId,
    long KnowledgeId,
    AiMetadataFilter Filter,
    int Limit);

/// <summary>命中文档及其命中的元数据键值（数组以逗号连接）。</summary>
public sealed record AiKnowledgeMetadataSearchHit(
    long DocumentId,
    string FileName,
    string? DocumentCode,
    IReadOnlyDictionary<string, string> MetaFields);

public sealed record AiKnowledgeMetadataSearchResult(
    bool Applied,
    string? Message,
    IReadOnlyList<AiKnowledgeMetadataSearchHit> Documents);

/// <summary>全库正则/关键词定位端口：实现位于知识模块，工具源消费。</summary>
public interface IAiKnowledgeGrepReader
{
    Task<AiKnowledgeGrepResult> GrepAsync(AiKnowledgeGrepQuery query, CancellationToken ct = default);
}

/// <summary>元数据精筛端口：实现位于知识模块，工具源消费。</summary>
public interface IAiKnowledgeMetadataSearcher
{
    Task<AiKnowledgeMetadataSearchResult> SearchAsync(AiKnowledgeMetadataSearchQuery query,
        CancellationToken ct = default);
}
