using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Modules.AiKnowledge.Application.Compile;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 索引完成编译钩子：向量发布成功后按文档当前已发布代次登记数据库编译任务（异步入队、不阻塞索引响应）。
/// 编译是只读旁路：入队失败或编译失败都不影响索引完成状态；重复索引由任务合并与 digest 复用收敛。
/// </summary>
public sealed partial class IndexCompileStage(
    IAiKnowledgeStore store,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeCompileQueueStore compileStore,
    AiKnowledgeCompileWakeup wakeup,
    IOptions<AiRagOptions> ragOptions,
    ILogger<IndexCompileStage> logger)
{
    /// <summary>投递单篇文档的自动编译任务；总开关关闭时不登记，避免无人消费的任务行。</summary>
    public async ValueTask EnqueueAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        var knowledge = await store.GetAsync(knowledgeId, ct);
        if (!(knowledge?.CompileEnabled ?? ragOptions.Value.Compile.Enabled))
        {
            return;
        }

        var document = await documentStore.GetDocumentAsync(documentId, ct);
        if (document is null || document.KnowledgeId != knowledgeId)
        {
            return;
        }

        // 编译入队是索引完成后的只读旁路：数据库抖动等失败只记录，绝不能反过来把已发布成功的索引判为失败。
        // 漏登记由派发器周期对账兜底补投，不会永久丢失。
        try
        {
            await compileStore.RequestAsync(new CompileEnqueueIntent(knowledgeId, document.Id,
                document.IndexGeneration, Force: false, Priority: Domain.AiKnowledgeCompileState.AutomaticPriority,
                Source: CompileEnqueueIntent.SourceIndex), ct);
            wakeup.Signal();
            Log.Enqueued(logger, knowledgeId, documentId, document.IndexGeneration);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.EnqueueFailed(logger, ex, knowledgeId, documentId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "索引完成，已投递编译任务：knowledgeId={KnowledgeId}, documentId={DocumentId}, generation={IndexGeneration}")]
        public static partial void Enqueued(ILogger logger, long knowledgeId, long documentId, int indexGeneration);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "索引完成后编译任务投递失败（不影响索引结果，由周期对账兜底）：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void EnqueueFailed(ILogger logger, Exception exception, long knowledgeId,
            long documentId);
    }
}
