using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 技能参数化变量取值目录：按用户 ID 只读解析昵称与部门名。
/// 技能声明只是文本占位符，取值统一走登录态用户/部门快照，禁止技能正文自行查询。
/// </summary>
public sealed class AiSkillUserDirectory(ISysUserRepository users, ISysDeptRepository departments)
    : IAiSkillUserDirectory
{
    public async Task<AiSkillUserIdentity?> FindAsync(long userId, CancellationToken ct = default)
    {
        var user = await users.GetAsync(userId, ct);
        if (user is null || user.IsDisabled)
        {
            return null;
        }

        string? deptName = null;
        if (user.DeptId is { } deptId)
        {
            deptName = (await departments.GetAsync(deptId, ct))?.DeptName;
        }

        var userName = string.IsNullOrWhiteSpace(user.NickName) ? user.UserName : user.NickName;
        return new AiSkillUserIdentity(userName, deptName ?? string.Empty);
    }
}
