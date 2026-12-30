using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>编译输入分段视图：只带结构构建所需字段，不暴露向量与隐藏父行。</summary>
public sealed record AiKnowledgeCompileChunkView(
    long ChunkId,
    int ChunkNo,
    string Content,
    string? Heading,
    int? HeadingLevel,
    int? Page,
    int StartPosition,
    int EndPosition,
    bool IsVisible);

/// <summary>入队意图：目标代次、是否 force、优先级与来源（来源仅用于日志/诊断）。</summary>
public sealed record CompileEnqueueIntent(
    long KnowledgeId,
    long DocumentId,
    int TargetIndexGeneration,
    bool Force = false,
    int Priority = AiKnowledgeCompileState.AutomaticPriority,
    string? Source = null)
{
    /// <summary>索引完成自动入队来源。</summary>
    public const string SourceIndex = "index";

    /// <summary>管理端手动重编来源。</summary>
    public const string SourceManual = "manual";

    /// <summary>周期对账补登记来源。</summary>
    public const string SourceReconcile = "reconcile";
}

/// <summary>入队结果：新增待执行数与合并进既有排队/执行中任务的数量。</summary>
public sealed record AiKnowledgeCompileEnqueueOutcome(int AcceptedCount, int CoalescedCount);

/// <summary>就绪文档的编译目标投影：整库重编与周期对账按当前索引代次登记任务。</summary>
public sealed record AiKnowledgeCompileDocumentTarget(long KnowledgeId, long DocumentId, int IndexGeneration);

/// <summary>租约领取快照：执行器据此运行并在每个写回点校验令牌。</summary>
public sealed record AiKnowledgeCompileClaim(
    string RunToken,
    long KnowledgeId,
    long DocumentId,
    int StartedRunSeq,
    int AttemptCount,
    bool RunningForce,
    int TargetIndexGeneration,
    DateTime LeaseUntil);

/// <summary>
/// 编译状态与产物端口：读取指定代次输入分段、事务内产物替换与失败/跳过/代次收口。
/// 队列、租约与健康读取见 <see cref="IAiKnowledgeCompileQueueStore"/>；产物为只读派生物，不参与召回主链替换。
/// </summary>
public interface IAiKnowledgeCompileStore
{
    /// <summary>读取指定索引代次的可见分段（按分段号升序），作为编译输入。</summary>
    Task<IReadOnlyList<AiKnowledgeCompileChunkView>> LoadChunksAsync(long documentId, int indexGeneration,
        CancellationToken ct = default);

    /// <summary>列出库内已就绪文档主键（整库重编用）。</summary>
    Task<IReadOnlyList<long>> ListReadyDocumentIdsAsync(long knowledgeId, CancellationToken ct = default);

    /// <summary>读取编译状态行；从未编译过返回 <c>null</c>。</summary>
    Task<AiKnowledgeCompileState?> LoadStateAsync(long knowledgeId, long documentId,
        CancellationToken ct = default);

    /// <summary>
    /// 事务内收口：先以 <c>RunToken + Status=compiling + LeaseUntil &gt; now</c> fencing 更新状态行，
    /// 成功后删除旧产物并插入本代产物；fencing 失败抛 <see cref="MudAdmin.SharedKernel.Exceptions.ConcurrencyConflictException"/>。
    /// </summary>
    Task CompleteArtifactsAsync(long knowledgeId, long documentId, string runToken, long startedRunSeq,
        string? digest, int artifactIndexGeneration, AiKnowledgeCompileArtifactCounts counts,
        IReadOnlyList<AiKnowledgeStructureNode> nodes, IReadOnlyList<AiKnowledgePageIndex> pages,
        IReadOnlyList<AiKnowledgeWiki> wiki, AiKnowledgeGraphArtifacts? graph, DateTime finishedAtUtc,
        IReadOnlyList<AiKnowledgeClaim>? claims = null, CancellationToken ct = default);

    /// <summary>
    /// digest 命中复用收口：只以带 fencing 的条件更新确认本代产物仍有效，不重写产物表。
    /// </summary>
    Task CompleteReuseAsync(long knowledgeId, long documentId, string runToken, long startedRunSeq,
        string? digest, int artifactIndexGeneration, AiKnowledgeCompileArtifactCounts counts,
        DateTime finishedAtUtc, CancellationToken ct = default);

    /// <summary>
    /// 短暂延迟重试：文档正在重索引时按令牌退回 pending 并释放租约，保留尝试计数与已有产物。
    /// </summary>
    Task DeferPendingAsync(long knowledgeId, long documentId, string runToken, DateTime nextRetryAtUtc,
        CancellationToken ct = default);

    /// <summary>
    /// 事务内失败收口：按 <paramref name="retryable"/> 与 <paramref name="maxAttempts"/> 决定回 pending 退避或落 failed。
    /// </summary>
    Task FailAsync(long knowledgeId, long documentId, string runToken, string errorCode, string? message,
        bool retryable, int maxAttempts, TimeSpan retryDelay, DateTime finishedAtUtc,
        CancellationToken ct = default);

    /// <summary>记录当前编译阶段；令牌不符（已失去租约）返回 false。</summary>
    Task<bool> UpdateStageAsync(long knowledgeId, long documentId, string runToken, string stage,
        CancellationToken ct = default);

    /// <summary>置跳过并保留降级分类；错误码与原因一并写入状态行。</summary>
    Task SkipAsync(long knowledgeId, long documentId, string runToken, string errorCode, string? reason,
        CancellationToken ct = default);

    /// <summary>把库内全部 pending 任务批量置 skipped（关闭编译开关同事务调用）。</summary>
    Task<int> SkipPendingAsync(long knowledgeId, string errorCode, string? reason, CancellationToken ct = default);

    /// <summary>把执行中任务的代次目标刷新到最新代次并释放租约，下一轮按新代次执行。</summary>
    Task SupersedeTargetAsync(long knowledgeId, long documentId, string runToken, int targetIndexGeneration,
        DateTime nowUtc, CancellationToken ct = default);

    /// <summary>级联清理某文档的全部编译产物与状态（文档删除时调用）。</summary>
    Task PurgeAsync(long knowledgeId, long documentId, CancellationToken ct = default);
}
