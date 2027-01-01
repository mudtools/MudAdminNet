using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.AI.Ports;

/// <summary>
/// 会话上下文（读取侧）：<paramref name="ContextReset"/>=true 表示模型变更或超活跃窗口，调用方须<b>不带</b>历史重开上下文（并向前端下发一次性提示）。
/// <paramref name="DroppedThroughSeq"/>&gt;0：裁剪覆盖到该 seq（含更早未加载轮次）；
/// <paramref name="CachedSummary"/> 非空：库内摘要已覆盖全部裁剪内容，可直接复用（免再调 LLM）；
/// <paramref name="Dropped"/>：被裁剪轮次（仅含已加载部分，供摘要转写）。
/// 压缩来源 <paramref name="CompactionSource"/>：<see cref="AiCompactionSources.Trigger"/>（达阈值主动压缩）、
/// <see cref="AiCompactionSources.Passive"/>（未达阈值但按预算被动裁剪）、null（无裁剪）。
/// 调用方据此决定是否调摘要器与写审计。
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
/// 一次压缩审计写入：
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
/// <paramref name="IsAutomatedRun"/> 标记自动任务运行会话：同样不进入用户会话列表。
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
    string? CitationAuditJson = null,
    string ScopeKind = AiChatScopeKinds.Agent,
    long ScopeId = 0,
    string? ReasoningContent = null,
    bool IsSubAgentThread = false,
    bool IsAutomatedRun = false,
    string? ContextBreakdownJson = null);

/// <summary>
/// 一轮落库的返回：本轮 user / assistant 两行的会话内序号。
/// <para>供流式结束帧下发 <c>assistantSeq</c>，让前端能把即时反馈定位到当轮消息。</para>
/// </summary>
public sealed record AiChatTurnWriteResult(int UserSeq, int AssistantSeq);

/// <summary>
/// 反馈写入参数：仅助手行；<paramref name="ReasonTags"/> 已在命令层校验（稳定码、≤3、去重），
/// <paramref name="Comment"/> 已裁剪并限制长度；<paramref name="FeedbackTimeUtc"/> 由命令层用 TimeProvider 生成。
/// </summary>
public sealed record AiTurnFeedbackWrite(
    string Rating,
    IReadOnlyList<string> ReasonTags,
    string? Comment,
    DateTime FeedbackTimeUtc);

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
/// 上下文用量快照：按轮数/字符预算裁剪最近历史，返回保留区消息、是否裁剪标记与最近落库的分类 JSON。
/// </summary>
public sealed record AiChatUsageSnapshot(
    IReadOnlyList<AiChatHistoryMessage> RetainedMessages,
    bool Compacted,
    string? ContextBreakdownJson = null);

/// <summary>
/// AI 会话存储端口（服务端历史唯一真相；实现见 Persistence.FreeSql）：
/// 所有方法都以 <c>userId</c> 为前置过滤，查不到即视为不存在（越权与不存在同语义）。
/// <para>
/// 写方法只做 SQL，不自行开启事务；调用方的写命令默认经事务管道执行（显式退出事务的命令除外），
/// 以保证"两行 + 会话计数"原子提交。
/// </para>
/// </summary>
public interface IAiChatSessionStore
{
    /// <summary>
    /// 读取会话上下文：会话不存在返回 null；模型/智能体/发布版本变更或超活跃窗口时返回
    /// <see cref="AiChatSessionContext.ContextReset"/>=true 且消息为空；消息按时间正序，
    /// 并按 <see cref="AiChatContextSpec"/> 的轮次 / 字符 / token 三条预算裁剪（token 口径与调用方同源）。
    /// </summary>
    /// <param name="spec">身份 + 预算规格；压缩策略见 <see cref="AiChatContextSpec.Compaction"/>。</param>
    Task<AiChatSessionContext?> FindContextAsync(AiChatContextSpec spec, CancellationToken ct = default);

    /// <summary>重置上下文代际并绑定新模型/智能体版本/作用域；旧代际轮次保留但不再进入上下文与历史重放。</summary>
    Task ResetContextAsync(long userId, string sessionId, string modelKey, long? agentId,
        long? agentVersionId, string scopeKind, long scopeId, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>
    /// 追加一轮（会话不存在则创建；seq 取当前最大值 +1/+2）。
    /// 返回本轮 user/assistant 的 seq，供结束帧下发 <c>assistantSeq</c>。
    /// </summary>
    Task<AiChatTurnWriteResult> AppendTurnAsync(AiChatTurnWrite write, CancellationToken ct = default);

    /// <summary>
    /// 写入/更新一条助手轮次反馈：按 <c>userId + sessionId + seq + Role=assistant</c> 定位。
    /// 会话不存在、不属于该用户或该 seq 不是助手行时返回 false（越权与不存在同语义）。
    /// </summary>
    Task<bool> SetTurnFeedbackAsync(long userId, string sessionId, int seq, AiTurnFeedbackWrite feedback,
        CancellationToken ct = default);

    /// <summary>
    /// 清空一条助手轮次的反馈：定位条件同 <see cref="SetTurnFeedbackAsync"/>；
    /// 原本无反馈时幂等返回 true。
    /// </summary>
    Task<bool> ClearTurnFeedbackAsync(long userId, string sessionId, int seq, CancellationToken ct = default);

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

    /// <summary>
    /// 运维分页读取全站会话记录：排除子智能体链路与自动任务运行会话，
    /// 按最后活跃时刻倒序；关键词匹配标题、会话标识与归属用户的用户名 / 昵称。
    /// </summary>
    Task<PageResult<AiChatSessionOpsItem>> ListForOpsAsync(AiChatSessionOpsFilter filter,
        CancellationToken ct = default);

    /// <summary>
    /// 运维读取任意用户会话详情（越权概念不适用，权限由端点授权控制）；
    /// 带当前上下文代际轮次（按 seq 正序、最多 <paramref name="turnLimit"/> 条），会话不存在返回 null。
    /// </summary>
    Task<AiChatSessionOpsDetail?> GetForOpsAsync(string sessionId, int turnLimit,
        CancellationToken ct = default);
}
