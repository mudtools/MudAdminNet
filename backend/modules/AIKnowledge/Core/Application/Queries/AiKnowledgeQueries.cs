using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.Queries;

public sealed record GetAiKnowledgePageQuery(PageQuery Page, string? Name, string? Status, string? Keyword,
    IReadOnlyList<long>? Ids = null) : IQuery<PageResult<AiKnowledgeVo>>;
public sealed record GetAiKnowledgeQuery(long Id) : IQuery<AiKnowledgeVo?>;

/// <summary>
/// 治理端文档列表：服务端分页 + 关键词/阶段筛选。
/// <paramref name="OnlyFailed"/> 优先级最高（解析失败 或 向量失败），置位时忽略其余筛选。
/// </summary>
public sealed record GetAiKnowledgeDocumentsQuery(
    long KnowledgeId,
    PageQuery Page,
    string? Keyword = null,
    string? Status = null,
    string? VectorSyncStatus = null,
    bool OnlyFailed = false) : IQuery<PageResult<AiKnowledgeDocumentVo>>;

/// <summary>
/// 知识文档清单导出：与列表同一组筛选条件，但不受列表页大小上限约束（导出专用，单次上限见处理器）。
/// </summary>
public sealed record GetAiKnowledgeDocumentExportQuery(
    long KnowledgeId,
    string? Keyword = null,
    string? Status = null,
    string? VectorSyncStatus = null,
    bool OnlyFailed = false) : IQuery<IReadOnlyList<AiKnowledgeDocumentVo>>;

/// <summary>文档工作台首屏与轮询摘要；库不存在或不可查询时返回 <c>null</c>。</summary>
public sealed record GetAiKnowledgeWorkspaceQuery(long KnowledgeId) : IQuery<AiKnowledgeWorkspaceVo?>;

/// <summary>库内切块管线版本列表（管理端绑定选择器）；要求 ManageBit，避免普通查看者读取配置。</summary>
public sealed record GetAiKnowledgeChunkPipelinesQuery(long KnowledgeId)
    : IQuery<IReadOnlyList<AiKnowledgeChunkPipelineVo>>;

/// <summary>
/// 分段查看：按文档分页/关键词/页码列出分段，<paramref name="ChunkId"/> 非空时精确定位单条
/// （引用回跳场景：只取该分段，不返回整篇）。排障场景，响应不含向量本体。
/// </summary>
public sealed record GetAiKnowledgeDocumentChunksQuery(long KnowledgeId, long DocumentId, PageQuery Page,
    string? Keyword, long? ChunkId = null, int? PageNumber = null)
    : IQuery<PageResult<AiKnowledgeChunkVo>>;
public sealed record GetAiKnowledgeReferencesQuery(long KnowledgeId) : IQuery<IReadOnlyList<AiAgentVersionReference>>;
/// <summary>
/// 待索引文档扫描：兜底任务使用。<paramref name="MinPendingAgeSeconds"/> 非空时只拾取滞留超过该秒数的
/// Pending 文档，给事件驱动的即时派发留出窗口；过期租约的 Processing 文档不受该阈值限制。
/// </summary>
public sealed record GetPendingAiKnowledgeDocumentIdsQuery(int BatchSize, int? MinPendingAgeSeconds = null)
    : IQuery<IReadOnlyList<long>>;
public sealed record GetAiKnowledgeEmbeddingModelsQuery : IQuery<IReadOnlyList<AiKnowledgeEmbeddingModelOption>>;

/// <summary>库内问答 / 召回测试可选的重排模型列表（按 Rerank 类型过滤）。</summary>
public sealed record GetAiKnowledgeRerankModelsQuery : IQuery<IReadOnlyList<AiKnowledgeRerankModelOption>>;

/// <summary>Vision 档可选的视觉模型列表（聊天类型且声明支持视觉输入）。</summary>
public sealed record GetAiKnowledgeVisionModelsQuery : IQuery<IReadOnlyList<AiKnowledgeVisionModelOption>>;
public sealed record GetAiKnowledgeGrantsQuery(long KnowledgeId) : IQuery<ResourceGrantConfigVo>;
public sealed record GetAiKnowledgeCatalogQuery(PageQuery Page, string? Keyword)
    : IQuery<PageResult<AiKnowledgeCatalogItemVo>>;
public sealed record GetAiKnowledgeCatalogDetailQuery(long Id) : IQuery<AiKnowledgeCatalogDetailVo?>;
public sealed record GetAiKnowledgeCatalogDocumentsQuery(long KnowledgeId, PageQuery Page)
    : IQuery<PageResult<AiKnowledgeCatalogDocumentVo>>;

/// <summary>
/// OCR 校对工作区：基线元信息 + 指定页（缺省取首个低置信页）生效行载荷。
/// 只读接口同样要求 <c>EditBit</c>，避免普通查看者读取内部草稿。
/// </summary>
public sealed record GetAiKnowledgeProofreadWorkspaceQuery(long KnowledgeId, long DocumentId, int? Page = null)
    : IQuery<AiKnowledgeOcrProofreadWorkspaceVo>;

/// <summary>校对发布进度轮询：直读文档行与最新任务，不走缓存。</summary>
public sealed record GetAiKnowledgeProofreadStatusQuery(long KnowledgeId, long DocumentId)
    : IQuery<AiKnowledgeOcrProofreadStatusVo>;

/// <summary>原页 PNG 渲染图：处理器内完成 EditBit 校验与 OSS 读取，控制器包装为文件响应。</summary>
public sealed record GetAiKnowledgeProofreadPageImageQuery(long KnowledgeId, long DocumentId, int Page)
    : IQuery<AiKnowledgeOcrProofreadPageImage?>;

/// <summary>
/// 待执行校对任务扫描：兜底任务使用。<paramref name="MinPendingAgeSeconds"/> 非空时只拾取滞留超过该秒数的
/// Pending 任务，给事件驱动的即时派发留出窗口；租约过期的 Processing 任务不受该阈值限制。
/// </summary>
public sealed record GetPendingAiKnowledgeOcrProofreadTaskIdsQuery(int BatchSize, int? MinPendingAgeSeconds = null)
    : IQuery<IReadOnlyList<long>>;
