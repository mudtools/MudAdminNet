namespace MudAdmin.Api.Contracts.Ai;

public sealed record AiVectorCollectionSpec(string Name, int Dimension, string Distance = "Cosine");

public sealed record AiVectorRecord(
    string Id,
    long KnowledgeId,
    long DocumentId,
    long ChunkId,
    int IndexGeneration,
    ReadOnlyMemory<float> Vector);

public sealed record AiVectorFilter(
    IReadOnlyCollection<long> KnowledgeIds,
    IReadOnlyCollection<long>? DocumentIds = null,
    IReadOnlyDictionary<long, int>? DocumentGenerations = null);

/// <summary>
/// 命中高亮区间（UTF-16 下标，<c>[Start, End)</c>），相对展示用 snippet。
/// <para>
/// 单一实现约束：区间由后端按检索词计算并合并去重，前端只渲染；
/// 无原文权限时区间基于脱敏后片段计算。
/// </para>
/// </summary>
public readonly record struct AiHighlightRange(int Start, int End);

/// <param name="Source">命中来源（关键词通道为 <c>keyword_content</c>/<c>keyword_keyword</c>/<c>keyword_question</c>；向量为 null）。</param>
/// <param name="KeywordHit">是否同时被关键词通道命中：融合按 ChunkId 去重后保留该事实，供占位块过滤判定使用。</param>
public sealed record AiVectorMatch(
    string Id,
    long KnowledgeId,
    long DocumentId,
    long ChunkId,
    double Score,
    string? Source = null,
    bool KeywordHit = false);

public sealed record AiVectorTargetSnapshot(
    long TargetId,
    long KnowledgeId,
    long DocumentId,
    int Generation,
    int Attempts,
    string Provider,
    string Collection,
    int Dimension,
    string EmbeddingModelKey);

/// <summary>按索引时冻结的 target 快照解析向量提供程序，禁止运行时静默换库。</summary>
public interface IAiVectorStoreResolver
{
    Task<IVectorStore> ResolveAsync(AiVectorTargetSnapshot target, CancellationToken ct = default);
}

/// <summary>
/// 向量索引形态快照：实际生效的索引类型与跳过原因。用于治理端发现「维度超限导致精确扫描」这类静默性能退化。
/// </summary>
/// <param name="Collection">集合名（对应一个知识库的向量表）。</param>
/// <param name="Dimension">该集合的向量维度。</param>
/// <param name="IndexType">实际索引类型：<c>hnsw</c> / <c>exact</c>（无索引，精确扫描）/ <c>scan</c>（内置库流式扫描）/ <c>n/a</c>。</param>
/// <param name="SkippedReason">未使用近似索引的原因；已用近似索引时为 <c>null</c>。</param>
public sealed record AiVectorIndexInfo(
    string Collection,
    int Dimension,
    string IndexType,
    string? SkippedReason);

/// <summary>
/// 可选端口：报告某集合实际建立的向量索引形态。未实现时治理端按配置推断，不虚构运行期状态。
/// </summary>
public interface IVectorIndexInspector
{
    Task<AiVectorIndexInfo> DescribeAsync(string collection, int dimension, CancellationToken ct = default);
}

/// <summary>可插拔向量存储；当前仅内置，外部适配器交付前不得静默回退。</summary>
public interface IVectorStore
{
    string Provider { get; }

    Task EnsureCollectionAsync(AiVectorCollectionSpec collection, CancellationToken ct = default);

    Task UpsertAsync(string collection, IReadOnlyList<AiVectorRecord> records, CancellationToken ct = default);

    Task DeleteAsync(string collection, IReadOnlyList<string> ids, CancellationToken ct = default);

    Task DeleteByFilterAsync(string collection, AiVectorFilter filter, CancellationToken ct = default);

    Task<IReadOnlyList<AiVectorMatch>> SearchAsync(
        string collection,
        ReadOnlyMemory<float> query,
        int topK,
        AiVectorFilter filter,
        CancellationToken ct = default);

    Task<bool> IsHealthyAsync(CancellationToken ct = default);
}
