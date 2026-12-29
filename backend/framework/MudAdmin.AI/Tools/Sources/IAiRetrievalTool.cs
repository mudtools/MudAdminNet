using Microsoft.Extensions.AI;

using MudAdmin.AI.Chat.Turns;
using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 检索类工具统一抽象：来源只做模式门控、快照裁剪与分发；每个工具只持有自身依赖并实现一次调用。
/// </summary>
internal interface IAiRetrievalTool
{
    /// <summary>工具名（AiToolCatalog），与快照名单、授权键同源。</summary>
    string ToolName { get; }

    /// <summary>构建运行期工具函数，入参名与默认值由载体方法签名决定。</summary>
    AIFunction CreateFunction(AiRetrievalToolContext context, string description);

    /// <summary>未绑定轮次时的占位函数：只承载描述符，不产生副作用。</summary>
    AIFunction CreatePlaceholder(string description);
}

/// <summary>本轮检索工具调用的公共上下文：门控放行后由各工具共享的轮次、智能体与预算。</summary>
internal sealed record AiRetrievalToolContext(
    AiTurnToolScope Scope,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    AiAgenticBudget Budget);

/// <summary>检索工具调用请求基类：一次调用共享的轮次、智能体、绑定范围与预算。</summary>
internal abstract record AiRetrievalToolCall(
    AiTurnToolScope Scope,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    AiAgenticBudget Budget);

/// <summary>语义检索调用（search_knowledge）。</summary>
internal sealed record AiSearchKnowledgeCall(
    AiTurnToolScope Scope,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    AiAgenticBudget Budget,
    string? Question,
    int? TopK,
    string? Intent)
    : AiRetrievalToolCall(Scope, AgentId, AgentVersionId, KnowledgeIds, Config, Budget);

/// <summary>分段窗口精读调用（read_chunk）。</summary>
internal sealed record AiReadChunkCall(
    AiTurnToolScope Scope,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    AiAgenticBudget Budget,
    string? DocumentId,
    IReadOnlyList<string>? AnchorChunkIds,
    int? NumberNeighbors,
    bool? Raw,
    string? Intent)
    : AiRetrievalToolCall(Scope, AgentId, AgentVersionId, KnowledgeIds, Config, Budget);

/// <summary>文档清单列举调用（list_documents）。</summary>
internal sealed record AiListDocumentsCall(
    AiTurnToolScope Scope,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    AiAgenticBudget Budget)
    : AiRetrievalToolCall(Scope, AgentId, AgentVersionId, KnowledgeIds, Config, Budget);

/// <summary>全文定位调用（grep_chunks）。</summary>
internal sealed record AiGrepChunksCall(
    AiTurnToolScope Scope,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    AiAgenticBudget Budget,
    string? KnowledgeId,
    string? Pattern,
    bool? IsRegex,
    int? Limit,
    string? Intent)
    : AiRetrievalToolCall(Scope, AgentId, AgentVersionId, KnowledgeIds, Config, Budget);

/// <summary>元数据筛选调用（search_metadata）。</summary>
internal sealed record AiMetadataFilterCall(
    AiTurnToolScope Scope,
    long AgentId,
    long AgentVersionId,
    IReadOnlyList<long> KnowledgeIds,
    AiAgentKnowledgeConfig Config,
    AiAgenticBudget Budget,
    string? KnowledgeId,
    IReadOnlyList<AiMetadataFilterCondition>? Conditions,
    string? Logic,
    int? Limit,
    string? Intent)
    : AiRetrievalToolCall(Scope, AgentId, AgentVersionId, KnowledgeIds, Config, Budget);
