namespace MudAdmin.SharedKernel.Constants;

/// <summary>
/// 智能体适用端取值（sys_agent.visible_domains；新增端必须同步 <c>MudAdmin.Domain.System.SysMenuDomains</c>
/// 与客户端种子）。
/// </summary>
public static class AiAgentDomains
{
    /// <summary>管理端</summary>
    public const string Admin = "admin";

    /// <summary>业务端</summary>
    public const string Biz = "biz";

    /// <summary>移动端</summary>
    public const string App = "app";
}
