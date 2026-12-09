using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 知识库文档向量索引任务
/// </summary>
[JobExecutor("aiKnowledgeIndex", Group = "mudadmin", Description = "知识库文档向量索引")]
public sealed partial class AiKnowledgeIndexJob(
    ILogger<AiKnowledgeIndexJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory,
    IOptions<AiRagOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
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
        var batchSize = Math.Clamp(options.Value.IndexBatchSize, 1, 100);
        using var scope = scopeFactory.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Mediator.IMediator>();
        var documentIds = await mediator.Send(new GetPendingAiKnowledgeDocumentIdsQuery(batchSize), ct);
        var succeeded = 0;
        var failed = 0;
        foreach (var documentId in documentIds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var documentScope = scopeFactory.CreateAsyncScope();
                var indexer = documentScope.ServiceProvider.GetRequiredService<AiKnowledgeIndexer>();
                if (await indexer.IndexAsync(documentId, ct))
                {
                    succeeded++;
                }
                else
                {
                    failed++;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                Log.IndexDocumentFailed(logger, ex, documentId);
            }
        }
        Log.IndexBatch(logger, documentIds.Count, succeeded, failed);
        return JobExecutionResult.Success($"扫描 {documentIds.Count} 篇文档，成功索引 {succeeded} 篇，失败 {failed} 篇");
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "知识索引批次完成：扫描={Scanned} 成功={Succeeded} 失败={Failed}")]
        public static partial void IndexBatch(ILogger logger, int scanned, int succeeded, int failed);

        [LoggerMessage(Level = LogLevel.Warning, Message = "知识文档索引批次内失败：documentId={DocumentId}")]
        public static partial void IndexDocumentFailed(ILogger logger, Exception exception, long documentId);
    }
}
