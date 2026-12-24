using Mediator;

using MudAdmin.Modules.AiKnowledge.Dtos;

using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 批量重新索引：逐条复用 <see cref="ReprocessAiKnowledgeDocumentCommand"/>。
/// </summary>
/// <remarks>
/// <b>刻意不实现 <c>ITransactionalCommand</c></b>：事务管道按深度计数，只有根提交真正 Commit，
/// 且内层回滚会把深度归零并回滚<b>根事务</b>。批量命令若自身开启事务，
/// 第 N 条失败就会把前 N-1 条一起回滚、后续条目落在无事务状态，与"部分成功"语义相悖。
/// 不标记事务时每条 <c>Send</c> 各自 Begin/Commit，失败只影响该条。
/// </remarks>
public sealed record BatchReprocessAiKnowledgeDocumentsCommand(long KnowledgeId,
    IReadOnlyList<long> DocumentIds, string? OcrMode = null, bool? KeepProofread = null)
    : ICommand<AiKnowledgeBatchResultVo>;

/// <summary>批量删除：逐条复用 <see cref="DeleteAiKnowledgeDocumentCommand"/>（含直传文档 OSS 清理）。</summary>
public sealed record BatchRemoveAiKnowledgeDocumentsCommand(long KnowledgeId, IReadOnlyList<long> DocumentIds)
    : ICommand<AiKnowledgeBatchResultVo>;

public sealed class BatchReprocessAiKnowledgeDocumentsCommandHandler(
    IMediator mediator,
    IAiKnowledgeAccessGuard accessGuard)
    : ICommandHandler<BatchReprocessAiKnowledgeDocumentsCommand, AiKnowledgeBatchResultVo>
{
    public async ValueTask<AiKnowledgeBatchResultVo> Handle(BatchReprocessAiKnowledgeDocumentsCommand command,
        CancellationToken cancellationToken)
    {
        // 先做一次资源位裁决快速失败，避免 100 条各打一次 403。
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var ids = AiKnowledgeBatchGuards.Normalize(command.DocumentIds);
        return await AiKnowledgeBatchRunner.RunAsync(ids, async (documentId, ct) =>
                await mediator.Send(new ReprocessAiKnowledgeDocumentCommand(command.KnowledgeId, documentId,
                    command.OcrMode, null, command.KeepProofread), ct),
            cancellationToken);
    }
}

public sealed class BatchRemoveAiKnowledgeDocumentsCommandHandler(
    IMediator mediator,
    IAiKnowledgeAccessGuard accessGuard)
    : ICommandHandler<BatchRemoveAiKnowledgeDocumentsCommand, AiKnowledgeBatchResultVo>
{
    public async ValueTask<AiKnowledgeBatchResultVo> Handle(BatchRemoveAiKnowledgeDocumentsCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var ids = AiKnowledgeBatchGuards.Normalize(command.DocumentIds);
        return await AiKnowledgeBatchRunner.RunAsync(ids, async (documentId, ct) =>
                await mediator.Send(new DeleteAiKnowledgeDocumentCommand(command.KnowledgeId, documentId), ct),
            cancellationToken);
    }
}

/// <summary>批量执行骨架：逐条调用单条命令，成功计数、失败留痕（部分成功语义）。</summary>
internal static class AiKnowledgeBatchRunner
{
    internal const string NotFoundReason = "文档不存在、已删除或不属于该知识库";

    internal static async Task<AiKnowledgeBatchResultVo> RunAsync(IReadOnlyList<long> documentIds,
        Func<long, CancellationToken, ValueTask<bool>> operation, CancellationToken cancellationToken)
    {
        var succeeded = 0;
        var failures = new List<AiKnowledgeBatchFailure>();
        foreach (var documentId in documentIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await operation(documentId, cancellationToken))
                {
                    succeeded++;
                }
                else
                {
                    failures.Add(new AiKnowledgeBatchFailure(documentId, NotFoundReason));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 领域/业务异常（如"文档正在索引中"）逐条留痕，不中断整批。
                failures.Add(new AiKnowledgeBatchFailure(documentId, ex.Message));
            }
        }
        return new AiKnowledgeBatchResultVo(succeeded, failures);
    }
}
