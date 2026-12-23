using System.Globalization;
using System.Linq.Expressions;

using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 回答反馈总览读模型（GET /ai/feedback/overview）：统计窗口取展示时区的「今天」折算成 UTC 区间，
/// 只数助手行；比率分母为 0 时返回 null，由前端展示「—」，绝不返回除零占位值。
/// </summary>
public sealed class GetAiFeedbackOverviewQueryHandler(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions) : IQueryHandler<GetAiFeedbackOverviewQuery, AiFeedbackOverview>
{
    private const int MaxDays = 90;

    private readonly TimeZoneInfo _zone = displayOptions.Value.Resolve();

    public async ValueTask<AiFeedbackOverview> Handle(GetAiFeedbackOverviewQuery query,
        CancellationToken cancellationToken)
    {
        // Days 缺省即 7（DTO 默认值）；显式传入的非法值按边界夹取，0/负数落到 1
        var days = Math.Clamp(query.Days, 1, MaxDays);
        var (start, _) = AiUsageWindows.DayWindow(timeProvider, _zone, -(days - 1));
        var (_, end) = AiUsageWindows.Today(timeProvider, _zone);

        // 每次统计都基于新建的查询：FreeSql 的 ISelection 在 CountAsync 后会改写内部投影，
        // 复用同一实例会让后续计数退化成对已聚合结果再计数（返回 1）。
        async Task<int> CountAsync(Expression<Func<SysAiChatTurn, bool>>? extra,
            CancellationToken cancellationToken)
        {
            var select = fsql.Select<SysAiChatTurn>()
                .Where(a => a.Role == SysAiChatTurn.RoleAssistant
                            && a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end);
            if (extra is not null)
            {
                select = select.Where(extra);
            }

            return (int)await select.CountAsync(cancellationToken);
        }

        var total = await CountAsync(null, cancellationToken);
        var good = await CountAsync(a => a.FeedbackRating == AiFeedbackRatings.Good, cancellationToken);
        var bad = await CountAsync(a => a.FeedbackRating == AiFeedbackRatings.Bad, cancellationToken);

        // 已评价数只认 good/bad：历史脏数据不计入分子，避免两个比率口径不一致
        var rated = good + bad;
        return new AiFeedbackOverview(
            days,
            total,
            rated,
            good,
            bad,
            rated == 0 ? null : Math.Round(good / (double)rated, 4),
            total == 0 ? null : Math.Round(rated / (double)total, 4));
    }
}

/// <summary>
/// 回答反馈明细分页读模型（GET /ai/feedback/list）：仅返回<b>已评价</b>的助手轮次，默认按反馈时间倒序。
/// <para>
/// 轮次表不存智能体与会话标识，需要两跳补齐：先按筛选条件分页取轮次，再批量取会话
/// （SessionId / AgentId）与显示名（模型注册表 + 已发布智能体）。摘要在服务端截断，正文不外泄。
/// </para>
/// </summary>
public sealed class GetAiFeedbackListQueryHandler(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    IAiModelRegistry modelRegistry,
    IAiAgentRuntimeReader agentReader) : IQueryHandler<GetAiFeedbackListQuery, PageResult<AiFeedbackRecordItem>>
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;
    private const int MaxDays = 90;
    private const int SnippetMaxLength = 200;

    private readonly TimeZoneInfo _zone = displayOptions.Value.Resolve();

    public async ValueTask<PageResult<AiFeedbackRecordItem>> Handle(GetAiFeedbackListQuery query,
        CancellationToken cancellationToken)
    {
        var rating = NormalizeRating(query.Rating);
        var modelKey = query.ModelKey?.Trim();
        var reasonTag = NormalizeReasonTag(query.ReasonTag);

        var (start, end) = ResolveWindow(query);

        // 每次取数都基于新建的查询：FreeSql 的 ISelection 在 CountAsync 后会改写内部投影，
        // 复用同一实例会让后续分页退化成对已聚合结果再查询。
        ISelect<SysAiChatTurn> Build()
        {
            var select = fsql.Select<SysAiChatTurn>()
                .Where(a => a.Role == SysAiChatTurn.RoleAssistant && a.FeedbackRating != null)
                .Where(a => a.FeedbackTime != null && a.FeedbackTime >= start && a.FeedbackTime < end);
            if (!string.IsNullOrEmpty(rating))
            {
                select = select.Where(a => a.FeedbackRating == rating);
            }

            if (!string.IsNullOrEmpty(modelKey))
            {
                select = select.Where(a => a.ModelKey == modelKey);
            }

            // 轮次表没有智能体列：智能体绑定在会话上，用相关子查询按会话过滤，避免把整表 ID 拉进内存
            if (query.AgentId is { } agentId)
            {
                select = select.Where(a => fsql.Select<SysAiChatSession>()
                    .Where(session => session.Id == a.SessionPk && session.AgentId == agentId)
                    .Any());
            }

            if (reasonTag is not null)
            {
                // 带引号匹配 JSON 数组元素，杜绝子串误伤（如 other 命中 another）
                var quoted = $"\"{reasonTag}\"";
                select = select.Where(a => a.FeedbackReasonTagsJson != null
                                           && a.FeedbackReasonTagsJson.Contains(quoted));
            }

            return select;
        }

        var pageNum = Math.Max(1, query.PageNum);
        var pageSize = query.PageSize <= 0 ? DefaultPageSize : Math.Min(query.PageSize, MaxPageSize);
        var total = await Build().CountAsync(cancellationToken);
        var rows = await Build()
            .OrderByDescending(a => a.FeedbackTime)
            .OrderByDescending(a => a.Id)
            .Page(pageNum, pageSize)
            .ToListAsync(a => new FeedbackTurnRow(
                a.SessionPk, a.Seq, a.ModelKey, a.DegradedFrom, a.Content, a.CitationsJson,
                a.FeedbackRating, a.FeedbackReasonTagsJson, a.FeedbackComment, a.FeedbackTime), cancellationToken);

        var sessions = await LoadSessionsAsync(rows, cancellationToken);
        var modelNames = await LoadModelNamesAsync(cancellationToken);
        var agentNames = await LoadAgentNamesAsync(rows, sessions, cancellationToken);

        var items = rows
            .Select(row =>
            {
                sessions.TryGetValue(row.SessionPk, out var session);
                return new AiFeedbackRecordItem
                {
                    SessionId = session.SessionId ?? string.Empty,
                    Seq = row.Seq,
                    ModelKey = row.ModelKey,
                    ModelName = row.ModelKey is null ? null : modelNames.GetValueOrDefault(row.ModelKey),
                    DegradedFrom = row.DegradedFrom,
                    AgentId = session.AgentId?.ToString(CultureInfo.InvariantCulture),
                    AgentName = session.AgentId is null ? null : agentNames.GetValueOrDefault(session.AgentId.Value),
                    Rating = row.FeedbackRating ?? string.Empty,
                    ReasonTags = AiFeedbackReasonTagsJson.Deserialize(row.FeedbackReasonTagsJson),
                    Comment = row.FeedbackComment,
                    ContentSnippet = Snippet(row.Content),
                    CitationCount = AiCitationJson.Deserialize(row.CitationsJson).Count,
                    FeedbackTime = row.FeedbackTime is { } time ? DateUtils.EnsureUtc(time) : null
                };
            })
            .ToList();

        return PageResult.Build(items, total);
    }

    /// <summary>显式时间区间优先（闭开区间，沿用全库既有的 BeginTime/EndTime 口径）；否则回退最近 Days 天。</summary>
    private (DateTime Start, DateTime End) ResolveWindow(GetAiFeedbackListQuery query)
    {
        if (query.BeginTime.HasValue || query.EndTime.HasValue)
        {
            return (query.BeginTime ?? DateTime.MinValue, query.EndTime ?? DateTime.MaxValue);
        }

        var days = Math.Clamp(query.Days, 1, MaxDays);
        var (start, _) = AiUsageWindows.DayWindow(timeProvider, _zone, -(days - 1));
        var (_, end) = AiUsageWindows.Today(timeProvider, _zone);
        return (start, end);
    }

    private static string? NormalizeRating(string? rating)
    {
        var value = rating?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        // 非法评级按"不过滤"处理：既不拼进 SQL 比较，也不报错打断列表（前端只会传 good/bad）
        return AiFeedbackRatings.IsValid(value) ? value : null;
    }

    /// <summary>非法原因码直接当作"无匹配"处理：既不放行 SQL 通配注入，也不抛异常打断列表。</summary>
    private static string? NormalizeReasonTag(string? reasonTag)
    {
        var value = reasonTag?.Trim();
        return string.IsNullOrEmpty(value) || !AiFeedbackReasons.IsValid(value) ? null : value;
    }

    private async Task<IReadOnlyDictionary<long, (string? SessionId, long? AgentId)>> LoadSessionsAsync(
        IReadOnlyList<FeedbackTurnRow> rows, CancellationToken cancellationToken)
    {
        var pks = rows.Select(row => row.SessionPk).Distinct().ToArray();
        if (pks.Length == 0)
        {
            return new Dictionary<long, (string?, long?)>();
        }

        var pairs = await fsql.Select<SysAiChatSession>()
            .Where(s => pks.Contains(s.Id))
            .ToListAsync(s => new { s.Id, s.SessionId, s.AgentId }, cancellationToken);
        return pairs.ToDictionary(p => p.Id, p => ((string?)p.SessionId, p.AgentId));
    }

    private async Task<IReadOnlyDictionary<string, string>> LoadModelNamesAsync(CancellationToken cancellationToken)
    {
        var models = await modelRegistry.ListEnabledAsync(cancellationToken);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in models)
        {
            map[model.ModelKey] = model.DisplayName;
        }

        return map;
    }

    private async Task<IReadOnlyDictionary<long, string>> LoadAgentNamesAsync(IReadOnlyList<FeedbackTurnRow> rows,
        IReadOnlyDictionary<long, (string? SessionId, long? AgentId)> sessions, CancellationToken cancellationToken)
    {
        var ids = rows.Select(row => sessions.GetValueOrDefault(row.SessionPk).AgentId)
            .OfType<long>()
            .Distinct()
            .ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        // domain 为空按管理端处理，与治理侧口径一致：停用资产仍可显示名称
        var agents = await agentReader.ListPublishedByIdsAsync(ids, domain: null, cancellationToken);
        return agents.ToDictionary(agent => agent.AgentId, agent => agent.Name);
    }

    /// <summary>摘要截断：超长按字符截断并补省略号；换行压成空格，避免表格错位。</summary>
    private static string Snippet(string content)
    {
        var text = content.ReplaceLineEndings(" ").Trim();
        return text.Length <= SnippetMaxLength ? text : text[..SnippetMaxLength] + "…";
    }

    /// <summary>明细分页投影行：只取展示必需字段，正文不出读模型边界。</summary>
    private sealed record FeedbackTurnRow(
        long SessionPk,
        int Seq,
        string? ModelKey,
        string? DegradedFrom,
        string Content,
        string? CitationsJson,
        string? FeedbackRating,
        string? FeedbackReasonTagsJson,
        string? FeedbackComment,
        DateTime? FeedbackTime);
}
