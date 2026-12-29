using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程监控概览 Handler：只做只读统计，近 30 天实例/历史任务在内存聚合（跨数据库安全），
/// 待办数与到期事件等待走数据库计数。
/// </summary>
public sealed class GetWorkflowMonitorOverviewQueryHandler(IFreeSql fsql, TimeProvider timeProvider, IDictService dictService)
    : IQueryHandler<GetWorkflowMonitorOverviewQuery, WorkflowMonitorOverviewVo>
{
    private static readonly string[] StatusOrder =
    [
        WorkflowStatus.Draft,
        WorkflowStatus.Waiting,
        WorkflowStatus.Back,
        WorkflowStatus.Cancel,
        WorkflowStatus.Finish,
        WorkflowStatus.Invalid,
        WorkflowStatus.Termination
    ];

    public async ValueTask<WorkflowMonitorOverviewVo> Handle(GetWorkflowMonitorOverviewQuery query,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var today = now.Date;
        var since = today.AddDays(-29);
        var trendDays = Math.Clamp(query.TrendDays, 1, 30);

        var instances = await fsql.Select<FlowInstance>()
            .Where(a => a.CreateTime >= since && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => new { a.FlowStatus, a.CreateTime, a.UpdateTime }, cancellationToken);
        var pendingTasks = await fsql.Select<FlowTask>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .CountAsync(cancellationToken);
        var dueWaits = await fsql.Select<FlowEventWait>()
            .Where(a => a.Status == WorkflowEventWaitStatus.Waiting
                        && a.NextTriggerAt != null && a.NextTriggerAt <= now
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .CountAsync(cancellationToken);
        var hisTasks = await fsql.Select<FlowHisTask>()
            .Where(a => a.CreateTime >= since && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => new { a.FlowStatus }, cancellationToken);
        var todayStarted = await fsql.Select<FlowInstance>()
            .Where(a => a.CreateTime >= today && (a.DelFlag == null || a.DelFlag != "1"))
            .CountAsync(cancellationToken);
        var todayFinished = await fsql.Select<FlowInstance>()
            .Where(a => a.UpdateTime >= today
                        && (a.FlowStatus == WorkflowStatus.Finish || a.FlowStatus == WorkflowStatus.Invalid
                            || a.FlowStatus == WorkflowStatus.Termination)
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .CountAsync(cancellationToken);

        var running = new HashSet<string>(WorkflowStatus.Running, StringComparer.Ordinal);
        var finishedStatuses = new HashSet<string>(WorkflowStatus.Finished, StringComparer.Ordinal);

        var finishedInstances = instances.Where(item => finishedStatuses.Contains(item.FlowStatus)).ToList();
        var durations = finishedInstances
            .Where(item => item.CreateTime is not null && item.UpdateTime is not null)
            .Select(item => (item.UpdateTime!.Value - item.CreateTime!.Value).TotalMinutes)
            .Where(minutes => minutes >= 0)
            .ToList();

        var statusLabels = await dictService.GetAllDictAsync(WorkflowConstants.BusinessStatusDict, cancellationToken);
        var distribution = StatusOrder.Select(item => new WorkflowMonitorStatusItemVo
        {
            Status = item,
            Label = statusLabels.GetValueOrDefault(item, item),
            Count = instances.Count(row => string.Equals(row.FlowStatus, item, StringComparison.Ordinal))
        }).ToList();

        var trend = new List<WorkflowMonitorTrendItemVo>();
        for (var offset = trendDays - 1; offset >= 0; offset--)
        {
            var date = today.AddDays(-offset);
            trend.Add(new WorkflowMonitorTrendItemVo
            {
                Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Started = instances.Count(item => item.CreateTime is { } created && created.Date == date),
                Finished = finishedInstances.Count(item => item.UpdateTime is { } updated && updated.Date == date)
            });
        }

        return new WorkflowMonitorOverviewVo
        {
            GeneratedAt = now,
            TotalInstances = instances.Count,
            ActiveInstances = instances.Count(item => running.Contains(item.FlowStatus)),
            FinishedInstances = finishedInstances.Count,
            PendingTasks = (int)pendingTasks,
            DueEventWaits = (int)dueWaits,
            TodayStarted = (int)todayStarted,
            TodayFinished = (int)todayFinished,
            AvgDurationMinutes = durations.Count == 0 ? 0 : Math.Round(durations.Average(), 1),
            AutoPassRate = hisTasks.Count == 0
                ? 0
                : Math.Round(hisTasks.Count(item =>
                    string.Equals(item.FlowStatus, WorkflowTaskStatus.AutoPass, StringComparison.Ordinal))
                    / (double)hisTasks.Count, 3),
            StatusDistribution = distribution,
            DailyTrend = trend
        };
    }
}
