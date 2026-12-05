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
public sealed class AiChatSessionStore(IFreeSql fsql) : IAiChatSessionStore
{
    /// <summary>会话列表单页上限（防止前端一次拉全表）</summary>
    private const int MaxPageSize = 100;

    public async Task<AiChatSessionContext?> FindContextAsync(long userId, string sessionId, string modelKey,
        long? agentId, long? agentVersionId, DateTime nowUtc, TimeSpan idleWindow, int maxTurns, int maxChars,
        string scopeKind, long scopeId, CancellationToken ct = default)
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
        var (kept, dropped, throughSeq) = SplitByChars(rows, maxChars);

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
            CachedSummary: cached);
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
                LastMessageAt = write.NowUtc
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

    public async Task<PageResult<AiSessionSummaryItem>> ListAsync(long userId, int pageNum, int pageSize,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, pageNum);
        var size = Math.Clamp(pageSize, 1, MaxPageSize);

        var total = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId)
            .CountAsync(ct);
        if (total == 0)
        {
            return PageResult.Build<AiSessionSummaryItem>();
        }

        var rows = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId)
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
        var (kept, _, throughSeq) = SplitByChars(rows, maxChars);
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
    /// 从最新往旧累加字符预算拆出保留区与裁剪区；至少保留最新一条，避免预算过小导致完全丢上下文。
    /// <para>
    /// 保留区必须是<b>连续的时间后缀</b>：一旦某条放不进预算，它与其之前的所有轮次都进入裁剪区，
    /// 不能"跳过超大消息继续保留更早的小消息"——否则历史会出现空洞（例如 user/assistant 配对断裂），
    /// 且 <see cref="AiChatSessionContext.DroppedThroughSeq"/> 无法正确表达被裁剪区间。
    /// </para>
    /// </summary>
    private static (List<AiChatHistoryMessage> Kept, List<AiChatHistoryMessage> Dropped, long ThroughSeq)
        SplitByChars(List<SysAiChatTurn> rows, int maxChars)
    {
        var budget = Math.Max(1, maxChars);
        var kept = new List<SysAiChatTurn>();
        var used = 0;
        // rows[0..cutIndex) 为裁剪区；默认 0 表示全部保留
        var cutIndex = 0;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var content = rows[i].Content ?? string.Empty;
            if (kept.Count > 0 && used + content.Length > budget)
            {
                cutIndex = i + 1;
                break;
            }

            kept.Add(rows[i]);
            used += content.Length;
            cutIndex = i;
        }

        kept.Reverse();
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
        return (kept.Select(ToHistoryMessage).ToList(),
            dropped.Select(ToHistoryMessage).ToList(),
            throughSeq);
    }

    private static AiChatHistoryMessage ToHistoryMessage(SysAiChatTurn row)
        => new(row.Role, row.Content ?? string.Empty);
}
