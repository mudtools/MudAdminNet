namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 用户 AI 偏好端口（sys_ai_user_pref；docs/ai-config-remediation-plan.md §5.3 / P3）：
/// 只保存"上次选择的模型"，作为 /ai/config 的初始选中项。
/// 悬空偏好（模型已停用/删除）由调用方忽略并回落系统默认，不抛异常。
/// </summary>
public interface IAiUserPreferenceStore
{
    /// <summary>读取用户上次选择的模型标识（未设置返回 null）</summary>
    Task<string?> GetDefaultModelKeyAsync(long userId, CancellationToken ct = default);

    /// <summary>保存用户偏好（<paramref name="modelKey"/> 为空表示恢复跟随系统默认）</summary>
    Task SaveAsync(long userId, string? modelKey, CancellationToken ct = default);

    /// <summary>是否已同意"附件内容将发送给第三方模型"（未同意返回 false）</summary>
    Task<bool> HasAttachmentConsentAsync(long userId, CancellationToken ct = default);

    /// <summary>记录或撤回附件同意（<paramref name="nowUtc"/> 用于记录同意时间）</summary>
    Task SaveAttachmentConsentAsync(long userId, bool consented, DateTime nowUtc, CancellationToken ct = default);
}
