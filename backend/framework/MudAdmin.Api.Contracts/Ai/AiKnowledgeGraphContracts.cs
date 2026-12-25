using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>抽取输入片段：编译期按 chunk 原样投喂，<paramref name="Heading"/> 提供章节上下文。</summary>
public sealed record AiKnowledgeExtractionChunk(
    long ChunkId,
    int ChunkNo,
    string? Heading,
    string Content);

/// <summary>
/// 实体关系抽取请求；<paramref name="MaxEntities"/> / <paramref name="MaxRelations"/> 为防爆上限，
/// 由实现自行截断，调用方不重复裁剪。
/// </summary>
public sealed record AiKnowledgeEntityRelationRequest(
    long OwnerUserId,
    string Title,
    IReadOnlyList<AiKnowledgeExtractionChunk> Chunks,
    int MaxEntities,
    int MaxRelations);

/// <summary>抽取到的实体；归一化与去重由模块侧完成，这里保留原始名与别名。</summary>
public sealed record AiKnowledgeExtractedEntity(
    string Name,
    string Type,
    IReadOnlyList<string> Aliases,
    string? Description,
    IReadOnlyList<long> EvidenceChunkIds);

/// <summary>
/// 抽取到的关系：源/目标用实体名引用（附类型便于同名消歧），
/// 模块侧按 <c>(normalized_name, type)</c> 绑定到实体行。
/// </summary>
public sealed record AiKnowledgeExtractedRelation(
    string SourceName,
    string SourceType,
    string TargetName,
    string TargetType,
    string RelationType,
    double Weight,
    IReadOnlyList<long> EvidenceChunkIds);

/// <summary>实体关系抽取结果；<paramref name="Note"/> 记录降级原因，失败不抛业务异常。</summary>
public sealed record AiKnowledgeEntityRelationResult(
    IReadOnlyList<AiKnowledgeExtractedEntity> Entities,
    IReadOnlyList<AiKnowledgeExtractedRelation> Relations,
    string? Note);

/// <summary>
/// 编译期实体关系抽取端口：实现由 <c>MudAdmin.AI</c> 提供并注册进执行端最小装配；
/// 无论成功与否都不抛业务异常，失败返回空集合与注记，编译继续走文本检索。
/// </summary>
public interface IAiKnowledgeEntityRelationExtractor
{
    Task<AiKnowledgeEntityRelationResult> ExtractAsync(AiKnowledgeEntityRelationRequest request,
        CancellationToken ct = default);
}

/// <summary>本体断言抽取请求。</summary>
public sealed record AiKnowledgeOntologyRequest(
    long OwnerUserId,
    string Title,
    IReadOnlyList<AiKnowledgeExtractionChunk> Chunks);

/// <summary>单条本体断言（主语-谓语-宾语）及其证据分段。</summary>
public sealed record AiKnowledgeExtractedAssertion(
    string Subject,
    string Predicate,
    [property: JsonPropertyName("Object")] string ObjectValue,
    IReadOnlyList<long> EvidenceChunkIds);

/// <summary>本体断言抽取结果；<paramref name="Note"/> 记录降级原因，失败不抛业务异常。</summary>
public sealed record AiKnowledgeOntologyResult(
    IReadOnlyList<AiKnowledgeExtractedAssertion> Assertions,
    string? Note);

/// <summary>
/// 编译期本体断言抽取端口：实现由 <c>MudAdmin.AI</c> 提供并注册进执行端最小装配；
/// 无论成功与否都不抛业务异常，失败返回空集合与注记，编译继续。
/// </summary>
public interface IAiKnowledgeOntologyExtractor
{
    Task<AiKnowledgeOntologyResult> ExtractAsync(AiKnowledgeOntologyRequest request,
        CancellationToken ct = default);
}
