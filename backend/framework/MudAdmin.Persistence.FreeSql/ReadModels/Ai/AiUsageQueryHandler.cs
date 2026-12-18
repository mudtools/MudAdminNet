using System.Globalization;
using System.Linq.Expressions;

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
/// 三个维度只提供「分组键 + 身份回填」差异（匿名类型键经 describe 归一），
/// 调用数 / 失败数 / 模型名 / token 四类库侧聚合与结果合成共用 <see cref="AggregateAsync{TKey}"/> 骨架，
/// 避免三段逐行复制导致切换维度后指标口径漂移。</para>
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

        // 父行 = 用户实际发起的一次请求；子行（ParentTurnId 非空）只贡献 token，不重复计数。
        // FreeSql 的 GroupBy 会污染被复用的 ISelect 实例，故按次新建查询而非共享同一个对象。
        ISelect<SysAiUsage> ParentRows() => ApplyFilters(Window().Where(a => a.ParentTurnId == null));
        ISelect<SysAiUsage> TokenRows() => ApplyFilters(Window());
        var dimension = NormalizeDimension(query.Dimension);

        return dimension switch
        {
            "user" => await AggregateAsync(days, dimension, ParentRows, TokenRows,
                a => new { Key = a.UserId, Scene = a.Scene == null || a.Scene == "" ? AiUsageScenes.Chat : a.Scene },
                key => (key.Key.ToString(CultureInfo.InvariantCulture), NormalizeScene(key.Scene)),
                (item, identity) => item.UserId = long.Parse(identity, CultureInfo.InvariantCulture),
                cancellationToken),
            "dept" => await AggregateAsync(days, dimension, ParentRows, TokenRows,
                a => new { Key = a.DeptId ?? 0L, Scene = a.Scene == null || a.Scene == "" ? AiUsageScenes.Chat : a.Scene },
                key => (key.Key.ToString(CultureInfo.InvariantCulture), NormalizeScene(key.Scene)),
                (item, identity) => item.DeptId = identity == "0" ? null : long.Parse(identity, CultureInfo.InvariantCulture),
                cancellationToken),
            _ => await AggregateAsync(days, dimension, ParentRows, TokenRows,
                a => new { Key = a.ModelKey ?? string.Empty, Scene = a.Scene == null || a.Scene == "" ? AiUsageScenes.Chat : a.Scene },
                key => (key.Key, NormalizeScene(key.Scene)),
                (item, identity) => item.ModelKey = identity,
                cancellationToken)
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

    /// <summary>
    /// 维度共享骨架：基础统计（父行）、失败数（父行）、模型名（父行）、token（含子轮）四类库侧聚合，
    /// 之后统一合成、排序并汇总。三个维度仅 keyOf / describe / bindIdentity 不同。
    /// </summary>
    private static async Task<AiUsageOverview> AggregateAsync<TKey>(
        int days,
        string dimension,
        Func<ISelect<SysAiUsage>> parentRows,
        Func<ISelect<SysAiUsage>> tokenRows,
        Expression<Func<SysAiUsage, TKey>> keyOf,
        Func<TKey, (string Identity, string Scene)> describe,
        Action<AiUsageItem, string> bindIdentity,
        CancellationToken ct)
    {
        var stats = new List<UsageRawStat>();
        foreach (var group in await parentRows().GroupBy(keyOf)
                     .ToListAsync(g => new { g.Key, Calls = g.Count(), Duration = (int)g.Sum(g.Value.DurationMs) }, ct))
        {
            var (identity, scene) = describe(group.Key);
            stats.Add(new UsageRawStat(identity, scene, group.Calls, group.Duration));
        }

        var failureMap = new Dictionary<string, int>();
        foreach (var group in await parentRows().Where(a => !a.Success).GroupBy(keyOf)
                     .ToListAsync(g => new { g.Key, Count = g.Count() }, ct))
        {
            var (identity, scene) = describe(group.Key);
            failureMap[UsageRawStat.MapKeyOf(identity, scene)] = group.Count;
        }

        var nameMap = new Dictionary<string, string>();
        foreach (var group in await parentRows().GroupBy(keyOf)
                     .ToListAsync(g => new { g.Key, ModelName = g.Max(g.Value.ModelName) }, ct))
        {
            if (!string.IsNullOrWhiteSpace(group.ModelName))
            {
                var (identity, scene) = describe(group.Key);
                nameMap[UsageRawStat.MapKeyOf(identity, scene)] = group.ModelName!;
            }
        }

        var tokenMap = new Dictionary<string, (int Input, int Output)>();
        foreach (var group in await tokenRows().GroupBy(keyOf)
                     .ToListAsync(g => new
                     {
                         g.Key,
                         Input = (int)g.Sum(g.Value.InputTokens),
                         Output = (int)g.Sum(g.Value.OutputTokens)
                     }, ct))
        {
            var (identity, scene) = describe(group.Key);
            tokenMap[UsageRawStat.MapKeyOf(identity, scene)] = (group.Input, group.Output);
        }

        var degradedCalls = (int)await parentRows().Where(a => a.DegradedFrom != null).CountAsync(ct);

        var items = stats
            .Select(item =>
            {
                var mapped = new AiUsageItem
                {
                    Dimension = dimension,
                    ModelName = nameMap.GetValueOrDefault(item.MapKey),
                    Scene = item.Scene,
                    Calls = item.Calls,
                    Failures = failureMap.GetValueOrDefault(item.MapKey),
                    InputTokens = tokenMap.TryGetValue(item.MapKey, out var tokens) ? tokens.Input : 0,
                    OutputTokens = tokenMap.TryGetValue(item.MapKey, out tokens) ? tokens.Output : 0,
                    AvgDurationMs = item.Calls == 0 ? 0 : item.Duration / item.Calls
                };
                bindIdentity(mapped, item.IdentityKey);
                return mapped;
            })
            .OrderByDescending(item => item.Calls)
            .ThenBy(item => item.ModelKey ?? item.UserId?.ToString(CultureInfo.InvariantCulture)
                ?? item.DeptId?.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal)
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

    /// <summary>分组结果里的空场景再兜底归并到对话（库侧分组键已用同样的条件表达式归一）。</summary>
    private static string NormalizeScene(string? scene)
        => string.IsNullOrWhiteSpace(scene) ? AiUsageScenes.Chat : scene;

    private static string NormalizeDimension(string? dimension) => dimension?.Trim().ToLowerInvariant() switch
    {
        null or "" or "model" => "model",
        "user" => "user",
        "dept" => "dept",
        _ => throw new ServiceException("用量维度仅支持 model / user / dept")
    };

    /// <summary>分组中间投影：身份键 + 场景 + 库侧聚合值；MapKey 为跨查询合并用的复合键。</summary>
    private sealed record UsageRawStat(string IdentityKey, string Scene, int Calls, int Duration)
    {
        public string MapKey { get; } = MapKeyOf(IdentityKey, Scene);

        public static string MapKeyOf(string identity, string scene) => $"{identity}\n{scene}";
    }
}
