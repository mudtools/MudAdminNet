namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 知识编译状态：与索引状态相互独立，失败不阻断索引完成，可单独重编。
/// </summary>
public static class AiKnowledgeCompileStatus
{
    /// <summary>任务意图已持久化在库、等待被领取。</summary>
    public const string Pending = "pending";

    /// <summary>当前有持有未过期租约的执行者（或租约刚过期待回收）。</summary>
    public const string Compiling = "compiling";

    /// <summary>最近一次任务目标已完成（<c>CompletedSeq == RequestedSeq</c>）。</summary>
    public const string Ready = "ready";

    /// <summary>本次目标尝试达到上限或遇到不可重试错误；人工重编或新目标入队后重新执行。</summary>
    public const string Failed = "failed";

    /// <summary>编译被跳过（开关关闭、无可用内容等降级态）；重新开启开关或 force 入队后转 pending。</summary>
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

    /// <summary>可重试失败次数达到上限。</summary>
    public const string RetryExhausted = "retry_exhausted";

    /// <summary>执行租约过期，任务已被回收重领。</summary>
    public const string LeaseExpired = "lease_expired";

    /// <summary>文档不存在、未归属该库或尚未就绪。</summary>
    public const string DocumentNotReady = "document_not_ready";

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
    int Claims = 0,
    int SemanticTreeNodes = 0);

/// <summary>
/// 单篇文档的编译状态行。<see cref="RequestedSeq"/>/<see cref="CompletedSeq"/> 以字符串输出，
/// 前端只做相等比较与展示，不做数值运算。
/// </summary>
public sealed record AiKnowledgeCompileStateVo(
    string DocumentId,
    string FileName,
    string Status,
    string? ArtifactDigest,
    string? Stage,
    string? ErrorCode,
    string? ErrorMessage,
    AiKnowledgeCompileArtifactCounts Counts,
    string RequestedSeq,
    string CompletedSeq,
    int TargetIndexGeneration,
    int ArtifactIndexGeneration,
    bool ArtifactAvailable,
    bool TargetReady,
    int AttemptCount,
    DateTime? NextRetryAtUtc,
    DateTime? LeaseUntil,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc);

/// <summary>
/// 库级编译健康视图：汇总状态分布与失败明细，供管理端编译面板使用。
/// <see cref="DocumentCount"/> 为参与编译的就绪（<c>Ready</c>）文档数，非库内全部文档数；
/// <see cref="ReadyCount"/> 定义为 <c>TargetReady == true</c> 的文档数（当前索引代次已编译就绪），
/// 避免旧代次遗留 ready 造成虚高；<see cref="PendingCount"/> 仍为排队与编译中合计。
/// </summary>
public sealed record AiKnowledgeCompileHealthVo(
    string KnowledgeId,
    bool CompileEnabled,
    bool CompileOverridden,
    bool GlobalCompileEnabled,
    int DocumentCount,
    int ReadyCount,
    int FailedCount,
    int PendingCount,
    int QueuedCount,
    int CompilingCount,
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

/// <summary>
/// 重编持久化接收结果：<see cref="Status"/> 只表达本次入队请求是否被接受，与文档编译状态机解耦。
/// </summary>
public sealed record AiKnowledgeCompileEnqueueResult(
    bool Accepted,
    int AcceptedCount,
    int CoalescedCount,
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
    string? Summary,
    string TreeKind);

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
/// <see cref="Truncated"/> 表示任一分区触及展示上限被截断；
/// <see cref="Stale"/> 表示产物基于旧索引代次，<see cref="TargetReady"/> 表示当前目标代次已就绪。
/// </summary>
public sealed record AiKnowledgeCompileArtifactsVo(
    long DocumentId,
    string Status,
    AiKnowledgeCompileArtifactCounts? Counts,
    IReadOnlyList<AiKnowledgeCompileStructureNodeVo> StructureNodes,
    IReadOnlyList<AiKnowledgeCompilePageIndexVo> Pages,
    IReadOnlyList<AiKnowledgeCompileWikiVo> Wiki,
    bool Truncated,
    string? ArtifactDigest = null,
    int ArtifactIndexGeneration = 0,
    bool Stale = false,
    bool TargetReady = false);
