using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Dtos;

/// <summary>召回测试默认参数（单一来源）：预览入参默认值、同查库数上限与 limits 端点下发共用。</summary>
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

    public string Code { get; set; } = "";

    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
    public string EmbeddingModelName { get; set; } = "";
    public int EmbeddingDimension { get; set; }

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

    public int? ChunkTargetChars { get; set; }

    public int? ChunkOverlapChars { get; set; }

    public string? MetadataSchemaJson { get; set; }

    public string? ChunkingPreset { get; set; }

    /// <summary>切块策略实际生效来源（含语义/问答的降级提示），供库详情展示。</summary>
    public string ChunkingEffectiveSource { get; set; } = "";

    public int? ChunkOverlapPercent { get; set; }

    public bool? AutoQuestions { get; set; }

    public string DefaultOcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    public string? VisualModelKey { get; set; }

    public bool? ParentChild { get; set; }

    public double? VectorSimilarityWeight { get; set; }

    public bool? VectorOnly { get; set; }

    public bool RankFeatureEnabled { get; set; }

    public int? TableRowsPerChunk { get; set; }

    public bool QueryExpansionEnabled { get; set; }

    public string? QueryExpansionModelKey { get; set; }

    /// <summary>库级 Claim Filter 开关；null=沿用全局默认。</summary>
    public bool? ClaimFilterEnabled { get; set; }

    /// <summary>库级图谱抽取开关；留空表示沿用全局默认。</summary>
    public bool? GraphEnabled { get; set; }

    /// <summary>库级本体断言抽取开关；留空表示沿用全局默认。</summary>
    public bool? OntologyEnabled { get; set; }

    /// <summary>生效切块管线版本主键；未绑定为 <c>null</c>（沿用库级切块字段）。</summary>
    public long? ActivePipelineVersionId { get; set; }

    /// <summary>生效管线名称；未绑定为空。</summary>
    public string? ActivePipelineName { get; set; }

    /// <summary>生效管线种类（template/dsl）；未绑定为空。</summary>
    public string ActivePipelineKind { get; set; } = "";

    /// <summary>生效管线快照哈希；未绑定为空，供「生效来源」比对与诊断留档。</summary>
    public string ActivePipelineHash { get; set; } = "";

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

    /// <summary>是否附带召回链路调试信息；默认 false，此时响应体与既有调用方逐位一致（Trace 为 null 且 JSON 忽略该字段）。</summary>
    public bool IncludeTrace { get; init; }

    /// <summary>元数据过滤条件（可选）；只收窄当前可见文档范围。</summary>
    public AiMetadataFilter? MetadataFilter { get; init; }

    /// <summary>半自动过滤的键集合（可选）；与过滤条件取交集，未列出的键不参与求值。</summary>
    public IReadOnlyList<string>? MetadataKeys { get; init; }

    /// <summary>是否启用多查询扩展；默认关闭（多一次文本模型调用），仅库级开关开启时前端展示。</summary>
    public bool EnableQueryExpansion { get; init; }
}

/// <summary>三路相似度分解：仅召回测试（IncludeTrace=true）返回，用于定位召回原因；生产对话链路不产生。</summary>
public sealed record AiKnowledgeSimilarityBreakdown(double Term, double Vector, double Hybrid);

/// <summary>
/// 预览级多模态引用：区域裁剪图的源对象与定位（页码 + UTF-16 锚点）及缩略图对象主键。
/// 仅用于前端渲染引用来源与缩略图，不参与召回打分、不进引用正文。
/// </summary>
public sealed record AiKnowledgePreviewMedia(long SourceOssId, int Page, int StartPosition, int EndPosition,
    long? ThumbnailOssId = null);

public sealed record AiKnowledgePreviewItem(long KnowledgeId, string KnowledgeName, long DocumentId,
    string DocumentCode, string FileName, long ChunkId, int ChunkNo, string Snippet, double Score,
    int StartPosition = 0, int EndPosition = 0, string? Heading = null, int? Page = null,
    double? Top = null, double? Left = null,
    IReadOnlyList<AiHighlightRange>? HighlightRanges = null,
    AiKnowledgeSimilarityBreakdown? SimilarityBreakdown = null,
    IReadOnlyList<AiKnowledgePreviewMedia>? Media = null);

public sealed record AiKnowledgePreviewVo(IReadOnlyList<AiKnowledgePreviewItem> Items, long ElapsedMilliseconds,
    AiKnowledgePreviewTrace? Trace = null);

/// <summary>召回调试：只含各通道/各阶段进出数量，不含明细；仅 IncludeTrace=true 时产生。</summary>
/// <param name="CoarseTopK">粗排池大小（向量 KNN 首次取数上限）；未进入粗排链路时为 null。</param>
/// <param name="KnnSecondPassIds">两段融合第二段的候选 ID 数；非 Knn 模式为 null。</param>
/// <param name="TermSimilarities">两段融合第二段的词项相似度明细（键为分段 ID 字符串）；非 Knn 模式为 null。</param>
/// <param name="VectorProvider">本次召回实际命中的向量库提供者；未进入向量通道时为 null。</param>
/// <param name="VectorIndexType">实际索引形态：hnsw / exact / scan / n/a（适配器未实现诊断端口）。</param>
/// <param name="HnswSkippedReason">未使用近似索引的原因；已用近似索引时为 null。</param>
public sealed record AiKnowledgePreviewTrace(
    IReadOnlyList<AiKnowledgePreviewChannel> Channels,
    IReadOnlyList<AiKnowledgePreviewStage> Stages,
    int? CoarseTopK = null,
    int? KnnSecondPassIds = null,
    IReadOnlyDictionary<string, double>? TermSimilarities = null,
    string? VectorProvider = null,
    string? VectorIndexType = null,
    string? HnswSkippedReason = null);

/// <summary>单条召回通道的命中数；<paramref name="FallbackReason"/> 非空表示该通道降级/未启用。</summary>
public sealed record AiKnowledgePreviewChannel(string Channel, int HitCount, string? FallbackReason = null);

/// <summary>单个后处理阶段的候选数变化；<paramref name="Note"/> 非空表示该阶段被跳过或降级。</summary>
public sealed record AiKnowledgePreviewStage(string Stage, int Before, int After, string? Note = null);

/// <summary>分段查看行：不含向量本体（只给 HasVector）；隐藏父行不出现在列表。</summary>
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
    string? SemanticDescription = null,
    /// <summary>切块来源：auto / manual / dsl；用于区分人工与管线产出。</summary>
    string SourceKind = "auto",
    /// <summary>产出本代分块的切块管线版本；库级切分为 <c>null</c>。</summary>
    long? PipelineVersionId = null);

public sealed record AiKnowledgeLimitsVo(int MaxDocumentBytes, IReadOnlyList<string> AllowedExtensions,
    IReadOnlyList<string> RejectedExtensions, int DefaultTopK, double DefaultThreshold, int MaxPreviewTargets);

/// <summary>文档工作台首屏与 5 秒轮询摘要：只含库信息、四类计数与能力位，不含重字段。</summary>
public sealed class AiKnowledgeWorkspaceVo
{
    public long Id { get; set; }

    public string Code { get; set; } = "";

    public string Name { get; set; } = "";
    public string Status { get; set; } = AiKnowledgeStatus.Enabled;
    public string EmbeddingModelKey { get; set; } = "";
    public int EmbeddingDimension { get; set; }

    public string? RerankModelKey { get; set; }

    public string DefaultOcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    public string? VisualModelKey { get; set; }

    public string? MetadataSchemaJson { get; set; }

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

    /// <summary>库级分块预设；未绑定管线时参与切块（manual 需逐文档提交人工边界）。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>生效切块管线版本主键；未绑定为 <c>null</c>。与库详情同口径，供工作台直接展示生效来源。</summary>
    public long? ActivePipelineVersionId { get; set; }

    /// <summary>生效管线名称；未绑定为空。</summary>
    public string? ActivePipelineName { get; set; }

    /// <summary>生效管线种类（template/dsl）；未绑定为空。</summary>
    public string ActivePipelineKind { get; set; } = "";

    /// <summary>生效管线快照哈希；未绑定为空。</summary>
    public string ActivePipelineHash { get; set; } = "";

    public int? Version { get; set; }
}

/// <summary>单篇文档的索引进度快照：阶段 + 百分比 + 是否已请求取消。</summary>
public sealed record AiKnowledgeIndexingDocumentVo(long Id, string FileName, int IndexStage, int IndexProgress,
    bool CancelRequested);

public sealed class AiKnowledgeBatchBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
}

/// <summary>单文档重跑：<c>ocrMode</c> / <c>parseProfile</c> 指定本次档位；留空表示保持文档当前值。</summary>
public sealed class AiKnowledgeReprocessBo
{
    public string? OcrMode { get; set; }

    /// <summary>外部解析档（local/mineru/docling）；留空表示不改动。</summary>
    public string? ParseProfile { get; set; }

    /// <summary>是否保留已有人工校对（默认保留）；置 false 时丢弃校对稿与未发布草稿。</summary>
    public bool? KeepProofread { get; set; }
}

/// <summary>批量重跑：文档集 + 本次解析档位（留空取库级默认）。</summary>
public sealed class AiKnowledgeBatchReprocessBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
    public string? OcrMode { get; set; }

    /// <summary>是否保留已有人工校对（默认保留）；批量入口通常不传，由后端按默认策略处理。</summary>
    public bool? KeepProofread { get; set; }
}

/// <summary>全量重建索引：<c>ocrMode</c> 指定本次解析档位；留空表示取各库默认档位。</summary>
public sealed class AiKnowledgeRebuildAllIndexesBo
{
    public string? OcrMode { get; set; }
}

/// <summary>批量操作结果：部分成功语义，失败明细逐条返回（不静默吞错）。</summary>
public sealed record AiKnowledgeBatchResultVo(int Succeeded, IReadOnlyList<AiKnowledgeBatchFailure> Failures);

public sealed record AiKnowledgeBatchFailure(long DocumentId, string Reason);

public sealed record AiKnowledgeCatalogAgentVo(long AgentId, string AgentKey, string AgentName);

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

public sealed class AiKnowledgeBo : IAiKnowledgeSettings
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

    /// <summary>库级 Claim Filter 开关；留空表示沿用全局默认（创建）/清除（更新）。</summary>
    public bool? ClaimFilterEnabled { get; set; }

    /// <summary>库级图谱抽取开关；留空表示沿用全局默认，开启后编译期抽取实体与关系。</summary>
    public bool? GraphEnabled { get; set; }

    /// <summary>库级本体断言抽取开关；留空表示沿用全局默认，开启后编译期抽取三元组。</summary>
    public bool? OntologyEnabled { get; set; }

    /// <summary>库级 Claim 编译开关；留空表示沿用全局默认，开启后编译期抽取 Claim。</summary>
    public bool? ClaimsEnabled { get; set; }
}

public sealed class AiKnowledgeUpdateBo : IAiKnowledgeSettings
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

    /// <summary>库级 Claim Filter 开关；留空表示沿用全局默认（创建）/清除（更新）。</summary>
    public bool? ClaimFilterEnabled { get; set; }

    /// <summary>通用更新不接受图谱抽取开关：字段仅保留请求兼容，传入非空一律拒绝，请走编译设置入口。</summary>
    public bool? GraphEnabled { get; set; }

    /// <summary>通用更新不接受本体抽取开关：字段仅保留请求兼容，传入非空一律拒绝，请走编译设置入口。</summary>
    public bool? OntologyEnabled { get; set; }

    /// <summary>通用更新不接受 Claim 编译开关：字段仅保留请求兼容，传入非空一律拒绝，请走编译设置入口。</summary>
    public bool? ClaimsEnabled { get; set; }
}

/// <summary>
/// 编译设置写入体：只改图谱/本体/Claim 开关，版本用于乐观并发；
/// 开关为 <c>null</c> 表示清除库级覆盖、运行时沿用全局默认。
/// </summary>
public sealed class AiKnowledgeCompileSettingsBo
{
    public long Id { get; set; }
    public int Version { get; set; }
    public bool? GraphEnabled { get; set; }
    public bool? OntologyEnabled { get; set; }
    public bool? ClaimsEnabled { get; set; }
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

    /// 原文下载能力位：直传文档恒 <c>true</c>；导入文档取决于源文档下载权限。服务端读取时独立复核。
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

    /// <summary>OCR 低置信页码（逗号分隔，升序）；无则 <c>null</c>，供列表标签与校对入口定位。</summary>
    public string? LowConfidencePages { get; set; }

    /// <summary>OCR 平均置信度；无 OCR 结果时为 <c>null</c>。</summary>
    public double? OcrAverageConfidence { get; set; }

    /// <summary>最近一次 OCR/解析失败分类（EngineUnavailable / BudgetExhausted / NoTextFound / Unsupported / Corrupted）；成功或重跑前为 <c>null</c>。</summary>
    public string? OcrFailureKind { get; set; }

    /// <summary>解析档位：Basic / Enhanced。</summary>
    public string OcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>实际生效的外部解析档：local / mineru / docling（回落本地时为 local）。</summary>
    public string ParseProfile { get; set; } = "local";

    /// <summary>用户请求的外部解析档；与 <see cref="ParseProfile"/> 不一致即发生降级。</summary>
    public string RequestedParseProfile { get; set; } = "local";

    /// <summary>索引期降级原因汇总（分号分隔，如解析档位回落、切块策略降级）；无则 <c>null</c>。</summary>
    public string? DegradedReasons { get; set; }

    /// <summary>最近一次索引租约标识；用于把列表行与执行端日志/队列记录关联。</summary>
    public string? LastRunId { get; set; }

    /// <summary>邮件/Epub 附件是否参与索引。</summary>
    public bool AttachIndexEnabled { get; set; } = true;

    /// <summary>人工切块边界 JSON（严格 {version:1,boundaries:[{start,end}]}）；<c>null</c> 表示未配置。</summary>
    public string? ManualBoundariesJson { get; set; }

    /// <summary>索引进度阶段；与 <see cref="IndexProgress"/> 配合展示（0 空闲 / 1 解析 / 2 分段 / 3 向量化 / 4 同步 / 5 完成 / -1 失败）。</summary>
    public int IndexStage { get; set; }

    /// <summary>索引进度百分比（0~100）。</summary>
    public int IndexProgress { get; set; }

    /// <summary>是否已请求取消；处理中且为 <c>true</c> 时为「取消中」过渡态。</summary>
    public bool CancelRequested { get; set; }

    /// <summary>是否可进入 OCR 人工校对：存在基线快照且当前用户对库有编辑权限（列表批量组装）。</summary>
    public bool CanProofread { get; set; }

    /// <summary>人工校对生效状态：none / draft / active。</summary>
    public string ProofreadStatus { get; set; } = AiKnowledgeProofreadStatus.None;

    /// <summary>校对增量发布同步状态：idle / pending / processing / syncing / failed。</summary>
    public string ProofreadSyncStatus { get; set; } = AiKnowledgeProofreadSyncStatus.Idle;

    public string? ProofreadSyncError { get; set; }

    /// <summary>是否存在未终结的校对发布任务（待执行/处理中/向量同步中）。</summary>
    public bool HasActiveProofread { get; set; }

    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}
