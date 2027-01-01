using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 会话存储（docs/需求说明-05-AI.md）：
/// 服务端历史是唯一真相；所有读写都以 <c>user_id + session_id</c> 为前置条件，
/// 越权与不存在同语义（返回 null/false）。
/// <para>
/// 本类只做 SQL，<b>不</b>开启事务：多表写由调用方写命令的默认事务管道统一提交，
/// 保证"user + assistant + 会话计数"原子生效。
/// </para>
/// </summary>
public sealed class AiChatSessionStore(IFreeSql fsql, IAiContextBudgetPlanner contextPlanner) : IAiChatSessionStore
{
    /// <summary>会话列表单页上限（防止前端一次拉全表）</summary>
    private const int MaxPageSize = 100;

    /// <summary>压缩审计单次返回上限（会话详情时间线不需要全量）</summary>
    private const int MaxCompactionRows = 200;

    public async Task<AiChatSessionContext?> FindContextAsync(AiChatContextSpec spec, CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == spec.UserId && a.SessionId == spec.SessionId)
            .FirstAsync(ct);
        if (session is null)
        {
            return null;
        }

        // 模型变更、作用域变更或超过活跃窗口：不携带历史，由调用方向前端下发一次性"上下文已重置"
        var reset = !string.Equals(session.ModelKey, spec.ModelKey, StringComparison.Ordinal)
                    || session.AgentId != spec.AgentId
                    || session.AgentVersionId != spec.AgentVersionId
                    || !string.Equals(string.IsNullOrEmpty(session.ScopeKind) ? AiChatScopeKinds.Agent : session.ScopeKind,
                        spec.ScopeKind, StringComparison.Ordinal)
                    || session.ScopeId != spec.ScopeId
                    || session.LastMessageAt < spec.NowUtc - spec.IdleWindow;
        if (reset)
        {
            return new AiChatSessionContext(session.SessionId, session.ModelKey, true, []);
        }

        var rows = await LoadRecentTurnsAsync(session.Id, session.ContextGeneration,
            Math.Max(1, spec.MaxTurns), ct);
        var split = contextPlanner.Split(rows, spec.MaxChars, spec.MaxTokens, spec.Compaction);

        // 摘要压缩：throughSeq > 0 表示有历史被裁剪（含未加载的更早轮次）。
        // 库内摘要已覆盖到 throughSeq 时直接复用，不再调 LLM。
        var cached = split.ThroughSeq > 0
                     && session.Summary is { Length: > 0 }
                     && (session.SummarySeq ?? 0) >= split.ThroughSeq
            ? session.Summary
            : null;

        return new AiChatSessionContext(session.SessionId, session.ModelKey, false, split.Kept,
            Dropped: split.Dropped.Count > 0 ? split.Dropped : null,
            DroppedThroughSeq: split.ThroughSeq > 0 ? split.ThroughSeq : null,
            CachedSummary: cached,
            CompactionSource: split.Source);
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
        session.ContextBreakdownJson = null;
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

    public async Task<AiChatTurnWriteResult> AppendTurnAsync(AiChatTurnWrite write, CancellationToken ct = default)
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
            CitationAuditJson = write.CitationAuditJson,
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
        session.ContextBreakdownJson = write.ContextBreakdownJson;
        await fsql.Update<SysAiChatSession>().SetSource(session).ExecuteAffrowsAsync(ct);

        return new AiChatTurnWriteResult(userTurn.Seq, assistantTurn.Seq);
    }

    /// <inheritdoc />
    public async Task<bool> SetTurnFeedbackAsync(long userId, string sessionId, int seq,
        AiTurnFeedbackWrite feedback, CancellationToken ct = default)
    {
        // 定位条件：会话归属 + 助手行；不存在/越权/角色不符一律按「不存在」处理，不泄漏存在性
        var sessionPk = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .Limit(1)
            .ToOneAsync(a => a.Id, ct);
        if (sessionPk == 0)
        {
            return false;
        }

        var affected = await fsql.Update<SysAiChatTurn>()
            .Where(a => a.SessionPk == sessionPk && a.Role == SysAiChatTurn.RoleAssistant && a.Seq == seq)
            .Set(a => a.FeedbackRating, feedback.Rating)
            .Set(a => a.FeedbackReasonTagsJson, AiFeedbackReasonTagsJson.Serialize(feedback.ReasonTags))
            .Set(a => a.FeedbackComment, feedback.Comment)
            .Set(a => a.FeedbackTime, feedback.FeedbackTimeUtc)
            .ExecuteAffrowsAsync(ct);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ClearTurnFeedbackAsync(long userId, string sessionId, int seq,
        CancellationToken ct = default)
    {
        var sessionPk = await fsql.Select<SysAiChatSession>()
            .Where(a => a.UserId == userId && a.SessionId == sessionId)
            .Limit(1)
            .ToOneAsync(a => a.Id, ct);
        if (sessionPk == 0)
        {
            return false;
        }

        var affected = await fsql.Update<SysAiChatTurn>()
            .Where(a => a.SessionPk == sessionPk && a.Role == SysAiChatTurn.RoleAssistant && a.Seq == seq)
            .Set(a => a.FeedbackRating, null)
            .Set(a => a.FeedbackReasonTagsJson, null)
            .Set(a => a.FeedbackComment, null)
            .Set(a => a.FeedbackTime, null)
            .ExecuteAffrowsAsync(ct);

        // 无反馈时幂等成功：仅当该助手行确实存在即视为成功
        return affected > 0 || await TurnExistsAsync(sessionPk, seq, ct);
    }

    private async Task<bool> TurnExistsAsync(long sessionPk, int seq, CancellationToken ct)
    {
        return await fsql.Select<SysAiChatTurn>()
            .Where(a => a.SessionPk == sessionPk && a.Role == SysAiChatTurn.RoleAssistant && a.Seq == seq)
            .AnyAsync(ct);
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
                    citations.Count > 0 ? citations : null,
                    string.IsNullOrWhiteSpace(a.ReasoningContent) ? null : a.ReasoningContent,
                    a.InputTokens, a.OutputTokens, a.DurationMs,
                    ResolveFeedback(a));
            })
            .ToList();
        return new AiSessionTurnsResult(sessionId, turns, hasMore, session.AgentId, session.AgentVersionId);
    }

    /// <summary>反馈映射：仅助手行且已有评级才返回；用户行恒为 null。</summary>
    private static AiTurnFeedback? ResolveFeedback(SysAiChatTurn turn)
    {
        if (turn.Role != SysAiChatTurn.RoleAssistant || string.IsNullOrWhiteSpace(turn.FeedbackRating))
        {
            return null;
        }

        return new AiTurnFeedback(turn.FeedbackRating,
            AiFeedbackReasonTagsJson.Deserialize(turn.FeedbackReasonTagsJson), turn.FeedbackComment,
            turn.FeedbackTime);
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
        var split = contextPlanner.Split(rows, maxChars, 0, null);
        return new AiChatUsageSnapshot(split.Kept, split.ThroughSeq > 0,
            session.ContextBreakdownJson);
    }

    /// <summary>取最近 <paramref name="maxTurns"/> 轮（消息级），按时间正序返回裁剪所需的最小投影</summary>
    private async Task<List<AiChatHistoryRow>> LoadRecentTurnsAsync(long sessionPk, int contextGeneration,
        int maxTurns, CancellationToken ct)
    {
        var rows = await fsql.Select<SysAiChatTurn>()
            .Where(a => a.SessionPk == sessionPk && a.ContextGeneration == contextGeneration)
            .OrderByDescending(a => a.Seq)
            .Limit(maxTurns * 2)
            .ToListAsync(a => new AiChatHistoryRow(a.Seq, a.Role, a.Content ?? string.Empty,
                a.AttachmentsJson), ct);
        rows.Reverse();
        return rows;
    }
    public async Task<PageResult<AiChatSessionOpsItem>> ListForOpsAsync(AiChatSessionOpsFilter filter,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, filter.PageNum);
        var size = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var keyword = filter.Keyword?.Trim();

        var query = fsql.Select<SysAiChatSession>()
            .Where(a => !a.IsSubAgentThread && !a.IsAutomatedRun);
        if (!string.IsNullOrEmpty(keyword))
        {
            var matchedUserIds = await fsql.Select<SysUser>()
                .Where(u => u.UserName.Contains(keyword) || u.NickName.Contains(keyword))
                .Limit(500)
                .ToListAsync(u => u.UserId, ct).ConfigureAwait(false);
            query = matchedUserIds.Count > 0
                ? query.Where(a => a.Title.Contains(keyword) || a.SessionId.Contains(keyword)
                                   || matchedUserIds.Contains(a.UserId))
                : query.Where(a => a.Title.Contains(keyword) || a.SessionId.Contains(keyword));
        }

        if (filter.AgentId is { } agentId)
        {
            query = query.Where(a => a.AgentId == agentId);
        }

        if (filter.BeginUtc is { } begin)
        {
            query = query.Where(a => a.LastMessageAt >= begin);
        }

        if (filter.EndExclusiveUtc is { } end)
        {
            query = query.Where(a => a.LastMessageAt < end);
        }

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        if (total == 0)
        {
            return PageResult.Build<AiChatSessionOpsItem>();
        }

        var rows = await query.OrderByDescending(a => a.LastMessageAt).Page(page, size)
            .ToListAsync(ct).ConfigureAwait(false);
        var userIds = rows.Select(row => row.UserId).Distinct().ToList();
        var users = await fsql.Select<SysUser>()
            .Where(u => userIds.Contains(u.UserId))
            .ToListAsync(u => new { u.UserId, u.UserName, u.NickName }, ct).ConfigureAwait(false);
        var names = users.ToDictionary(user => user.UserId, user => (user.UserName, user.NickName));
        var items = rows.Select(row =>
        {
            names.TryGetValue(row.UserId, out var user);
            return new AiChatSessionOpsItem(row.SessionId, row.Title, row.UserId, user.UserName,
                user.NickName, row.ModelKey, row.AgentId, row.AgentVersionId, NormalizeScopeKind(row.ScopeKind),
                row.ScopeId, row.TurnCount, row.InputTokens, row.OutputTokens, row.LastMessageAt, row.CreateTime);
        }).ToArray();
        return PageResult.Build(items, total);
    }

    public async Task<AiChatSessionOpsDetail?> GetForOpsAsync(string sessionId, int turnLimit,
        CancellationToken ct = default)
    {
        var session = await fsql.Select<SysAiChatSession>()
            .Where(a => a.SessionId == sessionId)
            .FirstAsync(ct).ConfigureAwait(false);
        if (session is null)
        {
            return null;
        }

        var users = await fsql.Select<SysUser>()
            .Where(u => u.UserId == session.UserId)
            .ToListAsync(u => new { u.UserName, u.NickName }, ct).ConfigureAwait(false);
        var owner = users.FirstOrDefault();
        var turns = await GetTurnsAsync(session.UserId, sessionId, null, turnLimit, ct).ConfigureAwait(false);
        return new AiChatSessionOpsDetail(session.SessionId, session.Title, session.UserId,
            owner?.UserName, owner?.NickName, session.ModelKey, session.AgentId, session.AgentVersionId,
            NormalizeScopeKind(session.ScopeKind), session.ScopeId, session.TurnCount, session.InputTokens,
            session.OutputTokens, session.LastMessageAt, session.CreateTime, turns.Turns, turns.HasMore);
    }

    private static string NormalizeScopeKind(string? scopeKind)
        => string.IsNullOrEmpty(scopeKind) ? AiChatScopeKinds.Agent : scopeKind;
}
