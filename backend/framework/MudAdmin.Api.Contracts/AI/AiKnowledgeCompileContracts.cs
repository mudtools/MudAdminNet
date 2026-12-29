namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 知识编译状态：与索引状态相互独立，失败不阻断索引完成，可单独重编。
/// </summary>
public static class AiKnowledgeCompileStatus
{
    /// <summary>尚未编译（未开启编译或文档刚就绪）。</summary>
    public const string Pending = "pending";

    /// <summary>编译进行中。</summary>
    public const string Compiling = "compiling";

    /// <summary>编译完成。</summary>
    public const string Ready = "ready";

    /// <summary>编译失败（可重编）。</summary>
    public const string Failed = "failed";

    /// <summary>编译被跳过（开关关闭、无可用内容或预算耗尽后的降级态）。</summary>
    public const string Skipped = "skipped";
}

/// <summary>编译错误分类（闭合集合，用于健康面板筛选与告警归并）。</summary>
public static class AiKnowledgeCompileErrorCodes
{
    /// <summary>编译总开关关闭。</summary>
    public const string CompileDisabled = "compile_disabled";

    /// <summary>摘要模型不可用。</summary>
    public const string ModelUnavailable = "model_unavailable";

    /// <summary>解析后没有可编译的正文。</summary>
    public const string ParseEmpty = "parse_empty";

    /// <summary>编译预算耗尽。</summary>
    public const string BudgetExhausted = "budget_exhausted";

    /// <summary>图谱/本体抽取失败已降级：编译仍完成，仅保留文本检索。</summary>
    public const string GraphSkipped = "graph_skipped";

    /// <summary>其它编译失败。</summary>
    public const string Failed = "failed";
}

/// <summary>
/// 单篇文档的编译产物计数；图谱/本体为可选产物，缺省 0 兼容既有编译路径。
/// <see cref="GraphSkipped"/> / <see cref="OntologySkipped"/> 标记该产物因抽取失败被降级（编译仍完成）。
/// </summary>
public sealed record AiKnowledgeCompileArtifactCounts(
    int StructureNodes,
    int PageIndexRows,
    int WikiEntries,
    int GraphEntities = 0,
    int GraphRelations = 0,
    int OntologyAssertions = 0,
    bool GraphSkipped = false,
    bool OntologySkipped = false,
    int Claims = 0);

/// <summary>单篇文档的编译状态行。</summary>
public sealed record AiKnowledgeCompileStateVo(
    long DocumentId,
    string FileName,
    string Status,
    string? Digest,
    string? Stage,
    string? ErrorCode,
    string? ErrorMessage,
    AiKnowledgeCompileArtifactCounts Counts,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc);

/// <summary>库级编译健康视图：汇总状态分布与失败明细，供管理端编译面板使用。</summary>
public sealed record AiKnowledgeCompileHealthVo(
    long KnowledgeId,
    bool CompileEnabled,
    bool CompileOverridden,
    bool GlobalCompileEnabled,
    int DocumentCount,
    int ReadyCount,
    int FailedCount,
    int PendingCount,
    int SkippedCount,
    IReadOnlyList<AiKnowledgeCompileStateVo> Details);

/// <summary>
/// 编译设置视图：图谱/本体开关按库生效，<see cref="Version"/> 为乐观并发版本。
/// <c>*Overridden</c> 标记对应开关是否设置了库级覆盖；<c>Global*</c> 为全局默认，
/// 供管理端渲染「跟随全局 / 显式开启 / 显式关闭」三态。
/// </summary>
public sealed record AiKnowledgeCompileSettingsVo(
    long KnowledgeId,
    bool GraphEnabled,
    bool OntologyEnabled,
    int Version,
    bool ClaimsEnabled = false,
    bool CompileEnabled = false,
    bool CompileOverridden = false,
    bool GraphOverridden = false,
    bool OntologyOverridden = false,
    bool ClaimsOverridden = false,
    bool GlobalCompileEnabled = false,
    bool GlobalGraphEnabled = false,
    bool GlobalOntologyEnabled = false,
    bool GlobalClaimsEnabled = false);

/// <summary>
/// 图谱摘要：产物规模与抽取降级概况；<see cref="ExtractionSkippedCount"/> 为图谱或本体
/// 抽取失败被降级的文档数（编译本身仍完成），供运维判断是否值得重新开启/重编。
/// </summary>
public sealed record AiKnowledgeGraphSummaryVo(
    long KnowledgeId,
    bool GraphEnabled,
    bool OntologyEnabled,
    int DocumentCount,
    int ReadyCount,
    int FailedCount,
    int EntityCount,
    int RelationCount,
    int AssertionCount,
    int ExtractionSkippedCount);

/// <summary>重编入队结果。</summary>
public sealed record AiKnowledgeCompileEnqueueResult(
    bool Accepted,
    string Status,
    string Message);

/// <summary>
/// 编译产物结构树节点（只读派生物）；主键统一字符串输出，避免超出 JS 安全整数。
/// </summary>
public sealed record AiKnowledgeCompileStructureNodeVo(
    string Id,
    string? ParentId,
    string NodeType,
    string Title,
    int Level,
    int OrderNo,
    string Path,
    int? PageNo,
    string? Summary);

/// <summary>编译产物页码索引行。</summary>
public sealed record AiKnowledgeCompilePageIndexVo(
    int PageNo,
    string Title,
    string? Summary);

/// <summary>编译产物 Wiki 词条行；<paramref name="RefId"/> 为章节级结构节点主键字符串。</summary>
public sealed record AiKnowledgeCompileWikiVo(
    string Scope,
    string RefId,
    string Title,
    string? Summary,
    IReadOnlyList<string> Keywords);

/// <summary>
/// 单篇文档的编译产物聚合视图；未编译返回空集合与当前状态。
/// <see cref="Truncated"/> 表示任一分区触及展示上限被截断。
/// </summary>
public sealed record AiKnowledgeCompileArtifactsVo(
    long DocumentId,
    string Status,
    AiKnowledgeCompileArtifactCounts? Counts,
    IReadOnlyList<AiKnowledgeCompileStructureNodeVo> StructureNodes,
    IReadOnlyList<AiKnowledgeCompilePageIndexVo> Pages,
    IReadOnlyList<AiKnowledgeCompileWikiVo> Wiki,
    bool Truncated);

/// <summary>
/// 知识编译端口：索引完成钩子与管理端重编入口共用；实现位于知识模块，
/// 只入队不等待，编译耗时与失败原因落编译状态表。
/// </summary>
public interface IAiKnowledgeCompiler
{
    /// <summary>
    /// 请求重编：<paramref name="documentId"/> 为空表示整库；<paramref name="force"/> 为 true 时忽略 digest 复用。
    /// 返回是否被接受（权限、库存在性与编译开关校验通过即接受）。
    /// </summary>
    Task<AiKnowledgeCompileEnqueueResult> RecompileAsync(long knowledgeId, long? documentId, bool force,
        CancellationToken ct = default);

    /// <summary>读取库级编译健康（可按文档过滤），不触发任何编译。</summary>
    Task<AiKnowledgeCompileHealthVo> GetHealthAsync(long knowledgeId, long? documentId, CancellationToken ct = default);
}
