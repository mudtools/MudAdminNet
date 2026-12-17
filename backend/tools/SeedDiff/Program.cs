using System.Reflection;
using System.Text.Json;

using FreeSql;

using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

// 只读对账工具：对比“代码声明的种子”与目标库现状，不写库、不建表。
// 用法：
//   dotnet run --project tools/SeedDiff -- --provider mysql --connection "<连接串>" \
//       [--module-assembly <MudAdmin.Modules.Workflow.dll 路径>]... [--json <输出路径>]
// 退出码：0 一致；1 存在差异；2 参数或连接错误。

var options = CliOptions.Parse(args);
if (options is null)
{
    CliOptions.PrintUsage();
    return 2;
}

try
{
    using var fsql = new FreeSqlBuilder()
        .UseConnectionString(options.DataType, options.ConnectionString)
        .UseAutoSyncStructure(false)
        .Build();
    fsql.ConfigureEntityMappings(typeof(FreeSqlEntityMappings).Assembly, options.Assemblies.ToArray());

    var contributors = InstallSeedCatalog.LoadContributors(options.Assemblies);
    var bundles = InstallSeedCatalog.BuildBundles(contributors, options.Assemblies);
    var versions = contributors.ToDictionary(contributor => contributor.ModuleName,
        contributor => contributor.SeedVersion, StringComparer.OrdinalIgnoreCase);
    versions[InstallSeedCatalog.CoreModuleName] = InstallSeedCatalog.CoreSeedVersion;
    var report = await DiffAsync(fsql, bundles, versions);

    Print(report);
    if (options.JsonPath is not null)
    {
        await File.WriteAllTextAsync(options.JsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        }));
        Console.WriteLine($"差异报告已写入 {options.JsonPath}");
    }

    return report.InSync ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"对账失败：{ex.Message}");
    Console.Error.WriteLine("请确认数据库已安装、连接串可访问，且已传入模块程序集路径。");
    return 2;
}

static async Task<SeedDiffReport> DiffAsync(IFreeSql fsql, IReadOnlyList<SeedBundle> bundles,
    IReadOnlyDictionary<string, string> versions)
{
    var cancellationToken = CancellationToken.None;
    var menuIds = bundles.SelectMany(bundle => bundle.Data.Menus).Select(menu => menu.Id).Distinct().ToList();
    var existingMenuIds = await fsql.Select<SysMenu>()
        .Where(menu => menuIds.Contains(menu.MenuId))
        .ToListAsync(menu => menu.MenuId, cancellationToken);

    var dictTypes = bundles.SelectMany(bundle => bundle.Data.DictTypes).ToList();
    var dictTypeIds = dictTypes.Select(dictType => dictType.Id).ToList();
    var dictTypeNames = dictTypes.Select(dictType => dictType.Type).ToList();
    var existingDictTypeIds = await fsql.Select<SysDictType>()
        .Where(dictType => dictTypeIds.Contains(dictType.DictId))
        .ToListAsync(dictType => dictType.DictId, cancellationToken);
    var existingDictTypeNames = await fsql.Select<SysDictType>()
        .Where(dictType => dictTypeNames.Contains(dictType.DictType!))
        .ToListAsync(dictType => dictType.DictType!, cancellationToken);

    var dictData = bundles.SelectMany(bundle => bundle.Data.DictData).ToList();
    var dictDataIds = dictData.Select(item => item.Id).ToList();
    var existingDictDataIds = await fsql.Select<SysDictData>()
        .Where(item => dictDataIds.Contains(item.DictCode))
        .ToListAsync(item => item.DictCode, cancellationToken);

    var configs = bundles.SelectMany(bundle => bundle.Data.Configs).ToList();
    var configIds = configs.Select(config => config.Id).ToList();
    var configKeys = configs.Select(config => config.Key).ToList();
    var existingConfigIds = await fsql.Select<SysConfig>()
        .Where(config => configIds.Contains(config.ConfigId))
        .ToListAsync(config => config.ConfigId, cancellationToken);
    var existingConfigKeys = await fsql.Select<SysConfig>()
        .Where(config => configKeys.Contains(config.ConfigKey!))
        .ToListAsync(config => config.ConfigKey!, cancellationToken);

    var registry = await fsql.Select<SysModuleSeed>().ToListAsync(cancellationToken);

    var missingMenus = menuIds.Except(existingMenuIds).Count();
    var missingDictTypes = dictTypes.Count(dictType =>
        !existingDictTypeIds.Contains(dictType.Id) && !existingDictTypeNames.Contains(dictType.Type));
    var missingDictData = dictData.Count(item => !existingDictDataIds.Contains(item.Id));
    var missingConfigs = configs.Count(config =>
        !existingConfigIds.Contains(config.Id) && !existingConfigKeys.Contains(config.Key));

    var registryIssues = new List<string>();
    foreach (var bundle in bundles)
    {
        var version = versions.GetValueOrDefault(bundle.ModuleName, InstallSeedCatalog.CoreSeedVersion);
        var row = registry.FirstOrDefault(item =>
            string.Equals(item.ModuleName, bundle.ModuleName, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            registryIssues.Add($"{bundle.ModuleName}：未登记");
        }
        else if (row.SeedVersion != version)
        {
            registryIssues.Add($"{bundle.ModuleName}：登记版本 {row.SeedVersion}");
        }
    }

    return new SeedDiffReport(
        DateTimeOffset.Now,
        bundles.Count,
        missingMenus,
        missingDictTypes,
        missingDictData,
        missingConfigs,
        registryIssues,
        missingMenus == 0 && missingDictTypes == 0 && missingDictData == 0 && missingConfigs == 0 && registryIssues.Count == 0);
}

static void Print(SeedDiffReport report)
{
    Console.WriteLine($"对账时间：{report.CheckedAt:yyyy-MM-dd HH:mm:ss}");
    Console.WriteLine($"种子包：{report.BundleCount} 个");
    Console.WriteLine($"缺失菜单：{report.MissingMenus}");
    Console.WriteLine($"缺失字典类型：{report.MissingDictTypes}");
    Console.WriteLine($"缺失字典数据：{report.MissingDictData}");
    Console.WriteLine($"缺失参数：{report.MissingConfigs}");
    if (report.RegistryIssues.Count > 0)
    {
        Console.WriteLine("模块登记异常：");
        foreach (var issue in report.RegistryIssues)
        {
            Console.WriteLine($"  - {issue}");
        }
    }

    Console.WriteLine(report.InSync ? "结论：与代码声明一致" : "结论：存在差异（只读模式，未修改数据库）");
}

internal sealed record SeedDiffReport(
    DateTimeOffset CheckedAt,
    int BundleCount,
    int MissingMenus,
    int MissingDictTypes,
    int MissingDictData,
    int MissingConfigs,
    IReadOnlyList<string> RegistryIssues,
    bool InSync);

internal sealed record CliOptions(DataType DataType, string ConnectionString, IReadOnlyList<Assembly> Assemblies, string? JsonPath)
{
    public static CliOptions? Parse(string[] args)
    {
        var provider = "mysql";
        string? connection = null;
        var assemblies = new List<Assembly>();
        string? jsonPath = null;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--provider" when index + 1 < args.Length:
                    provider = args[++index];
                    break;
                case "--connection" when index + 1 < args.Length:
                    connection = args[++index];
                    break;
                case "--module-assembly" when index + 1 < args.Length:
                    assemblies.Add(Assembly.LoadFrom(Path.GetFullPath(args[++index])));
                    break;
                case "--json" when index + 1 < args.Length:
                    jsonPath = args[++index];
                    break;
                default:
                    return null;
            }
        }

        var dataType = provider.ToLowerInvariant() switch
        {
            "mysql" => DataType.MySql,
            "sqlserver" => DataType.SqlServer,
            "postgresql" => DataType.PostgreSQL,
            "oracle" => DataType.Oracle,
            "sqlite" => DataType.Sqlite,
            _ => (DataType?)null
        };
        return dataType is null || string.IsNullOrWhiteSpace(connection)
            ? null
            : new CliOptions(dataType.Value, connection, assemblies, jsonPath);
    }

    public static void PrintUsage()
    {
        Console.WriteLine("用法：SeedDiff --provider <mysql|sqlserver|postgresql|oracle|sqlite> --connection <连接串>");
        Console.WriteLine("              [--module-assembly <模块程序集路径>]... [--json <报告路径>]");
        Console.WriteLine("工具只读：不会建表、插入或更新任何数据。");
    }
}
