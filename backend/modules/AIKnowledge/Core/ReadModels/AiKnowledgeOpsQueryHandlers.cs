using System.Linq.Expressions;

using FreeSql;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.ReadModels;

/// <summary>
/// 跨库文档队列处理器：可见性下推 + 固定排序（更新时间倒序）+ 批量能力位。
/// 与单库工作台列表共用筛选语义，额外支持「仅看有不可读页」。
/// </summary>
public sealed class GetAiKnowledgeOpsDocumentsQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeAccessGuard accessGuard)
    : IQueryHandler<GetAiKnowledgeOpsDocumentsQuery, PageResult<AiKnowledgeOpsDocumentVo>>
{
    /// <summary>治理端默认页大小：一屏一行。</summary>
    private const int DefaultPageSize = 20;

    /// <summary>页大小上限：与单库工作台/业务端目录对齐。</summary>
    private const int MaxPageSize = 200;

    public async ValueTask<PageResult<AiKnowledgeOpsDocumentVo>> Handle(GetAiKnowledgeOpsDocumentsQuery query,
        CancellationToken cancellationToken)
    {
        // 可见性下推为 EXISTS 子查询（不物化 ID 集合）：库多时不会 SQL 参数爆炸。
        // FreeSql 3.5.312 无法翻译「捕获的 ISelect 变量」嵌入另一个查询的 Any：
        // 其 Where 条件会被错误绑定到外层表别名，生成恒假条件并静默返回空集。
        // 因此守卫只产出谓词，由本方法在表达式树内重新构造子查询。
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.ReadBit,
            cancellationToken);
        var select = fsql.Select<AiKnowledgeDocument>()
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeDocument>(fsql, visibility, doc => doc.KnowledgeId));

        var keyword = AiKnowledgeQueryGuards.NormalizeKeyword(query.Keyword);
        select = select
            .WhereIf(keyword is not null, a => a.FileName.Contains(keyword!) || a.Code.Contains(keyword!))
            .WhereIf(query.KnowledgeId is > 0, a => a.KnowledgeId == query.KnowledgeId)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.VectorSyncStatus),
                a => a.VectorSyncStatus == query.VectorSyncStatus)
            .WhereIf(!string.IsNullOrWhiteSpace(query.OcrMode), a => a.OcrMode == query.OcrMode)
            .WhereIf(query.OnlyUnreadable, a => a.UnreadablePages != null)
            .WhereIf(!string.IsNullOrWhiteSpace(query.OcrFailureKind),
                a => a.OcrFailureKind == query.OcrFailureKind)
            // 「仅看失败」与其余筛选是叠加关系：勾选后不能吞掉关键词/库/状态等条件。
            .WhereIf(query.OnlyFailed, a => a.Status == AiKnowledgeDocumentStatus.Failed
                                           || a.VectorSyncStatus == AiKnowledgeVectorSyncStatus.Failed);

        var pageSize = query.Page.PageSize is { } size ? Math.Clamp(size, 1, MaxPageSize) : DefaultPageSize;
        var pageNum = Math.Max(1, query.Page.PageNum ?? PageQuery.DefaultPageNum);
        // 排序固定为更新时间倒序、id 倒序；仍经实体元数据白名单校验，前端不得传任意列名。
        var order = OrderByMapper.Map<AiKnowledgeDocument>(new PageRequest(pageNum, pageSize,
        [
            new OrderByItem("update_time", Ascending: false),
            new OrderByItem("id", Ascending: false)
        ]));
        foreach (var item in order)
        {
            select = select.OrderByPropertyName(item.Column, item.Ascending);
        }

        var total = await select.CountAsync(cancellationToken);
        var rows = await select.Page(pageNum, pageSize).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return PageResult.Build(Array.Empty<AiKnowledgeOpsDocumentVo>(), total);
        }

        var knowledgeIds = rows.Select(row => row.KnowledgeId).Distinct().ToArray();
        var names = (await fsql.Select<AiKnowledgeBase>().Where(a => knowledgeIds.Contains(a.Id))
                .ToListAsync(a => new { a.Id, a.Name }, cancellationToken))
            .ToDictionary(a => a.Id, a => a.Name);
        var capabilities = await accessGuard.GetCapabilitiesAsync(knowledgeIds, cancellationToken);

        var items = rows.Select(row =>
        {
            capabilities.TryGetValue(row.KnowledgeId, out var capability);
            return new AiKnowledgeOpsDocumentVo
            {
                Id = row.Id,
                KnowledgeId = row.KnowledgeId,
                KnowledgeName = names.GetValueOrDefault(row.KnowledgeId, ""),
                Code = row.Code,
                FileName = row.FileName,
                Status = row.Status,
                VectorSyncStatus = row.VectorSyncStatus,
                VectorSyncError = row.VectorSyncError,
                IndexStage = row.IndexStage,
                IndexProgress = row.IndexProgress,
                OcrApplied = row.OcrApplied,
                OcrPages = row.OcrPages,
                UnreadablePages = row.UnreadablePages,
                OcrFailureKind = row.OcrFailureKind,
                OcrMode = row.OcrMode,
                RequestedParseProfile = row.RequestedParseProfile,
                ParseProfile = row.ParseProfile,
                OcrAverageConfidence = row.OcrAverageConfidence,
                LowConfidenceLines = row.LowConfidenceLines,
                DegradedReasons = row.DegradedReasons,
                LastRunId = row.LastRunId,
                LastError = row.LastError,
                ChunkCount = row.ChunkCount,
                IndexedAt = row.IndexedAt,
                UpdateTime = row.UpdateTime,
                CanReprocess = capability?.CanEditDocuments ?? false,
                CanRemove = capability?.CanEditDocuments ?? false
            };
        }).ToArray();
        return PageResult.Build(items, total);
    }
}

/// <summary>
/// 召回测试库选择器：按 ReadBit 可见性收窄，装饰复用治理端列表同一实现，
/// 避免出现第二套「就绪数/模型名」口径。
/// </summary>
public sealed class GetAiKnowledgePreviewTargetsQueryHandler(
    IAiKnowledgeAccessGuard accessGuard,
    AiKnowledgeVoAssembler assembler)
    : IQueryHandler<GetAiKnowledgePreviewTargetsQuery, IReadOnlyList<AiKnowledgePreviewTargetVo>>
{
    /// <summary>选择器最多列出的库数（与治理端列表页大小上限对齐）。</summary>
    private const int MaxTargets = 200;

    public async ValueTask<IReadOnlyList<AiKnowledgePreviewTargetVo>> Handle(GetAiKnowledgePreviewTargetsQuery query,
        CancellationToken cancellationToken)
    {
        var visible = await accessGuard.ApplyVisibilityAsync(AiKnowledgeResourceAccess.ReadBit, cancellationToken);
        var rows = await visible
            .OrderByDescending(a => a.UpdateTime)
            .Page(1, MaxTargets)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var decorated = await assembler.AssembleAsync(rows, cancellationToken);
        return decorated.Select(vo => new AiKnowledgePreviewTargetVo(
            vo.Id,
            vo.Name,
            vo.Code,
            vo.Status == AiKnowledgeStatus.Enabled,
            vo.ReadyDocumentCount,
            vo.RerankModelKey,
            vo.MetadataSchemaJson,
            EmbeddingModelUnavailable: vo.EmbeddingModelName == "模型不存在",
            vo.QueryExpansionEnabled)).ToArray();
    }
}

/// <summary>
/// 跨库队列顶部计数：文档按 (status, vector_sync_status) 分组聚合，死信取向量删除墓碑。
/// 可见性同样下推为子查询，保证「只统计可见库」与列表口径一致。
/// </summary>
public sealed class GetAiKnowledgeOpsSummaryQueryHandler(IFreeSql fsql, IAiKnowledgeAccessGuard accessGuard)
    : IQueryHandler<GetAiKnowledgeOpsSummaryQuery, AiKnowledgeOpsSummaryVo>
{
    public async ValueTask<AiKnowledgeOpsSummaryVo> Handle(GetAiKnowledgeOpsSummaryQuery query,
        CancellationToken cancellationToken)
    {
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.ReadBit,
            cancellationToken);
        var groups = await fsql.Select<AiKnowledgeDocument>()
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeDocument>(fsql, visibility, doc => doc.KnowledgeId))
            .GroupBy(doc => new { doc.Status, doc.VectorSyncStatus })
            .ToListAsync(g => new
            {
                g.Key.Status,
                g.Key.VectorSyncStatus,
                Count = (int)g.Count()
            }, cancellationToken);

        var tally = new AiKnowledgeOpsTally();
        foreach (var group in groups)
        {
            tally.Add(group.Status, group.VectorSyncStatus, group.Count);
        }

        tally.DeadLettered = (int)await fsql.Select<AiKnowledgeVectorDelete>()
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeVectorDelete>(fsql, visibility, delete => delete.KnowledgeId))
            .Where(delete => delete.DeadLetteredAt != null)
            .CountAsync(cancellationToken);

        return new AiKnowledgeOpsSummaryVo(tally.Total,
            tally.DocumentCount(AiKnowledgeDocumentStatus.Pending),
            tally.DocumentCount(AiKnowledgeDocumentStatus.Processing),
            tally.DocumentCount(AiKnowledgeDocumentStatus.Ready),
            tally.DocumentCount(AiKnowledgeDocumentStatus.Failed),
            tally.DocumentCount(AiKnowledgeDocumentStatus.Cancelled),
            tally.VectorCount(AiKnowledgeVectorSyncStatus.Pending),
            tally.VectorCount(AiKnowledgeVectorSyncStatus.Syncing),
            tally.VectorCount(AiKnowledgeVectorSyncStatus.Synced),
            tally.VectorCount(AiKnowledgeVectorSyncStatus.Failed),
            tally.DeadLettered);
    }
}

/// <summary>
/// 向量删除死信分页（Tab 2）：只列已死信墓碑，可见性 ReadBit 下推、能力位 EditBit 逐行计算。
/// 文件名走批量补全（文档可能已被删除），不产生 N+1。
/// </summary>
public sealed class GetAiKnowledgeVectorDeletesQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeAccessGuard accessGuard)
    : IQueryHandler<GetAiKnowledgeVectorDeletesQuery, PageResult<AiKnowledgeVectorDeleteVo>>
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 200;

    public async ValueTask<PageResult<AiKnowledgeVectorDeleteVo>> Handle(GetAiKnowledgeVectorDeletesQuery query,
        CancellationToken cancellationToken)
    {
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.ReadBit,
            cancellationToken);
        var select = fsql.Select<AiKnowledgeVectorDelete>()
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeVectorDelete>(fsql, visibility, delete => delete.KnowledgeId))
            .Where(delete => delete.DeadLetteredAt != null)
            .WhereIf(query.KnowledgeId is > 0, delete => delete.KnowledgeId == query.KnowledgeId);
        // 文件名筛选下推为 EXISTS，保证分页 total 与过滤后行数一致（不内存二次过滤）。
        var keyword = AiKnowledgeQueryGuards.NormalizeKeyword(query.Keyword);
        if (keyword is not null)
        {
            select = select.Where(delete => fsql.Select<AiKnowledgeDocument>()
                .Where(doc => doc.Id == delete.DocumentId
                              && (doc.FileName.Contains(keyword) || doc.Code.Contains(keyword))).Any());
        }

        var pageSize = query.Page.PageSize is { } size ? Math.Clamp(size, 1, MaxPageSize) : DefaultPageSize;
        var pageNum = Math.Max(1, query.Page.PageNum ?? PageQuery.DefaultPageNum);
        // 死信按最近死信时间倒序、id 倒序；同样经实体元数据白名单校验。
        var order = OrderByMapper.Map<AiKnowledgeVectorDelete>(new PageRequest(pageNum, pageSize,
        [
            new OrderByItem("dead_lettered_at", Ascending: false),
            new OrderByItem("id", Ascending: false)
        ]));
        foreach (var item in order)
        {
            select = select.OrderByPropertyName(item.Column, item.Ascending);
        }

        var total = await select.CountAsync(cancellationToken);
        var rows = await select.Page(pageNum, pageSize).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return PageResult.Build(Array.Empty<AiKnowledgeVectorDeleteVo>(), total);
        }

        var knowledgeIds = rows.Select(row => row.KnowledgeId).Distinct().ToArray();
        var names = (await fsql.Select<AiKnowledgeBase>().Where(a => knowledgeIds.Contains(a.Id))
                .ToListAsync(a => new { a.Id, a.Name }, cancellationToken))
            .ToDictionary(a => a.Id, a => a.Name);
        var documentIds = rows.Select(row => row.DocumentId).Distinct().ToArray();
        var fileNames = (await fsql.Select<AiKnowledgeDocument>().Where(doc => documentIds.Contains(doc.Id))
                .ToListAsync(doc => new { doc.Id, doc.FileName }, cancellationToken))
            .ToDictionary(doc => doc.Id, doc => doc.FileName);
        var capabilities = await accessGuard.GetCapabilitiesAsync(knowledgeIds, cancellationToken);

        var items = rows
            .Select(row =>
            {
                capabilities.TryGetValue(row.KnowledgeId, out var capability);
                return new AiKnowledgeVectorDeleteVo(
                    row.Id,
                    row.KnowledgeId,
                    names.GetValueOrDefault(row.KnowledgeId, ""),
                    row.DocumentId,
                    fileNames.GetValueOrDefault(row.DocumentId, ""),
                    row.Provider,
                    row.FailureCount,
                    row.LastError,
                    row.DeadLetteredAt,
                    CanReset: capability?.CanEditDocuments ?? false);
            }).ToArray();
        return PageResult.Build(items, total);
    }
}

/// <summary>
/// 运行期诊断：配置快照 + OCR 引擎可用性 + 向量存储健康。
/// 不存在在线修改入口，<see cref="AiKnowledgeOpsStatusVo.RestartRequired"/> 恒为 <c>true</c>。
/// </summary>
public sealed class GetAiKnowledgeOpsStatusQueryHandler(
    IServiceProvider services,
    IFreeSql fsql,
    IAiKnowledgeAccessGuard accessGuard,
    IDocumentOcrEngine ocrEngine,
    IOptions<AiRagOptions> ragOptions,
    IOptions<AiVectorStoreOptions> vectorStoreOptions)
    : IQueryHandler<GetAiKnowledgeOpsStatusQuery, AiKnowledgeOpsStatusVo>
{
    public async ValueTask<AiKnowledgeOpsStatusVo> Handle(GetAiKnowledgeOpsStatusQuery query,
        CancellationToken cancellationToken)
    {
        var rag = ragOptions.Value;
        // 键控 provider 选择是该作用域 Handler 的白名单服务定位
        var store = services.GetRequiredKeyedService<IVectorStore>(vectorStoreOptions.Value.Provider);
        var vectorOptions = vectorStoreOptions.Value;
        var healthy = await store.IsHealthyAsync(cancellationToken);

        // 风险水位：可见范围内单文档最大分段数 / 上限；0 表示不限制。
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.ReadBit,
            cancellationToken);
        var maxChunks = await fsql.Select<AiKnowledgeDocument>()
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeDocument>(fsql, visibility, doc => doc.KnowledgeId))
            .MaxAsync(doc => doc.ChunkCount, cancellationToken);
        var risk = vectorOptions.BuiltInMaxChunks > 0 && maxChunks > 0
            ? Math.Round(maxChunks / (double)vectorOptions.BuiltInMaxChunks, 4)
            : 0d;

        // 外部档可用性只看部署是否注入 URL；未装配对应服务时按本地引擎解析。
        var externalParser = rag.ExternalParser;
        var lastFullRebuildAt = await fsql.Select<AiKnowledgeBase>()
            .Where(AiKnowledgeVisibilityPushdown.Exists<AiKnowledgeBase>(fsql, visibility,
                knowledge => knowledge.Id))
            .MaxAsync(knowledge => knowledge.LastFullRebuildAt, cancellationToken);
        var indexInfo = await ResolveVectorIndexInfoAsync(store, accessGuard, cancellationToken);

        // 内置向量库规模：取可见范围内「已发布且文档就绪」的分段总数，过滤条件与 BuiltInVectorStore
        // 单次扫描一致（代次相符 + Ready），避免把排队中/失败文档的分段计入规模口径。
        // 多表join沿用仓库既有写法（Select 声明全部实体 + 逐个 InnerJoin），不手写表达式树。
        var visibleKnowledgeIds = (await (await accessGuard.ApplyVisibilityAsync(
                AiKnowledgeResourceAccess.ReadBit, cancellationToken))
            .ToListAsync(a => a.Id, cancellationToken)).ToHashSet();
        var visibleChunks = await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeVectorTarget>()
            .InnerJoin<AiKnowledgeDocument>((chunk, document) => chunk.DocumentId == document.Id)
            .InnerJoin<AiKnowledgeVectorTarget>((chunk, target) => chunk.VectorTargetId == target.Id)
            .Where((chunk, document, target) => visibleKnowledgeIds.Contains(chunk.KnowledgeId)
                && chunk.IsVisible
                && target.Id == document.PublishedTargetId
                && chunk.IndexGeneration == target.IndexGeneration
                && document.Status == AiKnowledgeDocumentStatus.Ready)
            .CountAsync(cancellationToken);
        var scaleWarningChunks = rag.BuiltInVectorScaleWarningChunks;
        var scaleAdvice = string.Equals(store.Provider, AiVectorStoreOptions.BuiltIn,
                              StringComparison.OrdinalIgnoreCase)
                          && scaleWarningChunks > 0 && visibleChunks > scaleWarningChunks
            ? $"可见分段 {visibleChunks} 超过告警阈值 {scaleWarningChunks}，建议迁移 PgVector/Qdrant"
            : null;

        // 关键词通道回退触发率：进程内累计（重启清零），与 trace keyword_channel_fallback=like 同一事实源。
        var keywordSearchCount = AiKnowledgeMetrics.KeywordSearchCountValue;
        var keywordFallbackCount = AiKnowledgeMetrics.KeywordLikeFallbackCountValue;
        var keywordFallbackRate = keywordSearchCount == 0
            ? 0d
            : Math.Round(keywordFallbackCount / (double)keywordSearchCount, 4);

        // 索引侧降级累计：与 trace/文档诊断同一事实源，进程内计数（重启清零）。
        var tokenizerFallbackCount = AiKnowledgeMetrics.TokenizerFallbackCountValue;
        var embeddingDegradedBlocks = AiKnowledgeMetrics.EmbeddingDegradedBlocksValue;
        var chunkingFallbackCount = AiKnowledgeMetrics.ChunkingFallbackCountValue;

        return new AiKnowledgeOpsStatusVo(
            store.Provider,
            healthy,
            vectorOptions.CollectionPrefix,
            vectorOptions.BuiltInMaxChunks,
            maxChunks,
            risk,
            ocrEngine.IsAvailable,
            ocrEngine.UnavailableReason,
            rag.VisionTranscriptionEnabled,
            rag.PdfOcrMaxPages,
            rag.PdfOcrBudgetSeconds,
            rag.VisionMaxPages,
            rag.VisionBudgetSeconds,
            rag.MaxDocumentBytes,
            rag.MaxDocumentChars,
            rag.ChunkingStrategy,
            rag.ChunkTargetChars,
            rag.ChunkTargetTokens,
            rag.EnhanceConcurrency,
            rag.VectorSyncMaxRetries,
            rag.RetrievalTimeoutSeconds,
            rag.ParseProfile,
            !string.IsNullOrWhiteSpace(externalParser.MinerUUrl),
            !string.IsNullOrWhiteSpace(externalParser.DoclingUrl),
            rag.CoarseTopK,
            rag.MaxRetrievalCandidates,
            vectorOptions.MaxSearchResults,
            rag.AgenticRetrievalEnabled,
            rag.ClaimFilterEnabled,
            lastFullRebuildAt,
            RestartRequired: true,
            indexInfo.Dimension,
            string.IsNullOrWhiteSpace(indexInfo.IndexType) ? "n/a" : indexInfo.IndexType,
            indexInfo.SkippedReason,
            visibleChunks,
            scaleWarningChunks,
            scaleAdvice,
            keywordSearchCount,
            keywordFallbackCount,
            keywordFallbackRate,
            tokenizerFallbackCount,
            embeddingDegradedBlocks,
            chunkingFallbackCount);
    }

    /// <summary>
    /// 代表性向量索引形态：取可见范围内已发布目标的最大维度集合（大模型维度决定检索性能），
    /// 由适配器自报实际索引类型；未实现诊断端口的适配器返回 n/a，不虚构运行期状态。
    /// </summary>
    private async Task<AiVectorIndexInfo> ResolveVectorIndexInfoAsync(IVectorStore store,
        IAiKnowledgeAccessGuard accessGuard, CancellationToken cancellationToken)
    {
        if (store is not IVectorIndexInspector inspector)
        {
            return new AiVectorIndexInfo(string.Empty, 0, "n/a", null);
        }
        // 可见库 id 集合：与文档队列同口径，避免把隐藏库的向量规模计入诊断。
        var knowledgeIds = (await (await accessGuard.ApplyVisibilityAsync(
                AiKnowledgeResourceAccess.ReadBit, cancellationToken))
            .ToListAsync(a => a.Id, cancellationToken)).ToHashSet();
        if (knowledgeIds.Count == 0)
        {
            return new AiVectorIndexInfo(string.Empty, 0, "n/a", "当前可见范围内没有已发布的向量目标");
        }
        // 只取已发布目标：草稿/重跑中间目标不是检索实际使用的索引，取它们会高估维度与集合数。
        var publishedDocuments = await fsql.Select<AiKnowledgeDocument>()
            .Where(doc => knowledgeIds.Contains(doc.KnowledgeId)
                && doc.PublishedTargetId != null
                && doc.Status == AiKnowledgeDocumentStatus.Ready)
            .ToListAsync(doc => doc.PublishedTargetId, cancellationToken);
        var publishedTargetIds = publishedDocuments
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();
        if (publishedTargetIds.Length == 0)
        {
            return new AiVectorIndexInfo(string.Empty, 0, "n/a", "当前可见范围内没有已发布的向量目标");
        }
        var representative = await fsql.Select<AiKnowledgeVectorTarget>()
            .Where(target => publishedTargetIds.Contains(target.Id))
            .ToListAsync(target => new { target.CollectionName, target.Dimension }, cancellationToken);
        var max = representative.OrderByDescending(item => item.Dimension).FirstOrDefault();
        return max is null
            ? new AiVectorIndexInfo(string.Empty, 0, "n/a", "当前可见范围内没有已发布的向量目标")
            : await inspector.DescribeAsync(max.CollectionName, max.Dimension, cancellationToken);
    }
}
