using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Dtos;

/// <summary>
/// 召回测试默认参数（单一来源）：预览入参默认值与 <c>GET /ai/knowledge/limits</c> 下发共用，
/// 避免前端硬编码与后端默认值漂移。
/// </summary>
public static class AiKnowledgePreviewDefaults
{
    public const int DefaultTopK = 5;
    public const double DefaultThreshold = 0.2;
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

    /// <summary>库级分块预设（paper/laws/table/presentation/one）；<c>null</c> 表示沿用全局策略。</summary>
    public string? ChunkingPreset { get; set; }

    /// <summary>库级重叠百分比（0–50）；<c>null</c> 表示沿用固定重叠字符数。</summary>
    public int? ChunkOverlapPercent { get; set; }

    /// <summary>库级问题生成开关；<c>null</c> 表示沿用全局开关。</summary>
    public bool? AutoQuestions { get; set; }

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
}

public sealed record AiKnowledgePreviewItem(long KnowledgeId, string KnowledgeName, long DocumentId,
    string DocumentCode, string FileName, long ChunkId, int ChunkNo, string Snippet, double Score,
    int StartPosition = 0, int EndPosition = 0, string? Heading = null, int? Page = null);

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
/// <see cref="ParentContent"/> 按 <see cref="ParentContentPreviewLength"/> 截断。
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
    string? ParentContent,
    bool HasVector,
    long? VectorTargetId)
{
    /// <summary>父块正文的回显上限；父块可远大于子块，全量回显会让分段查看列表失去可用性。</summary>
    public const int ParentContentPreviewLength = 500;
}

public sealed record AiKnowledgeLimitsVo(int MaxDocumentBytes, IReadOnlyList<string> AllowedExtensions,
    int DefaultTopK, double DefaultThreshold);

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
    public int DocumentCount { get; set; }
    public int ReadyDocumentCount { get; set; }
    public int FailedDocumentCount { get; set; }
    public int SyncingDocumentCount { get; set; }
    public bool CanQuery { get; set; }
    public bool CanRead { get; set; }
    public bool CanEditDocuments { get; set; }
    public bool CanManage { get; set; }
    public int? Version { get; set; }
}

/// <summary>批量操作入参：单次上限见 <c>AiKnowledgeBatchGuards.MaxBatchSize</c>。</summary>
public sealed class AiKnowledgeBatchBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
}

/// <summary>单文档重跑：<c>enhancedOcr</c> 为 true 时升级为增强识别（更高 DPI/更多页数/更长时长）。</summary>
public sealed class AiKnowledgeReprocessBo
{
    public bool EnhancedOcr { get; set; }
}

/// <summary>批量重跑：文档集 + 是否增强识别。</summary>
public sealed class AiKnowledgeBatchReprocessBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
    public bool EnhancedOcr { get; set; }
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

    /// <summary>OCR 模式：Standard / Thorough（增强识别重跑）。</summary>
    public string OcrMode { get; set; } = AiKnowledgeOcrMode.Standard;

    public int? Version { get; set; }
    public DateTime? CreateTime { get; set; }
    public DateTime? UpdateTime { get; set; }
}
