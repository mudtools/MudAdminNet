using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.AI;

public sealed record AiKnowledgeIndexChunk(
    int ChunkNo,
    string Content,
    int TokenCount,
    ReadOnlyMemory<float> Vector,
    int StartPosition = 0,
    int EndPosition = 0,
    string? Heading = null,
    int? HeadingLevel = null,
    int? Page = null,
    double? Top = null,
    double? Left = null,
    string? ParentKey = null,
    bool IsVisible = true,
    string PrefixText = "",
    string? Keywords = null,
    string? Questions = null,
    /// <summary>语义来源标记；仅诊断用，正文为空时必须非空（docs/需求说明-06-AI知识库.md）。</summary>
    string? SemanticSource = null,
    /// <summary>区域视觉描述原文；供预览/排障展示，<b>不作为可引用正文</b>。</summary>
    string? SemanticDescription = null,
    /// <summary>块级摘要：进向量拼接与关键词通道，不作为可引用正文。</summary>
    string? Summary = null,
    /// <summary>切块来源：auto/manual/dsl；内置切分为 auto。</summary>
    string SourceKind = "auto",
    /// <summary>产出本代分块的 DSL 管线版本；内置切分为 null。</summary>
    long? PipelineVersionId = null,
    /// <summary>多模态媒体引用 JSON（页码/字符锚点/OSS 缩略图键）；无媒体为 null。</summary>
    string? MediaRefsJson = null,
    /// <summary>embedding 输入快照 JSON（title/fields/title_weight/tokenizer_asset_id/embedding_model_key/dimension）。</summary>
    string? EmbeddingInputJson = null,
    /// <summary>向量状态：embedded/truncated_embedded/skipped_*/failed_window/not_applicable_hidden。</summary>
    string VectorStatus = AiKnowledgeChunkVectorStatus.Embedded,
    /// <summary>缺向量原因码；有效向量为 null。</summary>
    string? VectorReasonCode = null,
    /// <summary>向量维度；无有效向量为 0。</summary>
    int VectorDimension = 0,
    /// <summary>块内容类别：text/table/placeholder/hidden_parent，与切块来源正交。</summary>
    string ContentKind = "text");

/// <summary>
/// 索引期 embedding 输入上下文：主流水线与校对发布链路在切块前解析一次（模型卡 + 文件名权重），
/// 由 <c>IndexChunkBuilder</c> 逐块生成 <c>embedding_input_json</c>，保证同一代分块的口径一致。
/// </summary>
public readonly record struct AiKnowledgeEmbeddingInputContext(
    string Title,
    double TitleWeight,
    string? TokenizerAssetId,
    string EmbeddingModelKey,
    int Dimension);

/// <summary>
/// 索引期分块增强（关键词/问题抽取）端口：知识模块只依赖本契约，
/// 实现由 <c>MudAdmin.AI</c> 提供并注册到执行端最小装配，保证 JobWorker 也能解析。
/// </summary>
public interface IAiKnowledgeChunkEnhancer
{
    /// <summary>
    /// 批量增强分块；返回结果与 <see cref="AiKnowledgeChunkEnhanceRequest.Contents"/> 同序。
    /// 无论成功与否都不抛业务异常：失败/超时/预算耗尽的块字段为空，并可带文档级注记。
    /// </summary>
    Task<AiKnowledgeChunkEnhanceResult> EnhanceAsync(AiKnowledgeChunkEnhanceRequest request,
        CancellationToken ct = default);
}

/// <summary>分块增强请求；<see cref="MaxBlocks"/> 为本次最多增强的块数（预算上限）。</summary>
public sealed record AiKnowledgeChunkEnhanceRequest(
    IReadOnlyList<string> Contents,
    long OwnerUserId,
    int MaxBlocks,
    bool? AutoQuestions = null,
    /// <summary>摘要开关覆盖；null 时取 <c>Ai:Rag:AutoSummary</c>。</summary>
    bool? AutoSummary = null);

/// <summary>单个分块的增强结果；字段为空表示该块未产出或未增强。</summary>
public sealed record AiKnowledgeChunkEnhancement(string? Keywords, string? Questions, string? Summary = null);

/// <summary>分块增强结果（与请求同序）与文档级注记（失败/预算耗尽等）。</summary>
public sealed record AiKnowledgeChunkEnhanceResult(
    IReadOnlyList<AiKnowledgeChunkEnhancement> Items,
    string? Note = null);

/// <summary>文档元数据字段声明（库级 schema）；<see cref="Enum"/> 非空时作为严格取值白名单。</summary>
/// <param name="Important">标记为重要标签：检索期 rank feature 用该字段值匹配问题并加权。</param>
public sealed record AiMetadataField(
    string Key,
    string? Type = null,
    string? Description = null,
    IReadOnlyList<string>? Enum = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Important = false);

/// <summary>
/// 索引期文档元数据抽取端口：按库级 schema 调用 LLM，输出仅含声明键的 JSON 对象。
/// 实现不得抛业务异常，失败返回空字段并附文档级注记。
/// </summary>
public interface IAiMetadataExtractor
{
    Task<AiMetadataExtractionResult> ExtractAsync(AiMetadataExtractionRequest request,
        CancellationToken ct = default);
}

/// <param name="Schema">库级声明的字段集合（空集合表示未启用抽取）。</param>
/// <param name="Content">文档正文（实现内部按字符预算截断）。</param>
public sealed record AiMetadataExtractionRequest(
    IReadOnlyList<AiMetadataField> Schema,
    string Content,
    long OwnerUserId);

/// <param name="FieldsJson">仅含声明键的 JSON 对象；空对象或 null 表示未抽到任何字段。</param>
public sealed record AiMetadataExtractionResult(
    string? FieldsJson,
    string? Note = null);

/// <summary>元数据过滤操作符。</summary>
public static class AiMetadataOperators
{
    public const string Contains = "contains";
    public const string NotContains = "not contains";
    public const string In = "in";
    public const string NotIn = "not in";
    public const string StartsWith = "start with";
    public const string EndsWith = "end with";
    public const string Empty = "empty";
    public const string NotEmpty = "not empty";
    public const string Equal = "=";
    public const string NotEqual = "≠";
    public const string GreaterThan = ">";
    public const string LessThan = "<";
    public const string GreaterOrEqual = "≥";
    public const string LessOrEqual = "≤";

    private static readonly Dictionary<string, string> Aliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["contains"] = Contains,
            ["not contains"] = NotContains,
            ["not_contains"] = NotContains,
            ["in"] = In,
            ["not in"] = NotIn,
            ["not_in"] = NotIn,
            ["start with"] = StartsWith,
            ["starts with"] = StartsWith,
            ["start_with"] = StartsWith,
            ["end with"] = EndsWith,
            ["ends with"] = EndsWith,
            ["end_with"] = EndsWith,
            ["empty"] = Empty,
            ["not empty"] = NotEmpty,
            ["not_empty"] = NotEmpty,
            ["="] = Equal,
            ["=="] = Equal,
            ["is"] = Equal,
            ["!="] = NotEqual,
            ["≠"] = NotEqual,
            ["not is"] = NotEqual,
            [">"] = GreaterThan,
            ["<"] = LessThan,
            [">="] = GreaterOrEqual,
            ["≥"] = GreaterOrEqual,
            ["<="] = LessOrEqual,
            ["≤"] = LessOrEqual,
        };

    /// <summary>把常见别名归一化为上表之一；未知值返回 null（调用方按不匹配处理）。</summary>
    public static string? Normalize(string? op)
    {
        var value = op?.Trim().ToLowerInvariant();
        return value is not null && Aliases.TryGetValue(value, out var normalized) ? normalized : null;
    }
}

/// <summary>单条元数据过滤条件；<see cref="Value"/> 为逗号分隔字符串（in/not in 按项拆分）。</summary>
public sealed record AiMetadataFilterCondition(string Key, string Op, string? Value = null);

/// <summary>
/// 元数据过滤组：<see cref="Logic"/> 为 <c>and</c>（默认）或 <c>or</c>。
/// 只收窄可见性范围内的文档，绝不放宽权限或知识库范围。
/// </summary>
public sealed record AiMetadataFilter(
    IReadOnlyList<AiMetadataFilterCondition> Conditions,
    string Logic = "and");

/// <summary>
/// 索引租约；完成和失败必须携带相同 Generation + LeaseUntil + RunId，
/// 以 fencing 过期抢占者与被取代尝试的迟到写入。
/// </summary>
public sealed record AiKnowledgeIndexLease(
    long DocumentId,
    long KnowledgeId,
    long OssId,
    string FileName,
    string? ContentType,
    long FileSize,
    int Generation,
    int Attempts,
    DateTime LeaseUntil,
    string RunId);
