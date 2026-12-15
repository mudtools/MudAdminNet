using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 用量总览读模型（docs/需求说明-05-AI.md）：聚合全在库侧完成（GroupBy + Count/Sum），不拉明细进内存；
/// 为避免方言差异<b>不</b>用条件聚合（COUNT(CASE WHEN…)），失败数单独分组查询后在内存合并。
/// token 口径：非流式取响应 UsageContent，流式汇总各增量；上游未回传用量时 token 记 0（不估算），
/// 故「上游不支持用量」表现为 token=0 而非错误。
/// 父子轮归因：子智能体调用也写一行，但调用次数/失败数/耗时/降级数只计父行
/// （<see cref="SysAiUsage.ParentTurnId"/> 为空），否则 TotalCalls 随引用深度翻倍；token 含子轮仍全量汇总。
/// </summary>
public sealed class GetAiUsageOverviewQueryHandler(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions) : IQueryHandler<GetAiUsageOverviewQuery, AiUsageOverview>
{
    /// <summary>窗口上限：防止一次拉取过长区间把看板拖慢</summary>
    private const int MaxDays = 90;

    private readonly TimeZoneInfo _zone = displayOptions.Value.Resolve();

    public async ValueTask<AiUsageOverview> Handle(GetAiUsageOverviewQuery query, CancellationToken cancellationToken)
    {
        var days = Math.Clamp(query.Days <= 0 ? 7 : query.Days, 1, MaxDays);
        var (start, _) = AiUsageWindows.DayWindow(timeProvider, _zone, -(days - 1));
        var (_, end) = AiUsageWindows.Today(timeProvider, _zone);

        ISelect<SysAiUsage> Window() => fsql.Select<SysAiUsage>()
            .Where(a => a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end);

        // 父行 = 用户实际发起的一次请求；子行（ParentTurnId 非空）只贡献 token，不重复计数
        ISelect<SysAiUsage> ParentRows() => Window().Where(a => a.ParentTurnId == null);

        // 按「模型 + 场景」分组：对话与后台链路（索引/检索/记忆）分列统计，互不污染指标；
        // 历史行 Scene 为空统一按对话归并，避免加列后老数据整片落进 null 分组。
        var stats = await ParentRows()
            .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
            .ToListAsync(g => new
            {
                g.Key.ModelKey,
                g.Key.Scene,
                Calls = g.Count(),
                Duration = (int)g.Sum(g.Value.DurationMs)
            }, cancellationToken);

        var failures = await ParentRows()
            .Where(a => !a.Success)
            .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
            .ToListAsync(g => new { g.Key.ModelKey, g.Key.Scene, Count = g.Count() }, cancellationToken);

        var names = await ParentRows()
            .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
            .ToListAsync(g => new { g.Key.ModelKey, g.Key.Scene, ModelName = g.Max(g.Value.ModelName) },
                cancellationToken);

        var degradedCalls = (int)await ParentRows().Where(a => a.DegradedFrom != null).CountAsync(cancellationToken);

        // token 含子轮：子智能体的模型调用也是真实成本
        var tokenStats = await Window()
            .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
            .ToListAsync(g => new
            {
                g.Key.ModelKey,
                g.Key.Scene,
                Input = (int)g.Sum(g.Value.InputTokens),
                Output = (int)g.Sum(g.Value.OutputTokens)
            }, cancellationToken);

        var failureMap = failures.ToDictionary(item => (item.ModelKey, item.Scene), item => item.Count);
        var nameMap = names
            .Where(item => !string.IsNullOrWhiteSpace(item.ModelName))
            .ToDictionary(item => (item.ModelKey, item.Scene), item => item.ModelName!);
        var tokenMap = tokenStats.ToDictionary(item => (item.ModelKey, item.Scene),
            item => (item.Input, item.Output));

        var items = stats
            .Select(item => new AiUsageItem(
                item.ModelKey,
                nameMap.GetValueOrDefault((item.ModelKey, item.Scene)),
                item.Scene,
                item.Calls,
                failureMap.GetValueOrDefault((item.ModelKey, item.Scene)),
                tokenMap.TryGetValue((item.ModelKey, item.Scene), out var tokens) ? tokens.Input : 0,
                tokenMap.TryGetValue((item.ModelKey, item.Scene), out tokens) ? tokens.Output : 0,
                item.Calls == 0 ? 0 : item.Duration / item.Calls))
            .OrderByDescending(item => item.Calls)
            .ThenBy(item => item.ModelKey, StringComparer.Ordinal)
            .ThenBy(item => item.Scene, StringComparer.Ordinal)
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