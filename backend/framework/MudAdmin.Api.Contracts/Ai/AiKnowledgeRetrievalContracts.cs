namespace MudAdmin.Api.Contracts.Ai;

/// <summary>服务端历史与知识检索共用的最小消息结构。</summary>
public sealed record AiChatHistoryMessage(string Role, string Content);

public sealed record AiKnowledgeRetrievalRequest(
    long UserId,
    long AgentId,
    long AgentVersionId,
    string Question,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    int MaxContextChars = 24_000,
    /// <summary>
    /// 本次检索的引用上下文 token 预算：为空时回落到 <c>AiRagOptions.CitationContextTokenBudget</c>；
    /// 小于等于 0 表示不限制。供 graph 检索节点按节点参数放大到 30k 默认预算。
    /// </summary>
    int? CitationTokenBudget = null,
    IReadOnlyList<string>? AlternativeQueries = null,
    AiMetadataFilter? MetadataFilter = null,
    IReadOnlyList<string>? MetadataKeys = null,
    /// <summary>本次检索的判官意图（为空回退 <see cref="Question"/>）；判官仍由检索管线单点调用。</summary>
    string? JudgeIntent = null);

/// <summary>
/// 引用片段正文块：与 <see cref="AiKnowledgeRetrievalResult.Citations"/> 同序（<c>CitationIndex</c> 为 0 基），
/// 供上层按作用域白名单<b>重建上下文</b>——只删引用而保留原文会让越界内容继续进 prompt。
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

/// <summary>知识文档元数据（只读检索工具用）：仅承载定位与展示所需的最小字段。</summary>
public sealed record AiDocumentMeta(
    long DocumentId,
    long KnowledgeId,
    string FileName,
    string? DocumentCode,
    int ChunkCount,
    DateTime? IndexedAtUtc);

/// <summary>分段读取结果：含正文、所属知识库名与源位置，供工具原样回给模型（脱敏由调用方完成）。</summary>
public sealed record AiDocumentChunkReadResult(
    long ChunkId,
    long DocumentId,
    long KnowledgeId,
    string KnowledgeName,
    int ChunkNo,
    string FileName,
    string? DocumentCode,
    string Content,
    string? Heading,
    int? Page,
    int StartPosition,
    int EndPosition);

/// <summary>
/// 知识文档只读端口（Agentic 检索工具用）：列文档、读分段。
/// <para>
/// 只读、不引入新解析；权限裁决与原文读取、结构导航同口径
/// （当轮绑定集合 ∩ ReadBit ∩ 库启用 ∩ 文档 Ready），
/// 实现位于 AIKnowledge 模块，对话框架只依赖本契约。结构树导航走
/// <see cref="IKnowledgeStructureReader"/>，不复用本端口。
/// </para>
/// </summary>
public interface IAiKnowledgeDocumentReader
{
    /// <summary>列出当前用户在这些知识库中有 ReadBit 的已就绪文档；最多 <paramref name="limit"/> 条（调用方保证 ≤ 20）。</summary>
    Task<IReadOnlyList<AiDocumentMeta>> ListVisibleDocumentsAsync(long userId,
        IReadOnlyCollection<long> knowledgeIds, int limit, CancellationToken ct = default);

    /// <summary>
    /// 按锚点分段集合读取邻域窗口：各锚点按 <c>ChunkNo ± numberNeighbors</c> 展开后合并去重，
    /// 按 <c>ChunkNo</c> 升序返回（调用方按请求的锚点主键集合区分锚点与邻域分段）。
    /// 不存在、未就绪、库停用、不在当轮绑定集合内或无权限统一返回空列表（避免探测存在性）；
    /// <paramref name="allowedKnowledgeIds"/> 为智能体发布快照绑定的库集合，为空或 <paramref name="anchorChunkIds"/> 为空一律拒绝。
    /// </summary>
    Task<IReadOnlyList<AiDocumentChunkReadResult>> ReadChunksWindowAsync(long userId, long documentId,
        IReadOnlyCollection<long> anchorChunkIds, int numberNeighbors,
        IReadOnlyCollection<long>? allowedKnowledgeIds, CancellationToken ct = default);
}
