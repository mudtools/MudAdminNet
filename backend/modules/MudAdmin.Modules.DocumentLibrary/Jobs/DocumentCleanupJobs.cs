using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.DocumentLibrary.Jobs;

[JobExecutor("documentRecycleCleanup", Group = "mudadmin", Description = "文档中心回收站过期清理")]
public sealed class DocumentRecycleCleanupJob(
    ILogger<DocumentRecycleCleanupJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Mediator.IMediator>();
        var purged = await mediator.Send(new PurgeExpiredDocumentsCommand(100), ct);
        return JobExecutionResult.Success($"彻底删除到期文档 {purged} 个");
    }
}

[JobExecutor("documentAccessLogCleanup", Group = "mudadmin", Description = "文档中心访问日志过期清理")]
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
