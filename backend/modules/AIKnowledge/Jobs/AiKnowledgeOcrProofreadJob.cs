using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Jobs;

/// <summary>
/// 知识库 OCR 校对增量发布兜底任务：发布/恢复机器结果已由请求事件即时派发，
/// 本任务只拾取滞留超过一个扫描周期的待执行任务与过期租约残留。
/// 分离部署未装配消息传输时事件不可跨进程投递，即时性退化为本任务周期。
/// </summary>
[JobExecutor("aiKnowledgeOcrProofread", Group = "mudadmin", Description = "知识库 OCR 校对增量更新兜底")]
public sealed partial class AiKnowledgeOcrProofreadJob(
    ILogger<AiKnowledgeOcrProofreadJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory,
    AiKnowledgeOcrProofreadRunner runner,
    IOptions<AiRagOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>兜底只捞滞留超过该秒数的待执行任务，给事件驱动的即时派发留出窗口。</summary>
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
        var taskIds = await mediator.Send(
            new GetPendingAiKnowledgeOcrProofreadTaskIdsQuery(batchSize, FallbackPendingAgeSeconds), ct);
        var succeeded = 0;
        var failed = 0;
        foreach (var taskId in taskIds)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // 单任务执行入口与事件驱动派发服务一致：独立作用域 + 失败隔离。
                if (await runner.RunAsync(taskId, ct))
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
                Log.ProofreadTaskFailed(logger, ex, taskId);
            }
        }
        Log.ProofreadBatch(logger, taskIds.Count, succeeded, failed);
        return JobExecutionResult.Success($"扫描 {taskIds.Count} 个校对任务，成功收口 {succeeded} 个，失败 {failed} 个");
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "知识校对批次完成：扫描={Scanned} 成功={Succeeded} 失败={Failed}")]
        public static partial void ProofreadBatch(ILogger logger, int scanned, int succeeded, int failed);

        [LoggerMessage(Level = LogLevel.Warning, Message = "校对发布批次内失败：taskId={TaskId}")]
        public static partial void ProofreadTaskFailed(ILogger logger, Exception exception, long taskId);
    }
}
