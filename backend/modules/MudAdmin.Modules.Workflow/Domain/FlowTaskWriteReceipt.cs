using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>移动办理回执；与任务写入同事务提交，键由 (user_id, idempotency_key) 唯一约束。</summary>
public sealed class FlowTaskWriteReceipt : AuditableEntity
{
    /// <summary>回执 id</summary>
    public long Id { get; set; }

    /// <summary>请求用户 id</summary>
    public long UserId { get; set; }

    /// <summary>客户端幂等键</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>规范化请求的 SHA-256</summary>
    public string RequestFingerprint { get; set; } = string.Empty;

    /// <summary>任务 id</summary>
    public long TaskId { get; set; }

    /// <summary>pending/completed</summary>
    public string Status { get; set; } = FlowTaskWriteReceiptStatus.Pending;

    /// <summary>首次结果类型；pending 时为空</summary>
    public string? ResultType { get; set; }

    /// <summary>首次结果 JSON；pending 时为空</summary>
    public string? ResultJson { get; set; }
}

public static class FlowTaskWriteReceiptStatus
{
    public const string Pending = "pending";
    public const string Completed = "completed";
}