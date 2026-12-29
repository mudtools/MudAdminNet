using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>分批清理过期的触发记录、EVENT 投递快照与完成态事件等待记录；重复执行天然幂等。</summary>
public sealed record CleanupWorkflowHistoryCommand : ICommand<int>;

public sealed class CleanupWorkflowHistoryCommandHandler(
    IWorkflowIntegrationRepository repository,
    IOptions<RetentionOptions> retention,
    TimeProvider timeProvider) : ICommandHandler<CleanupWorkflowHistoryCommand, int>
{
    private const int BatchSize = 500;
    private const int MaxBatches = 100;

    public async ValueTask<int> Handle(CleanupWorkflowHistoryCommand command, CancellationToken cancellationToken)
    {
        // Retention 统一语义：≤0 表示不自动清理（保留数据由运维手工处置）。
        // 这里必须先判空再算截止时间——AddDays(-0) 会把 cutoff 落在"现在"，等于一次清空全部历史。
        var recordDays = retention.Value.WorkflowTriggerRecordDays;
        var waitDays = retention.Value.WorkflowEventWaitDays;
        if (recordDays <= 0 && waitDays <= 0)
        {
            return 0;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var total = 0;
        if (recordDays > 0)
        {
            var recordCutoff = now.AddDays(-recordDays);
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
        }

        if (waitDays > 0)
        {
            var waitCutoff = now.AddDays(-waitDays);
            for (var batch = 0; batch < MaxBatches; batch++)
            {
                var deleted = await repository.CleanupEventWaitsAsync(waitCutoff, BatchSize, cancellationToken);
                total += deleted;
                if (deleted < BatchSize)
                {
                    break;
                }
            }
        }

        return total;
    }
}
