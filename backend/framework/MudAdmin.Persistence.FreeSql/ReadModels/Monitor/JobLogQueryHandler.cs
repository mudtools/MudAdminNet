using FreeSql;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 调度执行日志分页 Handler（默认 job_log_id 降序）。
/// 读侧走读写分离入口：无事务走从库，事务中回退主库（日志可接受复制延迟）。
/// </summary>
public sealed class GetSysJobLogPageQueryHandler(ReadOnlyDatabase db)
    : IQueryHandler<GetSysJobLogPageQuery, PageResult<SysJobLogVo>>
{
    public async ValueTask<PageResult<SysJobLogVo>> Handle(GetSysJobLogPageQuery query, CancellationToken cancellationToken)
    {
        var select = db.Orm.Select<SysJobLog>()
            .WhereIf(!string.IsNullOrEmpty(query.JobName), a => a.JobName!.Contains(query.JobName!))
            .WhereIf(!string.IsNullOrEmpty(query.JobGroup), a => a.JobGroup == query.JobGroup)
            .WhereIf(!string.IsNullOrEmpty(query.ExecutorName), a => a.ExecutorName == query.ExecutorName)
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrEmpty(query.LogType), a => a.LogType == query.LogType)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.JobName!.Contains(query.Keyword!) ||
                a.ExecutorName!.Contains(query.Keyword!) ||
                a.JobMessage!.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.StartTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.StartTime < query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        // 用户排序优先，默认 job_log_id 降序仅作末位 tiebreaker（FreeSql 首个 OrderBy 为主排序）
        foreach (var order in OrderByMapper.Map<SysJobLog>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        select = select.OrderByDescending(a => a.JobLogId);

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysJobLogVo(
                a.JobLogId,
                a.JobName,
                a.JobGroup,
                a.ExecutorName,
                a.JobParams,
                a.Status,
                a.JobMessage,
                a.ExceptionInfo,
                a.StartTime,
                a.StopTime,
                a.CostTime,
                a.LogType,
                null,
                a.MisfireReasonCode,
                a.MisfireCount,
                a.LastMisfireTime), cancellationToken);

        // 自定义任务的日志 job_name 存 Quartz JobKey（custom-{id}）：批量回填定义展示名，避免逐行查库
        var customKeys = rows.Where(row => string.Equals(row.JobGroup, SysJob.CustomGroupName, StringComparison.Ordinal)
                                       && !string.IsNullOrEmpty(row.JobName))
            .Select(row => row.JobName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var displayNames = customKeys.Count == 0
            ? []
            : await db.Orm.Select<SysJob>()
                .Where(job => customKeys.Contains(job.JobKey))
                .ToListAsync(cancellationToken);
        var displayNameMap = displayNames.ToDictionary(job => job.JobKey, job => job.JobName,
            StringComparer.OrdinalIgnoreCase);

        // 构造参数投影不经过实体元数据，UtcAop 拿不到属性、无法标记 Kind（读出为 Unspecified）。
        // 不补标会按浮空时间序列化（无 Z），前端只当作墙上时间原样展示，看起来就是「没有转本地时间」。
        return PageResult.Build(
            rows.Select(row => row with
            {
                LastMisfireTime = AsUtc(row.LastMisfireTime),
                StartTime = AsUtc(row.StartTime),
                StopTime = AsUtc(row.StopTime),
                JobDisplayName = displayNameMap.TryGetValue(row.JobName ?? string.Empty, out var name)
                    ? name
                    : row.JobName
            }).ToList(),
            total);
    }

    private static DateTime? AsUtc(DateTime? value) => value is { } time ? DateUtils.EnsureUtc(time) : null;
}