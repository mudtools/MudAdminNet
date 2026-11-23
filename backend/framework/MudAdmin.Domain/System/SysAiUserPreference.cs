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
}
