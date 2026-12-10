using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 会话上下文（读取侧）：<paramref name="ContextReset"/>=true 表示模型变更或超过活跃窗口，
/// 调用方必须<b>不带</b>历史重开上下文（并向前端下发一次性提示）。
/// <para>
/// 摘要压缩：<paramref name="DroppedThroughSeq"/> &gt; 0 表示裁剪掉的历史覆盖到该 seq（含更早未加载轮次）；
/// <paramref name="CachedSummary"/> 非空表示库内摘要已覆盖全部被裁剪内容，可直接复用（无需再调 LLM）；
/// <paramref name="Dropped"/> 是被裁剪轮次（仅含已加载部分，供摘要转写）。
/// </para>
/// <para>
/// 压缩来源（PRD-23 §3.2）：<paramref name="CompactionSource"/> 为
/// <see cref="AiCompactionSources.Trigger"/>（达 token 阈值主动压缩）/
/// <see cref="AiCompactionSources.Passive"/>（未达阈值但因预算被动裁剪）/ null（无裁剪）。
/// 调用方据此决定「是否调用摘要器」与「是否写审计记录」。
/// </para>
/// </summary>
public sealed record AiChatSessionContext(
    string SessionId,
    string ModelKey,
    bool ContextReset,
    IReadOnlyList<AiChatHistoryMessage> Messages,
    IReadOnlyList<AiChatHistoryMessage>? Dropped = null,
    long? DroppedThroughSeq = null,
    string? CachedSummary = null,
    string? CompactionSource = null);

/// <summary>
/// 一次压缩审计写入（<c>sys_ai_chat_compaction</c>；PRD-23 §3.2）：
/// 只追加、不改写；同一会话同一 <paramref name="ThroughSeq"/> 只落一条（幂等由存储层保证），
/// 用于「Passive 只记一次」与重试去重。
/// </summary>
public sealed record AiChatCompactionWrite(
    long UserId,
    string SessionId,
    string? ModelKey,
    long? AgentId,
    long? AgentVersionId,
    long ThroughSeq,
    string Summary,
    int DroppedTurns,
    string Source);

/// <summary>
/// 一轮对话的写入参数（用户 + 助手两行在产出后一次性写入；<paramref name="AssistantContent"/>
/// 为空时调用方不应调用写入）。<paramref name="AttachmentsJson"/> 只存元数据，绝不存字节。
/// <paramref name="ScopeKind"/>/<paramref name="ScopeId"/> 为本轮检索作用域，
/// 新建会话时写入；续聊时由存储层与既有值比对（不一致即重置上下文）。
/// <paramref name="IsSubAgentThread"/> 标记子智能体链路会话：仅运行期上下文使用，不进入用户会话列表。
/// </summary>
public sealed record AiChatTurnWrite(
    long UserId,
    string SessionId,
    string ModelKey,
    string UserContent,
    string? AttachmentsJson,
    string AssistantContent,
    string? DegradedFrom,
    int InputTokens,
    int OutputTokens,
    int DurationMs,
    DateTime NowUtc,
    long? AgentId = null,
    long? AgentVersionId = null,
    string? CitationsJson = null,
    string ScopeKind = AiChatScopeKinds.Agent,
    long ScopeId = 0,
    string? ReasoningContent = null,
    bool IsSubAgentThread = false);

/// <summary>
/// 会话用量所需的轻量头部（只读；用于解析智能体/模型预算，不加载轮次）。
/// </summary>
public sealed record AiChatSessionBrief(
    string SessionId,
    string ModelKey,
    long? AgentId,
    long? AgentVersionId,
    string ScopeKind,
    long ScopeId,
    int TurnCount,
    string? Summary,
    DateTime LastMessageAt);

/// <summary>
/// 上下文用量快照：按与 <see cref="IAiChatSessionStore.FindContextAsync"/> 相同的轮数/字符预算裁剪，
/// 返回保留区消息与被裁剪历史覆盖到的 seq；<paramref name="Compacted"/> 为 true 表示有历史被裁剪。
/// </summary>
public sealed record AiChatUsageSnapshot(
    IReadOnlyList<AiChatHistoryMessage> RetainedMessages,
    IReadOnlyList<AiChatCitation> Citations,
    bool Compacted,
    int DroppedMessages);

/// <summary>
/// AI 会话存储端口（服务端历史唯一真相；实现见 Persistence.FreeSql）：
/// 所有方法都以 <c>userId</c> 为前置过滤，查不到即视为不存在（越权与不存在同语义）。
/// <para>
/// 写方法只做 SQL，不自行开启事务；调用方必须经 <c>ITransactionalCommand</c> 管道执行，
/// 以保证"两行 + 会话计数"原子提交。
/// </para>
/// </summary>
public interface IAiChatSessionStore
{
    /// <summary>
    /// 读取会话上下文：会话不存在返回 null；模型、智能体、发布版本变更或超过活跃窗口时
    /// 返回 <see cref="AiChatSessionContext.ContextReset"/>=true 且消息为空。
    /// 消息按时间正序返回，并按 <paramref name="maxTurns"/> 条数、<paramref name="maxChars"/> 字符预算
    /// 与 <paramref name="maxTokens"/> token 预算裁剪（token 口径与调用方同源）。
    /// </summary>
    /// <param name="compaction">
    /// 压缩策略：历史 token 达到触发比时收紧到目标水位（<see cref="AiChatSessionContext.CompactionSource"/>=trigger），
    /// 否则用满额预算被动裁剪（passive）；null 表示不区分来源。
    /// </param>
    Task<AiChatSessionContext?> FindContextAsync(long userId, string sessionId, string modelKey,
        long? agentId, long? agentVersionId, DateTime nowUtc, TimeSpan idleWindow, int maxTurns, int maxChars,
        string scopeKind, long scopeId, int maxTokens = 0, AiCompactionPolicy? compaction = null,
        CancellationToken ct = default);

    /// <summary>重置上下文代际并绑定新模型/智能体版本/作用域；旧代际轮次保留但不再进入上下文与历史重放。</summary>
    Task ResetContextAsync(long userId, string sessionId, string modelKey, long? agentId,
        long? agentVersionId, string scopeKind, long scopeId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>追加一轮（会话不存在则创建；seq 取当前最大值 +1/+2）</summary>
    Task AppendTurnAsync(AiChatTurnWrite write, CancellationToken ct = default);

    /// <summary>
    /// 保存上下文摘要：摘要覆盖全部 seq &lt;= <paramref name="throughSeq"/> 的轮次。
    /// 覆盖式写入；失败由调用方告警，不影响本轮对话。
    /// </summary>
    Task SaveContextSummaryAsync(long userId, string sessionId, string summary, long throughSeq,
        CancellationToken ct = default);

    /// <summary>
    /// 回滚最后一轮：删除最后一条 user 及其后的所有行并回退轮次计数。
    /// 会话不存在返回 false；无轮次时幂等返回 true。
    /// </summary>
    Task<bool> RollbackLastTurnAsync(long userId, string sessionId, CancellationToken ct = default);

    /// <summary>删除会话（逻辑删会话 + 物理删轮次）；不存在或不属于该用户返回 false</summary>
    Task<bool> DeleteAsync(long userId, string sessionId, CancellationToken ct = default);

    /// <summary>
    /// 写入一条压缩审计：同一会话同一 <paramref name="write"/>.ThroughSeq 已存在时跳过（幂等），
    /// 保证「Passive 只记一次」与重试不重复落库。失败由调用方告警，不影响对话。
    /// </summary>
    Task AddCompactionAsync(AiChatCompactionWrite write, CancellationToken ct = default);

    /// <summary>按会话列出压缩审计（时间正序，最多 <paramref name="limit"/> 条）；会话不存在/越权返回空。</summary>
    Task<IReadOnlyList<AiChatCompactionItem>> ListCompactionsAsync(long userId, string sessionId, int limit,
        CancellationToken ct = default);

    /// <summary>分页列出当前用户的会话（按最后消息时间倒序）</summary>
    Task<PageResult<AiSessionSummaryItem>> ListAsync(long userId, int pageNum, int pageSize,
        CancellationToken ct = default);

    /// <summary>读取会话头部（不存在/越权返回 null）；只读，不触发上下文重置。</summary>
    Task<AiChatSessionBrief?> GetBriefAsync(long userId, string sessionId, CancellationToken ct = default);

    /// <summary>
    /// 上下文用量快照：按当前上下文代际取最近 <paramref name="maxTurns"/> 轮并按
    /// <paramref name="maxChars"/> 字符预算裁剪（至少保留最新一条），只读、无副作用；
    /// 会话不存在返回 null。用于展示口径，不与对话链路的 token 触发判定强耦合。
    /// </summary>
    Task<AiChatUsageSnapshot?> GetUsageSnapshotAsync(long userId, string sessionId, int maxTurns, int maxChars,
        CancellationToken ct = default);

    /// <summary>
    /// 读取会话轮次：按 seq 倒序取 <paramref name="limit"/>+1 条判断 hasMore，
    /// <paramref name="beforeSeq"/> 非空时只取更早的轮次；返回时按 seq 正序。
    /// </summary>
    Task<AiSessionTurnsResult> GetTurnsAsync(long userId, string sessionId, int? beforeSeq, int limit,
        CancellationToken ct = default);
}
