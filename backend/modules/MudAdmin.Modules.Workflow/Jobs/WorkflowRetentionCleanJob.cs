using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Workflow.Application;

namespace MudAdmin.Modules.Workflow.Jobs;

/// <summary>工作流历史清理：触发记录保留 90 天、完成态事件等待保留 30 天，分批物理删除。</summary>
[JobExecutor("workflowRetentionClean", Group = "workflow", Description = "工作流历史数据保留清理")]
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
