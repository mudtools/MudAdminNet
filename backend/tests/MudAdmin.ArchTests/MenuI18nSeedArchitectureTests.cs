using System.Reflection;
using System.Text.Json;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Install;
using MudAdmin.Seeding;

namespace MudAdmin.ArchTests;

/// <summary>
/// 菜单国际化门禁：种子里的 <c>I18nKey</c> 必须在前端中英文语言包中双向存在，
/// 防止后端新增菜单却漏配词条（英文界面显示 key）或语言包残留已删除菜单的孤儿词条。
/// </summary>
public sealed class MenuI18nSeedArchitectureTests
{
    [Fact]
    public void 种子菜单国际化键必须与前端语言包双向一致()
    {
        var root = FindRepositoryRoot();
        var seedKeys = CollectSeedMenuKeys();
        var zhKeys = ReadMenuKeys(root, "zh-CN");
        var enKeys = ReadMenuKeys(root, "en-US");

        Assert.True(seedKeys.Count > 0, "未采集到任何带 I18nKey 的种子菜单，请检查种子装配。");

        var missingInChinese = seedKeys.Except(zhKeys).Order(StringComparer.Ordinal).ToList();
        Assert.True(missingInChinese.Count == 0,
            "以下菜单键缺少 zh-CN 词条：\n  " + string.Join("\n  ", missingInChinese));

        var missingInEnglish = seedKeys.Except(enKeys).Order(StringComparer.Ordinal).ToList();
        Assert.True(missingInEnglish.Count == 0,
            "以下菜单键缺少 en-US 词条：\n  " + string.Join("\n  ", missingInEnglish));

        var orphanKeys = zhKeys.Except(seedKeys).Except(StaticMenuKeys)
            .Order(StringComparer.Ordinal).ToList();
        Assert.True(orphanKeys.Count == 0,
            "以下前端菜单词条没有对应种子菜单（应删除或补种子）：\n  " + string.Join("\n  ", orphanKeys));
    }

    /// <summary>前端静态路由（不来自种子）允许出现的菜单键。</summary>
    private static readonly HashSet<string> StaticMenuKeys = new(StringComparer.Ordinal)
    {
        "menu.root",
    };

    /// <summary>收集核心与已启用模块声明的全部菜单国际化键。</summary>
    private static HashSet<string> CollectSeedMenuKeys()
    {
        var assemblies = new List<Assembly>
        {
            typeof(InstallSeedCatalog).Assembly,
            typeof(Modules.DocumentLibrary.DocumentLibraryModule).Assembly,
            typeof(MudAdmin.Modules.OrgSync.Core.OrgSyncModule).Assembly,
            typeof(MudAdmin.Modules.Workflow.WorkflowModule).Assembly
        };
        var contributors = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, IsInterface: false }
                           && typeof(IInstallSeedContributor).IsAssignableFrom(type))
            .Select(CreateContributor)
            .Where(contributor => contributor is not null)
            .Select(contributor => contributor!)
            .ToList();

        return InstallSeedCatalog.BuildBundles(contributors, assemblies)
            .SelectMany(bundle => bundle.Data.Menus)
            .Select(menu => menu.I18nKey)
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => key!)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>实例化种子贡献者：优先无参构造，其次注入 <see cref="TimeProvider.System"/>。</summary>
    private static IInstallSeedContributor? CreateContributor(Type type)
    {
        var parameterless = type.GetConstructor(Type.EmptyTypes);
        if (parameterless is not null)
        {
            return (IInstallSeedContributor)parameterless.Invoke(null);
        }

        var withTimeProvider = type.GetConstructor([typeof(TimeProvider)]);
        return withTimeProvider is null
            ? null
            : (IInstallSeedContributor)withTimeProvider.Invoke([TimeProvider.System]);
    }

    /// <summary>读取前端菜单语言包并展开为 <c>menu.*</c> 扁平键集合。</summary>
    private static HashSet<string> ReadMenuKeys(string root, string locale)
    {
        var path = Path.Combine(root, "frontend", "packages", "foundation", "src", "i18n", "langs", locale,
            "menu.json");
        Assert.True(File.Exists(path), $"菜单语言包不存在：{path}");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        CollectKeys(document.RootElement, "menu", keys);
        return keys;
    }

    private static void CollectKeys(JsonElement element, string prefix, HashSet<string> keys)
    {
        foreach (var property in element.EnumerateObject())
        {
            var path = $"{prefix}.{property.Name}";
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                CollectKeys(property.Value, path, keys);
            }
            else
            {
                keys.Add(path);
            }
        }
    }

    /// <summary>从测试输出目录向上查找仓库根（含 <c>backend/MudAdmin.slnx</c>）。</summary>
    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/MudAdmin.slnx）");
    }
}
