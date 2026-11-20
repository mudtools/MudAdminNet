namespace RuoYi.Infrastructure.Install;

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
}
