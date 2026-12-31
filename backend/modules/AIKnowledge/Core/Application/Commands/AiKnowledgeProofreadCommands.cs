using System.Runtime.InteropServices;

using Mediator;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>按页保存 OCR 校对草稿：整页最终行序列 + 乐观锁版本。</summary>
public sealed record SaveAiKnowledgeProofreadPageCommand(long KnowledgeId, long DocumentId, int Page,
    SaveAiKnowledgeProofreadPageBo Body) : ICommand<AiKnowledgeOcrProofreadSaveResultVo>;

public sealed class SaveAiKnowledgeProofreadPageCommandHandler(
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeProofreadDraftService draftService)
    : ICommandHandler<SaveAiKnowledgeProofreadPageCommand, AiKnowledgeOcrProofreadSaveResultVo>
{
    public async ValueTask<AiKnowledgeOcrProofreadSaveResultVo> Handle(SaveAiKnowledgeProofreadPageCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var context = await draftService.LoadAsync(command.KnowledgeId, command.DocumentId, cancellationToken);
        return await draftService.SavePageAsync(context, command.Page, command.Body.Version,
            command.Body.Items, cancellationToken);
    }
}

/// <summary>发布 OCR 人工校对：固化载荷、入队非阻断任务并推进同步态。</summary>
public sealed record PublishAiKnowledgeProofreadCommand(long KnowledgeId, long DocumentId,
    AiKnowledgeProofreadVersionBo Body) : ICommand<AiKnowledgeOcrProofreadPublishVo>;

public sealed class PublishAiKnowledgeProofreadCommandHandler(
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeProofreadDraftService draftService)
    : ICommandHandler<PublishAiKnowledgeProofreadCommand, AiKnowledgeOcrProofreadPublishVo>
{
    public async ValueTask<AiKnowledgeOcrProofreadPublishVo> Handle(PublishAiKnowledgeProofreadCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var context = await draftService.LoadAsync(command.KnowledgeId, command.DocumentId, cancellationToken);
        return await draftService.PublishAsync(context, command.Body.Version, cancellationToken);
    }
}

/// <summary>放弃未发布校对草稿：恢复到最近一次已发布载荷或机器基线。</summary>
public sealed record DiscardAiKnowledgeProofreadDraftCommand(long KnowledgeId, long DocumentId,
    AiKnowledgeProofreadVersionBo Body) : ICommand<AiKnowledgeOcrProofreadSaveResultVo>;

public sealed class DiscardAiKnowledgeProofreadDraftCommandHandler(
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeProofreadDraftService draftService)
    : ICommandHandler<DiscardAiKnowledgeProofreadDraftCommand, AiKnowledgeOcrProofreadSaveResultVo>
{
    public async ValueTask<AiKnowledgeOcrProofreadSaveResultVo> Handle(
        DiscardAiKnowledgeProofreadDraftCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var context = await draftService.LoadAsync(command.KnowledgeId, command.DocumentId, cancellationToken);
        return await draftService.DiscardDraftAsync(context, command.Body.Version, cancellationToken);
    }
}

/// <summary>恢复 OCR 机器原文索引：清空人工校对生效状态并入队 restore 任务。</summary>
public sealed record RestoreMachineProofreadCommand(long KnowledgeId, long DocumentId,
    AiKnowledgeProofreadVersionBo Body) : ICommand<AiKnowledgeOcrProofreadPublishVo>;

public sealed class RestoreMachineProofreadCommandHandler(
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeProofreadDraftService draftService)
    : ICommandHandler<RestoreMachineProofreadCommand, AiKnowledgeOcrProofreadPublishVo>
{
    public async ValueTask<AiKnowledgeOcrProofreadPublishVo> Handle(RestoreMachineProofreadCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var context = await draftService.LoadAsync(command.KnowledgeId, command.DocumentId, cancellationToken);
        return await draftService.RestoreMachineAsync(context, command.Body.Version, cancellationToken);
    }
}

/// <summary>内置向量校对发布收口：同事务替换分段并推进文档目标代次。</summary>
public sealed record CompleteAiKnowledgeProofreadCommand(AiKnowledgeProofreadPublishContext Context,
    IReadOnlyList<AiKnowledgeIndexChunk> Chunks, AiVectorTargetSnapshot Target, string RunId,
    DateTime CompletedAtUtc, string IndexDigest, string? DegradedReasons = null) : ICommand<bool>;

public sealed class CompleteAiKnowledgeProofreadCommandHandler(
    IAiKnowledgeIndexPublicationStore publicationStore)
    : ICommandHandler<CompleteAiKnowledgeProofreadCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteAiKnowledgeProofreadCommand command,
        CancellationToken cancellationToken)
    {
        await publicationStore.ReplaceProofreadChunksAsync(command.Context,
            ToChunks(command.Chunks, command.Target), command.Target, command.RunId,
            command.CompletedAtUtc, command.IndexDigest, command.DegradedReasons, cancellationToken);
        return true;
    }

    private static AiKnowledgeChunk[] ToChunks(IReadOnlyList<AiKnowledgeIndexChunk> chunks,
        AiVectorTargetSnapshot target)
        => chunks.Select(chunk => AiKnowledgeChunk.Create(target.DocumentId, target.KnowledgeId,
            chunk.ChunkNo, chunk.Content, chunk.TokenCount,
            MemoryMarshal.AsBytes(chunk.Vector.Span).ToArray(), target.Generation, target.TargetId,
            chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.HeadingLevel, chunk.Page,
            chunk.Top, chunk.Left, chunk.ParentKey, chunk.IsVisible, chunk.PrefixText, chunk.Keywords,
            chunk.Questions,
            chunk.SemanticSource, chunk.SemanticDescription, chunk.Summary, sourceKind: chunk.SourceKind,
            pipelineVersionId: chunk.PipelineVersionId, mediaRefsJson: chunk.MediaRefsJson,
            embeddingInputJson: chunk.EmbeddingInputJson,
            vectorStatus: chunk.VectorStatus, vectorReasonCode: chunk.VectorReasonCode,
            vectorDimension: chunk.VectorDimension, contentKind: chunk.ContentKind)).ToArray();
}

/// <summary>外部向量校对预写：插入分段与发件箱行，交由向量同步任务切换目标。</summary>
public sealed record PrepareExternalAiKnowledgeProofreadCommand(AiKnowledgeProofreadPublishContext Context,
    IReadOnlyList<AiKnowledgeIndexChunk> Chunks, AiVectorTargetSnapshot Target, DateTime PreparedAtUtc,
    string IndexDigest, string? DegradedReasons = null) : ICommand<long>;

public sealed class PrepareExternalAiKnowledgeProofreadCommandHandler(
    IAiKnowledgeIndexPublicationStore publicationStore)
    : ICommandHandler<PrepareExternalAiKnowledgeProofreadCommand, long>
{
    public async ValueTask<long> Handle(PrepareExternalAiKnowledgeProofreadCommand command,
        CancellationToken cancellationToken)
        => await publicationStore.PrepareExternalProofreadAsync(command.Context,
            command.Chunks.Select(chunk => AiKnowledgeChunk.Create(command.Target.DocumentId,
                command.Target.KnowledgeId, chunk.ChunkNo, chunk.Content, chunk.TokenCount,
                MemoryMarshal.AsBytes(chunk.Vector.Span).ToArray(), command.Target.Generation,
                command.Target.TargetId, chunk.StartPosition, chunk.EndPosition, chunk.Heading,
                chunk.HeadingLevel, chunk.Page, chunk.Top, chunk.Left, chunk.ParentKey, chunk.IsVisible,
                chunk.PrefixText, chunk.Keywords, chunk.Questions, chunk.SemanticSource,
                chunk.SemanticDescription, chunk.Summary,
                sourceKind: chunk.SourceKind, pipelineVersionId: chunk.PipelineVersionId,
                mediaRefsJson: chunk.MediaRefsJson, embeddingInputJson: chunk.EmbeddingInputJson,
                vectorStatus: chunk.VectorStatus, vectorReasonCode: chunk.VectorReasonCode,
                vectorDimension: chunk.VectorDimension, contentKind: chunk.ContentKind)).ToArray(),
            command.Target, command.PreparedAtUtc,
            command.IndexDigest, command.DegradedReasons, cancellationToken);
}

/// <summary>标记/取消本页已核对：轻量进度标记，只更新 reviewed_pages 与版本号。</summary>
public sealed record MarkAiKnowledgeProofreadPageReviewedCommand(long KnowledgeId, long DocumentId,
    MarkAiKnowledgeProofreadPageReviewedBo Body)
    : ICommand<AiKnowledgeOcrProofreadSaveResultVo>;

public sealed class MarkAiKnowledgeProofreadPageReviewedCommandHandler(
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeProofreadDraftService draftService)
    : ICommandHandler<MarkAiKnowledgeProofreadPageReviewedCommand, AiKnowledgeOcrProofreadSaveResultVo>
{
    public async ValueTask<AiKnowledgeOcrProofreadSaveResultVo> Handle(
        MarkAiKnowledgeProofreadPageReviewedCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var context = await draftService.LoadAsync(command.KnowledgeId, command.DocumentId, cancellationToken);
        return await draftService.MarkReviewedAsync(context, command.Body.Page, command.Body.Version,
            command.Body.Reviewed, cancellationToken);
    }
}
