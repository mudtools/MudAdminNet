using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Application.Monitor;

/// <summary>批量删除调度执行日志（DELETE /monitor/jobLog/{jobLogIds}）</summary>
public sealed record DeleteSysJobLogCommand(long[] Ids) : ICommand<object?>;

/// <summary>清空调度执行日志（DELETE /monitor/jobLog/clean）</summary>
public sealed record CleanSysJobLogCommand : ICommand<object?>;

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
