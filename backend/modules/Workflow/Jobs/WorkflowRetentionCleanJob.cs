using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using Quartz;

namespace MudAdmin.Modules.Workflow.Jobs;

/// <summary>
/// 工作流历史清理：分批物理删除超过保留期的历史行。保留期统一取自配置节 <c>Retention</c>：
/// <c>Retention:WorkflowTriggerRecordDays</c> 控制触发器执行记录（默认 90 天），
/// <c>Retention:WorkflowEventWaitDays</c> 控制已结束的事件等待行（默认 30 天）；
/// 两者 <c>≤0</c> 均表示不清理。保留期不是本类内的写死常量，调整保留期只改配置。
/// </summary>
[JobExecutor("workflowRetentionClean", Group = "workflow", Description = "工作流历史数据保留清理", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed class WorkflowRetentionCleanJob(
    ILogger<WorkflowRetentionCleanJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IMediator mediator) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var deleted = await mediator.Send(new CleanupWorkflowHistoryCommand(), ct);
        return JobExecutionResult.Success($"清理 {deleted} 条工作流历史记录");
    }
}
