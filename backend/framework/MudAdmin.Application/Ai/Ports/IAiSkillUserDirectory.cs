namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 技能参数化变量的登录态身份取值端口：按用户 ID 解析昵称与部门名。
/// 未装配（可选端口）时 <c>user_name</c> / <c>dept_name</c> 不替换，保留原占位符并告警。
/// </summary>
public interface IAiSkillUserDirectory
{
    /// <summary>读取登录态身份快照；用户不存在或已停用返回 null。</summary>
    Task<AiSkillUserIdentity?> FindAsync(long userId, CancellationToken ct = default);
}

/// <summary>登录态身份快照：<see cref="UserName"/> 为昵称（缺失回落账号），<see cref="DeptName"/> 为部门名。</summary>
public sealed record AiSkillUserIdentity(string UserName, string DeptName);
