using System.Linq.Expressions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>
/// 图谱实体原始行：一篇文档一行；跨文档同名同类型由读取层聚合并集（别名、描述取并/最长）。
/// </summary>
public sealed record AiKnowledgeGraphEntityRow(
    long Id,
    long DocumentId,
    string Name,
    string Type,
    string? Description,
    IReadOnlyList<string> Aliases);

/// <summary>
/// 图谱边原始行：端点信息随边一并带回，读取层据此做跨文档聚合遍历，无需二次回查端点。
/// </summary>
public sealed record AiKnowledgeGraphEdgeRow(
    long SourceEntityId,
    string SourceName,
    string SourceNormalizedName,
    string SourceType,
    long TargetEntityId,
    string TargetName,
    string TargetNormalizedName,
    string TargetType,
    string RelationType,
    double Weight,
    IReadOnlyList<long> EvidenceChunkIds);

/// <summary>本体断言原始行：谓词在抽取时已归一化。</summary>
public sealed record AiKnowledgeGraphAssertionRow(
    string Subject,
    string Predicate,
    string ObjectValue,
    IReadOnlyList<long> EvidenceChunkIds);

/// <summary>
/// 证据片段行：字段齐全可直接进入检索账本，与 read_chunk 的 [ID:n] 口径一致。
/// </summary>
public sealed record AiKnowledgeGraphEvidenceRow(
    long ChunkId,
    long DocumentId,
    int ChunkNo,
    string Content,
    string? Heading,
    string FileName,
    string? DocumentCode,
    string KnowledgeName);

/// <summary>
/// 证据批次：<see cref="RemovedCount"/> 为命中但被可见性、文档状态或正文护栏剔除的条数，
/// 只进可观测指标，不返回给调用方（不泄露存在性）。
/// </summary>
public sealed record AiKnowledgeGraphEvidenceBatch(
    IReadOnlyList<AiKnowledgeGraphEvidenceRow> Rows,
    int RemovedCount);

/// <summary>
/// 图谱产物持久化只读端口：摘要统计、邻接遍历数据、断言与证据加载。
/// 写入侧由编译底座负责；本端口只读，越权剔除在证据加载处完成。
/// </summary>
public interface IAiKnowledgeGraphQueryStore
{
    /// <summary>库级图谱摘要：产物规模与抽取降级概况。</summary>
    Task<AiKnowledgeGraphSummaryVo> LoadSummaryAsync(long knowledgeId, bool graphEnabled, bool ontologyEnabled,
        CancellationToken ct = default);

    /// <summary>
    /// 列出实体行（按主键升序）；<paramref name="normalizedName"/> 非空时精确匹配归一化名称。
    /// 单次条数受 <paramref name="limit"/> 约束，由调用方按工具护栏传入。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeGraphEntityRow>> ListEntitiesAsync(long knowledgeId, string? normalizedName,
        int limit, CancellationToken ct = default);

    /// <summary>
    /// 列出至少一端命中给定归一化实体名集合的边（无向过滤），可选关系类型；
    /// 用于从起点实体出发、按跳数逐步扩大的邻接遍历。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeGraphEdgeRow>> ListEdgesAsync(long knowledgeId,
        IReadOnlyCollection<string> normalizedNames, string? relationType, int limit,
        CancellationToken ct = default);

    /// <summary>列出本体断言（按主键升序），单次条数受 <paramref name="limit"/> 约束。</summary>
    Task<IReadOnlyList<AiKnowledgeGraphAssertionRow>> ListAssertionsAsync(long knowledgeId, int limit,
        CancellationToken ct = default);

    /// <summary>
    /// 加载证据片段正文：仅返回可见库内、文档已就绪、分段可见且正文非空的命中行；
    /// 其余计入 <see cref="AiKnowledgeGraphEvidenceBatch.RemovedCount"/>。
    /// <paramref name="visibility"/> 由守卫构造，经下推表达式组装为 EXISTS 条件。
    /// </summary>
    Task<AiKnowledgeGraphEvidenceBatch> LoadEvidenceAsync(long knowledgeId, IReadOnlyCollection<long> chunkIds,
        Expression<Func<AiKnowledgeBase, bool>> visibility, CancellationToken ct = default);
}
