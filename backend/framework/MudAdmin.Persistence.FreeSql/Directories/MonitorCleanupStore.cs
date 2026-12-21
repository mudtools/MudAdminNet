using FreeSql;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 监控日志清理端口实现：保留原有分批策略与方言兼容处理
/// （操作日志按主键区间删除；AI 会话与 AI 记忆按批 IN 删除以兼容 SQLite 999 变量上限）。
/// </summary>
public sealed class MonitorCleanupStore(IFreeSql fsql) : IMonitorCleanupStore
{
    public async Task<int> PurgeOperLogsAsync(DateTime cutoff, int batchSize, CancellationToken ct = default)
    {
        var total = 0;
        while (true)
        {
            var ids = await fsql.Select<SysOperLog>()
                .Where(a => a.OperTime < cutoff)
                .OrderBy(a => a.OperId)
                .Take(batchSize)
                .ToListAsync(a => a.OperId, ct);
            if (ids.Count == 0)
            {
                break;
            }

            // 按主键区间删除而不是 ids.Contains(...)：5000 个 IN 参数在部分方言
            // （如 SQLite 默认 999 个变量上限）会直接报错；区间 + 原始时间条件等价且不会多删未超期记录。
            var minId = ids[0];
            var maxId = ids[ids.Count - 1];
            var deleted = await fsql.Delete<SysOperLog>()
                .Where(a => a.OperId >= minId && a.OperId <= maxId && a.OperTime < cutoff)
                .ExecuteAffrowsAsync(ct);
            total += deleted;

            // 并发删除等导致本批实际删除 0 行时退出，避免同一批 ID 反复查询形成死循环
            if (ids.Count < batchSize || deleted == 0)
            {
                break;
            }
        }

        return total;
    }

    public Task<int> PurgeJobLogsAsync(DateTime cutoff, CancellationToken ct = default)
        => fsql.Delete<SysJobLog>().Where(a => a.StartTime < cutoff).ExecuteAffrowsAsync(ct);

    public async Task<int> PurgeLoginInfosAsync(DateTime cutoff, int batchSize, CancellationToken ct = default)
    {
        var total = 0;
        while (true)
        {
            var ids = await fsql.Select<SysLoginInfo>()
                .Where(a => a.LoginTime < cutoff)
                .OrderBy(a => a.InfoId)
                .Take(batchSize)
                .ToListAsync(a => a.InfoId, ct);
            if (ids.Count == 0)
            {
                break;
            }

            // 与操作日志同策略：按主键区间删除，规避 SQLite 999 变量上限
            var minId = ids[0];
            var maxId = ids[ids.Count - 1];
            var deleted = await fsql.Delete<SysLoginInfo>()
                .Where(a => a.InfoId >= minId && a.InfoId <= maxId && a.LoginTime < cutoff)
                .ExecuteAffrowsAsync(ct);
            total += deleted;

            if (ids.Count < batchSize || deleted == 0)
            {
                break;
            }
        }

        return total;
    }

    public async Task<AiChatCleanupResult> PurgeAiChatSessionsAsync(DateTime cutoff, int batchSize,
        CancellationToken ct = default)
    {
        var sessions = 0;
        var turns = 0;
        while (true)
        {
            // 含逻辑删除的会话：否则 del_flag=1 的行永远留在表里
            var ids = await fsql.Select<SysAiChatSession>()
                .DisableGlobalFilter()
                .Where(a => a.LastMessageAt < cutoff)
                .OrderBy(a => a.Id)
                .Limit(batchSize)
                .ToListAsync(a => a.Id, ct);
            if (ids.Count == 0)
            {
                break;
            }

            var deletedTurns = await fsql.Delete<SysAiChatTurn>()
                .Where(a => ids.Contains(a.SessionPk))
                .ExecuteAffrowsAsync(ct);
            var deletedSessions = await fsql.Delete<SysAiChatSession>()
                .DisableGlobalFilter()
                .Where(a => ids.Contains(a.Id))
                .ExecuteAffrowsAsync(ct);
            turns += deletedTurns;
            sessions += deletedSessions;

            // 并发删除等导致本批为 0 时退出，避免同一批 ID 反复查询
            if (ids.Count < batchSize || deletedSessions == 0)
            {
                break;
            }
        }

        return new AiChatCleanupResult(sessions, turns);
    }

    public async Task<int> PurgeExpiredAiMemoriesAsync(DateTime nowUtc, int batchSize,
        CancellationToken ct = default)
    {
        var total = 0;
        while (true)
        {
            // 含逻辑删除的记忆：过期后无论是否已删除都物理清除，避免长期占用用户配额外的存储
            var ids = await fsql.Select<SysAiAgentMemory>()
                .DisableGlobalFilter()
                .Where(a => a.ExpireTime != null && a.ExpireTime <= nowUtc)
                .OrderBy(a => a.Id)
                .Limit(batchSize)
                .ToListAsync(a => a.Id, ct);
            if (ids.Count == 0)
            {
                break;
            }

            var deleted = await fsql.Delete<SysAiAgentMemory>()
                .DisableGlobalFilter()
                .Where(a => ids.Contains(a.Id))
                .ExecuteAffrowsAsync(ct);
            total += deleted;

            if (ids.Count < batchSize || deleted == 0)
            {
                break;
            }
        }

        return total;
    }
}
