using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

public sealed record AddAiKnowledgeCommand(AiKnowledgeBo Body) : ICommand<long>, ITransactionalCommand;
public sealed record UpdateAiKnowledgeCommand(AiKnowledgeUpdateBo Body) : ICommand<long>, ITransactionalCommand;
public sealed record SetAiKnowledgeStatusCommand(long Id, int Version, bool Enabled)
    : ICommand<long>, ITransactionalCommand;
public sealed record DeleteAiKnowledgeCommand(long Id, int Version) : ICommand<bool>, ITransactionalCommand;
public sealed record SaveAiKnowledgeGrantsCommand(long KnowledgeId, SaveResourceGrantsBo Body)
    : ICommand<long>, ITransactionalCommand;

public sealed class SaveAiKnowledgeGrantsCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeAccessGuard accessGuard,
    IResourceGrantService grants,
    TimeProvider timeProvider) : ICommandHandler<SaveAiKnowledgeGrantsCommand, long>
{
    public async ValueTask<long> Handle(SaveAiKnowledgeGrantsCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.KnowledgeId, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var knowledge = await store.GetAsync(command.KnowledgeId, cancellationToken)
                        ?? throw new ServiceException("知识库不存在");
        var expectedVersion = knowledge.Version ?? 1;
        if (command.Body.Version != expectedVersion)
        {
            throw new ConcurrencyConflictException();
        }
        var items = command.Body.Items
            .Select(a => new ResourceGrantItem(a.SubjectType, a.SubjectId, a.Actions))
            .ToArray();
        await grants.ReplaceAsync(AiKnowledgeResourceAccess.ResourceType, command.KnowledgeId, items,
            cancellationToken);
        // 推进资源并发版本：并发的第二次保存会因版本不匹配而冲突，避免授权静默覆盖。
        if (!await store.TouchVersionAsync(command.KnowledgeId, expectedVersion,
                timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return command.KnowledgeId;
    }
}

public sealed class AddAiKnowledgeCommandHandler(
    IAiKnowledgeStore store,
    IAiModelCatalog modelCatalog,
    ICurrentUser currentUser,
    IBillCodeGenerator codeGenerator,
    IOptions<AiRagOptions> ragOptions) : ICommandHandler<AddAiKnowledgeCommand, long>
{
    public async ValueTask<long> Handle(AddAiKnowledgeCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new ServiceException("请先登录");
        await EnsureAiEmbeddingModelAsync.InvokeAsync(modelCatalog, command.Body.EmbeddingModelKey, cancellationToken);
        await EnsureAiRerankModelAsync.InvokeAsync(modelCatalog, command.Body.RerankModelKey, cancellationToken);
        var code = (await codeGenerator.NextAsync(
            new BillCodeRequest(SystemBillRuleCodes.AiKnowledge), cancellationToken)).Code;
        var entity = AiKnowledgeRow.Create(command.Body.Name, command.Body.Description,
            command.Body.EmbeddingModelKey, userId, code);
        entity.ChangeRerankModel(command.Body.RerankModelKey);
        // 与全局值一起校验，避免"重叠 ≥ 目标"这类组合落库后到索引期才失败。
        AiKnowledgeChunkSizing.EnsureValid(command.Body.ChunkTargetChars, command.Body.ChunkOverlapChars,
            ragOptions.Value.ChunkTargetChars, ragOptions.Value.ChunkOverlapChars);
        entity.ChangeChunkSizing(command.Body.ChunkTargetChars, command.Body.ChunkOverlapChars);
        entity.ChangeMetadataSchema(command.Body.MetadataSchemaJson);
        entity.ChangeChunkingPreset(command.Body.ChunkingPreset);
        entity.ChangeChunkOverlapPercent(command.Body.ChunkOverlapPercent);
        entity.ChangeAutoQuestions(command.Body.AutoQuestions);
        entity.ChangeParentChild(command.Body.ParentChild);
        // 先定纯向量开关再写权重：开启纯向量时权重只能为 1 或空，反过来会误拒"关闭纯向量并同时设权重"。
        entity.ChangeVectorOnly(command.Body.VectorOnly);
        entity.ChangeVectorSimilarityWeight(command.Body.VectorSimilarityWeight);
        entity.ChangeRankFeature(command.Body.RankFeatureEnabled ?? false);
        // 表格行粒度改变分段结构（仅 table 预设）；新建时无文档，无需触发重建。
        entity.ChangeTableRowsPerChunk(command.Body.TableRowsPerChunk);
        // 查询增强是查询期策略，不参与重建判定。
        entity.ChangeQueryExpansion(command.Body.QueryExpansionEnabled, command.Body.QueryExpansionModelKey);
        entity.ChangeDefaultOcrMode(command.Body.DefaultOcrMode);
        entity.ChangeVisualModel(command.Body.VisualModelKey);
        if (await store.ExistsByNameAsync(entity.Name, null, cancellationToken))
        {
            throw new ServiceException("知识库名称已存在");
        }
        await store.AddAsync(entity, cancellationToken);
        return entity.Id;
    }
}

public sealed class UpdateAiKnowledgeCommandHandler(
    IAiKnowledgeStore store,
    IAiModelCatalog modelCatalog,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    TimeProvider timeProvider,
    IOptions<AiRagOptions> ragOptions) : ICommandHandler<UpdateAiKnowledgeCommand, long>
{
    public async ValueTask<long> Handle(UpdateAiKnowledgeCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        await accessGuard.EnsureAsync(body.Id, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var entity = await store.GetAsync(body.Id, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        entity.MarkExpectedVersion(body.Version);
        await EnsureAiEmbeddingModelAsync.InvokeAsync(modelCatalog, body.EmbeddingModelKey, cancellationToken);
        await EnsureAiRerankModelAsync.InvokeAsync(modelCatalog, body.RerankModelKey, cancellationToken);
        if (await store.ExistsByNameAsync(body.Name.Trim(), entity.Id, cancellationToken))
        {
            throw new ServiceException("知识库名称已存在");
        }
        var modelChanged = !string.Equals(entity.EmbeddingModelKey, body.EmbeddingModelKey, StringComparison.Ordinal);
        if (modelChanged
            && await AiKnowledgeReferenceText.GetSummaryAsync(knowledgeStore, entity.Id, cancellationToken)
                is { PublishedCount: > 0 } summary)
        {
            throw new ServiceException(AiKnowledgeReferenceText.Format(summary, "已发布", "更换 Embedding 模型"));
        }
        AiKnowledgeChunkSizing.EnsureValid(body.ChunkTargetChars, body.ChunkOverlapChars,
            ragOptions.Value.ChunkTargetChars, ragOptions.Value.ChunkOverlapChars);
        entity.UpdateDetails(body.Name, body.Description);
        entity.ChangeEmbeddingModel(body.EmbeddingModelKey);
        // 重排是查询期策略：只改排序行为，不参与 needReindex 判定、不影响向量目标。
        entity.ChangeRerankModel(body.RerankModelKey);
        // 分块数值变化同样让已有分段失效，必须与换模型一样触发整库重建索引。
        var sizingChanged = entity.ChangeChunkSizing(body.ChunkTargetChars, body.ChunkOverlapChars);
        // 元数据 schema 变化需要重抽文档元数据，同样以整库重建保证一致性。
        var schemaChanged = entity.ChangeMetadataSchema(body.MetadataSchemaJson);
        // 预设/重叠口径/问题开关都会改变分段或增强结果，变更即重建索引。
        var presetChanged = entity.ChangeChunkingPreset(body.ChunkingPreset);
        var overlapChanged = entity.ChangeChunkOverlapPercent(body.ChunkOverlapPercent);
        var questionsChanged = entity.ChangeAutoQuestions(body.AutoQuestions);
        // 父子开关改变分段结构（隐藏父行物化），变更即重建索引。
        var parentChildChanged = entity.ChangeParentChild(body.ParentChild);
        // 检索融合口径只影响查询期排序与候选，不改变分段/向量，不触发重建。
        entity.ChangeVectorOnly(body.VectorOnly);
        entity.ChangeVectorSimilarityWeight(body.VectorSimilarityWeight);
        // rank feature 同样只影响查询期排序，不参与重建判定。
        entity.ChangeRankFeature(body.RankFeatureEnabled ?? false);
        // 库级默认解析档位只影响此后新上传的文档与显式重置，不改变已有分段，故不参与重建判定。
        entity.ChangeDefaultOcrMode(body.DefaultOcrMode);
        // 视觉模型只影响 Vision 档的后续重跑，同样不触发整库重建。
        entity.ChangeVisualModel(body.VisualModelKey);
        // 表格行粒度改变分段结构（仅 table 预设），与分块数值同等对待：变更即整库重建。
        var tableRowsChanged = entity.ChangeTableRowsPerChunk(body.TableRowsPerChunk);
        // 查询增强是查询期策略，不参与重建判定。
        entity.ChangeQueryExpansion(body.QueryExpansionEnabled, body.QueryExpansionModelKey);
        if (!await store.UpdateAsync(entity,
                modelChanged || sizingChanged || schemaChanged || presetChanged || overlapChanged || questionsChanged
                || parentChildChanged || tableRowsChanged,
                timeProvider.GetUtcNow().UtcDateTime, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return entity.Id;
    }
}

public sealed class SetAiKnowledgeStatusCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeAccessGuard accessGuard,
    IAiAgentKnowledgeStore knowledgeStore,
    TimeProvider timeProvider)
    : ICommandHandler<SetAiKnowledgeStatusCommand, long>
{
    public async ValueTask<long> Handle(SetAiKnowledgeStatusCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.Id, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var entity = await store.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        entity.MarkExpectedVersion(command.Version);
        if (!command.Enabled)
        {
            var summary = await AiKnowledgeReferenceText.GetSummaryAsync(knowledgeStore, entity.Id,
                cancellationToken);
            if (summary.DraftCount + summary.PublishedCount > 0)
            {
                throw new ServiceException(AiKnowledgeReferenceText.Format(summary, "草稿或已发布", "停用"));
            }
            entity.Disable();
        }
        else
        {
            entity.Enable();
        }
        if (!await store.UpdateAsync(entity, false, timeProvider.GetUtcNow().UtcDateTime,
                cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return entity.Id;
    }
}

public sealed partial class DeleteAiKnowledgeCommandHandler(
    IAiKnowledgeStore store,
    IAiKnowledgeDocumentStore documentStore,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    IResourceGrantService grants,
    IKnowledgeFileStore fileStore,
    ILogger<DeleteAiKnowledgeCommandHandler> logger) : ICommandHandler<DeleteAiKnowledgeCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiKnowledgeCommand command, CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(command.Id, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var entity = await store.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("知识库不存在");
        entity.MarkExpectedVersion(command.Version);
        var summary = await AiKnowledgeReferenceText.GetSummaryAsync(knowledgeStore, command.Id, cancellationToken);
        if (summary.DraftCount + summary.PublishedCount > 0)
        {
            throw new ServiceException(AiKnowledgeReferenceText.Format(summary, "草稿或已发布", "删除"));
        }
        // 仅清理直传文档的 OSS；文档中心导入的文件由文档中心持有，归档引用原样保留。
        var directOssIds = await documentStore.ListDirectDocumentOssIdsAsync(command.Id, cancellationToken);
        var deleted = await store.DeleteAsync(entity, cancellationToken);
        if (!deleted)
        {
            return false;
        }
        await grants.DeleteAsync(AiKnowledgeResourceAccess.ResourceType, [command.Id], cancellationToken);
        foreach (var ossId in directOssIds)
        {
            try
            {
                await fileStore.DeleteAsync(ossId, cancellationToken);
            }
            catch (Exception ex)
            {
                Log.LogOssCleanupFailed(logger, ex, command.Id, ossId);
            }
        }
        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "删除知识库 {KnowledgeId} 的直传文档 OSS {OssId} 失败，已保留待人工清理")]
        public static partial void LogOssCleanupFailed(ILogger logger, Exception exception, long knowledgeId, long ossId);
    }
}

public sealed record UploadAiKnowledgeDocumentCommand(long KnowledgeId, string FileName, string? ContentType,
    long FileSize, Stream Content, string? OcrMode = null) : ICommand<AiKnowledgeDocumentVo>, ITransactionalCommand;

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
        if (command.FileSize <= 0 || command.FileSize > limits.MaxDocumentBytes)
        {
            throw new ServiceException($"文件不能为空且不能超过 {limits.MaxDocumentBytes} 字节");
        }
        var extension = Path.GetExtension(command.FileName);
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
            command.Content, cancellationToken);
        try
        {
            var code = (await codeGenerator.NextAsync(
                new BillCodeRequest(SystemBillRuleCodes.AiKnowledgeDocument), cancellationToken)).Code;
            // 文档级档位缺省即继承库级默认：让"整库统一档位"成为默认行为，逐篇覆盖只是例外。
            var document = AiKnowledgeDocument.Create(knowledge.Id, stored.OssId, stored.FileName,
                stored.ContentType, stored.Size, userId, code, ocrMode: command.OcrMode ?? knowledge.DefaultOcrMode);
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
    string? OcrMode = null) : ICommand<bool>, ITransactionalCommand;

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
        // 重跑未指定档位即回到库级默认：与"上传不指定即继承库默认"保持同一口径。
        return await documentStore.ReprocessAsync(command.KnowledgeId, command.DocumentId,
            command.OcrMode ?? knowledge.DefaultOcrMode, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
    }
}

public sealed record RequestAiKnowledgeDocumentCancelCommand(long KnowledgeId, long DocumentId)
    : ICommand<bool>, ITransactionalCommand;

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
    : ICommand<bool>, ITransactionalCommand;

public sealed partial class DeleteAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeDocumentStore documentStore,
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
        return deleted;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "删除知识文档 {DocumentId} 的 OSS {OssId} 失败，已保留待人工清理")]
        public static partial void LogDocumentOssCleanupFailed(ILogger logger, Exception exception, long documentId,
            long ossId);
    }
}

public sealed record ImportAiKnowledgeDocumentCommand(DocumentImportToKnowledgeRequestedEvent Event)
    : ICommand<int>, ITransactionalCommand;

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
    string? EnhanceNote = null, string? MetaFieldsJson = null, string? IndexDigest = null,
    AiKnowledgeExtractionDiagnostics? Diagnostics = null)
    : ICommand<bool>, ITransactionalCommand;

public sealed class CompleteAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeIndexLeaseStore leaseStore,
    IAiKnowledgeIndexPublicationStore publicationStore,
    TimeProvider timeProvider) : ICommandHandler<CompleteAiKnowledgeDocumentCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteAiKnowledgeDocumentCommand command, CancellationToken cancellationToken)
    {
        var document = await documentStore.GetDocumentAsync(command.Lease.DocumentId, cancellationToken)
                         ?? throw new ServiceException("知识文档不存在");
        if (document.IndexGeneration != command.Lease.Generation
            || document.LeaseUntil != command.Lease.LeaseUntil
            || document.Status != AiKnowledgeDocumentStatus.Processing)
        {
            throw new ConcurrencyConflictException("文档索引租约或代次已变化");
        }
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // 取消请求与收尾并发：完成命令让位，直接收口为 Cancelled，避免取消后仍发布分段。
        if (document.CancelRequested)
        {
            await leaseStore.CancelIndexAsync(command.Lease, now, cancellationToken);
            return false;
        }
        await publicationStore.ReplaceChunksAsync(document, command.Chunks.Select((chunk, index) =>
            AiKnowledgeChunk.Create(document.Id, document.KnowledgeId, chunk.ChunkNo, chunk.Content,
                chunk.TokenCount, System.Runtime.InteropServices.MemoryMarshal.AsBytes(chunk.Vector.Span).ToArray(),
                command.Target.Generation, command.Target.TargetId,
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.Top, chunk.Left,
                chunk.ParentKey, chunk.IsVisible, chunk.PrefixText, chunk.Keywords, chunk.Questions,
                chunk.SemanticSource, chunk.SemanticDescription, chunk.Summary)).ToArray(),
            command.Target, now, command.EnhanceNote,
            command.MetaFieldsJson, command.IndexDigest, command.Diagnostics, cancellationToken);
        return true;
    }
}

public sealed record PrepareExternalAiKnowledgeDocumentCommand(
    AiKnowledgeIndexLease Lease, IReadOnlyList<AiKnowledgeIndexChunk> Chunks, AiVectorTargetSnapshot Target,
    string? EnhanceNote = null, string? MetaFieldsJson = null, string? IndexDigest = null,
    AiKnowledgeExtractionDiagnostics? Diagnostics = null)
    : ICommand<long>, ITransactionalCommand;

public sealed class PrepareExternalAiKnowledgeDocumentCommandHandler(
    IAiKnowledgeIndexPublicationStore publicationStore,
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
                chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.Page, chunk.Top, chunk.Left,
                chunk.ParentKey, chunk.IsVisible, chunk.PrefixText, chunk.Keywords, chunk.Questions,
                chunk.SemanticSource, chunk.SemanticDescription, chunk.Summary)).ToArray();
        return await publicationStore.PrepareExternalAsync(command.Lease, chunks, command.Target,
            timeProvider.GetUtcNow().UtcDateTime, command.EnhanceNote, command.MetaFieldsJson,
            command.IndexDigest, command.Diagnostics, cancellationToken);
    }
}

public sealed record ClaimVectorOutboxCommand(string OwnerId) : ICommand<AiVectorOutboxWork?>, ITransactionalCommand;

public sealed class ClaimVectorOutboxCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<ClaimVectorOutboxCommand, AiVectorOutboxWork?>
{
    public async ValueTask<AiVectorOutboxWork?> Handle(ClaimVectorOutboxCommand command,
        CancellationToken cancellationToken)
        => await outboxStore.ClaimVectorOutboxAsync(command.OwnerId, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorSyncLeaseMinutes, 1, 60)), cancellationToken);
}

public sealed record MarkVectorUpsertedCommand(long OutboxId, int Version, string OwnerId, DateTime LeaseUntil)
    : ICommand<bool>, ITransactionalCommand;

public sealed class MarkVectorUpsertedCommandHandler(IAiKnowledgeVectorOutboxStore outboxStore)
    : ICommandHandler<MarkVectorUpsertedCommand, bool>
{
    public async ValueTask<bool> Handle(MarkVectorUpsertedCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.MarkVectorUpsertedAsync(command.OutboxId, command.Version, command.OwnerId,
            command.LeaseUntil, cancellationToken);
        return true;
    }
}

public sealed record PublishVectorOutboxCommand(long OutboxId, int Version, string OwnerId, DateTime LeaseUntil)
    : ICommand<bool>, ITransactionalCommand;

public sealed class PublishVectorOutboxCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<PublishVectorOutboxCommand, bool>
{
    public async ValueTask<bool> Handle(PublishVectorOutboxCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.PublishVectorOutboxAsync(command.OutboxId, command.Version, command.OwnerId,
            command.LeaseUntil, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)),
            cancellationToken);
        return true;
    }
}

public sealed record FailVectorOutboxCommand(long OutboxId, int Version, string OwnerId, DateTime LeaseUntil,
    string Error) : ICommand<bool>, ITransactionalCommand;

public sealed class FailVectorOutboxCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<FailVectorOutboxCommand, bool>
{
    public async ValueTask<bool> Handle(FailVectorOutboxCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.FailVectorOutboxAsync(command.OutboxId, command.Version, command.OwnerId,
            command.LeaseUntil, command.Error,
            timeProvider.GetUtcNow().UtcDateTime.AddSeconds(Math.Clamp(options.Value.VectorSyncRetrySeconds, 1, 3_600)),
            cancellationToken);
        return true;
    }
}

public sealed record ClaimVectorDeleteCommand(string OwnerId) : ICommand<AiVectorDeleteWork?>, ITransactionalCommand;

public sealed class ClaimVectorDeleteCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<ClaimVectorDeleteCommand, AiVectorDeleteWork?>
{
    public async ValueTask<AiVectorDeleteWork?> Handle(ClaimVectorDeleteCommand command,
        CancellationToken cancellationToken)
        => await outboxStore.ClaimVectorDeleteAsync(command.OwnerId, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorSyncLeaseMinutes, 1, 60)), cancellationToken);
}

public sealed record MarkVectorDeleteCleanedCommand(long DeleteId, int Version, string OwnerId, DateTime LeaseUntil)
    : ICommand<bool>, ITransactionalCommand;

public sealed class MarkVectorDeleteCleanedCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<MarkVectorDeleteCleanedCommand, bool>
{
    public async ValueTask<bool> Handle(MarkVectorDeleteCleanedCommand command, CancellationToken cancellationToken)
    {
        await outboxStore.MarkVectorDeleteCleanedAsync(command.DeleteId, command.Version, command.OwnerId,
            command.LeaseUntil, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Clamp(options.Value.VectorDeleteRetentionMinutes, 1, 7 * 24 * 60)),
            cancellationToken);
        return true;
    }
}

public sealed record FailVectorDeleteCommand(long DeleteId, int Version, string OwnerId, DateTime LeaseUntil,
    string Error) : ICommand<bool>, ITransactionalCommand;

public sealed class FailVectorDeleteCommandHandler(
    IAiKnowledgeVectorOutboxStore outboxStore,
    IOptions<AiRagOptions> options,
    TimeProvider timeProvider) : ICommandHandler<FailVectorDeleteCommand, bool>
{
    /// <summary>返回是否已转入死信（调用方据此发告警）。</summary>
    public async ValueTask<bool> Handle(FailVectorDeleteCommand command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return await outboxStore.FailVectorDeleteAsync(command.DeleteId, command.Version, command.OwnerId,
            command.LeaseUntil, command.Error,
            now.AddSeconds(Math.Clamp(options.Value.VectorSyncRetrySeconds, 1, 3_600)),
            now, AiKnowledgeVectorDelete.MaxDeleteFailures, cancellationToken);
    }
}

public sealed record ResetAiKnowledgeVectorDeleteDeadLetterCommand(long KnowledgeId, long DeleteId) : ICommand<bool>,
    ITransactionalCommand;

public sealed class ResetAiKnowledgeVectorDeleteDeadLetterCommandHandler(IAiKnowledgeVectorOutboxStore outboxStore)
    : ICommandHandler<ResetAiKnowledgeVectorDeleteDeadLetterCommand, bool>
{
    public async ValueTask<bool> Handle(ResetAiKnowledgeVectorDeleteDeadLetterCommand command,
        CancellationToken cancellationToken)
    {
        await outboxStore.ResetVectorDeleteDeadLetterAsync(command.KnowledgeId, command.DeleteId, cancellationToken);
        return true;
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

internal static class AiKnowledgeReferenceText
{
    public static async Task<AiKnowledgeReferenceSummary> GetSummaryAsync(IAiAgentKnowledgeStore store,
        long knowledgeId, CancellationToken ct)
    {
        var summaries = await store.GetReferenceSummariesAsync([knowledgeId], ct);
        return summaries.TryGetValue(knowledgeId, out var summary)
            ? summary
            : new AiKnowledgeReferenceSummary(knowledgeId, 0, 0, 0, [], [], []);
    }

    public static string Format(AiKnowledgeReferenceSummary summary, string scope, string action)
    {
        var references = scope == "已发布"
            ? summary.PublishedReferences
            : [.. summary.DraftReferences, .. summary.PublishedReferences];
        var names = references
            .Select(item => $"{item.AgentName}（版本 {item.VersionNo}）")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var detail = names.Length == 0 ? "未知智能体" : string.Join("、", names);
        var total = scope == "已发布" ? summary.PublishedCount : summary.DraftCount + summary.PublishedCount;
        return scope == "已发布"
            ? $"知识库仍被 {total} 个已发布智能体版本引用：{detail}；请先处理相关智能体的已发布引用后再{action}"
            : $"知识库仍被 {total} 个智能体版本引用（草稿 {summary.DraftCount} / 已发布 {summary.PublishedCount}）：{detail}；请先发布或丢弃草稿后再{action}";
    }
}

internal static class EnsureAiEmbeddingModelAsync
{
    public static async Task InvokeAsync(IAiModelCatalog catalog, string modelKey, CancellationToken ct)
    {
        var model = await catalog.FindAsync(modelKey, ct);
        if (model is null || !model.Enabled)
        {
            throw new ServiceException($"Embedding 模型'{modelKey}'不存在或未启用");
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Embedding, StringComparison.OrdinalIgnoreCase)
            || model.Dimension is not > 0)
        {
            throw new ServiceException("知识库只能使用已配置维度的 Embedding 模型");
        }
    }
}

/// <summary>
/// 库级重排模型保存期校验：与 Embedding 不同，重排没有维度约束；
/// 空值合法（表示关闭），非空时必须存在、已启用且类型为 Rerank。
/// </summary>
internal static class EnsureAiRerankModelAsync
{
    public static async Task InvokeAsync(IAiModelCatalog catalog, string? modelKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }
        var trimmed = modelKey.Trim();
        var model = await catalog.FindAsync(trimmed, ct);
        if (model is null || !model.Enabled)
        {
            throw new ServiceException($"重排模型'{trimmed}'不存在或未启用");
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Rerank, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("知识库重排只能使用 Rerank 类型模型");
        }
    }
}
