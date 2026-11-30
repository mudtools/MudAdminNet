using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

[JobExecutor("aiKnowledgeVectorSync", Group = "mudadmin", Description = "知识库外部向量同步与发布")]
public sealed partial class AiKnowledgeVectorSyncJob(
    ILogger<AiKnowledgeVectorSyncJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateAsyncScope();
        var synchronizer = scope.ServiceProvider.GetRequiredService<AiKnowledgeVectorSynchronizer>();
        var result = await synchronizer.SynchronizeBatchAsync(ct);
        Log.Batch(logger, result.Succeeded, result.Failed);
        return JobExecutionResult.Success($"向量同步成功 {result.Succeeded} 项，失败 {result.Failed} 项");
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "外部向量同步批次完成：成功={Succeeded} 失败={Failed}")]
        public static partial void Batch(ILogger logger, int succeeded, int failed);
    }
}
