using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 用量明细读模型（docs/需求说明-05-AI.md）：按「模型 + 场景」与总览同窗口分页，按创建时间倒序。
/// 调用次数与失败数只计父行、Token 含子轮，因此明细返回父子行并用 IsSubCall 标出子调用，
/// 这样明细里的 Token 合计能与总览对上；Scene 为空的历史行与总览一致归入对话。
/// </summary>
public sealed class GetAiUsageRecordsQueryHandler(
    IFreeSql fsql,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions) : IQueryHandler<GetAiUsageRecordsQuery, PageResult<AiUsageRecord>>
{
    private const int MaxDays = 90;
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    private readonly TimeZoneInfo _zone = displayOptions.Value.Resolve();

    public async ValueTask<PageResult<AiUsageRecord>> Handle(GetAiUsageRecordsQuery query,
        CancellationToken cancellationToken)
    {
        var modelKey = query.ModelKey?.Trim();

        // 下钻必须至少带一个维度（模型 / 用户 / 部门），否则会退化成全表扫描
        if (string.IsNullOrEmpty(modelKey) && query.UserId is null && query.DeptId is null)
        {
            return PageResult.Build<AiUsageRecord>();
        }

        var days = Math.Clamp(query.Days <= 0 ? 7 : query.Days, 1, MaxDays);
        var (start, _) = AiUsageWindows.DayWindow(timeProvider, _zone, -(days - 1));
        var (_, end) = AiUsageWindows.Today(timeProvider, _zone);
        var scene = string.IsNullOrWhiteSpace(query.Scene) ? AiUsageScenes.Chat : query.Scene.Trim();

        // 模型 / 场景 / 用户 / 部门均可空：模型维度下钻传模型，用户 / 部门维度下钻传主键
        var select = fsql.Select<SysAiUsage>()
            .Where(a => a.CreateTime != null && a.CreateTime >= start && a.CreateTime < end);
        if (!string.IsNullOrEmpty(modelKey))
        {
            select = select.Where(a => a.ModelKey == modelKey);
        }

        select = scene == AiUsageScenes.Chat
            ? select.Where(a => a.Scene == null || a.Scene == AiUsageScenes.Chat)
            : select.Where(a => a.Scene == scene);
        if (query.UserId is { } userId)
        {
            select = select.Where(a => a.UserId == userId);
        }

        if (query.DeptId is { } deptId)
        {
            select = select.Where(a => a.DeptId == deptId);
        }

        var total = await select.CountAsync(cancellationToken);
        var pageNum = Math.Max(1, query.PageNum);
        var pageSize = query.PageSize <= 0 ? DefaultPageSize : Math.Min(query.PageSize, MaxPageSize);
        var rows = await select
            .OrderByDescending(a => a.CreateTime)
            .OrderByDescending(a => a.Id)
            .Page(pageNum, pageSize)
            .ToListAsync(a => new
            {
                a.Id,
                a.CreateTime,
                a.UserId,
                a.DeptId,
                a.ModelKey,
                a.ModelName,
                a.Scene,
                a.Success,
                a.Stream,
                a.DegradedFrom,
                a.InputTokens,
                a.OutputTokens,
                a.DurationMs,
                a.ParentTurnId
            }, cancellationToken);

        // 构造投影不经过实体元数据，UtcAop 拿不到属性，需要手工补标 UTC，前端才能转本地时间展示
        var items = rows.Select(row => new AiUsageRecord
        {
            Id = row.Id,
            CreateTime = row.CreateTime is { } time ? DateUtils.EnsureUtc(time) : null,
            UserId = row.UserId,
            DeptId = row.DeptId,
            ModelKey = row.ModelKey,
            ModelName = row.ModelName,
            Scene = row.Scene ?? AiUsageScenes.Chat,
            Success = row.Success,
            Stream = row.Stream,
            DegradedFrom = row.DegradedFrom,
            InputTokens = row.InputTokens,
            OutputTokens = row.OutputTokens,
            DurationMs = row.DurationMs,
            IsSubCall = row.ParentTurnId != null
        }).ToList();
        return PageResult.Build(items, total);
    }
}
