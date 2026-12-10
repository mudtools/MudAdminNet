namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 记忆向量双通道（PRD-23 §3.4）：关系库关键词通道与向量通道并行、RRF 融合。
/// <para>
/// 单集合 <c>{Ai:VectorStore:CollectionPrefix}_memory</c>，以 payload <c>user_id</c>/<c>agent_id</c> 过滤，
/// 禁止按用户拆集合（集合数随用户线性膨胀，且 PgVector 无法对 payload 高效过滤）。
/// </para>
/// </summary>
public interface IAiMemoryVectorStore
{
    /// <summary>提供商标识（BuiltIn/Qdrant/PgVector）</summary>
    string Provider { get; }

    /// <summary>确保记忆集合存在（维度为当前 Embedding 模型维度）。</summary>
    Task EnsureCollectionAsync(int dimension, CancellationToken ct = default);

    /// <summary>写入/更新记忆向量（点 ID 稳定，重复写入覆盖）。</summary>
    Task UpsertAsync(IReadOnlyList<AiMemoryVectorRecord> records, CancellationToken ct = default);

    /// <summary>按点 ID 删除记忆向量（逻辑删除/过期清理用）。</summary>
    Task DeleteAsync(IReadOnlyList<string> pointIds, CancellationToken ct = default);

    /// <summary>按「用户 + 智能体（含全局）」过滤的向量检索。</summary>
    Task<IReadOnlyList<AiMemoryVectorMatch>> SearchAsync(ReadOnlyMemory<float> query, int topK,
        AiMemoryVectorFilter filter, CancellationToken ct = default);
}

/// <summary>记忆向量记录：<c>MemoryId</c> 为关系库主键，用于 RRF 融合回捞正文。</summary>
public sealed record AiMemoryVectorRecord(
    string PointId,
    long MemoryId,
    long UserId,
    long? AgentId,
    ReadOnlyMemory<float> Vector);

/// <summary>记忆向量过滤：必属用户；<paramref name="AgentId"/> 为空表示只取全局记忆。</summary>
public sealed record AiMemoryVectorFilter(long UserId, long? AgentId);

/// <summary>记忆向量命中：<paramref name="Score"/> 为提供方原始相似度（仅用于排序展示，不参与 RRF）。</summary>
public sealed record AiMemoryVectorMatch(long MemoryId, double Score);

/// <summary>记忆向量通道的稳定标识：集合名与点 ID 的唯一口径。</summary>
public static class AiMemoryVectorKeys
{
    public const string PointPrefix = "mem_";

    /// <summary>记忆集合名：<c>{CollectionPrefix}_memory</c>。</summary>
    public static string CollectionName(string collectionPrefix)
        => $"{collectionPrefix}_memory";

    /// <summary>点 ID：按关系库主键稳定生成，重复写入即覆盖。</summary>
    public static string PointId(long memoryId) => $"{PointPrefix}{memoryId}";
}
