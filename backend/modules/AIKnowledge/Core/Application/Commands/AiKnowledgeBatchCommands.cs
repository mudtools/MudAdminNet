using Mediator;

using MudAdmin.Modules.AiKnowledge.Dtos;

using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 批量重新索引：逐条复用 <see cref="ReprocessAiKnowledgeDocumentCommand"/>。
/// </summary>
/// <remarks>
/// <b>本命令显式实现 <c>INonTransactionalCommand</c></b>：整批退出默认事务，逐条 <c>Send</c> 各自成事务。
/// 若整批开根事务，第 N 条失败会触发根回滚，把前 N-1 条已成功条目一并回滚，
/// 与"部分成功"语义相悖；退出根事务后单条失败只影响该条。
/// </remarks>
public sealed record BatchReprocessAiKnowledgeDocumentsCommand(long KnowledgeId,
    IReadOnlyList<long> DocumentIds, string? OcrMode = null, bool? KeepProofread = null)
    : ICommand<AiKnowledgeBatchResultVo>, INonTransactionalCommand;

/// <summary>批量删除：逐条复用 <see cref="DeleteAiKnowledgeDocumentCommand"/>（含直传文档 OSS 清理）。</summary>
public sealed record BatchRemoveAiKnowledgeDocumentsCommand(long KnowledgeId, IReadOnlyList<long> DocumentIds)
    : ICommand<AiKnowledgeBatchResultVo>, INonTransactionalCommand;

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
