using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Integration;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 扫描流程触发器（TIMER 到期触发 + 失败记录退避重试）；返回本轮处理条数。
/// 不开事务：定时下次触发时间由 CAS 抢占、单条记录的状态回写彼此独立，失败不阻断整批。
/// </summary>
public sealed record ScanWorkflowTriggersCommand(bool IncludeRetries = true) : ICommand<int>;

/// <summary>触发器扫描 Handler：先跑到期定时器，再重试失败记录（两者都有各自的幂等键）。</summary>
public sealed partial class ScanWorkflowTriggersCommandHandler(
    WorkflowTriggerDispatcher dispatcher,
    TimeProvider timeProvider,
    ILogger<ScanWorkflowTriggersCommandHandler> logger) : ICommandHandler<ScanWorkflowTriggersCommand, int>
{
    public async ValueTask<int> Handle(ScanWorkflowTriggersCommand command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var fired = await dispatcher.RunDueTimersAsync(now, cancellationToken);
        var retried = command.IncludeRetries
            ? await dispatcher.RetryFailedRecordsAsync(now, cancellationToken)
            : 0;
        if (fired > 0 || retried > 0)
        {
            Log.LogInformation1(logger, fired, retried);
        }
        return fired + retried;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程触发器扫描完成：定时触发 {Fired} 条、失败重试 {Retried} 条")]
        public static partial void LogInformation1(ILogger logger, int fired, int retried);
    }
}
