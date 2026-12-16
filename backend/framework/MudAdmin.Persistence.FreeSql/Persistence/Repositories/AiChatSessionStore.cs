using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 会话存储（docs/需求说明-05-AI.md）：
/// 服务端历史是唯一真相；所有读写都以 <c>user_id + session_id</c> 为前置条件，
/// 越权与不存在同语义（返回 null/false）。
/// <para>
/// 本类只做 SQL，<b>不</b>开启事务：多表写由调用方的 <c>ITransactionalCommand</c> 管道统一提交，
/// 保证"user + assistant + 会话计数"原子生效。
/// </para>
/// </summary>
public sealed class AiChatSessionStore(IFreeSql fsql, IAiTokenCounter? tokenCounter = null) : IAiChatSessionStore
{
    /// <summary>会话列表单页上限（防止前端一次拉全表）</summary>
    private const int MaxPageSize = 100;

    /// <summary>压缩审计单次返回上限（会话详情时间线不需要全量）</summary>
    private const int MaxCompactionRows = 200;

    public async Task<AiChatSessionContext?> FindContextAsync(long userId, string sessionId, string modelKey,
        long? agentId, long? agentVersionId, DateTime nowUtc, TimeSpan idleWindow, int maxTurns, int maxChars,
        string scopeKind, long scopeId, int maxTokens = 0, AiCompactionPolicy? compaction = null,
        CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return null;
        }

        // 模型变更、作用域变更或超过活跃窗口：不携带历史，由调用方向前端下发一次性"上下文已重置"
        var reset = !string.Equals(session.ModelKey, modelKey, StringComparison.Ordinal)
                    || session.AgentId != agentId
                    || session.AgentVersionId != agentVersionId
                    || !string.Equals(string.IsNullOrEmpty(session.ScopeKind) ? AiChatScopeKinds.Agent : session.ScopeKind,
                        scopeKind, StringComparison.Ordinal)
                    || session.ScopeId != scopeId
                    || session.LastMessageAt < nowUtc - idleWindow;
        if (reset)
        {
            return new AiChatSessionContext(session.SessionId, session.ModelKey, true, []);
        }

        var rows = await LoadRecentTurnsAsync(session.Id, session.ContextGeneration, Math.Max(1, maxTurns), ct);
        var (kept, dropped, throughSeq, source) = SplitByBudget(rows, maxChars, maxTokens, compaction);

        // 摘要压缩：throughSeq > 0 表示有历史被裁剪（含未加载的更早轮次）。
        // 库内摘要已覆盖到 throughSeq 时直接复用，不再调 LLM。
        var cached = throughSeq > 0
                     && session.Summary is { Length: > 0 }
                     && (session.SummarySeq ?? 0) >= throughSeq
            ? session.Summary
            : null;

        return new AiChatSessionContext(session.SessionId, session.ModelKey, false, kept,
            Dropped: dropped.Count > 0 ? dropped : null,
            DroppedThroughSeq: throughSeq > 0 ? throughSeq : null,
            CachedSummary: cached,
            CompactionSource: source);
    }

    public async Task ResetContextAsync(long userId, string sessionId, string modelKey, long? agentId,
        long? agentVersionId, string scopeKind, long scopeId, DateTime nowUtc, CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return;
        }

        session.ModelKey = modelKey;
        session.AgentId = agentId;
        session.AgentVersionId = agentVersionId;
        session.ScopeKind = scopeKind;
        session.ScopeId = scopeId;
        session.ContextGeneration += 1;
        session.Summary = null;
        session.SummarySeq = null;
        session.TurnCount = 0;
        session.InputTokens = 0;
        session.OutputTokens = 0;
        session.LastMessageAt = nowUtc;
        await fsql.Update<SysAiChatSession>().SetSource(session).ExecuteAffrowsAsync(ct);
    }

    /// <inheritdoc />
    public async Task SaveContextSummaryAsync(long userId, string sessionId, string summary, long throughSeq,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(summary) || throughSeq <= 0)
        {
            return;
        }

        await fsql.Update<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .Set(a => a.Summary, summary)
            .Set(a => a.SummarySeq, throughSeq)
            .ExecuteAffrowsAsync(ct);
    }

    public async Task AppendTurnAsync(AiChatTurnWrite write, CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == write.UserId && a.SessionId == write.SessionId)
            .FirstAsync(ct);

        if (session is null)
        {
            session = new SysAiChatSession
            {
                UserId = write.UserId,
                SessionId = write.SessionId,
                ModelKey = write.ModelKey,
                AgentId = write.AgentId,
                AgentVersionId = write.AgentVersionId,
                ScopeKind = write.ScopeKind,
                ScopeId = write.ScopeId,
                Title = SysAiChatSession.BuildTitle(write.UserContent,
                    AiAttachmentJson.Deserialize(write.AttachmentsJson)
                        .Select(attachment => attachment.Name ?? string.Empty)),
                TurnCount = 0,
                InputTokens = 0,
                OutputTokens = 0,
                LastMessageAt = write.NowUtc,
                IsSubAgentThread = write.IsSubAgentThread,
                IsAutomatedRun = write.IsAutomatedRun
            };
            await fsql.Insert(session).ExecuteAffrowsAsync(ct);
        }

        // seq 取当前最大值递增：user=+1、assistant=+2；唯一索引 (session_pk, seq) 兜底并发乱序
        var maxSeq = await fsql.Select<SysAiChatTurn>()
            .Where(a => a.SessionPk == session.Id)
            .OrderByDescending(a => a.Seq)
            .Limit(1)
            .ToOneAsync(a => a.Seq, ct);

        var userTurn = new SysAiChatTurn
        {
            SessionPk = session.Id,
            Seq = maxSeq + 1,
            ContextGeneration = session.ContextGeneration,
            Role = SysAiChatTurn.RoleUser,
            Content = write.UserContent,
            AttachmentsJson = write.AttachmentsJson
        };
        var assistantTurn = new SysAiChatTurn
        {
            SessionPk = session.Id,
            Seq = maxSeq + 2,
            ContextGeneration = session.ContextGeneration,
            Role = SysAiChatTurn.RoleAssistant,
            Content = write.AssistantContent,
            ModelKey = write.ModelKey,
            DegradedFrom = write.DegradedFrom,
            InputTokens = write.InputTokens,
            OutputTokens = write.OutputTokens,
            DurationMs = write.DurationMs,
            CitationsJson = write.CitationsJson,
            ReasoningContent = write.ReasoningContent
        };
        await fsql.Insert(new[] { userTurn, assistantTurn }).ExecuteAffrowsAsync(ct);

        session.ModelKey = write.ModelKey;
        session.AgentId = write.AgentId;
        session.AgentVersionId = write.AgentVersionId;
        session.ScopeKind = write.ScopeKind;
        session.ScopeId = write.ScopeId;
        session.TurnCount += 1;
        session.InputTokens += write.InputTokens;
        session.OutputTokens += write.OutputTokens;
        session.LastMessageAt = write.NowUtc;
        await fsql.Update<SysAiChatSession>().SetSource(session).ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> RollbackLastTurnAsync(long userId, string sessionId, CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return false;
        }

        // 以最后一条 user 的 seq 为界：删除该轮 user + assistant（以及理论上更晚的残留）
        var lastUserSeq = await fsql.Select<SysAiChatTurn>()
            .Where(a => a.SessionPk == session.Id
                        && a.ContextGeneration == session.ContextGeneration
                        && a.Role == SysAiChatTurn.RoleUser)
            .OrderByDescending(a => a.Seq)
            .Limit(1)
            .ToOneAsync(a => a.Seq, ct);
        if (lastUserSeq <= 0)
        {
            return true;
        }

        await fsql.Delete<SysAiChatTurn>()
            .Where(a => a.SessionPk == session.Id
                        && a.ContextGeneration == session.ContextGeneration
                        && a.Seq >= lastUserSeq)
            .ExecuteAffrowsAsync(ct);

        session.TurnCount = Math.Max(0, session.TurnCount - 1);
        var lastCreateTime = await fsql.Select<SysAiChatTurn>()
            .Where(a => a.SessionPk == session.Id && a.ContextGeneration == session.ContextGeneration)
            .OrderByDescending(a => a.Seq)
            .Limit(1)
            .ToOneAsync(a => a.CreateTime, ct);
        if (lastCreateTime is not null)
        {
            session.LastMessageAt = lastCreateTime.Value;
        }

        await fsql.Update<SysAiChatSession>().SetSource(session).ExecuteAffrowsAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(long userId, string sessionId, CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return false;
        }

        // 会话逻辑删除（保留审计痕迹）+ 轮次物理删除（轮次无独立恢复价值）
        await fsql.Update<SysAiChatSession>()
            .Where(a => a.Id == session.Id)
            .Set(a => a.DelFlag, "1")
            .ExecuteAffrowsAsync(ct);
        await fsql.Delete<SysAiChatTurn>()
            .Where(a => a.SessionPk == session.Id)
            .ExecuteAffrowsAsync(ct);
        return true;
    }

    /// <inheritdoc />
    public async Task AddCompactionAsync(AiChatCompactionWrite write, CancellationToken ct = default)
    {
        if (write.ThroughSeq <= 0 || string.IsNullOrWhiteSpace(write.Summary))
        {
            return;
        }

        // 幂等：
        // - Passive 是被动裁剪的痕迹，不是独立事件，每会话只记最早一条，禁止每轮刷记录；
        // - Trigger 是真实的比例触发压缩，按 ThroughSeq 去重（重试/并发不重复落库）。
        var exists = string.Equals(write.Source, AiCompactionSources.Passive, StringComparison.Ordinal)
            ? await fsql.Select<SysAiChatCompaction>()
                .Where(a => a.UserId == write.UserId && a.SessionId == write.SessionId
                            && a.Source == AiCompactionSources.Passive)
                .AnyAsync(ct)
            : await fsql.Select<SysAiChatCompaction>()
                .Where(a => a.UserId == write.UserId && a.SessionId == write.SessionId
                            && a.ThroughSeq == write.ThroughSeq)
                .AnyAsync(ct);
        if (exists)
        {
            return;
        }

        await fsql.Insert(new SysAiChatCompaction
        {
            SessionId = write.SessionId,
            UserId = write.UserId,
            ModelKey = write.ModelKey,
            AgentId = write.AgentId,
            AgentVersionId = write.AgentVersionId,
            ThroughSeq = write.ThroughSeq,
            Summary = write.Summary,
            DroppedTurns = Math.Max(0, write.DroppedTurns),
            Source = string.Equals(write.Source, AiCompactionSources.Passive, StringComparison.Ordinal)
                ? AiCompactionSources.Passive
                : AiCompactionSources.Trigger
        }).ExecuteAffrowsAsync(ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiChatCompactionItem>> ListCompactionsAsync(long userId, string sessionId,
        int limit, CancellationToken ct = default)
    {
        // 会话归属校验与会话查询同口径：越权与不存在同语义（返回空）
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return [];
        }

        var take = Math.Clamp(limit, 1, MaxCompactionRows);
        var rows = await fsql.Select<SysAiChatCompaction>()
            .Where(a => a.SessionId == sessionId)
            .OrderBy(a => a.ThroughSeq)
            .Limit(take)
            .ToListAsync(ct);
        return rows.Select(row => new AiChatCompactionItem(row.Id, row.SessionId, row.ModelKey,
            row.AgentId, row.AgentVersionId, row.ThroughSeq, row.Summary, row.DroppedTurns, row.Source,
            row.CreateTime ?? DateTime.UtcNow)).ToArray();
    }

    public async Task<PageResult<AiSessionSummaryItem>> ListAsync(long userId, int pageNum, int pageSize,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, pageNum);
        var size = Math.Clamp(pageSize, 1, MaxPageSize);

        var total = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && !a.IsSubAgentThread && !a.IsAutomatedRun)
            .CountAsync(ct);
        if (total == 0)
        {
            return PageResult.Build<AiSessionSummaryItem>();
        }

        // 子智能体链路会话与自动运行会话只在运行期使用，不得出现在用户会话列表
        var rows = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && !a.IsSubAgentThread && !a.IsAutomatedRun)
            .OrderByDescending(a => a.LastMessageAt)
            .Page(page, size)
            .ToListAsync(ct);
        var items = rows.Select(row => new AiSessionSummaryItem(
            row.SessionId, row.ModelKey, row.Title, row.TurnCount, row.LastMessageAt,
            row.AgentId, row.AgentVersionId,
            string.IsNullOrEmpty(row.ScopeKind) ? AiChatScopeKinds.Agent : row.ScopeKind, row.ScopeId)).ToArray();
        return PageResult.Build(items, total);
    }

    public async Task<AiSessionTurnsResult> GetTurnsAsync(long userId, string sessionId, int? beforeSeq, int limit,
        CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return new AiSessionTurnsResult(sessionId, [], false);
        }

        var take = Math.Clamp(limit, 1, 100);
        var query = fsql.Select<SysAiChatTurn>()
            .Where(a => a.SessionPk == session.Id && a.ContextGeneration == session.ContextGeneration);
        if (beforeSeq is not null)
        {
            query = query.Where(a => a.Seq < beforeSeq);
        }

        // 多取一条判断 hasMore；返回前反转成时间正序
        var rows = await query
            .OrderByDescending(a => a.Seq)
            .Limit(take + 1)
            .ToListAsync(ct);
        var hasMore = rows.Count > take;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        rows.Reverse();
        var turns = rows
            .Select(a =>
            {
                var attachments = AiAttachmentJson.Deserialize(a.AttachmentsJson);
                var citations = AiCitationJson.Deserialize(a.CitationsJson);
                return new AiSessionTurnItem(
                    a.Seq, a.Role, a.Content, a.ModelKey, a.DegradedFrom, a.CreateTime ?? DateTime.UtcNow,
                    attachments.Count > 0 ? attachments : null,
                    citations.Count > 0 ? citations : null);
            })
            .ToList();
        return new AiSessionTurnsResult(sessionId, turns, hasMore, session.AgentId, session.AgentVersionId);
    }

    public async Task<AiChatSessionBrief?> GetBriefAsync(long userId, string sessionId,
        CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        return session is null
            ? null
            : new AiChatSessionBrief(session.SessionId, session.ModelKey, session.AgentId,
                session.AgentVersionId,
                string.IsNullOrEmpty(session.ScopeKind) ? AiChatScopeKinds.Agent : session.ScopeKind,
                session.ScopeId, session.TurnCount, session.Summary, session.LastMessageAt);
    }

    public async Task<AiChatUsageSnapshot?> GetUsageSnapshotAsync(long userId, string sessionId, int maxTurns,
        int maxChars, CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return null;
        }

        var rows = await LoadRecentTurnsAsync(session.Id, session.ContextGeneration, Math.Max(1, maxTurns), ct);
        var (kept, _, throughSeq, _) = SplitByBudget(rows, maxChars, 0, null);
        // 保留区是连续时间后缀：throughSeq 之前（含未加载的更早轮次）全部视为被裁剪
        var retainedRows = throughSeq > 0
            ? rows.Where(row => row.Seq > throughSeq).ToList()
            : rows;

        var citations = retainedRows
            .Where(row => string.Equals(row.Role, SysAiChatTurn.RoleAssistant, StringComparison.Ordinal))
            .SelectMany(row => AiCitationJson.Deserialize(row.CitationsJson))
            .ToList();
        var totalMessages = Math.Max(0, session.TurnCount * 2);
        var droppedMessages = Math.Max(0, totalMessages - kept.Count);
        return new AiChatUsageSnapshot(kept, citations, droppedMessages > 0, droppedMessages);
    }

    /// <summary>取最近 <paramref name="maxTurns"/> 轮（消息级），按时间正序返回</summary>
    private async Task<List<SysAiChatTurn>> LoadRecentTurnsAsync(long sessionPk, int contextGeneration,
        int maxTurns, CancellationToken ct)
    {
        var rows = await fsql.Select<SysAiChatTurn>()
            .Where(a => a.SessionPk == sessionPk && a.ContextGeneration == contextGeneration)
            .OrderByDescending(a => a.Seq)
            .Limit(maxTurns * 2)
            .ToListAsync(ct);
        rows.Reverse();
        return rows;
    }

    /// <summary>
    /// 按「触发比 → 目标水位」决定有效预算，再从最新往旧累加拆出保留区与裁剪区。
    /// <para>
    /// 口径统一：触发判定与裁剪执行都用 token 估算，字符预算仍作兜底；
    /// 保底轮数之内的最近轮次无条件保留。
    /// </para>
    /// </summary>
    private (List<AiChatHistoryMessage> Kept, List<AiChatHistoryMessage> Dropped, long ThroughSeq, string? Source)
        SplitByBudget(List<SysAiChatTurn> rows, int maxChars, int maxTokens, AiCompactionPolicy? policy)
    {
        var (charBudget, tokenBudget, triggered, minKeep) = ResolveEffectiveBudget(rows, maxChars, maxTokens, policy);

        var kept = new List<SysAiChatTurn>();
        var usedChars = 0;
        var usedTokens = 0L;
        // rows[0..cutIndex) 为裁剪区；默认 0 表示全部保留
        var cutIndex = 0;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var content = rows[i].Content ?? string.Empty;
            var tokens = CountTokens(content);
            // 保底轮次之内无条件保留；第一条始终保留，避免预算过小导致完全丢上下文
            var forceKeep = kept.Count < minKeep;
            if (!forceKeep && (usedChars + content.Length > charBudget || usedTokens + tokens > tokenBudget))
            {
                cutIndex = i + 1;
                break;
            }

            kept.Add(rows[i]);
            usedChars += content.Length;
            usedTokens += tokens;
            cutIndex = i;
        }

        kept.Reverse();

        // 证据链保护：携带附件的 user 消息不参与历史裁剪。
        // 保留区是连续后缀，因此把裁剪边界前移到最旧的附件消息处，宁可超预算也不丢证据。
        for (var i = 0; i < rows.Count && i < cutIndex; i++)
        {
            if (IsAttachmentTurn(rows[i]))
            {
                cutIndex = i;
                // rows 本身按时间正序，直接切片即可，不能再反转（kept 在上一条已反转为正序）
                kept = rows.Skip(cutIndex).ToList();
                break;
            }
        }

        var dropped = rows.Take(cutIndex).ToList();
        // 裁剪边界可能落在 assistant 上：保留区历史首条必须是 user，悬空的 assistant 归入裁剪区
        // （裁剪区按时间正序维护，追加到末尾以保持先后关系）
        while (kept.Count > 0 && !string.Equals(kept[0].Role, SysAiChatTurn.RoleUser, StringComparison.Ordinal))
        {
            dropped.Add(kept[0]);
            kept.RemoveAt(0);
        }

        var throughSeq = kept.Count > 0 ? kept[0].Seq - 1
            : dropped.Count > 0 ? dropped[^1].Seq
            : 0;
        var source = dropped.Count == 0
            ? null
            : triggered ? AiCompactionSources.Trigger : AiCompactionSources.Passive;
        return (kept.Select(ToHistoryMessage).ToList(),
            dropped.Select(ToHistoryMessage).ToList(),
            throughSeq,
            source);
    }

    /// <summary>
    /// 有效预算：未触发时用满额字符/token 预算；触发后收紧到目标水位。
    /// 返回 <c>minKeep</c>（保底消息条数，至少 1）。
    /// </summary>
    private (int CharBudget, int TokenBudget, bool Triggered, int MinKeep) ResolveEffectiveBudget(
        List<SysAiChatTurn> rows, int maxChars, int maxTokens, AiCompactionPolicy? policy)
    {
        var charBudget = Math.Max(1, maxChars);
        var tokenBudget = maxTokens > 0 ? Math.Max(1, maxTokens) : charBudget;
        var minKeep = 1;
        if (policy is null)
        {
            return (charBudget, tokenBudget, false, minKeep);
        }

        var normalized = policy.Normalize();
        minKeep = Math.Min(rows.Count, Math.Max(1, normalized.MinKeptTurns * 2));
        if (normalized.TriggerRatio <= 0 || rows.Count <= minKeep)
        {
            return (charBudget, tokenBudget, false, minKeep);
        }

        long historyTokens = 0;
        foreach (var row in rows)
        {
            historyTokens += CountTokens(row.Content);
        }

        if (historyTokens < normalized.TriggerRatio * tokenBudget)
        {
            return (charBudget, tokenBudget, false, minKeep);
        }

        return ((int)Math.Max(1, charBudget * normalized.TargetRatio),
            (int)Math.Max(1, tokenBudget * normalized.TargetRatio),
            true,
            minKeep);
    }

    private static bool IsAttachmentTurn(SysAiChatTurn row)
        => string.Equals(row.Role, SysAiChatTurn.RoleUser, StringComparison.Ordinal)
           && !string.IsNullOrWhiteSpace(row.AttachmentsJson);

    private int CountTokens(string? text)
        => string.IsNullOrEmpty(text)
            ? 0
            : tokenCounter?.Count(text) ?? text.Length;

    private static AiChatHistoryMessage ToHistoryMessage(SysAiChatTurn row)
        => new(row.Role, row.Content ?? string.Empty);
}
