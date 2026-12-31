using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>检索读模型端口：只读投影，供检索前过滤与召回后装配使用。</summary>
public interface IAiKnowledgeRetrievalReadStore
{
    Task<IReadOnlyList<AiKnowledgeEmbeddingTarget>> ListEmbeddingTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);

    Task<IReadOnlyList<AiKnowledgeCitationRow>> ListReadyCitationRowsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default);

    /// <summary>
    /// 读取隐藏父行正文（父子检索提升用）；键为 (文档ID, 父块键)，缺失的键不在结果中。
    /// 只返回已发布 <c>Ready</c> 文档、与当前发布目标同代的隐藏父行。
    /// </summary>
    Task<IReadOnlyDictionary<(long DocumentId, string ParentKey), ParentChunkContext>> ListParentContentsAsync(
        IReadOnlyCollection<long> documentIds, IReadOnlyCollection<string> parentKeys,
        CancellationToken ct = default);

    /// <summary>
    /// 读取指定分段的本地向量（用于检索后处理去重，避免再次调用 embedding）。
    /// 返回 chunkId → 向量；缺失的 id 不在字典中。
    /// </summary>
    Task<IReadOnlyDictionary<long, ReadOnlyMemory<float>>> ListChunkVectorsAsync(
        IReadOnlyCollection<long> chunkIds, CancellationToken ct = default);

    /// <summary>
    /// 读取可见知识库下的文档元数据（检索前过滤用）；<paramref name="documentIds"/> 为空表示全部。
    /// 只返回 <c>meta_fields_json</c> 非空的文档，避免把无元数据的文档带进内存求值。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeDocumentMetaRow>> ListDocumentMetadataAsync(
        IReadOnlyCollection<long> knowledgeIds, IReadOnlyCollection<long>? documentIds = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<AiKnowledgeRetrievalTarget>> ListRetrievalTargetsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);

    /// <summary>库级检索融合口径（向量权重覆盖与纯向量开关）；用于查询期加权融合，不触发重建。</summary>
    Task<IReadOnlyList<AiKnowledgeRetrievalSetting>> ListRetrievalSettingsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);

    /// <summary>
    /// 库级查询增强口径：召回测试按库开关决定是否出现多查询扩展选项。
    /// 纯查询期策略，变更不触发重建。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeQueryExpansionSetting>> ListQueryExpansionSettingsAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
}

public sealed record AiKnowledgeEmbeddingTarget(long KnowledgeId, string EmbeddingModelKey);

/// <summary>
/// 父子提升用的父块上下文：正文与落库 token 数。
/// <para>
/// token 预算必须按实际喂给模型的 <see cref="Content"/> 计量，而不是命中子块的 token 数，
/// 否则父块远大于子块时预算护栏会失效。
/// </para>
/// </summary>
public sealed record ParentChunkContext(long ChunkId, string Content, int TokenCount);

/// <summary>库级检索口径：<see cref="VectorSimilarityWeight"/> 为 null 时沿用全局；<see cref="VectorOnly"/> 为 null 时按全局混合检索开关。</summary>
public sealed record AiKnowledgeRetrievalSetting(long KnowledgeId, double? VectorSimilarityWeight, bool? VectorOnly,
    bool RankFeatureEnabled = false, string? MetadataSchemaJson = null, bool? ClaimFilterEnabled = null);

/// <summary>库级查询增强口径：<see cref="Enabled"/> 关闭时预览端不展示该选项，<see cref="ModelKey"/> 留空表示按默认 Chat 模型。</summary>
public sealed record AiKnowledgeQueryExpansionSetting(long KnowledgeId, bool Enabled, string? ModelKey);

public sealed record AiKnowledgeCitationRow(
    long ChunkId,
    long KnowledgeId,
    long DocumentId,
    int ChunkNo,
    string Content,
    string FileName,
    string DocumentCode,
    string KnowledgeName,
    int TokenCount,
    int StartPosition,
    int EndPosition,
    string? Heading,
    int? Page,
    string? ParentKey,
    string PrefixText = "",
    string? Keywords = null,
    string? Questions = null,
    /// <summary>标题位：分块所属章节标题（面包屑），供重排术语加权 title×2。</summary>
    string? Title = null,
    /// <summary>重要关键词位：增强产出的关键词，供重排术语加权 importantKeyword×5。</summary>
    string? ImportantKeyword = null,
    /// <summary>页内纵坐标（pt，左上原点 y 向下）；缺失时为 null，供 PDF 定位查看器画框。</summary>
    double? Top = null,
    /// <summary>页内横坐标（pt）；缺失时为 null。</summary>
    double? Left = null,
    /// <summary>
    /// 机器语义来源标记（如区域视觉描述占位块 <c>region_description</c>）；普通正文块为空。
    /// 召回侧据此识别零长度占位块，不新增 source 字段。
    /// </summary>
    string? SemanticSource = null,
    /// <summary>块级多模态引用 JSON（UTF-16 锚点 + 原图/缩略图对象主键）；无引用时为 null。</summary>
    string? MediaRefsJson = null,
    /// <summary>块内容类别：text/table/placeholder/hidden_parent；占位治理与展示按它判定。</summary>
    string ContentKind = "text");

/// <summary>文档元数据行（检索前过滤用）；<see cref="MetaFieldsJson"/> 为 JSON 对象，缺失时为 null。</summary>
public sealed record AiKnowledgeDocumentMetaRow(
    long DocumentId,
    long KnowledgeId,
    string? MetaFieldsJson);

public sealed record AiKnowledgeRetrievalTarget(
    long KnowledgeId,
    long DocumentId,
    int Generation,
    AiVectorTargetSnapshot Target);
