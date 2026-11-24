using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Workflow.Application;

namespace MudAdmin.Modules.Workflow.Jobs;

/// <summary>
/// 流程触发器扫描作业（flow_trigger TIMER 到期 + flow_trigger_record 失败重试）：
/// 由 JobWorker 的 <c>Scheduling:Jobs</c> 以固定间隔（默认 30s）调度。
/// 多实例可同时运行：定时触发器以 next_fire_at 条件更新抢占，记录重试按 next_retry_at 退避。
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
