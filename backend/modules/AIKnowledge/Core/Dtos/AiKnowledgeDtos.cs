using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Dtos;

/// <summary>
/// 召回测试默认参数（单一来源）：预览入参默认值、同查库数上限与 <c>GET /ai/knowledge/limits</c> 下发共用，
/// 避免前端硬编码与后端默认值漂移。
/// </summary>
public static class AiKnowledgePreviewDefaults
{
    public const int DefaultTopK = 5;
    public const double DefaultThreshold = 0.2;

    /// <summary>同查库数上限：校验、导出与前端选择器提示共用，禁止各处复制字面量。</summary>
    public const int MaxPreviewTargets = 20;
}

public sealed record AiKnowledgeEmbeddingModelOption(
    string ModelKey,
    string DisplayName,
    int? Dimension,
    bool Enabled);

/// <summary>库内问答 / 召回测试可选的重排模型；重排无维度概念，故独立于 Embedding 选项。</summary>
public sealed record AiKnowledgeRerankModelOption(
    string ModelKey,
    string DisplayName,
    bool Enabled);

/// <summary>Vision 档可选的视觉模型（聊天类型且声明支持视觉输入）。</summary>
public sealed record AiKnowledgeVisionModelOption(
    string ModelKey,
    string DisplayName,
    bool Enabled);

public sealed class AiKnowledgeVo
{
    public long Id { get; set; }

    /// <summary>业务编码（纯展示）。</summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
    public string EmbeddingModelName { get; set; } = "";
    public int EmbeddingDimension { get; set; }

    /// <summary>库级重排模型；<c>null</c> 表示库内问答与召回测试默认不启用重排。</summary>
    public string? RerankModelKey { get; set; }
    public string Status { get; set; } = AiKnowledgeStatus.Enabled;
    public long OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public string DeptName { get; set; } = "";
    public int DocumentCount { get; set; }
    public int ReadyDocumentCount { get; set; }
    public int FailedDocumentCount { get; set; }
    public int SyncingDocumentCount { get; set; }
    public int DraftReferenceCount { get; set; }
    public int PublishedReferenceCount { get; set; }
    public int ArchivedReferenceCount { get; set; }
    public IReadOnlyList<AiAgentVersionReference> DraftReferences { get; set; } = [];
    public IReadOnlyList<AiAgentVersionReference> PublishedReferences { get; set; } = [];
    public IReadOnlyList<AiAgentVersionReference> ArchivedReferences { get; set; } = [];
    public bool CanQuery { get; set; }
    public bool CanRead { get; set; }
    public bool CanEditDocuments { get; set; }
    public bool CanManage { get; set; }

    /// 知识库级分块目标字符数覆盖；<c>null</c> 表示沿用全局值。</summary>
    public int? ChunkTargetChars { get; set; }

    /// 知识库级分块重叠字符数覆盖；<c>null</c> 表示沿用全局值。</summary>
    public int? ChunkOverlapChars { get; set; }

    /// <summary>库级文档元数据 schema（JSON 字段数组）；<c>null</c> 表示未声明。</summary>
    public string? MetadataSchemaJson { get; set; }

    /// <summary>库级分块预设（paper/laws/table/presentation/one/qa）；<c>null</c> 表示沿用全局策略。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；<c>null</c> 表示沿用固定重叠字符数。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；<c>null</c> 表示沿用全局开关。</summary>
    public bool? AutoQuestions { get; set; }

    /// <summary>库级默认解析档位（Basic/Enhanced/Vision）；上传文档未显式指定时取此值。</summary>
    public string DefaultOcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>库级视觉模型；<c>null</c> 表示 Vision 档取全局默认视觉模型。</summary>
    public string? VisualModelKey { get; set; }

    /// <summary>库级父子分块开关（隐藏父行模型）；<c>null</c> 表示沿用全局配置。</summary>
    public bool? ParentChild { get; set; }

    /// <summary>库级向量相似度权重（0~1）；<c>null</c> 表示沿用全局 <c>Ai:Rag:VectorSimilarityWeight</c>。</summary>
    public double? VectorSimilarityWeight { get; set; }

    /// <summary>库级纯向量开关；<c>null</c> 表示沿用全局混合检索开关。</summary>
    public bool? VectorOnly { get; set; }

    /// <summary>库级 rank feature 开关（默认关闭）；开启后按「融合分 + 标签相似度 + 块重要度」重排。</summary>
    public bool RankFeatureEnabled { get; set; }

    /// <summary>库级表格行粒度（每块数据行数，仅 table 预设）；<c>null</c> = 自动整表。</summary>
    public int? TableRowsPerChunk { get; set; }

    /// <summary>库级查询增强开关；开启后召回测试可选启用多查询扩展（查询期策略）。</summary>
    public bool QueryExpansionEnabled { get; set; }

    /// <summary>库级查询扩展模型键；<c>null</c> = 取全局默认文本模型。</summary>
    public string? QueryExpansionModelKey { get; set; }

    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}

/// <summary>列表行级能力；由后端批量裁决，前端只负责展示。</summary>
public sealed record AiKnowledgeCapabilities(bool CanQuery, bool CanRead, bool CanEditDocuments, bool CanManage);

/// <summary>召回测试入参；与运行时检索共用同一管线与 ReadBit 可见性过滤。</summary>
public sealed record AiKnowledgePreviewBo
{
    public IReadOnlyList<long> KnowledgeIds { get; init; } = [];
    public string Query { get; init; } = string.Empty;
    public int TopK { get; init; } = AiKnowledgePreviewDefaults.DefaultTopK;
    public double Threshold { get; init; } = AiKnowledgePreviewDefaults.DefaultThreshold;
    public string? RerankModelKey { get; init; }

    /// <summary>
    /// 是否附带召回链路调试信息。默认 <c>false</c>，此时响应体与既有调用方逐位一致
    /// （<c>Trace</c> 为 null 且全局 JSON 管线按 <c>WhenWritingNull</c> 忽略该字段）。
    /// </summary>
    public bool IncludeTrace { get; init; }

    /// <summary>元数据过滤条件（可选）；只收窄当前可见文档范围。</summary>
    public AiMetadataFilter? MetadataFilter { get; init; }

    /// <summary>半自动过滤的键集合（可选）；与过滤条件取交集，未列出的键不参与求值。</summary>
    public IReadOnlyList<string>? MetadataKeys { get; init; }

    /// <summary>
    /// 是否启用多查询扩展（PRD-25 §4.4）。默认关闭：一次预览会多一次文本模型调用，
    /// 仅在库级开关 <c>QueryExpansionEnabled</c> 开启时由前端展示该选项。
    /// </summary>
    public bool EnableQueryExpansion { get; init; }
}

/// <summary>
/// 三路相似度分解（PRD-25 §4.6.3）：仅召回测试（<c>IncludeTrace=true</c>）返回，
/// 帮助定位“为什么这块被召回”；生产对话链路不产生该字段。
/// </summary>
public sealed record AiKnowledgeSimilarityBreakdown(double Term, double Vector, double Hybrid);

public sealed record AiKnowledgePreviewItem(long KnowledgeId, string KnowledgeName, long DocumentId,
    string DocumentCode, string FileName, long ChunkId, int ChunkNo, string Snippet, double Score,
    int StartPosition = 0, int EndPosition = 0, string? Heading = null, int? Page = null,
    double? Top = null, double? Left = null,
    IReadOnlyList<AiHighlightRange>? HighlightRanges = null,
    AiKnowledgeSimilarityBreakdown? SimilarityBreakdown = null);

public sealed record AiKnowledgePreviewVo(IReadOnlyList<AiKnowledgePreviewItem> Items, long ElapsedMilliseconds,
    AiKnowledgePreviewTrace? Trace = null);

/// <summary>
/// 召回调试：只描述"每个通道召回了多少、每个后处理阶段进出多少"，不含向量与候选明细。
/// 只在 <see cref="AiKnowledgePreviewBo.IncludeTrace"/> 为 true 时产生。
/// </summary>
public sealed record AiKnowledgePreviewTrace(
    IReadOnlyList<AiKnowledgePreviewChannel> Channels,
    IReadOnlyList<AiKnowledgePreviewStage> Stages);

/// <summary>单条召回通道的命中数；<paramref name="FallbackReason"/> 非空表示该通道降级/未启用。</summary>
public sealed record AiKnowledgePreviewChannel(string Channel, int HitCount, string? FallbackReason = null);

/// <summary>单个后处理阶段的候选数变化；<paramref name="Note"/> 非空表示该阶段被跳过或降级。</summary>
public sealed record AiKnowledgePreviewStage(string Stage, int Before, int After, string? Note = null);

/// <summary>
/// 分段查看行：排障场景用。<b>不含向量本体</b>（只给 <see cref="HasVector"/>），避免大 payload；
/// 隐藏父行（<c>is_visible=false</c>）不出现在分段查看列表。
/// </summary>
public sealed record AiKnowledgeChunkVo(
    long Id,
    long DocumentId,
    int ChunkNo,
    int IndexGeneration,
    string Content,
    string PrefixText,
    int StartPosition,
    int EndPosition,
    string? Heading,
    int? Page,
    int TokenCount,
    string? ParentKey,
    bool HasVector,
    long? VectorTargetId,
    /// <summary>语义来源；正文为空时非空（当前仅 region_description）。</summary>
    string? SemanticSource = null,
    /// <summary>区域视觉描述原文；仅供展示，<b>不得当作原文引用</b>。</summary>
    string? SemanticDescription = null);

public sealed record AiKnowledgeLimitsVo(int MaxDocumentBytes, IReadOnlyList<string> AllowedExtensions,
    int DefaultTopK, double DefaultThreshold, int MaxPreviewTargets);

/// <summary>
/// 文档工作台首屏与轮询摘要：只含库基本信息、四类文档计数与能力位，
/// 不含引用明细、分块配置等重字段，便于前端每 5 秒轮询。
/// </summary>
public sealed class AiKnowledgeWorkspaceVo
{
    public long Id { get; set; }

    /// <summary>业务编码（纯展示）。</summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";
    public string Status { get; set; } = AiKnowledgeStatus.Enabled;
    public string EmbeddingModelKey { get; set; } = "";
    public int EmbeddingDimension { get; set; }

    /// <summary>库级重排模型；召回测试面板用作下拉默认值。</summary>
    public string? RerankModelKey { get; set; }

    /// <summary>库级默认解析档位；上传对话框据此预选。</summary>
    public string DefaultOcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>库级视觉模型；<c>null</c> 表示 Vision 档取全局默认视觉模型。</summary>
    public string? VisualModelKey { get; set; }

    /// <summary>库级元数据 schema JSON（召回测试条件构造器的字段来源）；未声明时为空。</summary>
    public string? MetadataSchemaJson { get; set; }

    /// <summary>库级查询增强开关；开启后召回测试可选启用多查询扩展。</summary>
    public bool QueryExpansionEnabled { get; set; }

    public int DocumentCount { get; set; }
    public int ReadyDocumentCount { get; set; }
    public int FailedDocumentCount { get; set; }
    public int SyncingDocumentCount { get; set; }

    /// <summary>正在索引（含外部向量同步）的文档进度快照；随 5 秒轮询刷新，仅展示用途。</summary>
    public IReadOnlyList<AiKnowledgeIndexingDocumentVo> IndexingDocuments { get; set; } = [];

    public bool CanQuery { get; set; }
    public bool CanRead { get; set; }
    public bool CanEditDocuments { get; set; }
    public bool CanManage { get; set; }
    public int? Version { get; set; }
}

/// <summary>单篇文档的索引进度快照：阶段 + 百分比 + 是否已请求取消。</summary>
public sealed record AiKnowledgeIndexingDocumentVo(long Id, string FileName, int IndexStage, int IndexProgress,
    bool CancelRequested);

/// <summary>批量操作入参：单次上限见 <c>AiKnowledgeBatchGuards.MaxBatchSize</c>。</summary>
public sealed class AiKnowledgeBatchBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
}

/// <summary>单文档重跑：<c>ocrMode</c> 指定本次解析档位；留空表示取库级默认档位。</summary>
public sealed class AiKnowledgeReprocessBo
{
    public string? OcrMode { get; set; }
}

/// <summary>批量重跑：文档集 + 本次解析档位（留空取库级默认）。</summary>
public sealed class AiKnowledgeBatchReprocessBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
    public string? OcrMode { get; set; }
}

/// <summary>批量操作结果：部分成功语义，失败明细逐条返回（不静默吞错）。</summary>
public sealed record AiKnowledgeBatchResultVo(int Succeeded, IReadOnlyList<AiKnowledgeBatchFailure> Failures);

/// <summary>单条失败原因。</summary>
public sealed record AiKnowledgeBatchFailure(long DocumentId, string Reason);

/// <summary>业务端可见的已发布智能体摘要；用于知识库页直达「用 AI 提问」。</summary>
public sealed record AiKnowledgeCatalogAgentVo(long AgentId, string AgentKey, string AgentName);

/// <summary>业务端只读知识库目录项；不暴露模型、所有者与授权明细。</summary>
public sealed record AiKnowledgeCatalogItemVo(long Id, string Code, string Name, string? Description,
    int DocumentCount, int ReadyDocumentCount, bool CanRead, DateTime? UpdateTime,
    IReadOnlyList<AiKnowledgeCatalogAgentVo> Agents);

/// <summary>业务端知识库详情；不返回所有者、模型、引用与授权明细。</summary>
public sealed record AiKnowledgeCatalogDetailVo(long Id, string Code, string Name, string? Description,
    int DocumentCount, int ReadyDocumentCount, int FailedDocumentCount, int SyncingDocumentCount, bool CanRead,
    DateTime? UpdateTime, IReadOnlyList<AiKnowledgeCatalogAgentVo> Agents);

/// <summary>业务端知识文档目录项；不返回 OSS、索引租约与错误明细等内部字段。</summary>
public sealed record AiKnowledgeCatalogDocumentVo(long Id, string Code, long KnowledgeId, string FileName,
    string? ContentType, long FileSize, string Status, string VectorSyncStatus, int ChunkCount, DateTime? IndexedAt,
    DateTime? CreateTime, bool CanDownloadOriginal);

public sealed class AiKnowledgeBo
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";

    /// <summary>库级重排模型；留空表示库内问答与召回测试默认不启用重排。</summary>
    public string? RerankModelKey { get; set; }

    /// 分块目标字符数覆盖；留空表示沿用全局 <c>Ai:Rag:ChunkTargetChars</c>。</summary>
    public int? ChunkTargetChars { get; set; }

    /// 分块重叠字符数覆盖；留空表示沿用全局 <c>Ai:Rag:ChunkOverlapChars</c>。</summary>
    public int? ChunkOverlapChars { get; set; }

    /// <summary>库级文档元数据 schema（JSON 字段数组）；留空表示不抽取元数据。</summary>
    public string? MetadataSchemaJson { get; set; }

    /// <summary>库级分块预设；留空表示沿用全局策略。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；留空表示沿用固定重叠字符数。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；留空表示沿用全局开关。</summary>
    public bool? AutoQuestions { get; set; }

    /// <summary>库级默认解析档位（Basic/Enhanced/Vision）；留空表示取系统默认档位。</summary>
    public string? DefaultOcrMode { get; set; }

    /// <summary>库级视觉模型；留空表示 Vision 档取全局默认视觉模型。</summary>
    public string? VisualModelKey { get; set; }

    /// <summary>库级父子分块开关；留空表示沿用全局配置。</summary>
    public bool? ParentChild { get; set; }

    /// <summary>库级向量相似度权重（0~1）；留空表示沿用全局 <c>Ai:Rag:VectorSimilarityWeight</c>。</summary>
    public double? VectorSimilarityWeight { get; set; }

    /// <summary>库级纯向量开关；留空表示沿用全局混合检索开关。</summary>
    public bool? VectorOnly { get; set; }

    /// <summary>库级 rank feature 开关；留空表示关闭。</summary>
    public bool? RankFeatureEnabled { get; set; }

    /// <summary>库级表格行粒度（每块数据行数，仅 table 预设）；留空表示自动整表。</summary>
    public int? TableRowsPerChunk { get; set; }

    /// <summary>库级查询增强开关；开启后召回测试可选启用多查询扩展。</summary>
    public bool QueryExpansionEnabled { get; set; }

    /// <summary>库级查询扩展模型键；留空表示取全局默认文本模型。</summary>
    public string? QueryExpansionModelKey { get; set; }
}

public sealed class AiKnowledgeUpdateBo
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";

    /// <summary>库级重排模型；留空表示清除（库内问答与召回测试默认不再启用重排）。</summary>
    public string? RerankModelKey { get; set; }

    /// 分块目标字符数覆盖；留空表示沿用全局值。</summary>
    public int? ChunkTargetChars { get; set; }

    /// 分块重叠字符数覆盖；留空表示沿用全局值。</summary>
    public int? ChunkOverlapChars { get; set; }

    /// <summary>库级文档元数据 schema；留空表示清除（不再抽取元数据）。</summary>
    public string? MetadataSchemaJson { get; set; }

    /// <summary>库级分块预设；留空表示清除（沿用全局策略）。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；留空表示清除（沿用固定重叠字符数）。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；留空表示清除（沿用全局开关）。</summary>
    public bool? AutoQuestions { get; set; }

    /// <summary>库级默认解析档位（Basic/Enhanced/Vision）；留空表示清除（取系统默认档位）。</summary>
    public string? DefaultOcrMode { get; set; }

    /// <summary>库级视觉模型；留空表示清除（Vision 档取全局默认视觉模型）。</summary>
    public string? VisualModelKey { get; set; }

    /// <summary>库级父子分块开关；留空表示清除（沿用全局配置）。</summary>
    public bool? ParentChild { get; set; }

    /// <summary>库级向量相似度权重（0~1）；留空表示清除（沿用全局值）。</summary>
    public double? VectorSimilarityWeight { get; set; }

    /// <summary>库级纯向量开关；留空表示清除（沿用全局混合检索开关）。</summary>
    public bool? VectorOnly { get; set; }

    /// <summary>库级 rank feature 开关；留空表示关闭。</summary>
    public bool? RankFeatureEnabled { get; set; }

    /// <summary>库级表格行粒度（每块数据行数，仅 table 预设）；留空或 0 表示自动整表。</summary>
    public int? TableRowsPerChunk { get; set; }

    /// <summary>库级查询增强开关；开启后召回测试可选启用多查询扩展。</summary>
    public bool QueryExpansionEnabled { get; set; }

    /// <summary>库级查询扩展模型键；留空表示取全局默认文本模型。</summary>
    public string? QueryExpansionModelKey { get; set; }
}

public sealed class AiKnowledgeStatusBo
{
    public int Version { get; set; }
    public bool Enabled { get; set; }
}

public sealed class AiKnowledgeDocumentVo
{
    public long Id { get; set; }

    /// <summary>业务编码（纯展示，全局唯一）。</summary>
    public string Code { get; set; } = "";

    public long KnowledgeId { get; set; }
    public long OssId { get; set; }
    public string FileName { get; set; } = "";
    public string? ContentType { get; set; }
    public long FileSize { get; set; }

    /// 来源文档 id；<c>null</c> 表示知识库直传（文档中心导入时为源文档 id）。
    public long? SourceDocumentId { get; set; }

    /// 原文下载能力位：直传文档恒 <c>true</c>；导入文档取决于源文档下载权限。
    /// 仅用于前端显隐，服务端在原文读取时独立复核。
    public bool CanDownloadOriginal { get; set; }

    public long OwnerId { get; set; }
    public string Status { get; set; } = AiKnowledgeDocumentStatus.Pending;
    public string VectorSyncStatus { get; set; } = AiKnowledgeVectorSyncStatus.Pending;
    public string? VectorSyncError { get; set; }
    public int IndexGeneration { get; set; }
    public int Attempts { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string? LastError { get; set; }
    public int ChunkCount { get; set; }
    public DateTime? IndexedAt { get; set; }

    /// <summary>抽取/增强注记（不可读页、乱码页、关键词/元数据抽取失败等）。</summary>
    public string? EnhanceNote { get; set; }

    /// <summary>文档级元数据（JSON 对象）；<c>null</c> 表示未抽取。</summary>
    public string? MetaFieldsJson { get; set; }

    /// <summary>本次成功索引是否由 OCR 产出文本。</summary>
    public bool OcrApplied { get; set; }

    /// <summary>由 OCR 产出文本的页码（逗号分隔，升序）；无则 <c>null</c>。</summary>
    public string? OcrPages { get; set; }

    /// <summary>未能识别文字的页码（逗号分隔，升序）；无则 <c>null</c>。</summary>
    public string? UnreadablePages { get; set; }

    /// <summary>最近一次 OCR/解析失败分类（EngineUnavailable / BudgetExhausted / NoTextFound / Unsupported / Corrupted）；成功或重跑前为 <c>null</c>。</summary>
    public string? OcrFailureKind { get; set; }

    /// <summary>解析档位：Basic / Enhanced。</summary>
    public string OcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>索引进度阶段；与 <see cref="IndexProgress"/> 配合展示（0 空闲 / 1 解析 / 2 分段 / 3 向量化 / 4 同步 / 5 完成 / -1 失败）。</summary>
    public int IndexStage { get; set; }

    /// <summary>索引进度百分比（0~100）。</summary>
    public int IndexProgress { get; set; }

    /// <summary>是否已请求取消；处理中且为 <c>true</c> 时为「取消中」过渡态。</summary>
    public bool CancelRequested { get; set; }

    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}
