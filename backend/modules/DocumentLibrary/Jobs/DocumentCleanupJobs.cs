using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.DocumentLibrary.Jobs;

[JobExecutor("documentRecycleCleanup", Group = "mudadmin", Description = "文档中心回收站过期清理", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed class DocumentRecycleCleanupJob(
    ILogger<DocumentRecycleCleanupJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批删除条数（与命令侧一致，控制事务大小）</summary>
    private const int BatchSize = 100;

    /// <summary>单次执行最多批次数（100×20=2000）：回收站积压时分多日收敛，避免单个任务长时间占库</summary>
    private const int MaxBatches = 20;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Mediator.IMediator>();

        // 命令侧单批只处理 BatchSize 条；本任务循环"满批才继续"，把单日积压分批清干净。
        // 不足一批即视为已到尾部（含被知识引用跳过而未删的条目，留待引用解除后的下一轮）。
        var total = 0;
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            ct.ThrowIfCancellationRequested();
            var purged = await mediator.Send(new PurgeExpiredDocumentsCommand(BatchSize), ct);
            total += purged;
            if (purged < BatchSize)
            {
                break;
            }
        }

        return JobExecutionResult.Success($"彻底删除到期文档 {total} 个");
    }
}

[JobExecutor("documentAccessLogCleanup", Group = "mudadmin", Description = "文档中心访问日志过期清理", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed class DocumentAccessLogCleanupJob(
    ILogger<DocumentAccessLogCleanupJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Mediator.IMediator>();
        var deleted = await mediator.Send(new CleanupDocumentAccessLogsCommand(500), ct);
        return JobExecutionResult.Success($"清理过期访问日志 {deleted} 条");
    }
}
