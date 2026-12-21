using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Ports;

/// <summary>索引租约与取消的持久化端口：单行 CAS 状态机，不参与分段/向量写入。</summary>
public interface IAiKnowledgeIndexLeaseStore
{
    Task<AiKnowledgeIndexLease?> ClaimAsync(long documentId, DateTime nowUtc, int leaseMinutes,
        int maxAttempts, CancellationToken ct = default);

    Task<bool> FailAsync(AiKnowledgeIndexLease lease, string errorMessage,
        DocumentOcrFailureKind ocrFailureKind = DocumentOcrFailureKind.None, CancellationToken ct = default);

    /// <summary>写索引阶段/进度（仅当前租约与运行标识持有者）；不推进版本、不改租约。</summary>
    Task ReportIndexProgressAsync(long documentId, int generation, DateTime leaseUntil, string runId, int stage,
        int progress, CancellationToken ct = default);

    /// <summary>批次边界检查取消标志；旧代次或旧运行标识返回 false。</summary>
    Task<bool> IsCancelRequestedAsync(long documentId, int generation, string runId, CancellationToken ct = default);

    /// <summary>用户请求取消：待处理/失败直接转 Cancelled；处理中只置标志，等索引器收口。</summary>
    Task<bool> RequestCancelAsync(long knowledgeId, long documentId, DateTime nowUtc,
        CancellationToken ct = default);

    /// <summary>索引器收口取消：置 Cancelled 并释放租约。</summary>
    Task<bool> CancelIndexAsync(AiKnowledgeIndexLease lease, DateTime nowUtc, CancellationToken ct = default);
}
