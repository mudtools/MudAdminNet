using System.Text.Json.Serialization;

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

    /// <summary>用户主动取消索引（终态）；可重新索引。取消中的过渡态由 <c>Processing + CancelRequested</c> 派生。</summary>
    public const string Cancelled = "Cancelled";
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

/// <summary>
/// 命中高亮区间（UTF-16 下标，<c>[Start, End)</c>），相对展示用 snippet。
/// <para>
/// 单一实现约束（PRD-25 §4.6.1）：区间由后端按检索词计算并合并去重，前端只渲染；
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

public sealed record AiKnowledgeIndexChunk(
    int ChunkNo,
    string Content,
    int TokenCount,
    ReadOnlyMemory<float> Vector,
    int StartPosition = 0,
    int EndPosition = 0,
    string? Heading = null,
    int? Page = null,
    double? Top = null,
    double? Left = null,
    string? ParentKey = null,
    bool IsVisible = true,
    string PrefixText = "",
    string? Keywords = null,
    string? Questions = null,
    /// <summary>语义来源标记；仅诊断用，正文为空时必须非空（docs/需求说明-06-AI知识库.md §4.1.3）。</summary>
    string? SemanticSource = null,
    /// <summary>区域视觉描述原文；供预览/排障展示，<b>不作为可引用正文</b>。</summary>
    string? SemanticDescription = null,
    /// <summary>块级摘要（PRD-25 §4.2.3）：进向量拼接与关键词通道，不作为可引用正文。</summary>
    string? Summary = null);

/// <summary>
/// 索引期分块增强（关键词/问题抽取）端口：知识模块只依赖本契约，
/// 实现由 <c>MudAdmin.Ai</c> 提供并注册到执行端最小装配，保证 JobWorker 也能解析。
/// </summary>
public interface IAiKnowledgeChunkEnhancer
{
    /// <summary>
    /// 批量增强分块；返回结果与 <see cref="AiKnowledgeChunkEnhanceRequest.Contents"/> 同序。
    /// 无论成功与否都不抛业务异常：失败/超时/预算耗尽的块字段为空，并可带文档级注记。
    /// </summary>
    Task<AiKnowledgeChunkEnhanceResult> EnhanceAsync(AiKnowledgeChunkEnhanceRequest request,
        CancellationToken ct = default);
}

/// <summary>分块增强请求；<see cref="MaxBlocks"/> 为本次最多增强的块数（预算上限）。</summary>
public sealed record AiKnowledgeChunkEnhanceRequest(
    IReadOnlyList<string> Contents,
    long OwnerUserId,
    int MaxBlocks,
    bool? AutoQuestions = null,
    /// <summary>摘要开关覆盖；null 时取 <c>Ai:Rag:AutoSummary</c>（PRD-25 §4.2.3）。</summary>
    bool? AutoSummary = null);

/// <summary>单个分块的增强结果；字段为空表示该块未产出或未增强。</summary>
public sealed record AiKnowledgeChunkEnhancement(string? Keywords, string? Questions, string? Summary = null);

/// <summary>分块增强结果（与请求同序）与文档级注记（失败/预算耗尽等）。</summary>
public sealed record AiKnowledgeChunkEnhanceResult(
    IReadOnlyList<AiKnowledgeChunkEnhancement> Items,
    string? Note = null);

/// <summary>文档元数据字段声明（库级 schema）；<see cref="Enum"/> 非空时作为严格取值白名单。</summary>
/// <param name="Important">标记为重要标签：检索期 rank feature 用该字段值匹配问题并加权。</param>
public sealed record AiMetadataField(
    string Key,
    string? Type = null,
    string? Description = null,
    IReadOnlyList<string>? Enum = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Important = false);

/// <summary>
/// 索引期文档元数据抽取端口：按库级 schema 调用 LLM，输出仅含声明键的 JSON 对象。
/// 实现不得抛业务异常，失败返回空字段并附文档级注记。
/// </summary>
public interface IAiMetadataExtractor
{
    Task<AiMetadataExtractionResult> ExtractAsync(AiMetadataExtractionRequest request,
        CancellationToken ct = default);
}

/// <param name="Schema">库级声明的字段集合（空集合表示未启用抽取）。</param>
/// <param name="Content">文档正文（实现内部按字符预算截断）。</param>
public sealed record AiMetadataExtractionRequest(
    IReadOnlyList<AiMetadataField> Schema,
    string Content,
    long OwnerUserId);

/// <param name="FieldsJson">仅含声明键的 JSON 对象；空对象或 null 表示未抽到任何字段。</param>
public sealed record AiMetadataExtractionResult(
    string? FieldsJson,
    string? Note = null);

/// <summary>元数据过滤操作符。</summary>
public static class AiMetadataOperators
{
    public const string Contains = "contains";
    public const string NotContains = "not contains";
    public const string In = "in";
    public const string NotIn = "not in";
    public const string StartsWith = "start with";
    public const string EndsWith = "end with";
    public const string Empty = "empty";
    public const string NotEmpty = "not empty";
    public const string Equal = "=";
    public const string NotEqual = "≠";
    public const string GreaterThan = ">";
    public const string LessThan = "<";
    public const string GreaterOrEqual = "≥";
    public const string LessOrEqual = "≤";

    /// <summary>把常见别名归一化为上表之一；未知值返回 null（调用方按不匹配处理）。</summary>
    public static string? Normalize(string? op)
    {
        var value = op?.Trim().ToLowerInvariant();
        return value switch
        {
            "contains" => Contains,
            "not contains" or "not_contains" => NotContains,
            "in" => In,
            "not in" or "not_in" => NotIn,
            "start with" or "starts with" or "start_with" => StartsWith,
            "end with" or "ends with" or "end_with" => EndsWith,
            "empty" => Empty,
            "not empty" or "not_empty" => NotEmpty,
            "=" or "==" or "is" => Equal,
            "!=" or "≠" or "not is" => NotEqual,
            ">" => GreaterThan,
            "<" => LessThan,
            ">=" or "≥" => GreaterOrEqual,
            "<=" or "≤" => LessOrEqual,
            _ => null,
        };
    }
}

/// <summary>单条元数据过滤条件；<see cref="Value"/> 为逗号分隔字符串（in/not in 按项拆分）。</summary>
public sealed record AiMetadataFilterCondition(string Key, string Op, string? Value = null);

/// <summary>
/// 元数据过滤组：<see cref="Logic"/> 为 <c>and</c>（默认）或 <c>or</c>。
/// 只收窄可见性范围内的文档，绝不放宽权限或知识库范围。
/// </summary>
public sealed record AiMetadataFilter(
    IReadOnlyList<AiMetadataFilterCondition> Conditions,
    string Logic = "and");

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
    int MaxContextChars = 24_000,
    IReadOnlyList<string>? AlternativeQueries = null,
    AiMetadataFilter? MetadataFilter = null,
    IReadOnlyList<string>? MetadataKeys = null);

/// <summary>
/// 引用片段正文块：与 <see cref="AiKnowledgeRetrievalResult.Citations"/> 同序（<c>CitationIndex</c> 为 0 基），
/// 供上层按作用域白名单<b>重建上下文</b>——只删引用而保留原文会让越界内容继续进 prompt（BUG-06）。
/// </summary>
public sealed record AiKnowledgeContextBlock(int CitationIndex, string Body);

public sealed record AiKnowledgeRetrievalResult(
    IReadOnlyList<AiChatHistoryMessage> ContextMessages,
    IReadOnlyList<AiChatCitation> Citations,
    IReadOnlyList<AiKnowledgeContextBlock>? ContextBlocks = null);

/// <summary>对话运行时通过 Contracts 消费知识检索，不直接引用知识模块。</summary>
public interface IKnowledgeRetriever
{
    Task<AiKnowledgeRetrievalResult> RetrieveAsync(AiKnowledgeRetrievalRequest request,
        CancellationToken ct = default);
}

/// <summary>会话检索作用域类型（写入会话表与流式帧的稳定小写码）。</summary>
public static class AiChatScopeKinds
{
    /// <summary>智能体作用域：知识集合取自发布快照</summary>
    public const string Agent = "agent";

    /// <summary>知识库作用域：知识集合恒为该单库</summary>
    public const string Knowledge = "knowledge";
}

/// <summary>
/// 服务端构造的检索作用域。<see cref="KnowledgeIds"/> 对 <see cref="AiChatScopeKinds.Knowledge"/> 恒为单元素，
/// 这是「不可自选知识集合」的物理保证——入参只有一个库 ID，客户端无法提交集合。
/// <para>
/// <see cref="IsDegraded"/> 表示库仍存在且用户可读，但已停用：本轮按无命中回复，
/// 调用方不得据此中断会话（库重新启用后下一轮自动恢复）。
/// </para>
/// </summary>
public sealed record AiChatScope(
    string Kind,
    long ScopeId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    bool IsDegraded = false,
    string? Name = null);

/// <summary>
/// 知识库作用域解析端口：由知识库模块实现，对话框架只依赖本契约。
/// 库不存在或当前用户无读取权限时抛 <see cref="AiChatException"/>（<c>scope_unavailable</c>），
/// 两者同文案，避免探测存在性。
/// </summary>
public interface IKnowledgeScopeResolver
{
    Task<AiChatScope> ResolveAsync(long knowledgeBaseId, CancellationToken ct = default);
}

public sealed record AiKnowledgeFileContent(
    long OssId,
    string FileName,
    string? ContentType,
    Stream Content);

/// <summary>
/// 原文读取。<c>requirePublishedReference</c> 为 true 时要求目标知识库已被已发布智能体引用
/// （业务端 / APP 语义）；治理端（管理后台）传 false，仅按 ReadBit、库启用、文档就绪与
/// 导入文档的源下载权裁决，使管理员可下载自己知识库中尚未被引用的直传文档。
/// </summary>
public interface IAiKnowledgeContentReader
{
    Task<AiKnowledgeFileContent?> GetForUserAsync(long userId, bool requirePublishedReference, long knowledgeId,
        long documentId, CancellationToken ct = default);
}
