using System.Reflection;

namespace MudAdmin.Seeding;

/// <summary>
/// 种子目录：统一组装“核心 + 已启用模块”的声明式种子，供安装、同步、自检与对账工具共用。
/// 模块是否启用只看程序集清单（精确匹配 <c>MudAdmin.Modules.{ModuleName}</c>），核心不感知模块业务。
/// </summary>
public static class InstallSeedCatalog
{
    /// <summary>核心种子包的模块名</summary>
    public const string CoreModuleName = "Core";

    /// <summary>核心种子版本（安装数据版本）</summary>
    public static string CoreSeedVersion => InstallSeedData.SeedVersion;

    /// <summary>“系统管理”一级目录菜单 ID（模块菜单挂载到核心目录时使用，禁止写裸数字）</summary>
    public const long SystemDirMenuId = InstallSeedData.SystemDirId;

    /// <summary>“系统监控”一级目录菜单 ID</summary>
    public const long MonitorDirMenuId = InstallSeedData.MonitorDirId;

    /// <summary>“系统工具”一级目录菜单 ID</summary>
    public const long ToolDirMenuId = InstallSeedData.ToolDirId;

    /// <summary>“本部门及以下”演示角色 ID（安装默认授权全量菜单）</summary>
    public const long DeptScopeRoleId = InstallSeedData.DeptScopeRoleId;

    /// <summary>“仅本人”演示角色 ID（安装默认授权模块声明的自助菜单）</summary>
    public const long SelfScopeRoleId = InstallSeedData.SelfScopeRoleId;

    /// <summary>
    /// 演示数据：示例请假流程使用的单据规则编码（与 Workflow 的 <c>TestLeaveCodes.LeaveApplyRuleCode</c> 一致）。
    /// 规则随演示包写入，安装未勾选演示数据时不存在。
    /// </summary>
    public const string DemoLeaveBillRuleCode = "LEAVE_APPLY";

    /// <summary>核心声明式种子（菜单/字典/参数；核心没有模块自助菜单范围）。</summary>
    public static ModuleSeedData CoreSeedData => new(
        InstallSeedData.Menus,
        InstallSeedData.DictTypes,
        InstallSeedData.DictData,
        InstallSeedData.Configs,
        Array.Empty<long>());

    /// <summary>
    /// 模块是否启用：按 <c>MudAdmin.Modules.{ModuleName}</c> 程序集族匹配
    /// （模块三拆后为 <c>.Core</c> / <c>.Api</c> / <c>.Jobs</c>，任一存在即视为启用），避免相近名称误判。
    /// </summary>
    public static bool IsModuleEnabled(string moduleName, IEnumerable<Assembly> moduleAssemblies)
    {
        var expected = $"MudAdmin.Modules.{moduleName}";
        return moduleAssemblies.Any(assembly =>
            ModuleFamily(assembly.GetName().Name!).Equals(expected, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>取模块根名（去掉三拆后缀 <c>.Core</c> / <c>.Api</c> / <c>.Jobs</c>）。</summary>
    internal static string ModuleFamily(string assemblyName)
    {
        foreach (var suffix in new[] {".Core", ".Api", ".Jobs"})
        {
            if (assemblyName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return assemblyName[..^suffix.Length];
            }
        }

        return assemblyName;
    }

    /// <summary>收集核心与已启用模块的种子包（核心在前，模块按 Order 升序）。</summary>
    public static IReadOnlyList<SeedBundle> BuildBundles(IEnumerable<IInstallSeedContributor> contributors,
        IEnumerable<Assembly> moduleAssemblies)
    {
        var assemblies = moduleAssemblies as IReadOnlyCollection<Assembly> ?? moduleAssemblies.ToList();
        var bundles = new List<SeedBundle> { new(CoreModuleName, CoreSeedData) };
        bundles.AddRange(contributors
            .Where(contributor => IsModuleEnabled(contributor.ModuleName, assemblies))
            .OrderBy(contributor => contributor.Order)
            .Select(contributor => new SeedBundle(contributor.ModuleName, contributor.GetSeedData(), contributor.IdRange)));
        return bundles;
    }

    /// <summary>从程序集加载种子贡献者（供只读对账/冒烟工具在不启动宿主时使用）。</summary>
    public static IReadOnlyList<IInstallSeedContributor> LoadContributors(IEnumerable<Assembly> assemblies)
        => assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, IsInterface: false }
                           && typeof(IInstallSeedContributor).IsAssignableFrom(type))
            .Select(CreateContributor)
            .Where(contributor => contributor is not null)
            .OrderBy(contributor => contributor.GetType().FullName, StringComparer.Ordinal)
            .Select(contributor => contributor!)
            .ToList();

    /// <summary>
    /// 激活贡献者：优先无参构造；仅有 <see cref="TimeProvider"/> 依赖时用系统时钟兜底，
    /// 让声明式种子的对账工具不必启动宿主 DI（宿主内仍由 DI 选择带参构造）。
    /// </summary>
    private static IInstallSeedContributor? CreateContributor(Type type)
    {
        var parameterless = type.GetConstructor(Type.EmptyTypes);
        if (parameterless is not null)
        {
            return (IInstallSeedContributor)parameterless.Invoke(null);
        }

        var timeProviderOnly = type.GetConstructor([typeof(TimeProvider)]);
        if (timeProviderOnly is not null)
        {
            return (IInstallSeedContributor)timeProviderOnly.Invoke([TimeProvider.System]);
        }

        return null;
    }
}
