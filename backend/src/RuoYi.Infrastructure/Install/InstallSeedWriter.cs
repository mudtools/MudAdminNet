using FreeSql;

using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Install;

/// <summary>
/// 声明式种子落库器：只补缺、不更新、不删除。
/// 安装向导与运行期“同步模块数据”共用同一实现，避免两条写入路径产生行为漂移。
/// </summary>
internal static class InstallSeedWriter
{
    /// <summary>写入缺失菜单（幂等键：MenuId），返回新增行数。</summary>
    public static async Task<int> EnsureMenusAsync(IFreeSql fsql, IReadOnlyList<MenuSeed> seeds,
        DateTime now, CancellationToken cancellationToken)
    {
        if (seeds.Count == 0)
        {
            return 0;
        }

        var ids = seeds.Select(menu => menu.Id).ToArray();
        var existing = await fsql.Select<SysMenu>()
            .Where(menu => ids.Contains(menu.MenuId))
            .ToListAsync(menu => menu.MenuId, cancellationToken);
        var menus = seeds
            .Where(menu => !existing.Contains(menu.Id))
            .Select(menu => new SysMenu
            {
                MenuId = menu.Id,
                ParentId = menu.ParentId,
                MenuName = menu.Name,
                OrderNum = menu.Order,
                MenuType = menu.Type,
                Path = menu.Path ?? string.Empty,
                Component = menu.Component,
                IsFrame = SystemConstants.NO,
                IsCache = SystemConstants.NO,
                Visible = menu.Hidden ? "1" : "0",
                Status = SystemConstants.NORMAL,
                Perms = menu.Perms,
                Icon = menu.Icon ?? "#",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SUPER_ADMIN_USER_ID,
                CreateTime = now
            }).ToList();
        if (menus.Count == 0)
        {
            return 0;
        }

        await fsql.Insert(menus).ExecuteAffrowsAsync(cancellationToken);
        return menus.Count;
    }

    /// <summary>
    /// 默认角色授权：角色 1/3 全量菜单；角色 4 仅核心与模块声明的自助范围。
    /// 角色不存在时跳过，避免产生孤儿授权行。返回新增授权行数。
    /// </summary>
    public static async Task<int> EnsureRoleGrantsAsync(IFreeSql fsql, IReadOnlyList<MenuSeed> menus,
        IReadOnlyCollection<long> selfServiceMenuIds, CancellationToken cancellationToken)
    {
        var allMenuIds = menus.Select(menu => menu.Id).Distinct().ToList();
        if (allMenuIds.Count == 0)
        {
            return 0;
        }

        var declaredMenuIds = new HashSet<long>(allMenuIds);
        var grants = new Dictionary<long, IReadOnlyCollection<long>>
        {
            [SystemConstants.SUPER_ADMIN_ROLE_ID] = allMenuIds,
            [InstallSeedData.DeptScopeRoleId] = allMenuIds,
            [InstallSeedData.SelfScopeRoleId] = selfServiceMenuIds.Where(declaredMenuIds.Contains).Distinct().ToList()
        };

        var roleIds = grants.Keys.ToArray();
        var existingRoleIds = await fsql.Select<SysRole>()
            .Where(role => roleIds.Contains(role.RoleId))
            .ToListAsync(role => role.RoleId, cancellationToken);
        var roleMenus = new List<SysRoleMenu>();
        foreach (var (roleId, grantMenuIds) in grants)
        {
            if (!existingRoleIds.Contains(roleId))
            {
                continue;
            }

            var granted = new HashSet<long>(await fsql.Select<SysRoleMenu>()
                .Where(roleMenu => roleMenu.RoleId == roleId)
                .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken));
            roleMenus.AddRange(grantMenuIds
                .Where(granted.Add)
                .Select(menuId => new SysRoleMenu { RoleId = roleId, MenuId = menuId }));
        }

        if (roleMenus.Count == 0)
        {
            return 0;
        }

        await fsql.Insert(roleMenus).ExecuteAffrowsAsync(cancellationToken);
        return roleMenus.Count;
    }

    /// <summary>写入缺失字典类型（幂等键：DictId 或 DictType），返回新增行数。</summary>
    public static async Task<int> EnsureDictTypesAsync(IFreeSql fsql, IReadOnlyList<DictTypeSeed> seeds,
        DateTime now, CancellationToken cancellationToken)
    {
        if (seeds.Count == 0)
        {
            return 0;
        }

        var ids = seeds.Select(dictType => dictType.Id).ToArray();
        var types = seeds.Select(dictType => dictType.Type).ToArray();
        var existingIds = await fsql.Select<SysDictType>()
            .Where(dictType => ids.Contains(dictType.DictId))
            .ToListAsync(dictType => dictType.DictId, cancellationToken);
        // 字典类型名在各数据库的默认排序规则下大小写敏感性不同，这里统一按忽略大小写判定，避免重复插入
        var existingTypes = new HashSet<string>(
            await fsql.Select<SysDictType>()
                .Where(dictType => types.Contains(dictType.DictType!))
                .ToListAsync(dictType => dictType.DictType!, cancellationToken),
            StringComparer.OrdinalIgnoreCase);

        var dictTypes = seeds
            .Where(dictType => !existingIds.Contains(dictType.Id) && !existingTypes.Contains(dictType.Type))
            .Select(dictType => new SysDictType
            {
                DictId = dictType.Id,
                DictName = dictType.Name,
                DictType = dictType.Type,
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SUPER_ADMIN_USER_ID,
                CreateTime = now
            }).ToList();
        if (dictTypes.Count == 0)
        {
            return 0;
        }

        await fsql.Insert(dictTypes).ExecuteAffrowsAsync(cancellationToken);
        return dictTypes.Count;
    }

    /// <summary>写入缺失字典数据（幂等键：DictType + DictValue），返回新增行数。</summary>
    public static async Task<int> EnsureDictDataAsync(IFreeSql fsql, IReadOnlyList<DictDataSeed> seeds,
        DateTime now, CancellationToken cancellationToken)
    {
        if (seeds.Count == 0)
        {
            return 0;
        }

        var ids = seeds.Select(dictData => dictData.Id).ToArray();
        var types = seeds.Select(dictData => dictData.Type).Distinct().ToArray();
        var existingIds = await fsql.Select<SysDictData>()
            .Where(dictData => ids.Contains(dictData.DictCode))
            .ToListAsync(dictData => dictData.DictCode, cancellationToken);
        var existingValues = await fsql.Select<SysDictData>()
            .Where(dictData => types.Contains(dictData.DictType!))
            .ToListAsync(cancellationToken);
        var existingPairs = existingValues
            .Select(item => (Type: item.DictType ?? string.Empty, Value: item.DictValue ?? string.Empty))
            .ToHashSet();

        var dictDataRows = seeds
            .Where(dictData => !existingIds.Contains(dictData.Id)
                               && !existingPairs.Contains((dictData.Type, dictData.Value)))
            .Select(dictData => new SysDictData
            {
                DictCode = dictData.Id,
                DictSort = dictData.Sort,
                DictLabel = dictData.Label,
                DictValue = dictData.Value,
                DictType = dictData.Type,
                ListClass = dictData.ListClass,
                CssClass = dictData.CssClass,
                IsDefault = dictData.Default ? SystemConstants.YES : SystemConstants.NO,
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SUPER_ADMIN_USER_ID,
                CreateTime = now
            }).ToList();
        if (dictDataRows.Count == 0)
        {
            return 0;
        }

        await fsql.Insert(dictDataRows).ExecuteAffrowsAsync(cancellationToken);
        return dictDataRows.Count;
    }

    /// <summary>写入缺失参数（幂等键：ConfigKey），返回新增行数。</summary>
    public static async Task<int> EnsureConfigsAsync(IFreeSql fsql, IReadOnlyList<ConfigSeed> seeds,
        DateTime now, CancellationToken cancellationToken)
    {
        if (seeds.Count == 0)
        {
            return 0;
        }

        var ids = seeds.Select(config => config.Id).ToArray();
        var keys = seeds.Select(config => config.Key).ToArray();
        var existingIds = await fsql.Select<SysConfig>()
            .Where(config => ids.Contains(config.ConfigId))
            .ToListAsync(config => config.ConfigId, cancellationToken);
        // 参数键语义上不区分大小写，统一按忽略大小写判定，避免不同方言下幂等结果漂移
        var existingKeys = new HashSet<string>(
            await fsql.Select<SysConfig>()
                .Where(config => keys.Contains(config.ConfigKey!))
                .ToListAsync(config => config.ConfigKey!, cancellationToken),
            StringComparer.OrdinalIgnoreCase);

        var configs = seeds
            .Where(config => !existingIds.Contains(config.Id) && !existingKeys.Contains(config.Key))
            .Select(config => new SysConfig
            {
                ConfigId = config.Id,
                ConfigName = config.Name,
                ConfigKey = config.Key,
                ConfigValue = config.Value,
                ConfigType = config.Type,
                Remark = config.Remark,
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SUPER_ADMIN_USER_ID,
                CreateTime = now
            }).ToList();
        if (configs.Count == 0)
        {
            return 0;
        }

        await fsql.Insert(configs).ExecuteAffrowsAsync(cancellationToken);
        return configs.Count;
    }
}
