using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Domain.System;
using MudAdmin.Infrastructure;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Identity.Security;
using MudAdmin.SharedKernel.Constants;

// 冒烟播种工具：SQLite 建表（与 Api 同一套 FreeSql 映射）+ 最小登录/授权数据。
// 用法：dotnet run --project tools/SmokeSeed -- <db绝对路径>
var dbPath = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "smoke.db");
if (File.Exists(dbPath))
{
    File.Delete(dbPath);
}

var configuration = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["FreeSql:Provider"] = "sqlite",
        ["FreeSql:ConnectionString"] = $"Data Source={dbPath}",
        ["Encryption:Enabled"] = "false"
    })
    .Build();

var services = new ServiceCollection();
services.AddLogging();
services.AddSingleton<IConfiguration>(configuration);
services.AddMudAdminInfrastructure(configuration, []);
await using var provider = services.BuildServiceProvider();
var fsql = provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);

// 同步全部领域实体 + 发件箱/收件箱表；无主键的值对象跳过并报告
var entityTypes = typeof(SysUser).Assembly.GetTypes()
    .Where(t => t is { IsClass: true, IsAbstract: false } && t.Namespace?.StartsWith("MudAdmin.Domain") == true)
    .Concat(typeof(FreeSqlConfigurator).Assembly.GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false }
            && (t.Namespace?.StartsWith("MudAdmin.Persistence.FreeSql.Persistence.Outbox") == true
                || t.Namespace?.StartsWith("MudAdmin.Persistence.FreeSql.Persistence.Inbox") == true)
            && t.Name.EndsWith("Entry")))
    .ToArray();
var failed = new List<string>();
foreach (var type in entityTypes)
{
    try
    {
        fsql.CodeFirst.SyncStructure(type);
    }
    catch (Exception ex)
    {
        failed.Add($"{type.Name}: {ex.Message}");
    }
}

Console.WriteLine($"表结构同步完成：成功 {entityTypes.Length - failed.Count}/{entityTypes.Length}");
foreach (var item in failed)
{
    Console.WriteLine($"  跳过 {item}");
}

var hash = new BcryptPasswordService().Hash("admin123");

fsql.Insert(new List<SysDept>
{
    new() { DeptId = 100, ParentId = 0, Ancestors = "0", DeptName = "冒烟总公司", OrderNum = 0, Status = "0" },
    new() { DeptId = 101, ParentId = 100, Ancestors = "0,100", DeptName = "研发部", OrderNum = 1, Status = "0" },
    new() { DeptId = 102, ParentId = 100, Ancestors = "0,100", DeptName = "市场部", OrderNum = 2, Status = "0" }
}).ExecuteAffrows();

fsql.Insert(new List<SysUser>
{
    new() { UserId = SystemConstants.SuperAdminUserId, UserName = "admin", NickName = "超级管理员",
        Password = hash, DeptId = 100, Status = "0" },
    new() { UserId = 200, UserName = "smoke", NickName = "冒烟用户", Password = hash, DeptId = 101, Status = "0" },
    new() { UserId = 201, UserName = "smoke2", NickName = "冒烟用户二", Password = hash, DeptId = 102, Status = "0" }
}).ExecuteAffrows();

fsql.Insert(new SysRole
{
    RoleId = 2, RoleName = "冒烟角色", RoleKey = "smoke", RoleSort = 1, DataScope = "4", Status = "0"
}).ExecuteAffrows();

fsql.Insert(new SysMenu
{
    MenuId = 1000, MenuName = "用户列表", ParentId = 0, OrderNum = 1, Path = "user",
    Component = "system/user/index", MenuType = "C", Perms = "system:user:list", Status = "0"
}).ExecuteAffrows();

fsql.Insert(new List<SysUserRole>
{
    new() { UserId = 200, RoleId = 2 },
    new() { UserId = 201, RoleId = 2 }
}).ExecuteAffrows();
fsql.Insert(new SysRoleMenu { RoleId = 2, MenuId = 1000 }).ExecuteAffrows();

fsql.Insert(new SysClient
{
    Id = 1, ClientId = "e5cd7e4891bf95d1d19206ce24a7b32e", ClientKey = "pc", ClientSecret = "secret",
    GrantType = "password", DeviceType = "pc", AccessPath = "/**", Status = "0"
}).ExecuteAffrows();

Console.WriteLine($"播种完成：{dbPath}");
Console.WriteLine("账号：admin / smoke / smoke2，密码均 admin123；smoke 角色数据范围=本部门及以下(4)");