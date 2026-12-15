using FreeSql;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 单条执行日志详情读模型（AI 工具 A5）：按主键直读，补自定义任务展示名。
/// 只读库可接受复制延迟；异常全文可能很长，分段由门面负责。
/// </summary>
public sealed class GetSysJobLogDetailQueryHandler(ReadOnlyDatabase db)
    : IQueryHandler<GetSysJobLogDetailQuery, SysJobLogVo?>
{
    public async ValueTask<SysJobLogVo?> Handle(GetSysJobLogDetailQuery query, CancellationToken cancellationToken)
    {
        var row = await db.Orm.Select<SysJobLog>()
            .Where(log => log.JobLogId == query.JobLogId)
            .FirstAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var displayName = row.JobName;
        if (string.Equals(row.JobGroup, SysJob.CustomGroupName, StringComparison.Ordinal))
        {
            var definition = await db.Orm.Select<SysJob>()
                .Where(job => job.JobKey == row.JobName)
                .FirstAsync(cancellationToken);
            displayName = definition?.JobName ?? row.JobName;
        }

        return new SysJobLogVo(
            row.JobLogId,
            row.JobName,
            row.JobGroup,
            row.ExecutorName,
            row.JobParams,
            row.Status,
            row.JobMessage,
            row.ExceptionInfo,
            DateUtils.EnsureUtc(row.StartTime ?? DateTime.MinValue),
            row.StopTime is { } stop ? DateUtils.EnsureUtc(stop) : null,
            row.CostTime,
            row.LogType,
            displayName,
            row.MisfireReasonCode,
            row.MisfireCount,
            row.LastMisfireTime is { } last ? DateUtils.EnsureUtc(last) : null);
    }
}
