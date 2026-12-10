using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 用户记忆存储（sys_ai_agent_memory；docs/PRD/AI能力完善方案.md FR-1）：
/// 所有读写以 <c>user_id</c> 为前置条件，越权与不存在同语义。
/// 向量以 JSON 浮点数组随行保存，召回由 MudAdmin.Ai 在进程内计算余弦（不依赖模块向量库）。
/// <para>
/// 治理列表（<see cref="ListAsync"/>）不裁剪失效项：新增派生字段 <c>IsEnabled</c>/<c>IsExpired</c> 供前端辨状态，
/// 有效项优先排序、失效项沉底，保留可治理性（详见 PRD-15 D1）。派生字段由注入的 <see cref="TimeProvider"/> 计算，不落库。
/// </para>
/// </summary>
public sealed class AiAgentMemoryStore(IFreeSql fsql, TimeProvider timeProvider) : IAiAgentMemoryStore
{
    /// <summary>分页单页上限（防止前端一次拉全表）</summary>
    private const int MaxPageSize = 100;

    public async Task<PageResult<AiMemoryItem>> ListAsync(long userId, int pageNum, int pageSize,
        string? memoryType, string? keyword, string? status, CancellationToken ct = default)
    {
        var page = Math.Max(1, pageNum);
        var size = Math.Clamp(pageSize, 1, MaxPageSize);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var normalizedKeyword = string.IsNullOrWhiteSpace(keyword) ? null : keyword!.Trim();
        var normalizedStatus = string.IsNullOrWhiteSpace(status) ? null : status!.Trim().ToLowerInvariant();

        var query = fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId)
            .WhereIf(!string.IsNullOrWhiteSpace(memoryType), a => a.MemoryType == memoryType)
            .WhereIf(normalizedKeyword != null,
                a => a.Content.Contains(normalizedKeyword!) ||
                     (a.Keywords != null && a.Keywords.Contains(normalizedKeyword!)))
            .WhereIf(normalizedStatus == "active",
                a => a.Status == SystemConstants.Normal && (a.ExpireTime == null || a.ExpireTime > nowUtc))
            .WhereIf(normalizedStatus == "expired",
                a => a.ExpireTime != null && a.ExpireTime <= nowUtc)
            .WhereIf(normalizedStatus == "disabled",
                a => a.Status != SystemConstants.Normal);

        var total = await query.CountAsync(ct);
        if (total == 0)
        {
            return PageResult.Build<AiMemoryItem>();
        }

        var rows = await query
            // 有效项优先（0）在前、失效项（1）沉底；同组按重要度、创建时间倒序。
            .OrderBy(a => a.Status == SystemConstants.Normal && (a.ExpireTime == null || a.ExpireTime > nowUtc)
                ? 0
                : 1)
            .OrderByDescending(a => a.Importance)
            .OrderByDescending(a => a.CreateTime)
            .Page(page, size)
            .ToListAsync(ct);
        var items = rows.Select(memory => ToItem(memory, nowUtc)).ToList();
        return PageResult.Build(items, total);
    }

    public async Task<IReadOnlyList<SysAiAgentMemory>> LoadActiveAsync(long userId, long? agentId, int limit,
        DateTime nowUtc, CancellationToken ct = default)
    {
        var take = Math.Clamp(limit, 1, 500);
        return await fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId
                        && a.Status == SystemConstants.Normal
                        && (a.ExpireTime == null || a.ExpireTime > nowUtc)
                        && (a.AgentId == null || (agentId != null && a.AgentId == agentId)))
            .OrderByDescending(a => a.Importance)
            .OrderByDescending(a => a.UpdateTime)
            .Limit(take)
            .ToListAsync(ct);
    }

    public async Task<SysAiAgentMemory?> FindAsync(long userId, long id, CancellationToken ct = default)
        => await fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId && a.Id == id)
            .FirstAsync(ct);

    public async Task<SysAiAgentMemory?> FindDuplicateAsync(long userId, long? agentId, string memoryType,
        string? keywords, DateTime nowUtc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keywords))
        {
            return null;
        }

        return await fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId
                        && a.AgentId == agentId
                        && a.MemoryType == memoryType
                        && a.Keywords == keywords
                        && a.Status == SystemConstants.Normal
                        && (a.ExpireTime == null || a.ExpireTime > nowUtc))
            .OrderByDescending(a => a.UpdateTime)
            .FirstAsync(ct);
    }

    public Task AddAsync(SysAiAgentMemory memory, CancellationToken ct = default)
        => fsql.Insert(memory).ExecuteAffrowsAsync(ct);

    public async Task UpdateAsync(SysAiAgentMemory memory, CancellationToken ct = default)
    {
        // 乐观锁：只更新本次读取到的版本，避免并发更正互相覆盖（更新前的版本号作为 CAS 条件）
        var rows = await fsql.Update<SysAiAgentMemory>()
            .Where(a => a.UserId == memory.UserId && a.Id == memory.Id && a.Version == memory.Version)
            .Set(a => a.Content, memory.Content)
            .Set(a => a.Keywords, memory.Keywords)
            .Set(a => a.Importance, memory.Importance)
            .Set(a => a.Embedding, memory.Embedding)
            .Set(a => a.ExpireTime, memory.ExpireTime)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Set(a => a.Version, (memory.Version ?? 0) + 1)
            .ExecuteAffrowsAsync(ct);
        if (rows == 0)
        {
            throw new ConcurrencyConflictException("记忆已被修改，请刷新后重试");
        }
    }

    public async Task<bool> DeleteAsync(long userId, long id, CancellationToken ct = default)
        => (await DeleteManyAsync(userId, [id], ct)).Count > 0;

    public async Task<IReadOnlyList<long>> DeleteManyAsync(long userId, IReadOnlyList<long> ids,
        CancellationToken ct = default)
    {
        if (ids is null || ids.Count == 0)
        {
            return [];
        }

        // 先锁定本人仍未删除的行：向量点只允许删这批 ID，避免把他人的 pointId 一起删掉
        var idList = await fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId && ids.Contains(a.Id) && a.DelFlag == "0")
            .ToListAsync(a => a.Id, ct);
        if (idList.Count == 0)
        {
            return [];
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        await fsql.Update<SysAiAgentMemory>()
            .Where(a => a.UserId == userId && idList.Contains(a.Id))
            .Set(a => a.DelFlag, "1")
            .Set(a => a.UpdateTime, now)
            .ExecuteAffrowsAsync(ct);
        return idList;
    }

    public async Task<int> CountActiveAsync(long userId, DateTime nowUtc, CancellationToken ct = default)
        => (int)await fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId
                        && a.Status == SystemConstants.Normal
                        && (a.ExpireTime == null || a.ExpireTime > nowUtc))
            .CountAsync(ct);

    public async Task RecordHitsAsync(long userId, IReadOnlyList<long> ids, DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (ids is null || ids.Count == 0)
        {
            return;
        }

        var idList = ids.Distinct().ToList();
        await fsql.Update<SysAiAgentMemory>()
            .Where(a => a.UserId == userId && idList.Contains(a.Id))
            .Set(a => a.HitCount + 1)
            .Set(a => a.LastHitTime, nowUtc)
            .ExecuteAffrowsAsync(ct);
    }

    private static AiMemoryItem ToItem(SysAiAgentMemory memory, DateTime nowUtc) => new(
        memory.Id,
        memory.AgentId,
        memory.MemoryType,
        memory.Content,
        memory.Keywords,
        memory.Importance,
        memory.ExpireTime,
        memory.Status,
        memory.CreateTime,
        memory.UpdateTime,
        memory.IsEnabled,
        memory.IsExpired(nowUtc));
}
