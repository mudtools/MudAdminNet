using FreeSql;
using Mediator;

using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;

using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 跨库批量重新索引（PRD-23 §5.3）：按 <c>knowledgeId</c> 分组后逐组调用既有
/// <see cref="BatchReprocessAiKnowledgeDocumentsCommand"/>，绝不自开事务、绝不直改状态。
/// </summary>
public sealed record CrossKnowledgeBatchReprocessCommand(IReadOnlyList<long> DocumentIds, string? OcrMode = null)
    : ICommand<AiKnowledgeBatchResultVo>;

public sealed class CrossKnowledgeBatchReprocessCommandHandler(
    IFreeSql fsql,
    IMediator mediator,
    IAiKnowledgeAccessGuard accessGuard)
    : ICommandHandler<CrossKnowledgeBatchReprocessCommand, AiKnowledgeBatchResultVo>
{
    public async ValueTask<AiKnowledgeBatchResultVo> Handle(CrossKnowledgeBatchReprocessCommand command,
        CancellationToken cancellationToken)
    {
        var ids = AiKnowledgeBatchGuards.Normalize(command.DocumentIds);
        // 只处理当前用户可见的库；不可见库的文档与"不存在"同等留痕，不泄露存在性。
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.EditBit,
            cancellationToken);
        var pairs = await fsql.Select<AiKnowledgeDocument>()
            .Where(doc => ids.Contains(doc.Id))
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeDocument>(fsql, visibility,
                doc => doc.KnowledgeId))
            .ToListAsync(doc => new { doc.Id, doc.KnowledgeId }, cancellationToken);

        var groups = pairs
            .GroupBy(pair => pair.KnowledgeId)
            .OrderBy(group => group.Key)
            .Select(group => (KnowledgeId: group.Key, Ids: group.Select(pair => pair.Id).ToArray()))
            .ToArray();
        var matched = pairs.Select(pair => pair.Id).ToHashSet();

        var succeeded = 0;
        var failures = new List<AiKnowledgeBatchFailure>();
        foreach (var group in groups)
        {
            try
            {
                var result = await mediator.Send(
                    new BatchReprocessAiKnowledgeDocumentsCommand(group.KnowledgeId, group.Ids, command.OcrMode),
                    cancellationToken);
                succeeded += result.Succeeded;
                failures.AddRange(result.Failures);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 整库级失败（如该库无 EditBit）逐条留痕，后续库继续执行。
                foreach (var documentId in group.Ids)
                {
                    failures.Add(new AiKnowledgeBatchFailure(documentId, ex.Message));
                }
            }
        }

        foreach (var documentId in ids.Where(id => !matched.Contains(id)))
        {
            failures.Add(new AiKnowledgeBatchFailure(documentId, AiKnowledgeBatchRunner.NotFoundReason));
        }

        return new AiKnowledgeBatchResultVo(succeeded, failures);
    }
}

/// <summary>
/// 跨库批量删除（PRD-23 §七 C1）：与重跑同语义——按 <c>knowledgeId</c> 分组后逐组复用既有
/// <see cref="BatchRemoveAiKnowledgeDocumentsCommand"/>；不可见库与不存在的 id 同等留痕，不泄露存在性。
/// </summary>
public sealed record CrossKnowledgeBatchRemoveCommand(IReadOnlyList<long> DocumentIds)
    : ICommand<AiKnowledgeBatchResultVo>;

public sealed class CrossKnowledgeBatchRemoveCommandHandler(
    IFreeSql fsql,
    IMediator mediator,
    IAiKnowledgeAccessGuard accessGuard)
    : ICommandHandler<CrossKnowledgeBatchRemoveCommand, AiKnowledgeBatchResultVo>
{
    public async ValueTask<AiKnowledgeBatchResultVo> Handle(CrossKnowledgeBatchRemoveCommand command,
        CancellationToken cancellationToken)
    {
        var ids = AiKnowledgeBatchGuards.Normalize(command.DocumentIds);
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.EditBit,
            cancellationToken);
        var pairs = await fsql.Select<AiKnowledgeDocument>()
            .Where(doc => ids.Contains(doc.Id))
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeDocument>(fsql, visibility,
                doc => doc.KnowledgeId))
            .ToListAsync(doc => new { doc.Id, doc.KnowledgeId }, cancellationToken);

        var groups = pairs
            .GroupBy(pair => pair.KnowledgeId)
            .OrderBy(group => group.Key)
            .Select(group => (KnowledgeId: group.Key, Ids: group.Select(pair => pair.Id).ToArray()))
            .ToArray();
        var matched = pairs.Select(pair => pair.Id).ToHashSet();

        var succeeded = 0;
        var failures = new List<AiKnowledgeBatchFailure>();
        foreach (var group in groups)
        {
            try
            {
                var result = await mediator.Send(
                    new BatchRemoveAiKnowledgeDocumentsCommand(group.KnowledgeId, group.Ids),
                    cancellationToken);
                succeeded += result.Succeeded;
                failures.AddRange(result.Failures);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 整库级失败（如该库无 EditBit）逐条留痕，后续库继续执行。
                foreach (var documentId in group.Ids)
                {
                    failures.Add(new AiKnowledgeBatchFailure(documentId, ex.Message));
                }
            }
        }

        foreach (var documentId in ids.Where(id => !matched.Contains(id)))
        {
            failures.Add(new AiKnowledgeBatchFailure(documentId, AiKnowledgeBatchRunner.NotFoundReason));
        }

        return new AiKnowledgeBatchResultVo(succeeded, failures);
    }
}
