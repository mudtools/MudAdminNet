namespace MudAdmin.Domain.System;

/// <summary>
/// 用户 AI 偏好（sys_ai_user_pref；docs/ai-config-remediation-plan.md §5.3 / P3）：
/// 一人一行，记录上次选择的模型，作为 <c>/ai/config</c> 的初始选中项。
/// 不落 <c>sys_config</c>：那是全局键值配置，按用户分区语义不匹配。
/// 模型被停用/删除后此处的 key 变成"悬空偏好"，由 <c>/ai/config</c> 自动忽略（回落系统默认），不报错。
/// </summary>
public class SysAiUserPreference : AuditableEntity
{
    /// <summary>用户主键（一人一行，直接作主键）</summary>
    public long UserId { get; set; }

    /// <summary>偏好模型标识（可为空：表示恢复跟随系统默认）</summary>
    public string? DefaultModelKey { get; set; }

    /// <summary>
    /// 附件内容使用同意时间（UTC；null = 未同意）。
    /// 合规要求：首次携带附件前必须显式确认"内容将发送给第三方模型"，撤回后下次附件请求重新弹出确认。
    /// </summary>
    public DateTime? AttachmentConsentTime { get; set; }

    /// <summary>是否已同意附件内容使用条款</summary>
    public bool HasAttachmentConsent => AttachmentConsentTime.HasValue;

    /// <summary>记录同意时间（审计留痕，不做版本化）</summary>
    public void GrantAttachmentConsent(DateTime nowUtc) => AttachmentConsentTime = nowUtc;

    /// <summary>撤回同意（下次携带附件时重新确认）</summary>
    public void RevokeAttachmentConsent() => AttachmentConsentTime = null;
}
