using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.AiKnowledge.Application.VectorSync;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 知识库外部向量同步与发布任务
/// </summary>
[JobExecutor("aiKnowledgeVectorSync", Group = "mudadmin", Description = "知识库外部向量同步与发布")]
public sealed partial class AiKnowledgeVectorSyncJob(
    ILogger<AiKnowledgeVectorSyncJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory,
    IOptions<AiOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>
    /// 执行任务
    /// </summary>
    /// <param name="context">任务上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>任务执行结果</returns>
    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        // BuiltIn（进程内余弦）在索引期直接完成写入，不产生 outbox/墓碑：本任务无输入，
        // 自检跳过以免高频空转并把"无工作"记成正常执行（sys_job_log 噪声）
        if (string.Equals(options.Value.VectorStore.Provider, AiVectorStoreOptions.BuiltIn,
                StringComparison.OrdinalIgnoreCase))
        {
            return JobExecutionResult.Skipped("外部向量存储未启用（Provider=BuiltIn），跳过同步");
        }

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
