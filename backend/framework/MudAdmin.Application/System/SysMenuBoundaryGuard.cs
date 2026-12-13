using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>
/// 菜单边界继承守卫：菜单的归属域/业务应用/移动端标记变化时，子按钮必须同步继承。
/// 菜单命令与业务应用命令共用同一实现，避免两处复制的继承规则漂移。
/// </summary>
internal static class SysMenuBoundaryGuard
{
    public static async Task UpdateChildButtonsAsync(ISysMenuRepository repository, SysMenu parent,
        CancellationToken ct)
    {
        var children = await repository.GetByParentIdAsync(parent.MenuId, ct);
        foreach (var child in children.Where(child => child.MenuType == SystemConstants.TypeButton))
        {
            child.InheritDomainBoundary(parent);
            if (!await repository.UpdateAsync(child, ct))
            {
                throw new ServiceException("操作失败");
            }
        }
    }
}
