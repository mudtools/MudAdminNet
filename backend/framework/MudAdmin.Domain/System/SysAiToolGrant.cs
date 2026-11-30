namespace MudAdmin.Domain.System;

/// <summary>
/// AI 工具授权（sys_ai_tool_authorization；docs/ai-assistant-remediation-plan.md ADR-13）：
/// 一行 = 某工具授予某角色。授权只按角色聚合，<b>不</b>复用菜单按钮权限码，
/// 避免治理工具时污染权限树；默认不授权，超管始终可见。
/// </summary>
public class SysAiToolGrant : AuditableEntity
{
    /// <summary>工具授权键最大长度（与 sys_ai_tool_authorization.tool_key 一致）</summary>
    public const int ToolKeyMaxLength = 200;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>跨来源稳定授权键，唯一标识一个工具</summary>
    public string ToolKey { get; set; } = string.Empty;

    /// <summary>被授权的角色 ID</summary>
    public long RoleId { get; set; }

    /// <summary>规范化工具授权键：去首尾空白、拒绝空串与超长</summary>
    public static string NormalizeToolKey(string? toolKey)
    {
        var value = toolKey?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            throw new DomainException("工具授权键不能为空");
        }
        if (value.Length > ToolKeyMaxLength)
        {
            throw new DomainException($"工具授权键长度不能超过 {ToolKeyMaxLength} 个字符");
        }

        return value;
    }

    /// <summary>创建授权行（主键由调用方按雪花生成）</summary>
    public static SysAiToolGrant Create(string toolKey, long roleId, long id)
    {
        if (roleId <= 0)
        {
            throw new DomainException("角色不能为空");
        }

        return new SysAiToolGrant
        {
            Id = id,
            ToolKey = NormalizeToolKey(toolKey),
            RoleId = roleId,
        };
    }
}
