using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>流程发起回执；与发起写入同事务提交，键由 (user_id, idempotency_key) 唯一约束。</summary>
public sealed class FlowStartWriteReceipt : AuditableEntity
{
    /// <summary>回执 id</summary>
    public long Id { get; set; }

    /// <summary>请求用户 id</summary>
    public long UserId { get; set; }

    /// <summary>客户端幂等键</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>规范化请求的 SHA-256</summary>
    public string RequestFingerprint { get; set; } = string.Empty;

    /// <summary>发起入口：formStart / taskStart</summary>
    public string Operation { get; set; } = string.Empty;

    /// <summary>定义标识或流程编码，便于排查</summary>
    public string ScopeKey { get; set; } = string.Empty;

    /// <summary>pending/completed</summary>
    public string Status { get; set; } = FlowStartWriteReceiptStatus.Pending;

    /// <summary>首次结果类型；pending 时为空</summary>
    public string? ResultType { get; set; }

    /// <summary>首次结果 JSON；pending 时为空</summary>
    public string? ResultJson { get; set; }
}

public static class FlowStartWriteReceiptStatus
{
    public const string Pending = "pending";
    public const string Completed = "completed";
}
