using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/JobLogQueryHandler.cs。

/// <summary>
/// 调度执行日志分页（GET /monitor/jobLog/list）：
/// jobName 模糊、jobGroup/executorName 等值、status 等值、开始时间区间（半开）；默认 job_log_id 降序。
/// </summary>
public sealed record GetSysJobLogPageQuery(
    PageQuery Page,
    string? JobName,
    string? JobGroup,
    string? ExecutorName,
    string? Status,
    string? LogType,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<PageResult<SysJobLogVo>>;

/// <summary>
/// 调度执行日志导出（POST /monitor/jobLog/export）：筛选口径与列表一致，不分页。
/// </summary>
public sealed record GetSysJobLogExportQuery(
    string? JobName,
    string? JobGroup,
    string? ExecutorName,
    string? Status,
    string? LogType,
    DateTime? BeginTime,
    DateTime? EndTime,
    string? Keyword) : IQuery<IReadOnlyList<SysJobLogExportVo>>;

/// <summary>单条调度执行日志详情（AI 工具 A5 异常全文续读；含自定义任务展示名）</summary>
public sealed record GetSysJobLogDetailQuery(long JobLogId) : IQuery<SysJobLogVo?>;

/// <summary>批量删除调度执行日志（DELETE /monitor/jobLog/{jobLogIds}）</summary>
public sealed record DeleteSysJobLogCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>清空调度执行日志（DELETE /monitor/jobLog/clean）</summary>
public sealed record CleanSysJobLogCommand : ICommand<object?>, ITransactionalCommand;

/// <summary>调度日志删除 Handler</summary>
public sealed class DeleteSysJobLogCommandHandler(ISysLogRepository repository)
    : ICommandHandler<DeleteSysJobLogCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysJobLogCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteJobLogsAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}

/// <summary>调度日志清空 Handler</summary>
public sealed class CleanSysJobLogCommandHandler(ISysLogRepository repository)
    : ICommandHandler<CleanSysJobLogCommand, object?>
{
    public async ValueTask<object?> Handle(CleanSysJobLogCommand command, CancellationToken cancellationToken)
    {
        await repository.CleanJobLogsAsync(cancellationToken);
        return null;
    }
}