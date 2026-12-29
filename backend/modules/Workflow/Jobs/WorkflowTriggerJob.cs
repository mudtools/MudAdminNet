using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using Quartz;

namespace MudAdmin.Modules.Workflow.Jobs;

/// <summary>
/// 流程触发器扫描作业（TIMER 到期 + EVENT 持久化投递 + PENDING 恢复/FAILED 重试）：
/// 由 JobWorker 以 5 秒间隔调度。定时 CAS 与补发记录同事务，执行记录按租约抢占。
/// </summary>
[JobExecutor("workflowTrigger", Group = "workflow", Description = "流程触发器扫描（定时触发与失败重试）")]
public sealed class WorkflowTriggerJob(
    ILogger<WorkflowTriggerJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMediator mediator) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var handled = await mediator.Send(new ScanWorkflowTriggersCommand(true), ct);
        return JobExecutionResult.Success($"触发 {handled} 条");
    }
}
