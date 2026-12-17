using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 用量总览读模型（docs/需求说明-05-AI.md）：聚合全在库侧完成（GroupBy + Count/Sum），不拉明细进内存；
/// 为避免方言差异<b>不</b>用条件聚合（COUNT(CASE WHEN…)），失败数单独分组查询后在内存合并。
/// token 口径：非流式取响应 UsageContent，流式汇总各增量；上游未回传用量时 token 记 0（不估算），
/// 故「上游不支持用量」表现为 token=0 而非错误。
/// 父子轮归因：子智能体调用也写一行，但调用次数/失败数/耗时/降级数只计父行
/// （<see cref="SysAiUsage.ParentTurnId"/> 为空），否则 TotalCalls 随引用深度翻倍；token 含子轮仍全量汇总。
/// <para>维度：<c>model</c>（默认，按模型 + 场景）/ <c>user</c>（按用户 + 场景）/ <c>dept</c>（按部门 + 场景）；
/// 三种维度共用同一套口径与窗口，避免看板切换维度后指标对不上。</para>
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
        var dimension = NormalizeDimension(query.Dimension);

        ISelect<SysAiUsage> Window() => fsql.Select<SysAiUsage>()
            .Where(a => a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end);

        // 父行 = 用户实际发起的一次请求；子行（ParentTurnId 非空）只贡献 token，不重复计数
        ISelect<SysAiUsage> ParentRows() =>
            ApplyFilters(Window().Where(a => a.ParentTurnId == null));

        var stats = new List<RawStat>();
        var failureMap = new Dictionary<string, int>();
        var nameMap = new Dictionary<string, string>();
        var tokenMap = new Dictionary<string, (int Input, int Output)>();

        if (dimension == UsageDimension.Model)
        {
            stats.AddRange(await ParentRows()
                .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
                .ToListAsync(g => new RawStat
                {
                    ModelKey = g.Key.ModelKey,
                    Scene = g.Key.Scene,
                    Calls = g.Count(),
                    Duration = (int)g.Sum(g.Value.DurationMs)
                }, cancellationToken));

            foreach (var row in await ParentRows()
                         .Where(a => !a.Success)
                         .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new { Key = $"{g.Key.ModelKey}\n{g.Key.Scene}", Count = g.Count() },
                             cancellationToken))
            {
                failureMap[row.Key] = row.Count;
            }

            foreach (var row in await ParentRows()
                         .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new { Key = $"{g.Key.ModelKey}\n{g.Key.Scene}", ModelName = g.Max(g.Value.ModelName) },
                             cancellationToken))
            {
                if (!string.IsNullOrWhiteSpace(row.ModelName))
                {
                    nameMap[row.Key] = row.ModelName!;
                }
            }

            foreach (var row in await ApplyFilters(Window())
                         .GroupBy(a => new { a.ModelKey, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new
                         {
                             Key = $"{g.Key.ModelKey}\n{g.Key.Scene}",
                             Input = (int)g.Sum(g.Value.InputTokens),
                             Output = (int)g.Sum(g.Value.OutputTokens)
                         }, cancellationToken))
            {
                tokenMap[row.Key] = (row.Input, row.Output);
            }
        }
        else if (dimension == UsageDimension.User)
        {
            stats.AddRange(await ParentRows()
                .GroupBy(a => new { a.UserId, Scene = a.Scene ?? AiUsageScenes.Chat })
                .ToListAsync(g => new RawStat
                {
                    UserId = g.Key.UserId,
                    Scene = g.Key.Scene,
                    Calls = g.Count(),
                    Duration = (int)g.Sum(g.Value.DurationMs)
                }, cancellationToken));

            foreach (var row in await ParentRows()
                         .Where(a => !a.Success)
                         .GroupBy(a => new { a.UserId, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new { Key = $"{g.Key.UserId}\n{g.Key.Scene}", Count = g.Count() },
                             cancellationToken))
            {
                failureMap[row.Key] = row.Count;
            }

            foreach (var row in await ParentRows()
                         .GroupBy(a => new { a.UserId, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new { Key = $"{g.Key.UserId}\n{g.Key.Scene}", ModelName = g.Max(g.Value.ModelName) },
                             cancellationToken))
            {
                if (!string.IsNullOrWhiteSpace(row.ModelName))
                {
                    nameMap[row.Key] = row.ModelName!;
                }
            }

            foreach (var row in await ApplyFilters(Window())
                         .GroupBy(a => new { a.UserId, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new
                         {
                             Key = $"{g.Key.UserId}\n{g.Key.Scene}",
                             Input = (int)g.Sum(g.Value.InputTokens),
                             Output = (int)g.Sum(g.Value.OutputTokens)
                         }, cancellationToken))
            {
                tokenMap[row.Key] = (row.Input, row.Output);
            }
        }
        else
        {
            stats.AddRange(await ParentRows()
                .GroupBy(a => new { DeptId = a.DeptId ?? 0L, Scene = a.Scene ?? AiUsageScenes.Chat })
                .ToListAsync(g => new RawStat
                {
                    DeptId = g.Key.DeptId,
                    Scene = g.Key.Scene,
                    Calls = g.Count(),
                    Duration = (int)g.Sum(g.Value.DurationMs)
                }, cancellationToken));

            foreach (var row in await ParentRows()
                         .Where(a => !a.Success)
                         .GroupBy(a => new { DeptId = a.DeptId ?? 0L, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new { Key = $"{g.Key.DeptId}\n{g.Key.Scene}", Count = g.Count() },
                             cancellationToken))
            {
                failureMap[row.Key] = row.Count;
            }

            foreach (var row in await ParentRows()
                         .GroupBy(a => new { DeptId = a.DeptId ?? 0L, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new { Key = $"{g.Key.DeptId}\n{g.Key.Scene}", ModelName = g.Max(g.Value.ModelName) },
                             cancellationToken))
            {
                if (!string.IsNullOrWhiteSpace(row.ModelName))
                {
                    nameMap[row.Key] = row.ModelName!;
                }
            }

            foreach (var row in await ApplyFilters(Window())
                         .GroupBy(a => new { DeptId = a.DeptId ?? 0L, Scene = a.Scene ?? AiUsageScenes.Chat })
                         .ToListAsync(g => new
                         {
                             Key = $"{g.Key.DeptId}\n{g.Key.Scene}",
                             Input = (int)g.Sum(g.Value.InputTokens),
                             Output = (int)g.Sum(g.Value.OutputTokens)
                         }, cancellationToken))
            {
                tokenMap[row.Key] = (row.Input, row.Output);
            }
        }

        var degradedCalls = (int)await ParentRows().Where(a => a.DegradedFrom != null).CountAsync(cancellationToken);

        var items = stats
            .Select(item => new AiUsageItem
            {
                Dimension = DimensionKey(dimension),
                ModelKey = item.ModelKey,
                ModelName = nameMap.GetValueOrDefault(KeyOf(item)),
                UserId = item.UserId,
                DeptId = item.DeptId == 0 ? null : item.DeptId,
                Scene = item.Scene,
                Calls = item.Calls,
                Failures = failureMap.GetValueOrDefault(KeyOf(item)),
                InputTokens = tokenMap.TryGetValue(KeyOf(item), out var tokens) ? tokens.Input : 0,
                OutputTokens = tokenMap.TryGetValue(KeyOf(item), out tokens) ? tokens.Output : 0,
                AvgDurationMs = item.Calls == 0 ? 0 : item.Duration / item.Calls
            })
            .OrderByDescending(item => item.Calls)
            .ThenBy(item => item.ModelKey ?? item.UserId?.ToString() ?? item.DeptId?.ToString() ?? string.Empty,
                StringComparer.Ordinal)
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

        string KeyOf(RawStat item) => dimension switch
        {
            UsageDimension.Model => $"{item.ModelKey}\n{item.Scene}",
            UsageDimension.User => $"{item.UserId}\n{item.Scene}",
            _ => $"{item.DeptId ?? 0}\n{item.Scene}"
        };

        ISelect<SysAiUsage> ApplyFilters(ISelect<SysAiUsage> select)
        {
            if (query.UserId is { } userId)
            {
                select = select.Where(a => a.UserId == userId);
            }

            if (query.DeptId is { } deptId)
            {
                select = select.Where(a => a.DeptId == deptId);
            }

            return select;
        }
    }

    private static UsageDimension NormalizeDimension(string? dimension) => dimension?.Trim().ToLowerInvariant() switch
    {
        null or "" or "model" => UsageDimension.Model,
        "user" => UsageDimension.User,
        "dept" => UsageDimension.Dept,
        _ => throw new ServiceException("用量维度仅支持 model / user / dept")
    };

    private static string DimensionKey(UsageDimension dimension) => dimension switch
    {
        UsageDimension.Model => "model",
        UsageDimension.User => "user",
        _ => "dept"
    };

    private enum UsageDimension
    {
        Model,
        User,
        Dept
    }

    /// <summary>分组中间投影：仅承载当前维度关心的键，其余维度为 null</summary>
    private sealed class RawStat
    {
        public string? ModelKey { get; set; }

        public string? ModelName { get; set; }

        public long? UserId { get; set; }

        public long? DeptId { get; set; }

        public string Scene { get; set; } = AiUsageScenes.Chat;

        public int Calls { get; set; }

        public int Duration { get; set; }
    }
}
