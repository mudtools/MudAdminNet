using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

public sealed record UploadAiKnowledgeDocumentCommand(long KnowledgeId, string FileName, string? ContentType,
    long FileSize, Stream Content, string? OcrMode = null, string? ParseProfile = null,
    bool? AttachIndexEnabled = null) : ICommand<AiKnowledgeDocumentVo>;

public sealed partial class UploadAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeDocumentStore documentStore,
    IKnowledgeFileWriter fileWriter,
    IKnowledgeFileStore fileStore,
    IAiKnowledgeAccessGuard accessGuard,
    ICurrentUser currentUser,
    IDocumentTextExtractor textExtractor,
    IBillCodeGenerator codeGenerator,
    ILogger<UploadAiKnowledgeDocumentCommandHandler> logger,
    IOptions<AiRagOptions> ragOptions) : ICommandHandler<UploadAiKnowledgeDocumentCommand, AiKnowledgeDocumentVo>
{
    public async ValueTask<AiKnowledgeDocumentVo> Handle(UploadAiKnowledgeDocumentCommand command,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new ServiceException("请先登录");
        var limits = ragOptions.Value;
        var extension = Path.GetExtension(command.FileName);
        // 超限文案同时给出允许格式，避免用户只看到字节数却不知道该传什么。
        if (command.FileSize <= 0 || command.FileSize > limits.MaxDocumentBytes)
        {
            throw new ServiceException($"文件不能为空且不能超过 {limits.MaxDocumentBytes} 字节，仅支持 {string.Join("、", textExtractor.SupportedExtensions)}");
        }
        // 音视频先特判：白名单校验前给出专用文案，避免笼统的「不支持的文档类型」。
        if (DocumentMediaFormats.IsAudioVideo(extension))
        {
            throw new ServiceException($"{DocumentMediaFormats.RejectedMessage}：{extension}，知识库仅支持文档类文件");
        }
        // 旧版二进制 Office 在解析器白名单之前拦截，给出明确的转换指引。
        if (LegacyOfficeFormats.RejectionMessage(extension) is { } legacyMessage)
        {
            throw new ServiceException(legacyMessage);
        }
        if (string.IsNullOrEmpty(extension)
            || !textExtractor.SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new ServiceException($"不支持的文档类型：{extension}，仅支持 {string.Join("、", textExtractor.SupportedExtensions)}");
        }
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                         ?? throw new ServiceException("知识库不存在");
        // 停用库不再接收新增内容：索引器会跳过停用库，收下只会留下永不处理的 Pending 行。
        if (knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            throw new ServiceException("知识库已停用，请先启用后再上传文档");
        }
        var stored = await fileWriter.WriteAsync(command.FileName, command.ContentType, command.FileSize,
            command.Content, ct: cancellationToken);
        try
        {
            var code = (await codeGenerator.NextAsync(
                new BillCodeRequest(SystemBillRuleCodes.AiKnowledgeDocument), cancellationToken)).Code;
            // 文档级档位缺省即继承全局默认：让"整库统一档位"成为默认行为，逐篇覆盖只是例外。
            var document = AiKnowledgeDocument.Create(knowledge.Id, stored.OssId, stored.FileName,
                stored.ContentType, stored.Size, userId, code, ocrMode: command.OcrMode ?? knowledge.DefaultOcrMode,
                parseProfile: command.ParseProfile ?? limits.ParseProfile,
                attachIndexEnabled: command.AttachIndexEnabled ?? limits.AttachIndexEnabled);
            await documentStore.AddDocumentAsync(document, cancellationToken);
            return AiKnowledgeMapping.ToDocumentVo(document);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // OSS 写入不随数据库事务回滚：落库失败时补偿删除已写文件，避免孤儿对象。
            try
            {
                await fileStore.DeleteAsync(stored.OssId, cancellationToken);
            }
            catch (Exception cleanupEx)
            {
                Log.LogUploadOssCompensationFailed(logger, cleanupEx, stored.OssId);
            }
            throw;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "上传知识文档失败后清理 OSS {OssId} 失败，已保留待人工清理")]
        public static partial void LogUploadOssCompensationFailed(ILogger logger, Exception exception, long ossId);
    }
}

public sealed record ReprocessAiKnowledgeDocumentCommand(long KnowledgeId, long DocumentId,
    string? OcrMode = null, string? ParseProfile = null, bool? KeepProofread = null)
    : ICommand<bool>;

public sealed class ReprocessAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeAccessGuard accessGuard,
    TimeProvider timeProvider) : ICommandHandler<ReprocessAiKnowledgeDocumentCommand, bool>
{
    public async ValueTask<bool> Handle(ReprocessAiKnowledgeDocumentCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                        ?? throw new ServiceException("知识库不存在");
        // 重跑未指定档位即保持文档请求档（RequestedParseProfile），索引期可再次尝试外部档并在成功后改写生效档。
        // KeepProofread 缺省视为保留；显式 false 才在重跑入口清空校对生效状态。
        return await documentStore.ReprocessAsync(command.KnowledgeId, command.DocumentId,
            command.OcrMode ?? knowledge.DefaultOcrMode, timeProvider.GetUtcNow().UtcDateTime,
            command.ParseProfile, command.KeepProofread != false, cancellationToken);
    }
}

public sealed record RequestAiKnowledgeDocumentCancelCommand(long KnowledgeId, long DocumentId)
    : ICommand<bool>;

public sealed class RequestAiKnowledgeDocumentCancelCommandHandler(
    IAiKnowledgeIndexLeaseStore leaseStore,
    IAiKnowledgeAccessGuard accessGuard,
    TimeProvider timeProvider) : ICommandHandler<RequestAiKnowledgeDocumentCancelCommand, bool>
{
    public async ValueTask<bool> Handle(RequestAiKnowledgeDocumentCancelCommand command,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        return await leaseStore.RequestCancelAsync(command.KnowledgeId, command.DocumentId,
            timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
    }
}

/// <summary>索引器观察到取消标志后的收口命令；租约作为 fencing，避免旧任务取消新代次。</summary>
public sealed record CancelAiKnowledgeIndexCommand(AiKnowledgeIndexLease Lease) : ICommand<bool>;

public sealed class CancelAiKnowledgeIndexCommandHandler(
    IAiKnowledgeIndexLeaseStore leaseStore,
    TimeProvider timeProvider) : ICommandHandler<CancelAiKnowledgeIndexCommand, bool>
{
    public async ValueTask<bool> Handle(CancelAiKnowledgeIndexCommand command,
        CancellationToken cancellationToken)
        => await leaseStore.CancelIndexAsync(command.Lease, timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);
}

public sealed record DeleteAiKnowledgeDocumentCommand(long KnowledgeId, long DocumentId)
    : ICommand<bool>;

public sealed partial class DeleteAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeCompileStore compileStore,
    IAiKnowledgeAccessGuard accessGuard,
    IKnowledgeFileStore fileStore,
    ILogger<DeleteAiKnowledgeDocumentCommandHandler> logger)
    : ICommandHandler<DeleteAiKnowledgeDocumentCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiKnowledgeDocumentCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var document = await documentStore.GetDocumentAsync(command.DocumentId, cancellationToken);
        if (document is null || document.KnowledgeId != command.KnowledgeId)
        {
            return false;
        }
        var deleted = await documentStore.DeleteDocumentAsync(command.KnowledgeId, command.DocumentId, cancellationToken);
        // 编译产物是文档的只读派生物、无独立生命周期：文档删除即随之清理（失败不改变删除结果）。
        if (deleted)
        {
            try
            {
                await compileStore.PurgeAsync(command.KnowledgeId, command.DocumentId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogCompilePurgeFailed(logger, ex, command.KnowledgeId, command.DocumentId);
            }
        }
        // 直传文档（SourceDocumentId 为 NULL）的 OSS 归知识库独占，删除文档时一并清理；
        // 文档中心导入的文件由文档中心持有 OSS，不能在这里删。
        // 知识直传文件不经文档中心上传，键没有 private/document-library 前缀，
        // 不能复用 IDocumentFileStore（其私有前缀校验必然拒绝），走知识模块专用删除端口。
        if (deleted && document.SourceDocumentId is null)
        {
            try
            {
                await fileStore.DeleteAsync(document.OssId, cancellationToken);
            }
            catch (Exception ex)
            {
                Log.LogDocumentOssCleanupFailed(logger, ex, document.Id, document.OssId);
            }
        }
        // 媒体对象：附件与多模态缩略图按媒体元数据中的 ossId 级联清理（单个失败不影响其余）
        if (deleted)
        {
            var media = AiKnowledgeMediaMeta.FromJson(document.MediaMetaJson);
            var mediaOssIds = (media?.Attachments ?? []).Select(attachment => attachment.OssId)
                .Concat(media?.Thumbnails ?? []);
            foreach (var ossId in mediaOssIds)
            {
                try
                {
                    await fileStore.DeleteAsync(ossId, cancellationToken);
                }
                catch (Exception ex)
                {
                    Log.LogDocumentOssCleanupFailed(logger, ex, document.Id, ossId);
                }
            }
        }
        return deleted;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "删除知识文档 {DocumentId} 的 OSS {OssId} 失败，已保留待人工清理")]
        public static partial void LogDocumentOssCleanupFailed(ILogger logger, Exception exception, long documentId,
            long ossId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "删除知识库 {KnowledgeId} 下文档 {DocumentId} 后清理编译产物失败（不影响删除结果）")]
        public static partial void LogCompilePurgeFailed(ILogger logger, Exception exception, long knowledgeId,
            long documentId);
    }
}

public sealed record ImportAiKnowledgeDocumentCommand(DocumentImportToKnowledgeRequestedEvent Event)
    : ICommand<int>;

public sealed class ImportAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeDocumentStore documentStore,
    IBillCodeGenerator codeGenerator,
    TimeProvider timeProvider) : ICommandHandler<ImportAiKnowledgeDocumentCommand, int>
{
    public async ValueTask<int> Handle(ImportAiKnowledgeDocumentCommand command, CancellationToken cancellationToken)
        => await documentStore.ImportDocumentAsync(command.Event,
            token => AllocateCodeAsync(codeGenerator, token),
            timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

    private static async Task<string> AllocateCodeAsync(IBillCodeGenerator codeGenerator, CancellationToken ct)
        => (await codeGenerator.NextAsync(new BillCodeRequest(SystemBillRuleCodes.AiKnowledgeDocument), ct)).Code;
}

public sealed record ClaimAiKnowledgeDocumentCommand(long DocumentId) : ICommand<AiKnowledgeIndexLease?>;

public sealed class ClaimAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeIndexLeaseStore leaseStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<ClaimAiKnowledgeDocumentCommand, AiKnowledgeIndexLease?>
{
    public async ValueTask<AiKnowledgeIndexLease?> Handle(ClaimAiKnowledgeDocumentCommand command,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return await leaseStore.ClaimAsync(command.DocumentId, now, options.Value.IndexLeaseMinutes,
            options.Value.MaxIndexAttempts, cancellationToken);
    }
}

public sealed record CompleteAiKnowledgeDocumentCommand(
    AiKnowledgeIndexLease Lease, IReadOnlyList<AiKnowledgeIndexChunk> Chunks, AiVectorTargetSnapshot Target,
    string? EnhanceNote = null, string? MetaFieldsJson = null, string? MediaMetaJson = null,
    string? IndexDigest = null, AiKnowledgeExtractionDiagnostics? Diagnostics = null,
    AiKnowledgeOcrSnapshot? Baseline = null, string? EffectiveProofreadJson = null,
    string? EffectiveProofreadHash = null)
    : ICommand<bool>;

public sealed class CompleteAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeIndexLeaseStore leaseStore,
    IAiKnowledgeIndexPublicationStore publicationStore,
    AiKnowledgeProofreadSnapshotMigrator proofreadSnapshotMigrator,
    TimeProvider timeProvider) : ICommandHandler<CompleteAiKnowledgeDocumentCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteAiKnowledgeDocumentCommand command, CancellationToken cancellationToken)
    {
        var document = await documentStore.GetDocumentAsync(command.Lease.DocumentId, cancellationToken)
                         ?? throw new ServiceException("知识文档不存在");
        if (document.IndexGeneration != command.Lease.Generation
            || document.LeaseUntil != command.Lease.LeaseUntil
            || document.LastRunId != command.Lease.RunId
            || document.Status != AiKnowledgeDocumentStatus.Processing)
        {
            throw new ConcurrencyConflictException("文档索引租约、代次或运行标识已变化");
        }
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // 取消请求与收尾并发：完成命令让位，直接收口为 Cancelled，避免取消后仍发布分段。
        if (document.CancelRequested)
        {
            await leaseStore.CancelIndexAsync(command.Lease, now, cancellationToken);
            return false;
        }
        await publicationStore.ReplaceChunksAsync(document, command.Chunks.Select((chunk, index) => // 附件元数据随完成命令落库，删除级联按 ossId 清理
            AiKnowledgeChunk.Create(document.Id, document.KnowledgeId, chunk.ChunkNo, chunk.Content,
                chunk.TokenCount, System.Runtime.InteropServices.MemoryMarshal.AsBytes(chunk.Vector.Span).ToArray(),
                command.Target.Generation, command.Target.TargetId,
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.HeadingLevel, chunk.Page,
                chunk.Top, chunk.Left,
                chunk.ParentKey, chunk.IsVisible, chunk.PrefixText, chunk.Keywords, chunk.Questions,
                chunk.SemanticSource, chunk.SemanticDescription, chunk.Summary, sourceKind: chunk.SourceKind,
                pipelineVersionId: chunk.PipelineVersionId, mediaRefsJson: chunk.MediaRefsJson,
                embeddingInputJson: chunk.EmbeddingInputJson,
                vectorStatus: chunk.VectorStatus, vectorReasonCode: chunk.VectorReasonCode,
                vectorDimension: chunk.VectorDimension, contentKind: chunk.ContentKind)).ToArray(),
            command.Target, command.Lease.RunId, now, command.EnhanceNote,
            command.MetaFieldsJson, command.MediaMetaJson, command.IndexDigest, command.Diagnostics,
            command.Baseline, cancellationToken);
        // 重跑应用了人工合并时同事务对齐校对稿到新基线，保证后续发布任务仍锚定最新快照。
        await proofreadSnapshotMigrator.MigrateAsync(document, command.Baseline!,
            command.EffectiveProofreadJson, command.EffectiveProofreadHash, cancellationToken);
        return true;
    }
}

public sealed record PrepareExternalAiKnowledgeDocumentCommand(
    AiKnowledgeIndexLease Lease, IReadOnlyList<AiKnowledgeIndexChunk> Chunks, AiVectorTargetSnapshot Target,
    string? EnhanceNote = null, string? MetaFieldsJson = null, string? MediaMetaJson = null,
    string? IndexDigest = null, AiKnowledgeExtractionDiagnostics? Diagnostics = null,
    AiKnowledgeOcrSnapshot? Baseline = null, string? EffectiveProofreadJson = null,
    string? EffectiveProofreadHash = null)
    : ICommand<long>;

public sealed class PrepareExternalAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeIndexPublicationStore publicationStore,
    IAiKnowledgeDocumentStore documentStore,
    AiKnowledgeProofreadSnapshotMigrator proofreadSnapshotMigrator,
    TimeProvider timeProvider) : ICommandHandler<PrepareExternalAiKnowledgeDocumentCommand, long>
{
    public async ValueTask<long> Handle(PrepareExternalAiKnowledgeDocumentCommand command,
        CancellationToken cancellationToken)
    {
        var chunks = command.Chunks.Select(chunk =>
            AiKnowledgeChunk.Create(command.Target.DocumentId, command.Target.KnowledgeId, chunk.ChunkNo,
                chunk.Content, chunk.TokenCount,
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(chunk.Vector.Span).ToArray(),
                command.Target.Generation, command.Target.TargetId,
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.HeadingLevel, chunk.Page,
                chunk.Top, chunk.Left,
                chunk.ParentKey, chunk.IsVisible, chunk.PrefixText, chunk.Keywords, chunk.Questions,
                chunk.SemanticSource, chunk.SemanticDescription, chunk.Summary, sourceKind: chunk.SourceKind,
                pipelineVersionId: chunk.PipelineVersionId, mediaRefsJson: chunk.MediaRefsJson,
                embeddingInputJson: chunk.EmbeddingInputJson,
                vectorStatus: chunk.VectorStatus, vectorReasonCode: chunk.VectorReasonCode,
                vectorDimension: chunk.VectorDimension, contentKind: chunk.ContentKind)).ToArray();
        var targetId = await publicationStore.PrepareExternalAsync(command.Lease, chunks, command.Target,
            timeProvider.GetUtcNow().UtcDateTime, command.EnhanceNote, command.MetaFieldsJson,
            command.MediaMetaJson, command.IndexDigest, command.Diagnostics, command.Baseline, cancellationToken);
        // 与内置向量同口径：外部档收尾后同样对齐校对稿到新基线。
        var document = await documentStore.GetDocumentAsync(command.Lease.DocumentId, cancellationToken)
                       ?? throw new ServiceException("知识文档不存在");
        await proofreadSnapshotMigrator.MigrateAsync(document, command.Baseline!,
            command.EffectiveProofreadJson, command.EffectiveProofreadHash, cancellationToken);
        return targetId;
    }
}

public sealed record FailAiKnowledgeDocumentCommand(AiKnowledgeIndexLease Lease, string Error,
    DocumentOcrFailureKind OcrFailureKind = DocumentOcrFailureKind.None) : ICommand<bool>;

public sealed class FailAiKnowledgeDocumentCommandHandler(IAiKnowledgeIndexLeaseStore leaseStore)
    : ICommandHandler<FailAiKnowledgeDocumentCommand, bool>
{
    public async ValueTask<bool> Handle(FailAiKnowledgeDocumentCommand command, CancellationToken cancellationToken)
        => await leaseStore.FailAsync(command.Lease, command.Error, command.OcrFailureKind, cancellationToken);
}
