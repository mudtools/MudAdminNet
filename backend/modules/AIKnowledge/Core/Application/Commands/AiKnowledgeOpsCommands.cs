using FreeSql;
using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;


using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 全量重建索引：把当前用户可见范围内的全部文档置回待索引（代次递增），由执行端重新抽取、切块与嵌入。
/// 用于 digest 升版、分块参数模型升级等"旧分段必须整体失效"的场景；部分成功语义，失败逐条留痕。
/// 本命令显式实现 <c>INonTransactionalCommand</c>：整批退出默认事务，逐组独立提交，单组失败不影响其他组。
/// </summary>
public sealed record RebuildAllAiKnowledgeIndexesCommand(string? OcrMode = null)
    : ICommand<AiKnowledgeBatchResultVo>, INonTransactionalCommand;

public sealed class RebuildAllAiKnowledgeIndexesCommandHandler(
    IFreeSql fsql,
    IMediator mediator,
    IAiKnowledgeAccessGuard accessGuard,
    TimeProvider timeProvider)
    : ICommandHandler<RebuildAllAiKnowledgeIndexesCommand, AiKnowledgeBatchResultVo>
{
    public async ValueTask<AiKnowledgeBatchResultVo> Handle(RebuildAllAiKnowledgeIndexesCommand command,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        // 与跨库批量重跑同口径：只处理可见性 EditBit 覆盖的库，不可见库与"不存在"同等留痕，不泄露存在性。
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.EditBit,
            cancellationToken);
        var pairs = await fsql.Select<AiKnowledgeDocument>()
            .Where(document => document.DelFlag == "0")
            // 正在索引且租约有效的文档交给当前运行完成，避免把"稍后自然结束"误报成失败。
            .Where(document => document.Status != AiKnowledgeDocumentStatus.Processing
                                || document.LeaseUntil <= nowUtc)
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeDocument>(fsql, visibility,
                document => document.KnowledgeId))
            .ToListAsync(document => new { document.Id, document.KnowledgeId }, cancellationToken);

        var groups = pairs
            .GroupBy(pair => pair.KnowledgeId)
            .OrderBy(group => group.Key)
            .Select(group => (KnowledgeId: group.Key, Ids: group.Select(pair => pair.Id).ToArray()))
            .ToArray();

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
                // 全量重建时间只作运维诊断，不参与 digest；写库失败不回滚本次重处理结果。
                await fsql.Update<AiKnowledgeBase>()
                    .Set(entity => entity.LastFullRebuildAt, nowUtc)
                    .Where(entity => entity.Id == group.KnowledgeId)
                    .ExecuteAffrowsAsync(cancellationToken);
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

        return new AiKnowledgeBatchResultVo(succeeded, failures);
    }
}

/// <summary>
/// 跨库批量重新索引：按 <c>knowledgeId</c> 分组后逐组调用既有
/// <see cref="BatchReprocessAiKnowledgeDocumentsCommand"/>；本命令显式实现 <c>INonTransactionalCommand</c>，
/// 整批退出默认事务、逐组独立提交，绝不直改状态。
/// </summary>
public sealed record CrossKnowledgeBatchReprocessCommand(IReadOnlyList<long> DocumentIds, string? OcrMode = null)
    : ICommand<AiKnowledgeBatchResultVo>, INonTransactionalCommand;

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
/// 跨库批量删除：与重跑同语义——按 <c>knowledgeId</c> 分组后逐组复用既有
/// <see cref="BatchRemoveAiKnowledgeDocumentsCommand"/>；本命令显式实现 <c>INonTransactionalCommand</c>，
/// 整批退出默认事务、逐组独立提交；不可见库与不存在的 id 同等留痕，不泄露存在性。
/// </summary>
public sealed record CrossKnowledgeBatchRemoveCommand(IReadOnlyList<long> DocumentIds)
    : ICommand<AiKnowledgeBatchResultVo>, INonTransactionalCommand;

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
