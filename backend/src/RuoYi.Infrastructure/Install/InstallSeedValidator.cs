namespace RuoYi.Infrastructure.Install;

/// <summary>种子校验结果：错误会中止安装，告警仅记录日志。</summary>
public sealed record SeedValidationResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

/// <summary>种子主键段分配（冻结，新增模块按此登记；避免模块间主键冲突）。</summary>
public static class InstallSeedIdRanges
{
    /// <summary>核心菜单/按钮上界（不含）：1761400000000020000 起分配给新模块</summary>
    public const long CoreMenuEnd = 1761400000000020000L;

    /// <summary>Workflow 菜单/按钮段（Java 对齐，禁止其他模块复用）</summary>
    public const long WorkflowMenuStart = 1761400000000011500L;
    public const long WorkflowMenuEnd = 1761400000000012000L;

    /// <summary>新模块菜单起点：每个模块 1000 个</summary>
    public const long ModuleMenuStart = 1761400000000020000L;

    /// <summary>核心字典上界（不含）：核心字典类型 1761600000000000001 起、字典数据 1761601000000000001 起</summary>
    public const long CoreDictEnd = 1761602000000000000L;

    /// <summary>Workflow 字典段（2100~2151，沿用 Java 值）</summary>
    public const long WorkflowDictStart = 2000L;
    public const long WorkflowDictEnd = 2200L;

    /// <summary>新模块字典起点</summary>
    public const long ModuleDictStart = 1761602000000000000L;

    /// <summary>核心参数上界（不含）</summary>
    public const long CoreConfigEnd = 1761700000000000100L;

    /// <summary>新模块参数起点</summary>
    public const long ModuleConfigStart = 1761700000000000100L;
}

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

        // —— ID 段归属：核心/Workflow/新模块各用独立段，越界即判为配置错误 ——
        var menuRangeOwners = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (moduleName, menu) in menus)
        {
            var (from, to, registered) = ResolveMenuRange(moduleName);
            if (!registered && menuRangeOwners.TryAdd(moduleName, false))
            {
                warnings.Add($"模块 {moduleName} 未在 ID 段分配表登记，默认使用新模块段（≥ {InstallSeedIdRanges.ModuleMenuStart}）");
            }
            if (menu.Id < from || menu.Id >= to)
            {
                errors.Add($"模块 {moduleName} 的菜单 {menu.Name}（{menu.Id}）不在分配段 [{from}, {to})");
            }
        }

        foreach (var (moduleName, dictType) in bundles.SelectMany(bundle =>
                     bundle.Data.DictTypes.Select(dictType => (bundle.ModuleName, DictType: dictType))))
        {
            var (from, to) = ResolveDictRange(moduleName);
            if (dictType.Id < from || dictType.Id >= to)
            {
                errors.Add($"模块 {moduleName} 的字典类型 {dictType.Type}（{dictType.Id}）不在分配段 [{from}, {to})");
            }
        }

        foreach (var (moduleName, dictData) in bundles.SelectMany(bundle =>
                     bundle.Data.DictData.Select(dictData => (bundle.ModuleName, DictData: dictData))))
        {
            var (from, to) = ResolveDictRange(moduleName);
            if (dictData.Id < from || dictData.Id >= to)
            {
                errors.Add($"模块 {moduleName} 的字典数据 {dictData.Label}（{dictData.Id}）不在分配段 [{from}, {to})");
            }
        }

        foreach (var (moduleName, config) in bundles.SelectMany(bundle =>
                     bundle.Data.Configs.Select(config => (bundle.ModuleName, Config: config))))
        {
            var isCore = string.Equals(moduleName, InstallSeedCatalog.CoreModuleName, StringComparison.OrdinalIgnoreCase);
            if (isCore ? config.Id >= InstallSeedIdRanges.CoreConfigEnd : config.Id < InstallSeedIdRanges.ModuleConfigStart)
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

    /// <summary>菜单 ID 段：核心 &lt; 2.0xxx；Workflow 使用 Java 对齐段；其他模块使用新模块段。</summary>
    private static (long From, long To, bool Registered) ResolveMenuRange(string moduleName)
    {
        if (string.Equals(moduleName, InstallSeedCatalog.CoreModuleName, StringComparison.OrdinalIgnoreCase))
        {
            return (0, InstallSeedIdRanges.CoreMenuEnd, true);
        }
        if (string.Equals(moduleName, "Workflow", StringComparison.OrdinalIgnoreCase))
        {
            return (InstallSeedIdRanges.WorkflowMenuStart, InstallSeedIdRanges.WorkflowMenuEnd, true);
        }
        return (InstallSeedIdRanges.ModuleMenuStart, long.MaxValue, false);
    }

    /// <summary>字典 ID 段：核心 &lt; 2.0xxx；Workflow 沿用 2100~2151；其他模块使用新模块段。</summary>
    private static (long From, long To) ResolveDictRange(string moduleName)
    {
        if (string.Equals(moduleName, InstallSeedCatalog.CoreModuleName, StringComparison.OrdinalIgnoreCase))
        {
            return (0, InstallSeedIdRanges.CoreDictEnd);
        }
        if (string.Equals(moduleName, "Workflow", StringComparison.OrdinalIgnoreCase))
        {
            return (InstallSeedIdRanges.WorkflowDictStart, InstallSeedIdRanges.WorkflowDictEnd);
        }
        return (InstallSeedIdRanges.ModuleDictStart, long.MaxValue);
    }
}
