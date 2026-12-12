using FreeSql;
using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.ReadModels;

public sealed class GetAiKnowledgePageQueryHandler(
    IFreeSql fsql,
    IAiModelCatalog modelCatalog,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    ISystemDirectory directory)
    : IQueryHandler<GetAiKnowledgePageQuery, PageResult<AiKnowledgeVo>>
{
    public async ValueTask<PageResult<AiKnowledgeVo>> Handle(GetAiKnowledgePageQuery query,
        CancellationToken cancellationToken)
    {
        var select = (await accessGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.QueryBit, cancellationToken))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Name), a => a.Name.Contains(query.Name!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.Name.Contains(query.Keyword!) || a.Code.Contains(query.Keyword!)
                || a.Description!.Contains(query.Keyword!))
            // 选择器水合：按已选 ID 精确过滤，避免回显走关键词模糊查询。
            .WhereIf(query.Ids is { Count: > 0 }, a => query.Ids!.Contains(a.Id));
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        foreach (var order in OrderByMapper.Map<AiKnowledgeEntity>(page))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        return PageResult.Build(await DecorateAsync(rows, modelCatalog, knowledgeStore, accessGuard, fsql, directory,
            cancellationToken), total);
    }

    internal static async Task<List<AiKnowledgeVo>> DecorateAsync(IReadOnlyList<AiKnowledgeEntity> rows,
        IAiModelCatalog modelCatalog, IAiAgentKnowledgeStore knowledgeStore, IAiKnowledgeAccessGuard accessGuard,
        IFreeSql fsql, ISystemDirectory directory, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }
        var ids = rows.Select(a => a.Id).ToArray();
        var documents = await fsql.Select<AiKnowledgeDocument>().Where(a => ids.Contains(a.KnowledgeId))
            .ToListAsync(a => new { a.KnowledgeId, a.Status, a.VectorSyncStatus }, cancellationToken);
        var models = await modelCatalog.ListAsync(rows.Select(a => a.EmbeddingModelKey).Distinct().ToArray(),
            cancellationToken);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        var summaries = await knowledgeStore.GetReferenceSummariesAsync(ids, cancellationToken);
        var capabilities = await accessGuard.GetCapabilitiesAsync(ids, cancellationToken);
        var ownerIds = rows.Select(a => a.OwnerId).Where(a => a > 0).Distinct().ToArray();
        var ownerNames = ownerIds.Length == 0
            ? new Dictionary<long, string>()
            : await directory.GetUserNamesAsync(ownerIds, cancellationToken);
        var ownerDeptIds = (await Task.WhenAll(ownerIds.Select(async id => (Id: id,
                DeptId: await directory.GetUserDeptIdAsync(id, cancellationToken)))))
            .Where(a => a.DeptId is > 0)
            .ToDictionary(a => a.Id, a => a.DeptId!.Value);
        var deptNames = ownerDeptIds.Count == 0
            ? new Dictionary<long, string>()
            : await directory.GetDeptNamesAsync(ownerDeptIds.Values.Distinct().ToArray(), cancellationToken);
        return rows.Select(row =>
        {
            modelMap.TryGetValue(row.EmbeddingModelKey, out var model);
            // 计数口径唯一来源：与工作台、业务端详情共用（见 AiKnowledgeDocumentCounts）。
            var counts = AiKnowledgeDocumentCounts.FromRows(documents
                .Where(a => a.KnowledgeId == row.Id)
                .Select(a => (a.Status, (string?)a.VectorSyncStatus)));
            summaries.TryGetValue(row.Id, out var references);
            capabilities.TryGetValue(row.Id, out var capability);
            ownerNames.TryGetValue(row.OwnerId, out var ownerName);
            deptNames.TryGetValue(ownerDeptIds.GetValueOrDefault(row.OwnerId), out var deptName);
            return new AiKnowledgeVo
            {
                Id = row.Id,
                Code = row.Code,
                Name = row.Name,
                Description = row.Description,
                EmbeddingModelKey = row.EmbeddingModelKey,
                EmbeddingModelName = model?.DisplayName ?? "模型不存在",
                EmbeddingDimension = model?.Dimension ?? 0,
                RerankModelKey = row.RerankModelKey,
                Status = row.Status,
                OwnerId = row.OwnerId,
                OwnerName = ownerName ?? "",
                DeptName = deptName ?? "",
                DocumentCount = counts.Total,
                ReadyDocumentCount = counts.Ready,
                FailedDocumentCount = counts.Failed,
                SyncingDocumentCount = counts.Syncing,
                DraftReferenceCount = references?.DraftCount ?? 0,
                PublishedReferenceCount = references?.PublishedCount ?? 0,
                ArchivedReferenceCount = references?.ArchivedCount ?? 0,
                DraftReferences = references?.DraftReferences ?? [],
                PublishedReferences = references?.PublishedReferences ?? [],
                ArchivedReferences = references?.ArchivedReferences ?? [],
                CanQuery = capability?.CanQuery ?? false,
                CanRead = capability?.CanRead ?? false,
                CanEditDocuments = capability?.CanEditDocuments ?? false,
                CanManage = capability?.CanManage ?? false,
                ChunkTargetChars = row.ChunkTargetChars,
                ChunkOverlapChars = row.ChunkOverlapChars,
                MetadataSchemaJson = row.MetadataSchemaJson,
                ChunkingPreset = row.ChunkingPreset,
                ChunkOverlapPercent = row.ChunkOverlapPercent,
                AutoQuestions = row.AutoQuestions,
                DefaultOcrMode = row.DefaultOcrMode,
                VisualModelKey = row.VisualModelKey,
                ParentChild = row.ParentChild,
                VectorSimilarityWeight = row.VectorSimilarityWeight,
                VectorOnly = row.VectorOnly,
                RankFeatureEnabled = row.RankFeatureEnabled,
                TableRowsPerChunk = row.TableRowsPerChunk,
                QueryExpansionEnabled = row.QueryExpansionEnabled,
                QueryExpansionModelKey = row.QueryExpansionModelKey,
                Version = row.Version,
                CreateTime = row.CreateTime,
                UpdateTime = row.UpdateTime
            };
        }).ToList();
    }
}

public sealed class GetAiKnowledgeQueryHandler(
    IFreeSql fsql,
    IAiModelCatalog modelCatalog,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    ISystemDirectory directory)
    : IQueryHandler<GetAiKnowledgeQuery, AiKnowledgeVo?>
{
    public async ValueTask<AiKnowledgeVo?> Handle(GetAiKnowledgeQuery query, CancellationToken cancellationToken)
    {
        var entity = await (await accessGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.QueryBit,
                cancellationToken))
            .Where(a => a.Id == query.Id)
            .FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }
        var items = await GetAiKnowledgePageQueryHandler.DecorateAsync([entity], modelCatalog, knowledgeStore,
            accessGuard, fsql, directory, cancellationToken);
        return items[0];
    }
}

public sealed class GetAiKnowledgeEmbeddingModelsQueryHandler(IAiModelCatalog modelCatalog)
    : IQueryHandler<GetAiKnowledgeEmbeddingModelsQuery, IReadOnlyList<AiKnowledgeEmbeddingModelOption>>
{
    public async ValueTask<IReadOnlyList<AiKnowledgeEmbeddingModelOption>> Handle(
        GetAiKnowledgeEmbeddingModelsQuery query, CancellationToken cancellationToken)
    {
        var page = await modelCatalog.PageAsync(new PageQuery(), AiModelTypes.Embedding, cancellationToken);
        return page.Rows.Select(model => new AiKnowledgeEmbeddingModelOption(
            model.ModelKey, model.DisplayName, model.Dimension, model.Enabled)).ToArray();
    }
}

/// <summary>重排模型列表：与 Embedding 列表同构，但重排没有维度概念，返回独立契约。</summary>
public sealed class GetAiKnowledgeRerankModelsQueryHandler(IAiModelCatalog modelCatalog)
    : IQueryHandler<GetAiKnowledgeRerankModelsQuery, IReadOnlyList<AiKnowledgeRerankModelOption>>
{
    public async ValueTask<IReadOnlyList<AiKnowledgeRerankModelOption>> Handle(
        GetAiKnowledgeRerankModelsQuery query, CancellationToken cancellationToken)
    {
        var page = await modelCatalog.PageAsync(new PageQuery(), AiModelTypes.Rerank, cancellationToken);
        return page.Rows.Select(model => new AiKnowledgeRerankModelOption(
            model.ModelKey, model.DisplayName, model.Enabled)).ToArray();
    }
}

/// <summary>Vision 档视觉模型列表：聊天类型且声明支持视觉输入（选型只展示这类模型）。</summary>
public sealed class GetAiKnowledgeVisionModelsQueryHandler(IAiModelCatalog modelCatalog)
    : IQueryHandler<GetAiKnowledgeVisionModelsQuery, IReadOnlyList<AiKnowledgeVisionModelOption>>
{
    public async ValueTask<IReadOnlyList<AiKnowledgeVisionModelOption>> Handle(
        GetAiKnowledgeVisionModelsQuery query, CancellationToken cancellationToken)
    {
        var page = await modelCatalog.PageAsync(new PageQuery(), AiModelTypes.Chat, cancellationToken);
        return page.Rows
            .Where(model => model.SupportsVision)
            .Select(model => new AiKnowledgeVisionModelOption(model.ModelKey, model.DisplayName, model.Enabled))
            .ToArray();
    }
}

/// <summary>
/// 治理端文档列表：服务端分页 + 关键词/阶段筛选。
/// 权限裁决与改造前一致（库存在 + <c>QueryBit</c> 可见），不可见时返回空页而不是 403，
/// 避免"无权限"与"不存在"退化成两种可区分响应。
/// </summary>
public sealed class GetAiKnowledgeDocumentsQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard,
    IDocumentDownloadAccessReader documentDownloadAccess)
    : IQueryHandler<GetAiKnowledgeDocumentsQuery, PageResult<AiKnowledgeDocumentVo>>
{
    /// <summary>治理端默认页大小：一屏一行。</summary>
    private const int DefaultPageSize = 20;

    /// <summary>页大小上限：与业务端 catalog 文档接口对齐，禁止"一页拉全库"。</summary>
    private const int MaxPageSize = 200;

    public async ValueTask<PageResult<AiKnowledgeDocumentVo>> Handle(GetAiKnowledgeDocumentsQuery query,
        CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(query.KnowledgeId, cancellationToken) is null
            || !await accessGuard.CanAccessAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit,
                cancellationToken))
        {
            return PageResult.Build<AiKnowledgeDocumentVo>();
        }

        var select = fsql.Select<AiKnowledgeDocument>().Where(a => a.KnowledgeId == query.KnowledgeId);
        if (query.OnlyFailed)
        {
            select = select.Where(a => a.Status == AiKnowledgeDocumentStatus.Failed
                                       || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Failed);
        }
        else
        {
            // 关键词复用查询护栏（去空白 + 64 字符上限），与分段/目录查询保持一致。
            var keyword = AiKnowledgeQueryGuards.NormalizeKeyword(query.Keyword);
            select = select
                .WhereIf(keyword is not null, a => a.FileName.Contains(keyword!) || a.Code.Contains(keyword!))
                .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status)
                .WhereIf(!string.IsNullOrWhiteSpace(query.VectorSyncStatus),
                    a => a.VectorSyncStatus == query.VectorSyncStatus);
        }

        var pageSize = query.Page.PageSize is { } size ? Math.Clamp(size, 1, MaxPageSize) : DefaultPageSize;
        var pageNum = Math.Max(1, query.Page.PageNum ?? PageQuery.DefaultPageNum);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.CreateTime).OrderBy(a => a.Id)
            .Page(pageNum, pageSize).ToListAsync(cancellationToken);
        var downloadable = await AiKnowledgeDownloadCapability.ResolveAsync(documentDownloadAccess,
            rows.Select(row => row.SourceDocumentId), cancellationToken);
        var items = rows.Select(row =>
        {
            var vo = AiKnowledgeMapping.ToDocumentVo(row);
            vo.CanDownloadOriginal = AiKnowledgeDownloadCapability.CanDownload(row.SourceDocumentId, downloadable);
            return vo;
        }).ToArray();
        return PageResult.Build(items, total);
    }
}

/// <summary>
/// 知识文档清单导出：筛选项与治理端列表一致，绕开列表 200 行上限，最多导出 10000 行
/// （与文档中心/访问日志导出同口径，超出请缩小筛选范围）。
/// </summary>
public sealed class GetAiKnowledgeDocumentExportQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard)
    : IQueryHandler<GetAiKnowledgeDocumentExportQuery, IReadOnlyList<AiKnowledgeDocumentVo>>
{
    private const int MaxRows = 10_000;

    public async ValueTask<IReadOnlyList<AiKnowledgeDocumentVo>> Handle(
        GetAiKnowledgeDocumentExportQuery query, CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(query.KnowledgeId, cancellationToken) is null
            || !await accessGuard.CanAccessAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit,
                cancellationToken))
        {
            return [];
        }

        var select = fsql.Select<AiKnowledgeDocument>().Where(a => a.KnowledgeId == query.KnowledgeId);
        if (query.OnlyFailed)
        {
            select = select.Where(a => a.Status == AiKnowledgeDocumentStatus.Failed
                                       || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Failed);
        }
        else
        {
            var keyword = AiKnowledgeQueryGuards.NormalizeKeyword(query.Keyword);
            select = select
                .WhereIf(keyword is not null, a => a.FileName.Contains(keyword!) || a.Code.Contains(keyword!))
                .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status)
                .WhereIf(!string.IsNullOrWhiteSpace(query.VectorSyncStatus),
                    a => a.VectorSyncStatus == query.VectorSyncStatus);
        }

        var rows = await select.OrderByDescending(a => a.CreateTime).OrderBy(a => a.Id)
            .Take(MaxRows).ToListAsync(cancellationToken);
        return rows.Select(AiKnowledgeMapping.ToDocumentVo).ToArray();
    }
}

/// <summary>
/// 文档工作台摘要：库基本信息 + 四类计数 + 能力位。
/// 计数走一次 SQL 分组聚合（<c>knowledge_id</c> 有索引），避免轮询把全量文档拉进内存。
/// </summary>
public sealed class GetAiKnowledgeWorkspaceQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard,
    IAiModelCatalog modelCatalog)
    : IQueryHandler<GetAiKnowledgeWorkspaceQuery, AiKnowledgeWorkspaceVo?>
{
    /// <summary>进度快照条数上限：只用于展示，超量时截断而不是分页（轮询接口保持轻量）。</summary>
    private const int MaxIndexingDocuments = 100;

    public async ValueTask<AiKnowledgeWorkspaceVo?> Handle(GetAiKnowledgeWorkspaceQuery query,
        CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(query.KnowledgeId, cancellationToken);
        if (entity is null)
        {
            return null;
        }
        var capabilities = await accessGuard.GetCapabilitiesAsync([entity.Id], cancellationToken);
        if (!capabilities.TryGetValue(entity.Id, out var capability) || !capability.CanQuery)
        {
            // 与 GET {id}/documents 同口径：不可查询即视为不可见，不暴露存在性差异。
            return null;
        }

        var groups = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.KnowledgeId == entity.Id)
            .GroupBy(a => new { a.Status, a.VectorSyncStatus })
            .ToListAsync(g => new { g.Key.Status, g.Key.VectorSyncStatus, Count = g.Count() }, cancellationToken);
        var counts = AiKnowledgeDocumentCounts.FromGroups(
            groups.Select(group => (group.Status, (string?)group.VectorSyncStatus, group.Count)));

        var indexingRows = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.KnowledgeId == entity.Id
                        && a.Status != AiKnowledgeDocumentStatus.Cancelled
                        && (a.Status == AiKnowledgeDocumentStatus.Pending
                            || a.Status == AiKnowledgeDocumentStatus.Processing
                            || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Pending
                            || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Syncing))
            .OrderBy(a => a.UpdateTime).OrderBy(a => a.Id)
            .Take(MaxIndexingDocuments)
            .ToListAsync(a => new { a.Id, a.FileName, a.IndexStage, a.IndexProgress, a.CancelRequested },
                cancellationToken);

        var models = await modelCatalog.ListAsync([entity.EmbeddingModelKey], cancellationToken);
        var model = models.FirstOrDefault(a => a.ModelKey == entity.EmbeddingModelKey);
        return new AiKnowledgeWorkspaceVo
        {
            Id = entity.Id,
            Code = entity.Code,
            Name = entity.Name,
            Status = entity.Status,
            EmbeddingModelKey = entity.EmbeddingModelKey,
            EmbeddingDimension = model?.Dimension ?? 0,
            RerankModelKey = entity.RerankModelKey,
            DefaultOcrMode = entity.DefaultOcrMode,
            VisualModelKey = entity.VisualModelKey,
            MetadataSchemaJson = entity.MetadataSchemaJson,
            QueryExpansionEnabled = entity.QueryExpansionEnabled,
            DocumentCount = counts.Total,
            ReadyDocumentCount = counts.Ready,
            FailedDocumentCount = counts.Failed,
            SyncingDocumentCount = counts.Syncing,
            IndexingDocuments = indexingRows
                .Select(row => new AiKnowledgeIndexingDocumentVo(row.Id, row.FileName, row.IndexStage,
                    row.IndexProgress, row.CancelRequested))
                .ToArray(),
            CanQuery = capability.CanQuery,
            CanRead = capability.CanRead,
            CanEditDocuments = capability.CanEditDocuments,
            CanManage = capability.CanManage,
            Version = entity.Version
        };
    }
}

/// <summary>
/// 分段查看：排障场景，按 <c>ReadBit</c> 授权（与检索、原文下载同源），
/// 关键词走 <c>LIKE</c>（不需要全文索引），响应<b>不含</b>向量本体。
/// </summary>
public sealed class GetAiKnowledgeDocumentChunksQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeAccessGuard accessGuard)
    : IQueryHandler<GetAiKnowledgeDocumentChunksQuery, PageResult<AiKnowledgeChunkVo>>
{
    /// <summary>未传 pageSize 时的默认页大小；分段正文较长，50 行足以覆盖单屏排障。</summary>
    private const int DefaultPageSize = 50;

    /// <summary>页大小上限；分段查看是排障入口，不允许"一页拉全库"把响应体撑爆。</summary>
    private const int MaxPageSize = 200;

    public async ValueTask<PageResult<AiKnowledgeChunkVo>> Handle(GetAiKnowledgeDocumentChunksQuery query,
        CancellationToken cancellationToken)
    {
        // 与检索/引用过滤同源：读取原文位不可见即 403，不做"静默空列表"降级，
        // 也不先查存在性（否则"无权限"与"不存在"会退化成两种可区分的响应，形成存在性泄露）。
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.ReadBit, cancellationToken);

        var page = PageRequest.Of(query.Page);
        var pageSize = query.Page.PageSize is { } size ? Math.Clamp(size, 1, MaxPageSize) : DefaultPageSize;
        var pageNum = Math.Max(1, page.PageNum);
        var keyword = AiKnowledgeQueryGuards.NormalizeKeyword(query.Keyword);
        var select = fsql.Select<AiKnowledgeChunk>()
            .Where(a => a.KnowledgeId == query.KnowledgeId && a.DocumentId == query.DocumentId)
            // 隐藏父行只服务于父子提升，不进入分段查看（否则正文重复且行数翻倍）。
            .Where(a => a.IsVisible)
            .WhereIf(query.ChunkId is > 0, a => a.Id == query.ChunkId)
            // 关键词框同时命中正文与关键词/语义描述：BUG-01 的图内信息只存在于描述里，
            // 只看 Content 会让“描述可被检索到”在分段查看中无法自证。
            .WhereIf(!string.IsNullOrEmpty(keyword), a => a.Content.Contains(keyword!)
                                                          || (a.Keywords != null && a.Keywords.Contains(keyword!))
                                                          || (a.SemanticDescription != null
                                                              && a.SemanticDescription.Contains(keyword!)));
        var total = await select.CountAsync(cancellationToken);
        foreach (var order in OrderByMapper.Map<AiKnowledgeChunk>(page))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        var rows = await select.OrderBy(a => a.ChunkNo).OrderBy(a => a.Id)
            .Page(pageNum, pageSize).ToListAsync(cancellationToken);
        return PageResult.Build(rows.Select(ToVo).ToArray(), total);
    }

    private static AiKnowledgeChunkVo ToVo(AiKnowledgeChunk chunk) => new(
        chunk.Id,
        chunk.DocumentId,
        chunk.ChunkNo,
        chunk.IndexGeneration,
        chunk.Content,
        chunk.PrefixText,
        chunk.StartPosition,
        chunk.EndPosition,
        chunk.Heading,
        chunk.Page,
        chunk.TokenCount,
        chunk.ParentKey,
        chunk.Vector is { Length: > 0 },
        chunk.VectorTargetId,
        chunk.SemanticSource,
        chunk.SemanticDescription);
}

/// <summary>
/// 目录/详情共用的智能体摘要：只取已发布引用（草稿与归档不进业务端），
/// 先按当前客户端域裁剪（不可见端的智能体不得出现在业务入口），
/// 同一智能体多版本去重后按名称 + 智能体 ID 稳定排序。
/// </summary>
public sealed class AiKnowledgeCatalogAgentDirectory(
    IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentRuntimeReader agentRuntimeReader,
    ICurrentClientDomain clientDomain)
{
    internal async Task<IReadOnlyDictionary<long, IReadOnlyList<AiKnowledgeCatalogAgentVo>>> ResolveAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken cancellationToken)
    {
        if (knowledgeIds.Count == 0)
        {
            return new Dictionary<long, IReadOnlyList<AiKnowledgeCatalogAgentVo>>();
        }

        var domain = await clientDomain.GetDomainAsync(cancellationToken);
        var visibleAgentIds = (await agentRuntimeReader.ListPublishedAsync(domain, cancellationToken))
            .Select(agent => agent.AgentId)
            .ToHashSet();
        var summaries = await knowledgeStore.GetReferenceSummariesAsync(knowledgeIds, cancellationToken);
        return summaries.ToDictionary(pair => pair.Key,
            pair => (IReadOnlyList<AiKnowledgeCatalogAgentVo>)pair.Value.PublishedReferences
                .Where(reference => visibleAgentIds.Contains(reference.AgentId))
                .GroupBy(reference => reference.AgentId)
                .Select(group => group.OrderByDescending(reference => reference.VersionNo).First())
                .OrderBy(reference => reference.AgentName, StringComparer.Ordinal)
                .ThenBy(reference => reference.AgentId)
                .Select(reference => new AiKnowledgeCatalogAgentVo(reference.AgentId, reference.AgentKey,
                    reference.AgentName))
                .ToArray());
    }
}

public sealed class GetAiKnowledgeCatalogQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeCatalogAgentDirectory agentDirectory)
    : IQueryHandler<GetAiKnowledgeCatalogQuery, PageResult<AiKnowledgeCatalogItemVo>>
{
    /// <summary>目录默认页大小：首屏只加载一屏，避免库规模增长后响应体线性膨胀</summary>
    private const int DefaultPageSize = 20;

    /// <summary>目录页大小上限</summary>
    private const int MaxPageSize = 100;

    public async ValueTask<PageResult<AiKnowledgeCatalogItemVo>> Handle(GetAiKnowledgeCatalogQuery query,
        CancellationToken cancellationToken)
    {
        var select = (await accessGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.QueryBit, cancellationToken))
            .Where(a => a.Status == AiKnowledgeStatus.Enabled);
        var keyword = AiKnowledgeQueryGuards.NormalizeKeyword(query.Keyword);
        if (keyword is not null)
        {
            select = select.Where(a => a.Name.Contains(keyword)
                                       || a.Code.Contains(keyword)
                                       || (a.Description != null && a.Description.Contains(keyword)));
        }

        var page = PageRequest.Of(query.Page);
        var pageSize = query.Page.PageSize is { } size ? Math.Clamp(size, 1, MaxPageSize) : DefaultPageSize;
        var pageNum = Math.Max(1, page.PageNum);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(pageNum, pageSize).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return PageResult.Build<AiKnowledgeCatalogItemVo>([], total);
        }

        var ids = rows.Select(a => a.Id).ToArray();
        var documents = await fsql.Select<AiKnowledgeDocument>().Where(a => ids.Contains(a.KnowledgeId))
            .ToListAsync(a => new { a.KnowledgeId, a.Status, a.VectorSyncStatus }, cancellationToken);
        var capabilities = await accessGuard.GetCapabilitiesAsync(ids, cancellationToken);
        var agents = await agentDirectory.ResolveAsync(ids, cancellationToken);
        var items = rows.Select(row =>
        {
            // 计数口径唯一来源：与治理端列表页、工作台摘要共用（见 AiKnowledgeDocumentCounts）。
            var counts = AiKnowledgeDocumentCounts.FromRows(documents
                .Where(item => item.KnowledgeId == row.Id)
                .Select(item => (item.Status, (string?)item.VectorSyncStatus)));
            return new AiKnowledgeCatalogItemVo(row.Id, row.Code, row.Name, row.Description, counts.Total,
                counts.Ready,
                capabilities.TryGetValue(row.Id, out var capability) && capability.CanRead,
                row.UpdateTime,
                agents.GetValueOrDefault(row.Id) ?? []);
        }).ToArray();
        return PageResult.Build(items, total);
    }
}

public sealed class GetAiKnowledgeCatalogDetailQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeCatalogAgentDirectory agentDirectory)
    : IQueryHandler<GetAiKnowledgeCatalogDetailQuery, AiKnowledgeCatalogDetailVo?>
{
    public async ValueTask<AiKnowledgeCatalogDetailVo?> Handle(GetAiKnowledgeCatalogDetailQuery query,
        CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(query.Id, cancellationToken);
        if (entity is null
            || entity.Status != AiKnowledgeStatus.Enabled
            || !await accessGuard.CanAccessAsync(entity.Id, AiKnowledgeResourceAccess.QueryBit, cancellationToken))
        {
            return null;
        }
        var documents = await fsql.Select<AiKnowledgeDocument>().Where(a => a.KnowledgeId == entity.Id)
            .ToListAsync(a => new { a.Status, a.VectorSyncStatus }, cancellationToken);
        var counts = AiKnowledgeDocumentCounts.FromRows(
            documents.Select(a => (a.Status, (string?)a.VectorSyncStatus)));
        var capabilities = await accessGuard.GetCapabilitiesAsync([entity.Id], cancellationToken);
        var agents = await agentDirectory.ResolveAsync([entity.Id], cancellationToken);
        return new AiKnowledgeCatalogDetailVo(entity.Id, entity.Code, entity.Name, entity.Description, counts.Total,
            counts.Ready, counts.Failed, counts.Syncing,
            capabilities.TryGetValue(entity.Id, out var capability) && capability.CanRead,
            entity.UpdateTime,
            agents.GetValueOrDefault(entity.Id) ?? []);
    }
}

public sealed class GetAiKnowledgeCatalogDocumentsQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard,
    IDocumentDownloadAccessReader documentDownloadAccess)
    : IQueryHandler<GetAiKnowledgeCatalogDocumentsQuery, PageResult<AiKnowledgeCatalogDocumentVo>>
{
    /// <summary>文档默认页大小</summary>
    private const int DefaultPageSize = 50;

    /// <summary>文档页大小上限</summary>
    private const int MaxPageSize = 200;

    public async ValueTask<PageResult<AiKnowledgeCatalogDocumentVo>> Handle(
        GetAiKnowledgeCatalogDocumentsQuery query, CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(query.KnowledgeId, cancellationToken) is not { Status: AiKnowledgeStatus.Enabled }
            || !await accessGuard.CanAccessAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit,
                cancellationToken))
        {
            return PageResult.Build<AiKnowledgeCatalogDocumentVo>();
        }
        var page = PageRequest.Of(query.Page);
        var pageSize = query.Page.PageSize is { } size ? Math.Clamp(size, 1, MaxPageSize) : DefaultPageSize;
        var pageNum = Math.Max(1, page.PageNum);
        var select = fsql.Select<AiKnowledgeDocument>().Where(a => a.KnowledgeId == query.KnowledgeId);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.CreateTime).OrderBy(a => a.Id)
            .Page(pageNum, pageSize).ToListAsync(cancellationToken);
        var downloadable = await AiKnowledgeDownloadCapability.ResolveAsync(documentDownloadAccess,
            rows.Select(row => row.SourceDocumentId), cancellationToken);
        var items = rows.Select(document => new AiKnowledgeCatalogDocumentVo(document.Id, document.Code,
            document.KnowledgeId, document.FileName, document.ContentType, document.FileSize, document.Status,
            document.VectorSyncStatus, document.ChunkCount, document.IndexedAt, document.CreateTime,
            AiKnowledgeDownloadCapability.CanDownload(document.SourceDocumentId, downloadable))).ToArray();
        return PageResult.Build(items, total);
    }
}

public sealed class GetAiKnowledgeReferencesQueryHandler(
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard)
    : IQueryHandler<GetAiKnowledgeReferencesQuery, IReadOnlyList<AiAgentVersionReference>>
{
    public async ValueTask<IReadOnlyList<AiAgentVersionReference>> Handle(GetAiKnowledgeReferencesQuery query,
        CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(query.KnowledgeId, cancellationToken) is null
            || !await accessGuard.CanAccessAsync(query.KnowledgeId, AiKnowledgeResourceAccess.QueryBit,
                cancellationToken))
        {
            return [];
        }
        var summaries = await knowledgeStore.GetReferenceSummariesAsync([query.KnowledgeId], cancellationToken);
        if (!summaries.TryGetValue(query.KnowledgeId, out var summary))
        {
            return [];
        }
        return summary.PublishedReferences
            .Concat(summary.DraftReferences)
            .Concat(summary.ArchivedReferences)
            .DistinctBy(a => a.AgentVersionId)
            .OrderBy(a => a.AgentKey, StringComparer.Ordinal)
            .ThenBy(a => a.VersionNo)
            .ToArray();
    }
}

public sealed class GetPendingAiKnowledgeDocumentIdsQueryHandler(
    IAiKnowledgeRepository repository,
    TimeProvider timeProvider) : IQueryHandler<GetPendingAiKnowledgeDocumentIdsQuery, IReadOnlyList<long>>
{
    public async ValueTask<IReadOnlyList<long>> Handle(GetPendingAiKnowledgeDocumentIdsQuery query,
        CancellationToken cancellationToken)
        => await repository.GetPendingDocumentIdsAsync(Math.Max(1, query.BatchSize), timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);
}

public sealed class GetAiKnowledgeGrantsQueryHandler(
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard,
    IResourceGrantService grants) : IQueryHandler<GetAiKnowledgeGrantsQuery, ResourceGrantConfigVo>
{
    public async ValueTask<ResourceGrantConfigVo> Handle(GetAiKnowledgeGrantsQuery query,
        CancellationToken cancellationToken)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.ManageBit, cancellationToken);
        var knowledge = await repository.GetAsync(query.KnowledgeId, cancellationToken)
                        ?? throw new ServiceException("知识库不存在");
        var items = await grants.ListAsync(AiKnowledgeResourceAccess.ResourceType, query.KnowledgeId,
            cancellationToken);
        return new ResourceGrantConfigVo
        {
            ResourceType = AiKnowledgeResourceAccess.ResourceType,
            ResourceId = query.KnowledgeId,
            Version = knowledge.Version ?? 1,
            Items =
            [
                .. items.Select(a => new ResourceGrantItemVo
                {
                    SubjectType = a.SubjectType,
                    SubjectId = a.SubjectId,
                    Actions = a.Actions
                })
            ]
        };
    }
}

/// <summary>
/// 原文下载能力位的按页求值：直传文档恒可下载（内容归知识库），
/// 导入文档取"可下载源文档"集合命中结果；整页一次批量查询，不逐行调用端口。
/// </summary>
internal static class AiKnowledgeDownloadCapability
{
    public static async Task<IReadOnlySet<long>> ResolveAsync(IDocumentDownloadAccessReader reader,
        IEnumerable<long?> sourceDocumentIds, CancellationToken ct)
    {
        var ids = sourceDocumentIds.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        return ids.Length == 0
            ? new HashSet<long>()
            : await reader.GetDownloadableIdsAsync(ids, ct);
    }

    public static bool CanDownload(long? sourceDocumentId, IReadOnlySet<long> downloadableSourceIds)
        => sourceDocumentId is not { } id || downloadableSourceIds.Contains(id);
}
