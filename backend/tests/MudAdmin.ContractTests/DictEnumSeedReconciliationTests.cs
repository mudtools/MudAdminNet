using System.Reflection;
using System.Text.RegularExpressions;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Seeding;

namespace MudAdmin.ContractTests;

/// <summary>
/// 前端字典登记（<c>DictEnum</c>）与安装种子（核心 + 已启用模块）的对账门禁。
///
/// 方向一：前端登记的类型必须真有种子，否则 <c>getDictOptions</c> 永远空、界面只剩 loading/fallback；
/// 方向二：种子里的非演示类型必须在前端登记，否则运营改了字典前端也不生效（三处口径一致）。
/// </summary>
public sealed class DictEnumSeedReconciliationTests
{
    private static readonly Regex DictEnumEntryPattern =
        new(@"^[ \t]*[A-Z][A-Z0-9_]*:[ \t]*'([A-Za-z0-9_]+)'", RegexOptions.Multiline);

    [Fact]
    public void 前端登记的字典类型必须存在于安装种子()
    {
        var seeded = SeededDictTypes();
        var missing = ReadRegisteredDictTypes()
            .Where(type => !seeded.Contains(type))
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();

        Assert.True(missing.Length == 0,
            "以下字典类型已在前端 DictEnum 登记，但安装种子（核心 + 模块）中没有对应字典类型：\n  "
            + string.Join("\n  ", missing));
    }

    [Fact]
    public void 非演示种子字典类型必须在前端登记()
    {
        var registered = ReadRegisteredDictTypes().ToHashSet(StringComparer.Ordinal);
        var orphan = SeededDictTypes()
            .Where(type => !registered.Contains(type))
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();

        Assert.True(orphan.Length == 0,
            "以下非演示字典类型已在安装种子中声明，但前端 DictEnum 未登记：\n  "
            + string.Join("\n  ", orphan));
    }

    /// <summary>解析前端 <c>dict-enum.ts</c> 中 <c>DictEnum</c> 的全部取值。</summary>
    private static string[] ReadRegisteredDictTypes()
    {
        var file = FindDictEnumFile();
        var matches = DictEnumEntryPattern.Matches(File.ReadAllText(file));
        return matches.Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>核心 + 全部已加载模块贡献者声明的非演示字典类型。</summary>
    private static HashSet<string> SeededDictTypes()
    {
        foreach (var name in typeof(Program).Assembly.GetReferencedAssemblies()
                     .Where(name => name.Name!.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal)))
        {
            Assembly.Load(name);
        }

        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var contributors = InstallSeedCatalog.LoadContributors(assemblies);
        var types = contributors
            .SelectMany(contributor => contributor.GetSeedData().DictTypes)
            .Where(type => !type.Demo)
            .Select(type => type.Type)
            .ToList();
        types.AddRange(InstallSeedData.DictTypes.Where(type => !type.Demo).Select(type => type.Type));

        return types.ToHashSet(StringComparer.Ordinal);
    }

    private static string FindDictEnumFile()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "frontend", "packages",
                "foundation", "src", "core", "constants", "dict-enum.ts");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }

        throw new FileNotFoundException("未找到 frontend/packages/foundation/src/core/constants/dict-enum.ts");
    }
}
