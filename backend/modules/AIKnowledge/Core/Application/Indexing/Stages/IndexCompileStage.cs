using Microsoft.Extensions.Logging;

using MudAdmin.Modules.AiKnowledge.Events;

namespace MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;

/// <summary>
/// 索引完成编译钩子：向量发布成功后把文档投递到进程内编译队列（异步入队、不阻塞索引响应）。
/// 编译是只读旁路：入队失败或编译失败都不影响索引完成状态；同一文档重复索引由编译侧 digest 复用判定收敛。
/// </summary>
public sealed partial class IndexCompileStage(
    AiKnowledgeCompileRequestChannel channel,
    ILogger<IndexCompileStage> logger)
{
    /// <summary>投递单篇文档的编译请求；队列满时通道丢弃最旧请求，写入不阻塞。</summary>
    public async ValueTask EnqueueAsync(long knowledgeId, long documentId, CancellationToken ct = default)
    {
        await channel.EnqueueAsync(new AiKnowledgeCompileRequest(knowledgeId, documentId), ct);
        Log.Enqueued(logger, knowledgeId, documentId);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug,
            Message = "索引完成，已投递编译请求：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
        public static partial void Enqueued(ILogger logger, long knowledgeId, long documentId);
    }
}
