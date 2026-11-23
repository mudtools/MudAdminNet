using FreeSql;

using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Ai;
using RuoYi.Application.Ai;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Ai;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.ReadModels.Ai;

/// <summary>
/// 用量总览读模型（docs/ai-config-remediation-plan.md §5.3 / P3）：
/// 聚合全在数据库侧完成（GroupBy + Count/Sum），不把明细行拉进内存；
/// 为避免方言差异，<b>不</b>用条件聚合（COUNT(CASE WHEN…)），失败数单独一次分组查询后在内存合并。
/// <para>
/// token 口径：非流式取响应的 UsageContent；流式汇总各增量的 UsageContent。
/// 上游未回传用量时 token 记 0（不估算），故"上游不支持用量"会体现为 token=0 而非错误。
/// </para>
/// </summary>
public sealed class GetAiUsageOverviewQueryHandler(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions) : IQueryHandler<GetAiUsageOverviewQuery, AiUsageOverview>
{
    /// <summary>窗口上限：防止一次拉取过长区间把看板拖慢</summary>
    private const int MaxDays = 90;

    private readonly TimeZoneInfo _zone = displayOptions.Value.Resolve();

    public async ValueTask<AiUsageOverview> Handle(GetAiUsageOverviewQuery query, CancellationToken ct)
    {
        var days = Math.Clamp(query.Days <= 0 ? 7 : query.Days, 1, MaxDays);
        var (start, _) = AiUsageWindows.DayWindow(timeProvider, _zone, -(days - 1));
        var (_, end) = AiUsageWindows.Today(timeProvider, _zone);

        ISelect<SysAiUsage> Window() => fsql.Select<SysAiUsage>()
            .Where(a => a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end);

        var stats = await Window()
            .GroupBy(a => a.ModelKey)
            .ToListAsync(g => new
            {
                ModelKey = g.Key,
                Calls = g.Count(),
                // FreeSql 的 Sum 统一返回 decimal：token/耗时都是整型列，显式收窄
                Input = (int)g.Sum(g.Value.InputTokens),
                Output = (int)g.Sum(g.Value.OutputTokens),
                Duration = (int)g.Sum(g.Value.DurationMs)
            }, ct);

        var failures = await Window()
            .Where(a => !a.Success)
            .GroupBy(a => a.ModelKey)
            .ToListAsync(g => new { ModelKey = g.Key, Count = g.Count() }, ct);

        var names = await Window()
            .GroupBy(a => a.ModelKey)
            .ToListAsync(g => new { ModelKey = g.Key, ModelName = g.Max(g.Value.ModelName) }, ct);

        var degradedCalls = (int)await Window().Where(a => a.DegradedFrom != null).CountAsync(ct);

        var failureMap = failures.ToDictionary(item => item.ModelKey, item => item.Count, StringComparer.Ordinal);
        var nameMap = names
            .Where(item => !string.IsNullOrWhiteSpace(item.ModelName))
            .ToDictionary(item => item.ModelKey, item => item.ModelName, StringComparer.Ordinal);

        var items = stats
            .Select(item => new AiUsageItem(
                item.ModelKey,
                nameMap.GetValueOrDefault(item.ModelKey),
                item.Calls,
                failureMap.GetValueOrDefault(item.ModelKey),
                item.Input,
                item.Output,
                item.Calls == 0 ? 0 : item.Duration / item.Calls))
            .OrderByDescending(item => item.Calls)
            .ThenBy(item => item.ModelKey, StringComparer.Ordinal)
            .ToList();

        var totalCalls = items.Sum(item => item.Calls);
        var totalFailures = items.Sum(item => item.Failures);
        var totalDuration = stats.Sum(item => item.Duration);

        return new AiUsageOverview(
            days,
            totalCalls,
            totalFailures,
            totalCalls == 0 ? 0 : Math.Round((totalCalls - totalFailures) / (double)totalCalls, 4),
            degradedCalls,
            items.Sum(item => item.InputTokens),
            items.Sum(item => item.OutputTokens),
            totalCalls == 0 ? 0 : totalDuration / totalCalls,
            items);
    }
}
