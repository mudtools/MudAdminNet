using Microsoft.Extensions.Logging;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>编译任务持久化诊断日志：独立成文件以避免主仓储触及单类型行数预算。</summary>
internal static partial class AiKnowledgeCompileStoreLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "编译任务新建：knowledgeId={KnowledgeId}, documentId={DocumentId}, source={Source}")]
    public static partial void RequestCreated(ILogger logger, long knowledgeId, long documentId, string? source);

    [LoggerMessage(Level = LogLevel.Information, Message = "编译任务并发创建冲突，已转合并登记：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
    public static partial void RequestConcurrentCreate(ILogger logger, long knowledgeId, long documentId);

    [LoggerMessage(Level = LogLevel.Information, Message = "编译完成 fencing 被拒绝：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
    public static partial void CompleteFencingRejected(ILogger logger, long knowledgeId, long documentId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "编译失败 fencing 被拒绝：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
    public static partial void FailFencingRejected(ILogger logger, long knowledgeId, long documentId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "编译跳过 fencing 被拒绝：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
    public static partial void SkipFencingRejected(ILogger logger, long knowledgeId, long documentId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "编译阶段 fencing 被拒绝：knowledgeId={KnowledgeId}, documentId={DocumentId}, stage={Stage}")]
    public static partial void StageFencingRejected(ILogger logger, long knowledgeId, long documentId, string stage);

    [LoggerMessage(Level = LogLevel.Debug, Message = "编译代次切换 fencing 被拒绝：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
    public static partial void SupersedeFencingRejected(ILogger logger, long knowledgeId, long documentId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "编译延迟重试 fencing 被拒绝：knowledgeId={KnowledgeId}, documentId={DocumentId}")]
    public static partial void DeferFencingRejected(ILogger logger, long knowledgeId, long documentId);
}
