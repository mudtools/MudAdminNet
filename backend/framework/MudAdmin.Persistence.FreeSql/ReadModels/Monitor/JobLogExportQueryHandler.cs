using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 调度执行日志导出 Handler：筛选口径与分页列表完全一致（默认 job_log_id 降序），
/// 不分页；行数上限由导出器的 <c>Excel:MaxExportRows</c> 闸门统一拦截。
/// 读侧走读写分离入口（日志可接受复制延迟）。
/// </summary>
public sealed class GetSysJobLogExportQueryHandler(ReadOnlyDatabase db)
    : IQueryHandler<GetSysJobLogExportQuery, IReadOnlyList<SysJobLogExportVo>>
{
    public async ValueTask<IReadOnlyList<SysJobLogExportVo>> Handle(GetSysJobLogExportQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await db.Orm.Select<SysJobLog>()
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
            .WhereIf(query.EndTime.HasValue, a => a.StartTime < query.EndTime)
            .OrderByDescending(a => a.JobLogId)
            .ToListAsync(a => new SysJobLogExportVo
            {
                JobLogId = a.JobLogId,
                JobName = a.JobName,
                JobGroup = a.JobGroup,
                ExecutorName = a.ExecutorName,
                JobParams = a.JobParams,
                Status = a.Status,
                JobMessage = a.JobMessage,
                ExceptionInfo = a.ExceptionInfo,
                StartTime = a.StartTime,
                StopTime = a.StopTime,
                CostTime = a.CostTime,
                LogType = a.LogType
            }, cancellationToken);

        // 自定义任务的日志 job_name 存 Quartz JobKey（custom-{id}）：批量回填定义展示名，与分页列表口径一致
        var customKeys = rows.Where(row => string.Equals(row.JobGroup, SysJob.CustomGroupName, StringComparison.Ordinal)
                                       && !string.IsNullOrEmpty(row.JobName))
            .Select(row => row.JobName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var displayNames = customKeys.Count == 0
            ? []
            : await db.Orm.Select<SysJob>().Where(job => customKeys.Contains(job.JobKey)).ToListAsync(cancellationToken);
        var displayNameMap = displayNames.ToDictionary(job => job.JobKey, job => job.JobName,
            StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            row.JobDisplayName = displayNameMap.TryGetValue(row.JobName ?? string.Empty, out var name)
                ? name
                : row.JobName;
        }

        return rows;
    }
}
