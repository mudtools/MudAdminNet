namespace MudAdmin.Modules.OrgSync.Domain;

/// <summary>
/// 同步明细日志（org_sync_item_log）：一次运行内每个对象的处理结果。
/// </summary>
public class OrgSyncItemLog : AuditableEntity
{
    /// <summary>phase 长度上限（plan / execute）</summary>
    public const int MaxPhaseLength = 16;

    /// <summary>action 长度上限（upsert / move / disable / create / link ...）</summary>
    public const int MaxActionLength = 32;

    /// <summary>object_key 长度上限</summary>
    public const int MaxObjectKeyLength = 160;

    /// <summary>subject_name 长度上限</summary>
    public const int MaxSubjectNameLength = 128;

    /// <summary>message 长度上限</summary>
    public const int MaxMessageLength = 1024;

    /// <summary>result 长度上限（ok / warn / skip / fail）</summary>
    public const int MaxResultLength = 16;

    /// <summary>记录主键</summary>
    public long Id { get; set; }

    /// <summary>所属运行 id</summary>
    public long RunId { get; set; }

    /// <summary>阶段（plan / execute）</summary>
    public string Phase { get; set; } = "execute";

    /// <summary>动作（upsert / move / disable / create / link ...）</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>对象键（source + external_type + external_id）</summary>
    public string ObjectKey { get; set; } = string.Empty;

    /// <summary>本地对象 id（可空：计划阶段尚未创建时）</summary>
    public long? SubjectId { get; set; }

    /// <summary>对象显示名</summary>
    public string? SubjectName { get; set; }

    /// <summary>处理说明</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>处理结果（ok / warn / skip / fail）</summary>
    public string Result { get; set; } = "ok";

    public static OrgSyncItemLog Create(long runId, string phase, string action, string objectKey,
        long? subjectId, string? subjectName, string message, string result)
    {
        if (string.IsNullOrWhiteSpace(phase) || phase.Length > MaxPhaseLength)
        {
            throw new DomainException("阶段必填且不超过 16 字");
        }
        if (string.IsNullOrWhiteSpace(action) || action.Length > MaxActionLength)
        {
            throw new DomainException("动作必填且不超过 32 字");
        }
        if (string.IsNullOrWhiteSpace(objectKey) || objectKey.Length > MaxObjectKeyLength)
        {
            throw new DomainException("对象键必填且不超过 160 字");
        }

        return new OrgSyncItemLog
        {
            RunId = runId,
            Phase = phase,
            Action = action,
            ObjectKey = objectKey[..MaxObjectKeyLength],
            SubjectId = subjectId,
            SubjectName = subjectName is { Length: > MaxSubjectNameLength } ? subjectName[..MaxSubjectNameLength] : subjectName,
            Message = message is { Length: > MaxMessageLength } ? message[..MaxMessageLength] : message,
            Result = result
        };
    }
}
