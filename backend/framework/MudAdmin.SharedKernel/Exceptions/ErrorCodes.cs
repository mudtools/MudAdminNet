namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>统一业务错误码约定（新增错误码须在契约回归中与源端 R 常量对齐）</summary>
public static class ErrorCodes
{
    /// <summary>系统警告消息</summary>
    public const int Warn = Domain.HttpStatus.Warn;

    public const string EntryForbidden = "ENTRY_FORBIDDEN";
    public const string ClientDisabled = "CLIENT_DISABLED";
    public const string SessionRevoked = "SESSION_REVOKED";
    public const string VersionUnsupported = "VERSION_UNSUPPORTED";
    public const string DomainMismatch = "DOMAIN_MISMATCH";
    public const string TaskAlreadyProcessed = "TASK_ALREADY_PROCESSED";
    public const string TaskStale = "TASK_STALE";
    public const string IdempotencyKeyReused = "IDEMPOTENCY_KEY_REUSED";

    /// <summary>流程设计修订号冲突（与普通 601 区分，前端据此提示刷新设计器/发起页）</summary>
    public const string WorkflowRevisionConflict = "WORKFLOW_REVISION_CONFLICT";

    /// <summary>校对草稿版本冲突（前端据此弹冲突确认并重新拉取工作区）</summary>
    public const string ProofreadVersionConflict = "PROOFREAD_VERSION_CONFLICT";

    /// <summary>文档仍被知识库引用，禁止彻底删除（前端据此提供知识库深链）</summary>
    public const string DocumentKnowledgeReference = "DOCUMENT_KNOWLEDGE_REFERENCE";
}
