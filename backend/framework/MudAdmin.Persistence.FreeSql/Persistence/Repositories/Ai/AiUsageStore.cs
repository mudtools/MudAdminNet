using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 用量存储（sys_ai_usage；docs/需求说明-05-AI.md）：
/// 追加写 + 当日计数。计数与看板都用<b>展示时区</b>（<c>Display:TimeZone</c>）的日界，
/// 与导出/调度同源——否则 UTC 日界会让 UTC+8 用户的"今天"错位 8 小时。
/// </summary>
public sealed class AiUsageStore(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions) : IAiUsageStore
{
    private readonly TimeZoneInfo _zone = displayOptions.Value.Resolve();

    public async Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default)
    {
        // 走 Insert 实体路径：雪花主键与 create_time/create_by 由审计 AOP 回填
        await fsql.Insert(new SysAiUsage
        {
            // 父子轮归因：父行 id 由对话链路预生成并显式落库，子行才能引用
            Id = entry.Id,
            ParentTurnId = entry.ParentTurnId,
            SubAgentId = entry.SubAgentId,
            Depth = entry.Depth,
            UserId = entry.UserId,
            // 调用时部门快照（后台任务为 null），供看板按部门聚合，不回查用户当前部门
            DeptId = entry.DeptId,
            ModelKey = entry.ModelKey,
            ModelName = entry.ModelName,
            SessionId = entry.SessionId,
            DegradedFrom = entry.DegradedFrom,
            InputTokens = entry.InputTokens,
            OutputTokens = entry.OutputTokens,
            DurationMs = entry.DurationMs,
            Success = entry.Success,
            Stream = entry.Stream,
            // 空场景按对话落库，保证新行读侧无需再判空
            Scene = string.IsNullOrWhiteSpace(entry.Scene) ? AiUsageScenes.Chat : entry.Scene
        }).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> CountTodayAsync(long userId, string modelKey, CancellationToken ct = default)
    {
        var (start, end) = AiUsageWindows.Today(timeProvider, _zone);
        // 只计成功调用：失败调用的 Redis 预扣已在调用方归还，
        // 这里若把失败行也算进配额，会导致"Redis 不可用时失败越多次、配额越紧"。
        return (int)await fsql.Select<SysAiUsage>()
            .Where(a => a.UserId == userId && a.ModelKey == modelKey && a.Success)
            .Where(a => a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end)
            .CountAsync(ct);
    }

    public async Task<int> SumTodayTokensAsync(long userId, string modelKey, CancellationToken ct = default)
    {
        var (start, end) = AiUsageWindows.Today(timeProvider, _zone);
        // 与次数口径一致：只计成功行；空集 SumAsync 返回 0（FreeSql 对整型求和返回 decimal，显式收敛）
        var sum = await fsql.Select<SysAiUsage>()
            .Where(a => a.UserId == userId && a.ModelKey == modelKey && a.Success)
            .Where(a => a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end)
            .SumAsync(a => a.InputTokens + a.OutputTokens, ct);
        return sum <= 0 ? 0 : (int)sum;
    }
}