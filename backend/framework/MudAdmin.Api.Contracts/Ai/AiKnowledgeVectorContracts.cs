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
public sealed record AiVectorMatch(
    string Id,
    long KnowledgeId,
    long DocumentId,
    long ChunkId,
    double Score,
    string? Source = null);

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
