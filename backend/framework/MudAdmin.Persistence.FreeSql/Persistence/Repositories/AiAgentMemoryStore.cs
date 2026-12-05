using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 用户记忆存储（sys_ai_agent_memory；docs/PRD/AI能力完善方案.md FR-1）：
/// 所有读写以 <c>user_id</c> 为前置条件，越权与不存在同语义。
/// 向量以 JSON 浮点数组随行保存，召回由 MudAdmin.Ai 在进程内计算余弦（不依赖模块向量库）。
/// </summary>
public sealed class AiAgentMemoryStore(IFreeSql fsql) : IAiAgentMemoryStore
{
    /// <summary>分页单页上限（防止前端一次拉全表）</summary>
    private const int MaxPageSize = 100;

    public async Task<PageResult<AiMemoryItem>> ListAsync(long userId, int pageNum, int pageSize,
        string? memoryType, CancellationToken ct = default)
    {
        var page = Math.Max(1, pageNum);
        var size = Math.Clamp(pageSize, 1, MaxPageSize);
        var query = fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId)
            .WhereIf(!string.IsNullOrWhiteSpace(memoryType), a => a.MemoryType == memoryType);

        var total = await query.CountAsync(ct);
        if (total == 0)
        {
            return PageResult.Build<AiMemoryItem>();
        }

        var rows = await query
            .OrderByDescending(a => a.Importance)
            .OrderByDescending(a => a.CreateTime)
            .Page(page, size)
            .ToListAsync(ct);
        var items = rows.Select(ToItem).ToList();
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

    public async Task<SysAiAgentMemory?> FindDuplicateAsync(long userId, string memoryType, string? keywords,
        DateTime nowUtc, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keywords))
        {
            return null;
        }

        return await fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId
                        && a.MemoryType == memoryType
                        && a.Keywords == keywords
                        && a.Status == SystemConstants.Normal
                        && (a.ExpireTime == null || a.ExpireTime > nowUtc))
            .OrderByDescending(a => a.UpdateTime)
            .FirstAsync(ct);
    }

    public Task AddAsync(SysAiAgentMemory memory, CancellationToken ct = default)
        => fsql.Insert(memory).ExecuteAffrowsAsync(ct);

    public Task UpdateAsync(SysAiAgentMemory memory, CancellationToken ct = default)
        => fsql.Update<SysAiAgentMemory>().SetSource(memory).ExecuteAffrowsAsync(ct);

    public async Task<bool> DeleteAsync(long userId, long id, CancellationToken ct = default)
    {
        var rows = await fsql.Update<SysAiAgentMemory>()
            .Where(a => a.UserId == userId && a.Id == id)
            .Set(a => a.DelFlag, "1")
            .ExecuteAffrowsAsync(ct);
        return rows > 0;
    }

    public async Task<int> CountActiveAsync(long userId, DateTime nowUtc, CancellationToken ct = default)
        => (int)await fsql.Select<SysAiAgentMemory>()
            .Where(a => a.UserId == userId
                        && a.Status == SystemConstants.Normal
                        && (a.ExpireTime == null || a.ExpireTime > nowUtc))
            .CountAsync(ct);

    private static AiMemoryItem ToItem(SysAiAgentMemory memory) => new(
        memory.Id,
        memory.AgentId,
        memory.MemoryType,
        memory.Content,
        memory.Keywords,
        memory.Importance,
        memory.ExpireTime,
        memory.Status,
        memory.CreateTime,
        memory.UpdateTime);
}
