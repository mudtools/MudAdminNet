using MudAdmin.Infrastructure.Abstractions.Install;

namespace MudAdmin.Infrastructure.Install;

/// <summary>种子校验结果：错误会中止安装，告警仅记录日志。</summary>
public sealed record SeedValidationResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// 安装种子校验：在落库前对核心与各模块声明的数据做全局一致性检查，
/// 避免主键冲突、父级缺失、字典值重复与参数键覆盖。
/// </summary>
public static class InstallSeedValidator
{
    public static SeedValidationResult Validate(IReadOnlyList<SeedBundle> bundles)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        var menus = bundles
            .SelectMany(bundle => bundle.Data.Menus.Select(menu => (bundle.ModuleName, Menu: menu)))
            .ToList();
        var menuIds = new HashSet<long>();
        var menuOwners = new Dictionary<long, string>();
        foreach (var (moduleName, menu) in menus)
        {
            if (!menuIds.Add(menu.Id))
            {
                errors.Add($"菜单 ID {menu.Id} 在模块 {menuOwners[menu.Id]} 与 {moduleName} 中重复");
                continue;
            }
            menuOwners[menu.Id] = moduleName;
        }

        foreach (var (moduleName, menu) in menus)
        {
            if (menu.ParentId != 0 && !menuIds.Contains(menu.ParentId))
            {
                errors.Add($"模块 {moduleName} 的菜单 {menu.Name}（{menu.Id}）父级 {menu.ParentId} 不存在");
            }

            if (menu.Type == "F")
            {
                continue;
            }

            if (menu.Domain is not (MenuSeed.AdminDomain or MenuSeed.BizDomain))
            {
                errors.Add($"模块 {moduleName} 的菜单 {menu.Name}（{menu.Id}）域 {menu.Domain} 非法");
            }
            if (menu.BusinessAppId is { } appId && (appId <= 0 || menu.Domain != MenuSeed.BizDomain))
            {
                errors.Add($"模块 {moduleName} 的菜单 {menu.Name}（{menu.Id}）只能以业务域挂载到有效业务应用");
            }
            if (menu.Mobile && menu.Domain != MenuSeed.BizDomain)
            {
                errors.Add($"模块 {moduleName} 的菜单 {menu.Name}（{menu.Id}）为移动端菜单但不是业务域");
            }
        }

        var dictTypeIds = new HashSet<long>();
        var dictTypeOwners = new Dictionary<long, string>();
        var dictTypeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dictTypeNameOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (moduleName, dictType) in bundles.SelectMany(bundle =>
                     bundle.Data.DictTypes.Select(dictType => (bundle.ModuleName, DictType: dictType))))
        {
            if (!dictTypeIds.Add(dictType.Id))
            {
                errors.Add($"字典类型 ID {dictType.Id} 在模块 {dictTypeOwners[dictType.Id]} 与 {moduleName} 中重复");
            }
            else
            {
                dictTypeOwners[dictType.Id] = moduleName;
            }

            if (!dictTypeNames.Add(dictType.Type))
            {
                errors.Add($"字典类型 {dictType.Type} 在模块 {dictTypeNameOwners[dictType.Type]} 与 {moduleName} 中重复");
            }
            else
            {
                dictTypeNameOwners[dictType.Type] = moduleName;
            }
        }

        var dictValues = new HashSet<(string Type, string Value)>();
        foreach (var (moduleName, dictData) in bundles.SelectMany(bundle =>
                     bundle.Data.DictData.Select(dictData => (bundle.ModuleName, DictData: dictData))))
        {
            if (!dictTypeNames.Contains(dictData.Type))
            {
                errors.Add($"模块 {moduleName} 的字典数据 {dictData.Label} 引用了未声明的字典类型 {dictData.Type}");
            }

            if (!dictValues.Add((dictData.Type, dictData.Value)))
            {
                errors.Add($"字典 {dictData.Type} 的值 {dictData.Value} 在模块 {moduleName} 中重复");
            }
        }

        var configKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (moduleName, config) in bundles.SelectMany(bundle =>
                     bundle.Data.Configs.Select(config => (bundle.ModuleName, Config: config))))
        {
            if (!configKeys.Add(config.Key))
            {
                errors.Add($"参数键 {config.Key} 在模块 {moduleName} 中重复");
            }
        }

        // —— ID 段归属：核心用核心段，模块用自己声明的段（未声明则用新模块段并告警） ——
        var ranges = bundles.ToDictionary(bundle => bundle.ModuleName,
            ResolveRanges, StringComparer.OrdinalIgnoreCase);
        var unregistered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bundle in bundles)
        {
            if (!ranges[bundle.ModuleName].Registered)
            {
                unregistered.Add(bundle.ModuleName);
            }
        }
        foreach (var moduleName in unregistered)
        {
            warnings.Add($"模块 {moduleName} 未在 ID 段分配表登记，默认使用新模块段（≥ {InstallSeedIdRanges.ModuleMenuStart}）");
        }

        foreach (var (moduleName, menu) in menus)
        {
            var range = ranges[moduleName].Menu;
            if (menu.Id < range.From || menu.Id >= range.To)
            {
                errors.Add($"模块 {moduleName} 的菜单 {menu.Name}（{menu.Id}）不在分配段 [{range.From}, {range.To})");
            }
        }

        foreach (var (moduleName, dictType) in bundles.SelectMany(bundle =>
                     bundle.Data.DictTypes.Select(dictType => (bundle.ModuleName, DictType: dictType))))
        {
            var range = ranges[moduleName].Dict;
            if (dictType.Id < range.From || dictType.Id >= range.To)
            {
                errors.Add($"模块 {moduleName} 的字典类型 {dictType.Type}（{dictType.Id}）不在分配段 [{range.From}, {range.To})");
            }
        }

        foreach (var (moduleName, dictData) in bundles.SelectMany(bundle =>
                     bundle.Data.DictData.Select(dictData => (bundle.ModuleName, DictData: dictData))))
        {
            var range = ranges[moduleName].Dict;
            if (dictData.Id < range.From || dictData.Id >= range.To)
            {
                errors.Add($"模块 {moduleName} 的字典数据 {dictData.Label}（{dictData.Id}）不在分配段 [{range.From}, {range.To})");
            }
        }

        foreach (var (moduleName, config) in bundles.SelectMany(bundle =>
                     bundle.Data.Configs.Select(config => (bundle.ModuleName, Config: config))))
        {
            if (ranges[moduleName].IsCore)
            {
                if (config.Id >= InstallSeedIdRanges.CoreConfigEnd)
                {
                    errors.Add($"模块 {moduleName} 的参数 {config.Key}（{config.Id}）不在分配段");
                }
            }
            else if (config.Id < InstallSeedIdRanges.ModuleConfigStart)
            {
                errors.Add($"模块 {moduleName} 的参数 {config.Key}（{config.Id}）不在分配段");
            }
        }

        // —— 跨模块权限串：多入口共享权限码合法，但跨模块复用通常是复制粘贴错误 ——
        var permOwners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (moduleName, menu) in menus.Where(item => !string.IsNullOrWhiteSpace(item.Menu.Perms)))
        {
            if (!permOwners.TryGetValue(menu.Perms!, out var owners))
            {
                owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                permOwners[menu.Perms!] = owners;
            }
            owners.Add(moduleName);
        }
        foreach (var (perms, owners) in permOwners.Where(pair => pair.Value.Count > 1))
        {
            warnings.Add($"权限码 {perms} 被多个模块共同声明：{string.Join("、", owners)}，请确认是否为有意共享");
        }

        foreach (var bundle in bundles)
        {
            foreach (var menuId in bundle.Data.SelfServiceMenuIds.Where(menuId => !menuIds.Contains(menuId)))
            {
                errors.Add($"模块 {bundle.ModuleName} 声明的自助菜单 {menuId} 不存在");
            }

            var duplicateButtonPerms = bundle.Data.Menus
                .Where(menu => menu.Type == "F" && !string.IsNullOrWhiteSpace(menu.Perms))
                .GroupBy(menu => (menu.ParentId, Perms: menu.Perms!))
                .Where(group => group.Count() > 1);
            foreach (var group in duplicateButtonPerms)
            {
                warnings.Add($"模块 {bundle.ModuleName} 在菜单 {group.Key.ParentId} 下重复声明按钮权限 {group.Key.Perms}");
            }
        }

        return new SeedValidationResult(errors, warnings);
    }

    /// <summary>解析种子包的主键段：核心固定核心段；模块用自己声明的段，未声明则落到新模块段（未登记）。</summary>
    private static SeedRangeSet ResolveRanges(SeedBundle bundle)
    {
        if (string.Equals(bundle.ModuleName, InstallSeedCatalog.CoreModuleName, StringComparison.OrdinalIgnoreCase))
        {
            return new SeedRangeSet(
                new SeedRange(0, InstallSeedIdRanges.CoreMenuEnd),
                new SeedRange(0, InstallSeedIdRanges.CoreDictEnd),
                true,
                true);
        }

        if (bundle.IdRange is { } declared)
        {
            return new SeedRangeSet(
                new SeedRange(declared.MenuFrom, declared.MenuTo),
                new SeedRange(declared.DictFrom, declared.DictTo),
                true,
                false);
        }

        return new SeedRangeSet(
            new SeedRange(InstallSeedIdRanges.ModuleMenuStart, long.MaxValue),
            new SeedRange(InstallSeedIdRanges.ModuleDictStart, long.MaxValue),
            false,
            false);
    }

    /// <summary>主键段（左闭右开）。</summary>
    private readonly record struct SeedRange(long From, long To);

    /// <summary>单个种子包的段位解析结果。</summary>
    private readonly record struct SeedRangeSet(SeedRange Menu, SeedRange Dict, bool Registered, bool IsCore);
}
