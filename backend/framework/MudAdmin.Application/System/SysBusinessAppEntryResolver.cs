using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>业务应用的有效 C 型入口（目录仅参与祖先路径，不作为入口）。</summary>
public sealed record SysBusinessAppMenuEntry(
    long MenuId,
    string? MenuName,
    string Path,
    string? Component,
    bool Mobile);

/// <summary>解析完整入口路径：只接受正常目录构成的完整父链，断链、环、非目录父节点均跳过。</summary>
public static class SysBusinessAppEntryResolver
{
    public static IReadOnlyList<SysBusinessAppMenuEntry> Resolve(IEnumerable<SysMenu> menus)
    {
        var normal = menus
            .Where(menu => menu.Status == SystemConstants.Normal && menu.Domain == SysMenuDomains.Biz)
            .Where(menu => menu.MenuType == SystemConstants.TypeDir || menu.MenuType == SystemConstants.TypeMenu)
            .ToList();
        var byId = normal.GroupBy(menu => menu.MenuId).ToDictionary(group => group.Key, group => group.First());
        var entries = new List<SysBusinessAppMenuEntry>();
        foreach (var menu in normal.Where(item => item.MenuType == SystemConstants.TypeMenu))
        {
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
                    || string.IsNullOrWhiteSpace(parent.Path))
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
                    "/" + string.Join('/', segments.AsEnumerable().Reverse()), menu.Component, menu.Mobile));
            }
        }

        return entries.OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .ThenBy(entry => entry.MenuId)
            .ToList();
    }
}