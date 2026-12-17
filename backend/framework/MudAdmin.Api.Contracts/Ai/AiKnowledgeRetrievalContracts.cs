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
    IReadOnlyList<string>? AlternativeQueries = null,
    AiMetadataFilter? MetadataFilter = null,
    IReadOnlyList<string>? MetadataKeys = null);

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
