using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.ReadModels;

/// <summary>
/// OCR 校对工作区查询：只读接口同样要求 EditBit，返回的是内部草稿内容。
/// </summary>
public sealed class GetAiKnowledgeProofreadWorkspaceQueryHandler(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    IAiKnowledgeOcrCorrectionStore correctionStore,
    IAiKnowledgeOcrPublishTaskStore publishTaskStore,
    IOptions<AiRagOptions> ragOptions)
    : IQueryHandler<GetAiKnowledgeProofreadWorkspaceQuery, AiKnowledgeOcrProofreadWorkspaceVo>
{
    public async ValueTask<AiKnowledgeOcrProofreadWorkspaceVo> Handle(
        GetAiKnowledgeProofreadWorkspaceQuery query, CancellationToken cancellationToken)
    {
        var (document, snapshot) = await LoadCoreAsync(documentStore, snapshotStore, query.KnowledgeId,
            query.DocumentId, cancellationToken);
        var correction = await correctionStore.GetCorrectionAsync(query.DocumentId, cancellationToken);
        var task = await publishTaskStore.GetLatestActiveTaskAsync(query.DocumentId, cancellationToken);
        var draftPages = ProofreadJson.DecodePayload(correction?.DraftJson);
        return AiKnowledgeOcrProofreadWorkspace.Build(
            document,
            ProofreadJson.DecodePages(snapshot.PagesJson),
            ProofreadJson.DecodeGroups(snapshot.GroupsJson),
            ProofreadJson.DecodeSectionProps(snapshot.SectionPropsJson),
            draftPages,
            AiKnowledgeProofreadState.HasUnpublishedDraft(correction),
            AiKnowledgeOcrProofreadWorkspace.ParsePages(correction?.ReviewedPages),
            IsActive(task),
            correction?.Version ?? 1,
            ragOptions.Value.Ocr.LowConfidenceThreshold,
            query.Page);
    }

    /// <summary>加载并校验文档/快照；不可见或未就绪即不存在。</summary>
    internal static async Task<(AiKnowledgeDocument Document, AiKnowledgeOcrSnapshot Snapshot)> LoadCoreAsync(
        IAiKnowledgeDocumentStore documentStore, IAiKnowledgeOcrSnapshotStore snapshotStore, long knowledgeId,
        long documentId, CancellationToken cancellationToken)
    {
        var document = await documentStore.GetDocumentAsync(documentId, cancellationToken)
            ?? throw new ServiceException("文档不存在");
        if (document.KnowledgeId != knowledgeId || document.Status != AiKnowledgeDocumentStatus.Ready)
        {
            throw new ServiceException("文档不存在");
        }
        var snapshot = await snapshotStore.GetSnapshotAsync(documentId, cancellationToken)
            ?? throw new ServiceException("机器基线快照缺失，请重新索引文档后再校对");
        return (document, snapshot);
    }

    internal static bool IsActive(AiKnowledgeOcrPublishTask? task)
        => task is not null && task.Status is AiKnowledgeOcrPublishTaskStatus.Pending
            or AiKnowledgeOcrPublishTaskStatus.Processing
            or AiKnowledgeOcrPublishTaskStatus.VectorSyncing;
}

/// <summary>校对发布进度轮询：直读文档行与最新任务，不走缓存。</summary>
public sealed class GetAiKnowledgeProofreadStatusQueryHandler(
    IAiKnowledgeAccessGuard accessGuard,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    IAiKnowledgeOcrPublishTaskStore publishTaskStore)
    : IQueryHandler<GetAiKnowledgeProofreadStatusQuery, AiKnowledgeOcrProofreadStatusVo>
{
    public async ValueTask<AiKnowledgeOcrProofreadStatusVo> Handle(GetAiKnowledgeProofreadStatusQuery query,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var (document, _) = await GetAiKnowledgeProofreadWorkspaceQueryHandler.LoadCoreAsync(documentStore,
            snapshotStore, query.KnowledgeId, query.DocumentId, cancellationToken);
        var task = await publishTaskStore.GetLatestActiveTaskAsync(query.DocumentId, cancellationToken);
        return new AiKnowledgeOcrProofreadStatusVo
        {
            ProofreadStatus = document.ProofreadStatus,
            ProofreadSyncStatus = document.ProofreadSyncStatus,
            ProofreadSyncError = document.ProofreadSyncError,
            HasActiveProofread = GetAiKnowledgeProofreadWorkspaceQueryHandler.IsActive(task),
            LatestTaskStatus = task?.Status,
            ActiveTaskId = GetAiKnowledgeProofreadWorkspaceQueryHandler.IsActive(task) ? task!.Id : null
        };
    }
}

/// <summary>
/// 原页 PNG 渲染：先经 EditBit 与文档归属校验取 <c>OssId</c>，再读源文件渲染，
/// 前端无法借此读取任意 OSS 对象。
/// </summary>
public sealed class GetAiKnowledgeProofreadPageImageQueryHandler(
    IAiKnowledgeAccessGuard accessGuard,
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    IStoredFileReader storedFileReader,
    IDocumentPageRenderer pageRenderer)
    : IQueryHandler<GetAiKnowledgeProofreadPageImageQuery, AiKnowledgeOcrProofreadPageImage?>
{
    private const int RenderDpi = 150;

    public async ValueTask<AiKnowledgeOcrProofreadPageImage?> Handle(GetAiKnowledgeProofreadPageImageQuery query,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.EditBit, cancellationToken);
        var (document, snapshot) = await GetAiKnowledgeProofreadWorkspaceQueryHandler.LoadCoreAsync(
            documentStore, snapshotStore, query.KnowledgeId, query.DocumentId, cancellationToken);
        if (query.Page < 1 || query.Page > snapshot.PageCount)
        {
            throw new DomainException($"页码超出文档页数范围（1~{snapshot.PageCount}）");
        }
        var content = await storedFileReader.ReadAsync(document.OssId, cancellationToken)
            ?? throw new ServiceException("源文件不存在");
        var images = await pageRenderer.RenderAsync(content.Content, [query.Page], RenderDpi, cancellationToken);
        var image = images.Count > 0 ? images[0] : null;
        if (image is null || image.Bytes.Length == 0)
        {
            throw new DomainException("原页图渲染失败，请稍后重试");
        }
        return new AiKnowledgeOcrProofreadPageImage(image.Page, image.MimeType, image.Bytes);
    }
}

/// <summary>待执行校对任务扫描：兜底任务使用，只读任务端口不触碰文档主进度。</summary>
public sealed class GetPendingAiKnowledgeOcrProofreadTaskIdsQueryHandler(
    IAiKnowledgeOcrPublishTaskStore publishTaskStore,
    TimeProvider timeProvider)
    : IQueryHandler<GetPendingAiKnowledgeOcrProofreadTaskIdsQuery, IReadOnlyList<long>>
{
    public async ValueTask<IReadOnlyList<long>> Handle(GetPendingAiKnowledgeOcrProofreadTaskIdsQuery query,
        CancellationToken cancellationToken)
        => await publishTaskStore.GetPendingTaskIdsAsync(Math.Max(1, query.BatchSize),
            timeProvider.GetUtcNow().UtcDateTime, query.MinPendingAgeSeconds, cancellationToken);
}
