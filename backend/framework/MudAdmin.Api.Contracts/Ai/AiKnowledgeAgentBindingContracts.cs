namespace MudAdmin.Api.Contracts.Ai;

/// <summary>知识库健康快照；用于发布体检与运行时降级判断。</summary>
public sealed record AiKnowledgeHealth(
    long KnowledgeId,
    string Name,
    bool Exists,
    bool Enabled,
    bool EmbeddingModelEnabled,
    int EmbeddingDimension,
    int DocumentCount,
    int ReadyDocumentCount,
    int FailedDocumentCount,
    int SyncingDocumentCount);

/// <summary>
/// 智能体绑定知识库的授权守卫；由知识模块实现，Application 层只依赖本端口。
/// 草稿保存、发布与回滚都必须调用，避免"能绑定但无权读取"的知识库进入版本历史。
/// </summary>
public interface IAiKnowledgeBindingAuthorizer
{
    Task EnsureCanBindAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
}

/// <summary>发布前校验知识引用；返回不存在或已停用的知识库健康快照。</summary>
public interface IAiKnowledgeCatalog
{
    /// <summary>批量读取健康快照；不存在的 ID 也会返回 <see cref="AiKnowledgeHealth.Exists"/> = false。</summary>
    Task<IReadOnlyList<AiKnowledgeHealth>> GetHealthAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default);
}

/// <summary>智能体版本知识关系的唯一写入与读取端口。</summary>
public interface IAiAgentKnowledgeStore
{
    Task EnsureSchemaAsync(CancellationToken ct = default);

    Task ReplaceAsync(long agentVersionId, IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default);

    Task<IReadOnlyList<long>> GetIdsAsync(long agentVersionId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetIdsByVersionsAsync(
        IReadOnlyCollection<long> agentVersionIds, CancellationToken ct = default);

    Task<IReadOnlyList<long>> ListPublishedKnowledgeIdsAsync(CancellationToken ct = default);

    /// <summary>
    /// 知识库引用的唯一读取口径：按目标知识库返回草稿/已发布/归档版本引用摘要。
    /// 列表、详情、引用抽屉与停用/删除/换模型校验必须共用本方法，禁止再用单一布尔或活跃版本口径。
    /// </summary>
    Task<IReadOnlyDictionary<long, AiKnowledgeReferenceSummary>> GetReferenceSummariesAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
}

public sealed record AiKnowledgeReferenceSummary(
    long KnowledgeId,
    int DraftCount,
    int PublishedCount,
    int ArchivedCount,
    IReadOnlyList<AiAgentVersionReference> PublishedReferences,
    IReadOnlyList<AiAgentVersionReference> DraftReferences,
    IReadOnlyList<AiAgentVersionReference> ArchivedReferences);

public sealed record AiAgentVersionReference(
    long AgentId,
    string AgentKey,
    string AgentName,
    long AgentVersionId,
    int VersionNo,
    string Status);

/// <summary>核心域向知识模块提供的智能体版本只读目录。</summary>
public interface IAiAgentVersionDirectory
{
    Task<IReadOnlyList<long>> ListPublishedVersionIdsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<AiAgentVersionReference>> ListActiveVersionsAsync(CancellationToken ct = default);
}
