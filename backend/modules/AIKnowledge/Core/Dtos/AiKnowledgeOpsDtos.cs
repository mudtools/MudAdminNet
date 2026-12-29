using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Dtos;

/// <summary>
/// 跨库文档队列行（只读运维台）：一行 = 一个文档，带所属库与当前用户对该库的能力位。
/// 筛选项与单库工作台列表同语义，额外提供「仅看有不可读页」与 OCR 档位/失败分类筛选。
/// </summary>
public sealed class AiKnowledgeOpsDocumentVo
{
    public long Id { get; set; }

    public long KnowledgeId { get; set; }

    /// <summary>所属知识库名称（列表内联展示，避免前端二次查库）。</summary>
    public string KnowledgeName { get; set; } = "";

    /// <summary>业务编码（纯展示，全局唯一）。</summary>
    public string Code { get; set; } = "";

    public string FileName { get; set; } = "";
    public string Status { get; set; } = AiKnowledgeDocumentStatus.Pending;
    public string VectorSyncStatus { get; set; } = AiKnowledgeVectorSyncStatus.Pending;
    public string? VectorSyncError { get; set; }
    public int IndexStage { get; set; }
    public int IndexProgress { get; set; }

    /// <summary>本次成功索引是否由 OCR 产出文本。</summary>
    public bool OcrApplied { get; set; }

    /// <summary>由 OCR 产出文本的页码（逗号分隔，升序）；无则 <c>null</c>。</summary>
    public string? OcrPages { get; set; }

    /// <summary>未能识别文字的页码（逗号分隔，升序）；无则 <c>null</c>。</summary>
    public string? UnreadablePages { get; set; }

    /// <summary>最近一次 OCR/解析失败分类（EngineUnavailable / BudgetExhausted / NoTextFound / Unsupported / Corrupted）；成功或重跑前为 <c>null</c>。</summary>
    public string? OcrFailureKind { get; set; }

    /// <summary>解析档位：Basic / Enhanced / Vision / Default。</summary>
    public string OcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>用户请求的外部解析档（local/mineru/docling）；与生效值不同即发生降级。</summary>
    public string RequestedParseProfile { get; set; } = "";

    /// <summary>实际生效的外部解析档（local/mineru/docling）；外部档回落时为 local。</summary>
    public string ParseProfile { get; set; } = "";

    /// <summary>OCR 文本平均置信度（按字符加权，0~1）；未启用 OCR 或无法统计时为 <c>null</c>。</summary>
    public double? OcrAverageConfidence { get; set; }

    /// <summary>低于档位阈值的文本行数；用于快速定位识别质量差的文档。</summary>
    public int LowConfidenceLines { get; set; }

    /// <summary>发生降级的环节与原因（分号分隔），例如 table-budget；无降级时为 <c>null</c>。</summary>
    public string? DegradedReasons { get; set; }

    /// <summary>最近一次索引租约标识；用于把队列行与执行端日志/任务记录关联。</summary>
    public string? LastRunId { get; set; }

    public string? LastError { get; set; }
    public int ChunkCount { get; set; }
    public DateTime? IndexedAt { get; set; }
    public DateTime? UpdateTime { get; set; }

    /// <summary>是否可重新索引（当前用户对该库具备 EditBit）。</summary>
    public bool CanReprocess { get; set; }

    /// <summary>是否可删除（当前用户对该库具备 EditBit）。</summary>
    public bool CanRemove { get; set; }
}

/// <summary>
/// 跨库文档队列顶部计数：只统计当前用户可见的知识库范围。
/// 「失败」= 解析失败；「向量同步失败」= 外部向量清理失败，二者允许同一行同时计入。
/// <c>DeadLettered</c> 为向量删除死信数（Tab 2），不计入文档处理阶段计数。
/// </summary>
public sealed record AiKnowledgeOpsSummaryVo(
    int Total,
    int Pending,
    int Processing,
    int Ready,
    int Failed,
    int Cancelled,
    int VectorPending,
    int VectorSyncing,
    int VectorSynced,
    int VectorFailed,
    int DeadLettered);

/// <summary>
/// 向量删除死信行（Tab 2）：只读列表 + 人工重置。
/// 文档可能已被删除，<paramref name="FileName"/> 允许为空。
/// </summary>
public sealed record AiKnowledgeVectorDeleteVo(
    long Id,
    long KnowledgeId,
    string KnowledgeName,
    long DocumentId,
    string FileName,
    string Provider,
    int FailureCount,
    string? LastError,
    DateTime? DeadLetteredAt,
    bool CanReset);

/// <summary>
/// 运行期诊断快照：只反映启动期配置与引擎可用性，不存在在线修改入口。
/// <c>BuiltInRiskLevel</c> = 可见范围内单文档最大分段数 / <see cref="BuiltInMaxChunks"/>（0 表示不限制）。
/// </summary>
public sealed record AiKnowledgeOpsStatusVo(
    string Provider,
    bool Healthy,
    string CollectionPrefix,
    int BuiltInMaxChunks,
    int BuiltInMaxDocumentChunks,
    double BuiltInRiskLevel,
    bool EngineAvailable,
    string? EngineUnavailableReason,
    bool VisionEnabled,
    int PdfOcrMaxPages,
    int PdfOcrBudgetSeconds,
    int VisionMaxPages,
    int VisionBudgetSeconds,
    int MaxDocumentBytes,
    int MaxDocumentChars,
    string ChunkingStrategy,
    int ChunkTargetChars,
    int ChunkTargetTokens,
    int EnhanceConcurrency,
    int VectorSyncMaxRetries,
    int RetrievalTimeoutSeconds,
    /// <summary>默认解析档位（local/mineru/docling）。</summary>
    string ParseProfile,
    /// <summary>MinerU 外部档是否已配置可用（部署注入 URL）。</summary>
    bool MinerUAvailable,
    /// <summary>Docling 外部档是否已配置可用（部署注入 URL）。</summary>
    bool DoclingAvailable,
    /// <summary>向量粗排池大小。</summary>
    int CoarseTopK,
    /// <summary>精排候选规模上限。</summary>
    int MaxRetrievalCandidates,
    /// <summary>单次向量检索允许返回的最大条数。</summary>
    int MaxSearchResults,
    /// <summary>Agentic 多轮检索总开关（默认关闭）。</summary>
    bool AgenticRetrievalEnabled,
    /// <summary>Claim Filter 全局默认开关（库级可覆盖）。</summary>
    bool ClaimFilterEnabled,
    /// <summary>可见范围内最近一次全量重建时间（UTC）；从未重建过为 null。</summary>
    DateTime? LastFullRebuildAt,
    bool RestartRequired,
    /// <summary>代表性集合的向量维度（可见范围内已发布目标的最大维度）。</summary>
    int VectorDimension,
    /// <summary>实际索引类型：hnsw / exact / scan / n/a（适配器未实现诊断端口）。</summary>
    string VectorIndexType,
    /// <summary>未使用近似索引的原因；已用近似索引时为 <c>null</c>。</summary>
    string? HnswSkippedReason,
    /// <summary>可见范围内「已发布且文档就绪」的分段总数（代次相符），内置向量库全表扫描的规模口径。</summary>
    long VisibleChunks,
    /// <summary>内置向量库规模告警阈值（0 表示关闭）。</summary>
    int BuiltInScaleWarningChunks,
    /// <summary>规模超阈值时的迁移建议（建议迁移 PgVector/Qdrant）；未超阈值或未启用告警时为 <c>null</c>。</summary>
    string? VectorScaleAdvice,
    /// <summary>关键词通道累计检索次数（进程内计数，重启清零）。</summary>
    long KeywordSearchCount,
    /// <summary>关键词全文索引回退 LIKE 累计次数（进程内计数，重启清零）。</summary>
    long KeywordLikeFallbackCount,
    /// <summary>LIKE 回退触发率（回退次数 / 关键词检索次数，0~1）；无检索记录时为 0。</summary>
    double KeywordFallbackRate,
    /// <summary>索引期 token 计数降级累计次数（进程内计数，重启清零）。</summary>
    long TokenizerFallbackCount,
    /// <summary>索引期被置空向量的块数累计（逐档裁剪失败或嵌入预算耗尽，进程内计数，重启清零）。</summary>
    long EmbeddingDegradedBlocks,
    /// <summary>切块策略回退累计次数（语义分块缺句向量等，进程内计数，重启清零）。</summary>
    long ChunkingFallbackCount);

/// <summary>召回测试库选择器项：可见性已按 ReadBit 收窄，附就绪数与停用标记。</summary>
public sealed record AiKnowledgePreviewTargetVo(
    long Id,
    string Name,
    string Code,
    bool Enabled,
    int ReadyCount,
    string? RerankModelKey,
    string? MetadataSchemaJson,
    bool EmbeddingModelUnavailable,
    /// <summary>库级查询增强开关；开启后召回测试可选用多查询扩展。</summary>
    bool QueryExpansionEnabled);
