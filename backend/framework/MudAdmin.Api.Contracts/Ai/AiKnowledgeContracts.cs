namespace MudAdmin.Api.Contracts.Ai;

/// <summary>服务端历史与知识检索共用的最小消息结构。</summary>
public sealed record AiChatHistoryMessage(string Role, string Content);

public static class AiKnowledgeStatus
{
    public const string Enabled = "0";
    public const string Disabled = "1";
}

public static class AiKnowledgeDocumentStatus
{
    public const string Pending = "Pending";
    public const string Processing = "Processing";
    public const string Ready = "Ready";
    public const string Failed = "Failed";
}

public static class AiKnowledgeVectorSyncStatus
{
    public const string Pending = "Pending";
    public const string Syncing = "Syncing";
    public const string Synced = "Synced";
    public const string Failed = "Failed";
}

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

public sealed record AiVectorMatch(
    string Id,
    long KnowledgeId,
    long DocumentId,
    long ChunkId,
    double Score);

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

/// <summary>可插拔向量存储；M1 仅 BuiltIn，外部适配器交付前不得静默回退。</summary>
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

/// <summary>发布前校验知识引用；返回不存在或已停用的知识库主键。</summary>
public interface IAiKnowledgeCatalog
{
    Task<IReadOnlyList<long>> FindUnavailableAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default);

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
    Task<bool> IsActiveAsync(long agentVersionId, CancellationToken ct = default);

    Task<IReadOnlyList<long>> ListPublishedVersionIdsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<long>> ListActiveVersionIdsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<AiAgentVersionReference>> ListActiveVersionsAsync(CancellationToken ct = default);
}

public sealed record AiKnowledgeIndexChunk(
    int ChunkNo,
    string Content,
    int TokenCount,
    ReadOnlyMemory<float> Vector,
    int StartPosition = 0,
    int EndPosition = 0,
    string? Heading = null,
    int? Page = null,
    string? ParentContent = null);

/// <summary>索引租约；完成和失败必须携带相同 LeaseUntil，以 fencing 过期抢占者的迟到写入。</summary>
public sealed record AiKnowledgeIndexLease(
    long DocumentId,
    long KnowledgeId,
    long OssId,
    string FileName,
    string? ContentType,
    long FileSize,
    int Generation,
    int Attempts,
    DateTime LeaseUntil);

public sealed record AiKnowledgeRetrievalRequest(
    long UserId,
    long AgentId,
    long AgentVersionId,
    string Question,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    int MaxContextChars = 24_000);

public sealed record AiKnowledgeRetrievalResult(
    IReadOnlyList<AiChatHistoryMessage> ContextMessages,
    IReadOnlyList<AiChatCitation> Citations);

/// <summary>对话运行时通过 Contracts 消费知识检索，不直接引用知识模块。</summary>
public interface IKnowledgeRetriever
{
    Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default);
}

public sealed record AiKnowledgeFileContent(
    long OssId,
    string FileName,
    string? ContentType,
    Stream Content);

/// <summary>原文读取先校验当前用户能否通过已发布智能体访问该知识库。</summary>
public interface IAiKnowledgeContentReader
{
    Task<AiKnowledgeFileContent?> GetForUserAsync(long userId, bool isAdmin, long knowledgeId,
        long documentId, CancellationToken ct = default);
}
