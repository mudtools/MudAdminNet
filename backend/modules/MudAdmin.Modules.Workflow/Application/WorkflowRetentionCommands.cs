using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>分批清理过期的触发记录、EVENT 投递快照与完成态事件等待记录；重复执行天然幂等。</summary>
public sealed record CleanupWorkflowHistoryCommand : ICommand<int>;

public sealed class CleanupWorkflowHistoryCommandHandler(
    IWorkflowIntegrationRepository repository,
    IOptions<WorkflowIntegrationOptions> options,
    TimeProvider timeProvider) : ICommandHandler<CleanupWorkflowHistoryCommand, int>
{
    private const int BatchSize = 500;
    private const int MaxBatches = 100;

    public async ValueTask<int> Handle(CleanupWorkflowHistoryCommand command, CancellationToken cancellationToken)
    {
        options.Value.ValidateRetentionDays();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var recordCutoff = now.AddDays(-options.Value.TriggerRecordRetentionDays);
        var waitCutoff = now.AddDays(-options.Value.EventWaitRetentionDays);
        var total = 0;
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var deleted = await repository.CleanupTriggerRecordsAsync(recordCutoff, BatchSize, cancellationToken);
            total += deleted;
            if (deleted < BatchSize)
            {
                break;
            }
        }
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var deleted = await repository.CleanupTriggerDeliveriesAsync(recordCutoff, BatchSize, cancellationToken);
            total += deleted;
            if (deleted < BatchSize)
            {
                break;
            }
        }
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var deleted = await repository.CleanupEventWaitsAsync(waitCutoff, BatchSize, cancellationToken);
            total += deleted;
            if (deleted < BatchSize)
            {
                break;
            }
        }
        return total;
    }
}
