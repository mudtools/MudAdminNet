using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 知识库文档向量索引兜底任务：上传/导入/重跑已由索引请求事件即时派发，
/// 本任务只拾取滞留超过一个扫描周期的待索引文档与过期租约残留。
/// 分离部署未装配消息传输时事件不可跨进程投递，即时性退化为本任务周期（见 docs/PRD/RAG能力完善方案.md）。
/// </summary>
[JobExecutor("aiKnowledgeIndex", Group = "mudadmin", Description = "知识库文档向量索引")]
public sealed partial class AiKnowledgeIndexJob(
    ILogger<AiKnowledgeIndexJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory,
    AiKnowledgeIndexRunner runner,
    IOptions<AiRagOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>兜底只捞滞留超过该秒数的待索引文档，给事件驱动的即时派发留出窗口。</summary>
    private const int FallbackPendingAgeSeconds = 60;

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
        var documentIds = await mediator.Send(
            new GetPendingAiKnowledgeDocumentIdsQuery(batchSize, FallbackPendingAgeSeconds), ct);
        var succeeded = 0;
        var failed = 0;
        foreach (var documentId in documentIds)
        {
                ct.ThrowIfCancellationRequested();
                try
                {
                    // 单篇执行入口与事件驱动派发服务一致：独立作用域 + 失败隔离。
                    if (await runner.RunAsync(documentId, ct))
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
