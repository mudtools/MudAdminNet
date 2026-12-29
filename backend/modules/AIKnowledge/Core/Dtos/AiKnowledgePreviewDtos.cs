using MudAdmin.Api.Contracts.AI;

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
