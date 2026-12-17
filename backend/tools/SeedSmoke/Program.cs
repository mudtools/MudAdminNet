using System.Reflection;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.SharedKernel.Constants;

// 跨方言种子冒烟：在指定空库中建表 -> 执行两遍种子同步 -> 校验幂等（第二遍零新增）。
// 用法：
//   dotnet run --project tools/SeedSmoke -- --provider <mysql|sqlserver|postgresql|oracle|sqlite> \
//       --connection "<连接串>" [--module-assembly <MudAdmin.Modules.Workflow.dll 路径>]...
// 退出码：0 通过；1 幂等/校验失败；2 参数或连接错误。
// 注意：会建表并写入种子数据，请使用一次性测试库。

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
    fsql.CodeFirst.SyncStructure(FreeSqlEntityMappings.ConfiguredTypes.ToArray());

    EnsureRoles(fsql);
    var contributors = InstallSeedCatalog.LoadContributors(options.Assemblies);
    var synchronizer = new ModuleSeedSynchronizer(contributors,
        Options.Create(new SeedOptions { ModuleAssemblies = options.Assemblies.ToArray() }),
        NullLogger<ModuleSeedSynchronizer>.Instance);

    var first = await synchronizer.SyncAsync(fsql, new ModuleSeedSyncOptions("smoke"), CancellationToken.None);
    var second = await synchronizer.SyncAsync(fsql, new ModuleSeedSyncOptions("smoke"), CancellationToken.None);

    Print("第一遍", first);
    Print("第二遍", second);

    var idempotent = second.MenuInserted == 0
                     && second.MenuUpdated == 0
                     && second.DictTypeInserted == 0
                     && second.DictDataInserted == 0
                     && second.ConfigInserted == 0
                     && second.RoleMenuInserted == 0;
    var passed = first.Errors.Count == 0 && second.Errors.Count == 0 && idempotent;
    Console.WriteLine(passed ? "结论：种子步骤冒烟通过（幂等）" : "结论：冒烟失败，请检查上方错误与第二遍新增数");
    return passed ? 0 : 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"冒烟执行失败：{ex.Message}");
    Console.Error.WriteLine("请确认连接串可访问、账号具备建表权限，且已传入模块程序集路径。");
    return 2;
}

static void EnsureRoles(IFreeSql fsql)
{
    var roles = new[]
    {
        new SysRole
        {
            RoleId = SystemConstants.SuperAdminRoleId,
            RoleName = "超级管理员",
            RoleKey = SystemConstants.SuperAdminRoleKey,
            RoleSort = 1,
            DataScope = "1",
            Status = SystemConstants.Normal,
            DelFlag = "0"
        },
        new SysRole
        {
            RoleId = InstallSeedCatalog.DeptScopeRoleId,
            RoleName = "本部门及以下",
            RoleKey = "test1",
            RoleSort = 2,
            DataScope = "4",
            Status = SystemConstants.Normal,
            DelFlag = "0"
        },
        new SysRole
        {
            RoleId = InstallSeedCatalog.SelfScopeRoleId,
            RoleName = "仅本人",
            RoleKey = "test2",
            RoleSort = 3,
            DataScope = "5",
            Status = SystemConstants.Normal,
            DelFlag = "0"
        }
    };
    foreach (var role in roles)
    {
        if (!fsql.Select<SysRole>().Where(item => item.RoleId == role.RoleId).Any())
        {
            fsql.Insert(role).ExecuteAffrows();
        }
    }
}

static void Print(string stage, ModuleSeedSyncResult result)
{
    Console.WriteLine($"{stage}：模块 {result.Modules.Count} 个，新增菜单 {result.MenuInserted}、"
                      + $"更新菜单 {result.MenuUpdated}、"
                      + $"字典类型 {result.DictTypeInserted}、字典数据 {result.DictDataInserted}、"
                      + $"参数 {result.ConfigInserted}、授权 {result.RoleMenuInserted}，耗时 {result.ElapsedMs} ms");
    foreach (var error in result.Errors)
    {
        Console.WriteLine($"  错误：{error}");
    }
    foreach (var module in result.Modules.Where(module => !string.IsNullOrWhiteSpace(module.Message)))
    {
        Console.WriteLine($"  {module.ModuleName}：{module.Message}");
    }
}

internal sealed record CliOptions(DataType DataType, string ConnectionString, IReadOnlyList<Assembly> Assemblies)
{
    public static CliOptions? Parse(string[] args)
    {
        var provider = "mysql";
        string? connection = null;
        var assemblies = new List<Assembly>();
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
            : new CliOptions(dataType.Value, connection, assemblies);
    }

    public static void PrintUsage()
    {
        Console.WriteLine("用法：SeedSmoke --provider <mysql|sqlserver|postgresql|oracle|sqlite> --connection <连接串>");
        Console.WriteLine("                [--module-assembly <模块程序集路径>]...");
        Console.WriteLine("工具会建表并写入种子数据，请使用一次性测试库。");
    }
}
