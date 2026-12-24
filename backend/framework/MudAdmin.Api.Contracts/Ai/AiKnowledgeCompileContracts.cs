namespace MudAdmin.Api.Contracts.Ai;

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

    /// <summary>其它编译失败。</summary>
    public const string Failed = "failed";
}

/// <summary>单篇文档的编译产物计数。</summary>
public sealed record AiKnowledgeCompileArtifactCounts(
    int StructureNodes,
    int PageIndexRows,
    int WikiEntries);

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
    int DocumentCount,
    int ReadyCount,
    int FailedCount,
    int PendingCount,
    int SkippedCount,
    IReadOnlyList<AiKnowledgeCompileStateVo> Details);

/// <summary>重编入队结果。</summary>
public sealed record AiKnowledgeCompileEnqueueResult(
    bool Accepted,
    string Status,
    string Message);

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
