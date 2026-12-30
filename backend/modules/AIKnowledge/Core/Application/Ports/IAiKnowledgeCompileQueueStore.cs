using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>
/// 编译任务队列端口：原子入队、乐观 CAS 租约、目标扫描与健康读取。
/// 与状态/产物写入端口分离，避免单接口承担过多职责。
/// </summary>
public interface IAiKnowledgeCompileQueueStore
{
    /// <summary>列出库内已就绪文档及其当前索引代次（整库重编用）。</summary>
    Task<IReadOnlyList<AiKnowledgeCompileDocumentTarget>> ListReadyTargetsAsync(long knowledgeId,
        CancellationToken ct = default);

    /// <summary>
    /// 扫描需要补登记的编译目标：无状态行、目标代次落后，或失败/跳过后旧产物对应的代次已被刷新。
    /// 每轮上限 <paramref name="maxCount"/>，只覆盖有效编译开启的知识库。
    /// </summary>
    Task<IReadOnlyList<AiKnowledgeCompileDocumentTarget>> ListReconcileTargetsAsync(int maxCount,
        bool globalCompileEnabled, CancellationToken ct = default);

    /// <summary>
    /// 原子登记一个入队意图：新行直接落 pending；已有行在单条 CAS 内递增 RequestedSeq 并合并 force/优先级。
    /// </summary>
    Task<AiKnowledgeCompileEnqueueOutcome> RequestAsync(CompileEnqueueIntent intent, CancellationToken ct = default);

    /// <summary>
    /// 批量原子登记入队意图（同一事务内先查后插/更，每批更新上限 200）。
    /// </summary>
    Task<AiKnowledgeCompileEnqueueOutcome> RequestManyAsync(IReadOnlyList<CompileEnqueueIntent> intents,
        CancellationToken ct = default);

    /// <summary>
    /// 条件 UPDATE 乐观 CAS 领取一个可执行任务；返回 <c>null</c> 表示本轮无任务或被其它实例抢走。
    /// 过期租约且 <see cref="Domain.AiKnowledgeCompileState.AttemptCount"/> 已达上限时直接收口 failed/lease_expired。
    /// </summary>
    Task<AiKnowledgeCompileClaim?> ClaimNextAsync(string leaseOwner, TimeSpan leaseDuration, int maxAttempts,
        DateTime nowUtc, CancellationToken ct = default);

    /// <summary>心跳续租；租约已被接管或状态已变返回 false。</summary>
    Task<bool> RenewLeaseAsync(long knowledgeId, long documentId, string runToken, string leaseOwner,
        DateTime newLeaseUntil, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>释放租约回到 pending（停机取消用）；不增加退避，立即可被重领。</summary>
    Task ReleaseLeaseAsync(long knowledgeId, long documentId, string runToken, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>库级编译健康：全部就绪文档 + 各自编译状态与产物计数；另带总开关覆盖来源与全局默认。</summary>
    Task<AiKnowledgeCompileHealthVo> LoadHealthAsync(long knowledgeId, long? documentId, bool compileEnabled,
        bool globalCompileEnabled, bool compileOverridden, CancellationToken ct = default);
}
