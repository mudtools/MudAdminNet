using FreeSql;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using Quartz;

namespace MudAdmin.Modules.Workflow.Jobs;

/// <summary>
/// 流程定时事件扫描作业（flow_event_wait TIMER_CATCH 周期触发）：
/// 由 JobWorker 的 <c>SchedulingSlices:Job:Jobs</c> 以固定间隔（默认 30s）调度。
/// 多实例可同时运行：每条到期行先按 status 条件更新抢占（lock_owner/lock_until），
/// 抢占失败即跳过；租约过期由下一轮扫描回收，进程崩溃不会留下永久占用的行。
/// </summary>
[JobExecutor("workflowEventTimer", Group = "workflow", Description = "流程定时事件扫描（flow_event_wait TIMER_CATCH）")]
public sealed class WorkflowEventTimerJob(
    ILogger<WorkflowEventTimerJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMediator mediator) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var fired = await mediator.Send(new ScanEventTimersCommand(100), ct);
        return JobExecutionResult.Success($"触发 {fired} 条定时事件");
    }
}
