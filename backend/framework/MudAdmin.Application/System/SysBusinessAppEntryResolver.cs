using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>业务应用的有效 C 型入口（目录仅参与祖先路径，不作为入口）。</summary>
public sealed record SysBusinessAppMenuEntry(
    long MenuId,
    string? MenuName,
    string Path,
    string? Component,
    bool Mobile,
    string? QueryParam);

/// <summary>
/// 解析完整入口路径：只接受正常目录构成的完整父链，断链、环、非目录父节点均跳过。
/// 指定 ownerAppId 时同时校验归属链：入口必须归属该应用，祖先目录不得归属其他应用；
/// 未归属公共目录与归属本应用的目录均合法（与 getRouters 的过滤口径一致）。
/// </summary>
public static class SysBusinessAppEntryResolver
{
    public static IReadOnlyList<SysBusinessAppMenuEntry> Resolve(IEnumerable<SysMenu> menus)
        => ResolveCore(menus, null);

    /// <summary>解析指定应用的入口：祖先链不得出现其他应用目录，避免发布成功但路由不可达。</summary>
    public static IReadOnlyList<SysBusinessAppMenuEntry> Resolve(IEnumerable<SysMenu> menus, long ownerAppId)
        => ResolveCore(menus, ownerAppId);

    private static IReadOnlyList<SysBusinessAppMenuEntry> ResolveCore(IEnumerable<SysMenu> menus, long? ownerAppId)
    {
        var normal = menus
            .Where(menu => menu.Status == SystemConstants.Normal && menu.Domain == SysMenuDomains.Biz)
            .Where(menu => menu.MenuType == SystemConstants.TypeDir || menu.MenuType == SystemConstants.TypeMenu)
            .ToList();
        var byId = normal.GroupBy(menu => menu.MenuId).ToDictionary(group => group.Key, group => group.First());
        var entries = new List<SysBusinessAppMenuEntry>();
        foreach (var menu in normal.Where(item => item.MenuType == SystemConstants.TypeMenu))
        {
            if (ownerAppId.HasValue && menu.BusinessAppId != ownerAppId)
            {
                continue;
            }

            var segments = new List<string>();
            if (!string.IsNullOrWhiteSpace(menu.Path) && !menu.IsInnerLink)
            {
                segments.Add(menu.Path.Trim('/'));
            }

            var current = menu;
            var seen = new HashSet<long> { menu.MenuId };
            var valid = segments.Count > 0;
            while (valid && current.ParentId != SystemConstants.TopParentId)
            {
                if (!seen.Add(current.ParentId)
                    || !byId.TryGetValue(current.ParentId, out var parent)
                    || parent.MenuType != SystemConstants.TypeDir
                    || string.IsNullOrWhiteSpace(parent.Path)
                    || (ownerAppId.HasValue && parent.BusinessAppId is { } appId && appId != ownerAppId))
                {
                    valid = false;
                    break;
                }
                segments.Add(parent.Path.Trim('/'));
                current = parent;
            }

            if (valid)
            {
                entries.Add(new SysBusinessAppMenuEntry(menu.MenuId, menu.MenuName,
                    "/" + string.Join('/', segments.AsEnumerable().Reverse()), menu.Component, menu.Mobile,
                    menu.QueryParam));
            }
        }

        return entries.OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .ThenBy(entry => entry.MenuId)
            .ToList();
    }
}
