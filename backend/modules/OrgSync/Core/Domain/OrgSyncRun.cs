namespace MudAdmin.Modules.OrgSync.Domain;

/// <summary>
/// 同步运行记录（org_sync_run）：一次计划+执行的可观测单元；dry_run=true 时不写任何业务表。
/// </summary>
public class OrgSyncRun : AuditableEntity
{
    /// <summary>source 长度上限</summary>
    public const int MaxSourceLength = 32;

    /// <summary>trigger_type 长度上限（manual / scheduled / sso）</summary>
    public const int MaxTriggerTypeLength = 16;

    /// <summary>状态：pending / running / success / failed</summary>
    public const string PendingStatus = "pending";
    public const string RunningStatus = "running";
    public const string SuccessStatus = "success";
    public const string FailedStatus = "failed";

    /// <summary>error_message 长度上限</summary>
    public const int MaxErrorMessageLength = 2048;

    /// <summary>counts JSON 长度上限</summary>
    public const int MaxCountsLength = 1024;

    /// <summary>记录主键</summary>
    public long Id { get; set; }

    /// <summary>同步源 id</summary>
    public long SourceId { get; set; }

    /// <summary>触发类型（manual / scheduled / sso）</summary>
    public string TriggerType { get; set; } = "manual";

    /// <summary>是否演练（不写任何表）</summary>
    public bool DryRun { get; set; }

    /// <summary>运行状态</summary>
    public string Status { get; set; } = PendingStatus;

    /// <summary>开始时间</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>结束时间</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>计划统计 JSON</summary>
    public string? TotalCountsJson { get; set; }

    /// <summary>结果统计 JSON</summary>
    public string? ResultCountsJson { get; set; }

    /// <summary>失败摘要</summary>
    public string? ErrorMessage { get; set; }

    public static OrgSyncRun Create(long sourceId, string triggerType, bool dryRun)
    {
        if (string.IsNullOrWhiteSpace(triggerType) || triggerType.Length > MaxTriggerTypeLength)
        {
            throw new DomainException("触发类型必填且不超过 16 字");
        }
        return new OrgSyncRun
        {
            SourceId = sourceId,
            TriggerType = triggerType,
            DryRun = dryRun,
            Status = PendingStatus
        };
    }

    /// <summary>标记开始</summary>
    public void MarkRunning(DateTime startedAt)
    {
        Status = RunningStatus;
        StartedAt = startedAt;
    }

    /// <summary>标记成功完成</summary>
    public void MarkSuccess(DateTime finishedAt, string? totalCountsJson, string? resultCountsJson)
    {
        Status = SuccessStatus;
        FinishedAt = finishedAt;
        TotalCountsJson = Limit(totalCountsJson, MaxCountsLength);
        ResultCountsJson = Limit(resultCountsJson, MaxCountsLength);
        ErrorMessage = null;
    }

    /// <summary>标记失败（摘要截断，不写凭据）</summary>
    public void MarkFailed(DateTime finishedAt, string? errorMessage)
    {
        Status = FailedStatus;
        FinishedAt = finishedAt;
        ErrorMessage = Limit(errorMessage, MaxErrorMessageLength);
    }

    private static string? Limit(string? value, int max)
        => value is not null && value.Length > max ? value[..max] : value;
}
