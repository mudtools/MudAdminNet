using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>图谱邻接查询：从实体出发做有界跳数遍历，超跳由实现收敛并提示。</summary>
public sealed record KnowledgeGraphQuery(
    long UserId,
    long KnowledgeId,
    string? Entity,
    string? RelationType,
    int Depth);

/// <summary>图谱实体节点；<paramref name="Aliases"/> 为抽取到的同义名，供模型换名重试。</summary>
public sealed record KnowledgeGraphEntity(
    long EntityId,
    string Name,
    string Type,
    string? Description,
    IReadOnlyList<string>? Aliases = null);

/// <summary>图谱关系边（邻接表）。</summary>
public sealed record KnowledgeGraphEdge(
    long SourceEntityId,
    long TargetEntityId,
    string RelationType,
    double Weight);

/// <summary>
/// 证据片段引用：仅含可见范围内的定位信息与摘要片段；字段齐全可直接进入检索账本，
/// 与 read_chunk 的 [ID:n] 编号口径一致。
/// </summary>
public sealed record KnowledgeGraphEvidence(
    long ChunkId,
    long DocumentId,
    long KnowledgeId,
    string KnowledgeName,
    int ChunkNo,
    string FileName,
    string? DocumentCode,
    string? Heading,
    string Snippet);

/// <summary>图谱遍历结果；<see cref="Compiled"/> 为 false 时表示该库未启用图谱或未编译。</summary>
public sealed record KnowledgeGraphExploreResult(
    bool Compiled,
    string Status,
    string? Message,
    IReadOnlyList<KnowledgeGraphEntity> Entities,
    IReadOnlyList<KnowledgeGraphEdge> Edges,
    IReadOnlyList<KnowledgeGraphEvidence> Evidence);

/// <summary>本体断言查询：三元组按需匹配，空谓词/对象表示通配。</summary>
public sealed record KnowledgeOntologyQuery(
    long UserId,
    long KnowledgeId,
    string Subject,
    string? Predicate,
    [property: JsonPropertyName("Object")] string? ObjectValue);

/// <summary>单条本体断言（主语-谓语-宾语）与证据来源。</summary>
public sealed record KnowledgeOntologyAssertion(
    string Subject,
    string Predicate,
    [property: JsonPropertyName("Object")] string ObjectValue,
    IReadOnlyList<KnowledgeGraphEvidence> Evidence);

/// <summary>本体断言查询结果。</summary>
public sealed record KnowledgeOntologyResult(
    bool Compiled,
    string Status,
    string? Message,
    IReadOnlyList<KnowledgeOntologyAssertion> Assertions);

/// <summary>
/// 知识图谱只读端口：实现位于知识模块，供图谱工具源调用；
/// 严格受可见性与数据范围约束，越权证据一律剔除。
/// </summary>
public interface IKnowledgeGraphReader
{
    Task<KnowledgeGraphExploreResult> ExploreAsync(KnowledgeGraphQuery query, CancellationToken ct = default);

    Task<KnowledgeOntologyResult> TraverseAsync(KnowledgeOntologyQuery query, CancellationToken ct = default);
}
