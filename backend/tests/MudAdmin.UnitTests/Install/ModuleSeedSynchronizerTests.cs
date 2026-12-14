using System.Globalization;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Install;
using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.Install;

/// <summary>模块种子同步：只补缺、注册表、孤儿菜单治理。</summary>
public sealed class ModuleSeedSynchronizerTests : IDisposable
{
    private const long CoreMenuId = 1L;
    private const long DemoMenuId = 1761400000000020000L;
    private const long DemoDictTypeId = 1761602000000000000L;
    private const long DemoDictDataId = 1761602000000000001L;
    private const long DemoConfigId = 1761700000000000100L;

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-seed-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    /// <summary>表结构 + 三个内置角色种子模板（进程内只建一次），用例复制独立文件保持隔离。</summary>
    private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
        "module_seed_synchronizer",
        fsql =>
        {
            fsql.ConfigureCoreEntityMappings();
            fsql.CodeFirst.SyncStructure(typeof(SysMenu), typeof(SysDictType), typeof(SysDictData), typeof(SysConfig),
                typeof(SysRole), typeof(SysRoleMenu), typeof(SysModuleSeed));

            var now = DateTime.UtcNow;
            fsql.Insert(new SysRole
            {
                RoleId = SystemConstants.SuperAdminRoleId,
                RoleName = "超级管理员",
                RoleKey = SystemConstants.SuperAdminRoleKey,
                RoleSort = 1,
                DataScope = "1",
                Status = SystemConstants.Normal,
                DelFlag = "0",
                CreateTime = now
            }).ExecuteAffrows();
            fsql.Insert(new SysRole
            {
                RoleId = InstallSeedData.DeptScopeRoleId,
                RoleName = "本部门及以下",
                RoleKey = "dept_scope",
                RoleSort = 2,
                DataScope = "4",
                Status = SystemConstants.Normal,
                DelFlag = "0",
                CreateTime = now
            }).ExecuteAffrows();
            fsql.Insert(new SysRole
            {
                RoleId = InstallSeedData.SelfScopeRoleId,
                RoleName = "仅本人",
                RoleKey = "self_scope",
                RoleSort = 3,
                DataScope = "5",
                Status = SystemConstants.Normal,
                DelFlag = "0",
                CreateTime = now
            }).ExecuteAffrows();
        }));

    public ModuleSeedSynchronizerTests()
    {
        File.Copy(SchemaTemplatePath.Value, _databasePath, overwrite: true);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
    }

    [Fact]
    public async Task 同步_只补缺且重复执行幂等()
    {
        var synchronizer = CreateSynchronizer();
        var bundles = BuildBundles(includeDemo: true);

        var first = await synchronizer.SyncAsync(_fsql, bundles, new ModuleSeedSyncOptions("test"), CancellationToken.None);
        var second = await synchronizer.SyncAsync(_fsql, bundles, new ModuleSeedSyncOptions("test"), CancellationToken.None);

        Assert.Empty(first.Errors);
        Assert.Equal(2, first.MenuInserted);
        Assert.Equal(3, first.DictTypeInserted + first.DictDataInserted + first.ConfigInserted);
        Assert.Equal(0, second.MenuInserted);
        Assert.Equal(0, second.MenuUpdated);
        Assert.Equal(0, second.DictTypeInserted);
        Assert.Equal(0, second.DictDataInserted);
        Assert.Equal(0, second.ConfigInserted);
        Assert.Equal(0, second.RoleMenuInserted);

        var registry = await _fsql.Select<SysModuleSeed>().ToListAsync();
        Assert.Equal(2, registry.Count);
        Assert.Contains(registry, row => row.ModuleName == "Core");
        Assert.Contains(registry, row => row.ModuleName == "Demo");

        // 仅本人角色只拿到模块声明的自助菜单
        var selfScopeMenus = await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.SelfScopeRoleId)
            .ToListAsync(roleMenu => roleMenu.MenuId);
        Assert.Equal(new[] { DemoMenuId }, selfScopeMenus);
    }

    [Fact]
    public async Task 同步_已存在菜单按种子对账且保留权限与状态()
    {
        var synchronizer = CreateSynchronizer();
        await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        await _fsql.Update<SysMenu>()
            .Set(menu => menu.MenuName, "旧名称")
            .Set(menu => menu.ParentId, 99L)
            .Set(menu => menu.OrderNum, 99)
            .Set(menu => menu.Icon, "old-icon")
            .Set(menu => menu.Perms, "custom:perm")
            .Set(menu => menu.Status, "1")
            .Where(menu => menu.MenuId == DemoMenuId)
            .ExecuteAffrowsAsync();
        await _fsql.Insert(new SysMenu
        {
            MenuId = 999L,
            ParentId = 0,
            MenuName = "用户自建菜单",
            OrderNum = 9,
            MenuType = "C",
            Path = "custom",
            Component = "custom/index",
            IsFrame = SystemConstants.No,
            IsCache = SystemConstants.No,
            Visible = "0",
            Status = SystemConstants.Normal,
            Perms = "custom:list",
            Icon = "#",
            CreateDept = InstallSeedData.RootDeptId,
            CreateBy = SystemConstants.SuperAdminUserId,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();

        var result = await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        var menu = await _fsql.Select<SysMenu>().Where(item => item.MenuId == DemoMenuId).FirstAsync();
        Assert.NotNull(menu);
        Assert.Equal("演示模块", menu.MenuName);
        Assert.Equal(0, menu.ParentId);
        Assert.Equal(3, menu.OrderNum);
        Assert.Equal("#", menu.Icon);
        // 权限码与停用状态不参与对账，避免契约漂移与模块治理被覆盖
        Assert.Equal("custom:perm", menu.Perms);
        Assert.Equal("1", menu.Status);
        Assert.Equal(1, result.MenuUpdated);
        Assert.Equal(0, result.MenuInserted);

        var custom = await _fsql.Select<SysMenu>().Where(item => item.MenuId == 999L).FirstAsync();
        Assert.NotNull(custom);
        Assert.Equal("用户自建菜单", custom.MenuName);
        Assert.Equal("custom", custom.Path);

        var third = await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        Assert.Equal(0, third.MenuUpdated);
    }

    [Fact]
    public async Task 同步_模块裁剪后停用菜单而不删除()
    {
        var synchronizer = CreateSynchronizer();
        await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        var result = await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: false),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        Assert.Contains("Demo", result.DisabledModules);
        Assert.Contains(result.Warnings, warning => warning.Contains("已停用"));
        var menu = await _fsql.Select<SysMenu>().Where(item => item.MenuId == DemoMenuId).FirstAsync();
        Assert.NotNull(menu);
        Assert.Equal("1", menu.Status);
    }

    [Fact]
    public async Task 同步_模块重新启用后应恢复被停用的菜单()
    {
        var synchronizer = CreateSynchronizer();
        await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: false),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        Assert.Equal("1", (await _fsql.Select<SysMenu>().Where(item => item.MenuId == DemoMenuId).FirstAsync())!.Status);
        Assert.True((await _fsql.Select<SysModuleSeed>().Where(row => row.ModuleName == "Demo").FirstAsync())!.Disabled);

        var result = await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        Assert.Contains(result.Warnings, warning => warning.Contains("重新启用"));
        Assert.Equal("0", (await _fsql.Select<SysMenu>().Where(item => item.MenuId == DemoMenuId).FirstAsync())!.Status);
        Assert.False((await _fsql.Select<SysModuleSeed>().Where(row => row.ModuleName == "Demo").FirstAsync())!.Disabled);
    }

    [Fact]
    public async Task 同步_未启用模块的菜单停用标记应幂等()
    {
        var synchronizer = CreateSynchronizer();
        await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        var first = await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: false),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        var second = await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: false),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        Assert.Contains("Demo", first.DisabledModules);
        // 第二遍菜单已停止可停用，不重复上报，也不重复改状态
        Assert.DoesNotContain("Demo", second.DisabledModules);
        Assert.True((await _fsql.Select<SysModuleSeed>().Where(row => row.ModuleName == "Demo").FirstAsync())!.Disabled);
    }

    [Fact]
    public async Task 同步_模块自有表失败只影响该模块的应用状态()
    {
        var synchronizer = CreateSynchronizer(new FakeContributor("Demo", fail: true),
            new FakeContributor("Core", message: "核心自有表已就绪"));
        var result = await synchronizer.SyncAsync(_fsql, BuildBundles(includeDemo: true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        Assert.NotEmpty(result.Errors);
        Assert.False(result.Modules.Single(module => module.ModuleName == "Demo").Applied);
        Assert.True(result.Modules.Single(module => module.ModuleName == "Core").Applied);
        Assert.Equal("核心自有表已就绪", result.Modules.Single(module => module.ModuleName == "Core").Message);
    }

    [Fact]
    public async Task 同步_校验失败时不落库()
    {
        var invalid = new SeedBundle("Demo", new ModuleSeedData(
            [new MenuSeed(1, 0, "越界菜单", 1, "C", "bad", "bad/index", "bad:list", "#")], [], [], [], []));

        var result = await CreateSynchronizer().SyncAsync(_fsql, [invalid],
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        Assert.NotEmpty(result.Errors);
        Assert.Equal(0, result.MenuInserted);
        Assert.Equal(0, await _fsql.Select<SysMenu>().CountAsync());
    }

    [Fact]
    public async Task 同步_菜单结构往返调整后可按种子回迁且不动权限与状态()
    {
        const long rootId = 1761400000000020100L;
        const long groupId = 1761400000000020110L;
        const long leafId = 1761400000000020120L;
        var synchronizer = CreateSynchronizer();

        var first = await synchronizer.SyncAsync(_fsql, RoundTripBundles(true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        Assert.Empty(first.Errors);
        Assert.Equal(3, first.MenuInserted);
        Assert.Equal(0, first.MenuUpdated);

        // 用户改过的权限码与停用状态不参与对账，往返调整结构时也不能被覆盖
        await _fsql.Update<SysMenu>()
            .Set(menu => menu.Perms, "custom:perm")
            .Set(menu => menu.Status, "1")
            .Where(menu => menu.MenuId == leafId)
            .ExecuteAffrowsAsync();

        var rolledBack = await synchronizer.SyncAsync(_fsql, RoundTripBundles(false),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        Assert.Equal(1, rolledBack.MenuUpdated);
        Assert.Equal(0, rolledBack.MenuInserted);
        Assert.Equal(rootId, (await _fsql.Select<SysMenu>().Where(menu => menu.MenuId == leafId).FirstAsync())!.ParentId);
        // 分组目录不随旧结构声明，但保留而不删除
        Assert.NotNull(await _fsql.Select<SysMenu>().Where(menu => menu.MenuId == groupId).FirstAsync());

        var restored = await synchronizer.SyncAsync(_fsql, RoundTripBundles(true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        Assert.Equal(1, restored.MenuUpdated);
        Assert.Equal(0, restored.MenuInserted);
        var leaf = await _fsql.Select<SysMenu>().Where(menu => menu.MenuId == leafId).FirstAsync();
        Assert.NotNull(leaf);
        Assert.Equal(groupId, leaf.ParentId);
        Assert.Equal("custom:perm", leaf.Perms);
        Assert.Equal("1", leaf.Status);
        Assert.Equal(3, await _fsql.Select<SysMenu>().CountAsync());

        var idempotent = await synchronizer.SyncAsync(_fsql, RoundTripBundles(true),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);
        Assert.Equal(0, idempotent.MenuUpdated);
        Assert.Equal(0, idempotent.MenuInserted);
        Assert.Equal(3, (await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == SystemConstants.SuperAdminRoleId)
            .CountAsync()));
    }

    private static List<SeedBundle> RoundTripBundles(bool grouped) => grouped
        ?
        [
            new SeedBundle("RoundTrip", new ModuleSeedData(
                [
                    new MenuSeed(1761400000000020100L, 0, "往返根目录", 1, "M", "roundtrip", null, null, "lucide:refresh-cw"),
                    new MenuSeed(1761400000000020110L, 1761400000000020100L, "分组目录", 1, "M", "group", null, null, "lucide:folder"),
                    new MenuSeed(1761400000000020120L, 1761400000000020110L, "叶子菜单", 1, "C", "leaf", "roundtrip/leaf/index", "roundtrip:leaf:list", "#")
                ],
                [], [], [], []))
        ]
        :
        [
            new SeedBundle("RoundTrip", new ModuleSeedData(
                [
                    new MenuSeed(1761400000000020100L, 0, "往返根目录", 1, "M", "roundtrip", null, null, "lucide:refresh-cw"),
                    new MenuSeed(1761400000000020120L, 1761400000000020100L, "叶子菜单", 1, "C", "leaf", "roundtrip/leaf/index", "roundtrip:leaf:list", "#")
                ],
                [], [], [], []))
        ];

    private static ModuleSeedSynchronizer CreateSynchronizer(params IInstallSeedContributor[] contributors)
        => new(contributors, Options.Create(new SeedOptions()),
            NullLogger<ModuleSeedSynchronizer>.Instance);

    /// <summary>模块自有表种子替身：可模拟失败与摘要消息。</summary>
    private sealed class FakeContributor(string moduleName, string? message = null, bool fail = false)
        : IInstallSeedContributor
    {
        public string ModuleName => moduleName;

        public int Order => 10;

        public ModuleSeedData GetSeedData() => new([], [], [], [], []);

        public Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
            => fail
                ? throw new InvalidOperationException("模拟模块自有表种子失败")
                : Task.FromResult(message);
    }

    private static List<SeedBundle> BuildBundles(bool includeDemo)
    {
        var bundles = new List<SeedBundle>
        {
            new("Core", new ModuleSeedData(
                [new MenuSeed(CoreMenuId, 0, "系统管理", 1, "M", "system", null, null, "lucide:settings")],
                [], [], [], []))
        };
        if (!includeDemo)
        {
            return bundles;
        }

        bundles.Add(new SeedBundle("Demo", new ModuleSeedData(
            [new MenuSeed(DemoMenuId, 0, "演示模块", 3, "C", "demo-module", "demo/module/index", "demo:module:list", "#")],
            [new DictTypeSeed(DemoDictTypeId, "演示状态", "demo_status")],
            [new DictDataSeed(DemoDictDataId, "demo_status", "正常", "1", 1)],
            [new ConfigSeed(DemoConfigId, "演示参数", "demo.seed.key", "1")],
            [DemoMenuId])));
        return bundles;
    }

    [Fact]
    public async Task 关闭演示时不写入演示行且不调用模块演示种子()
    {
        var contributor = new DemoAwareContributor();
        var synchronizer = CreateSynchronizer(contributor);

        var result = await synchronizer.SyncAsync(_fsql, DemoFlaggedBundles(),
            new ModuleSeedSyncOptions("test"), CancellationToken.None);

        Assert.Empty(result.Errors);
        Assert.Null(await _fsql.Select<SysMenu>().Where(menu => menu.MenuId == DemoMenuId).FirstAsync());
        Assert.Null(await _fsql.Select<SysDictType>().Where(dict => dict.DictType == "demo_status").FirstAsync());
        Assert.NotNull(await _fsql.Select<SysMenu>().Where(menu => menu.MenuId == DemoFlagPlatformMenuId).FirstAsync());
        Assert.False(contributor.DemoCalled);
        Assert.DoesNotContain(result.Modules, module => module.Message?.Contains("示例流程") == true);
        var selfScopeMenus = await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.SelfScopeRoleId)
            .ToListAsync(roleMenu => roleMenu.MenuId);
        Assert.Empty(selfScopeMenus);

        // 注册表详情仍记录完整声明（模块裁剪治理要覆盖演示菜单）
        var registry = await _fsql.Select<SysModuleSeed>().Where(row => row.ModuleName == "Demo").FirstAsync();
        Assert.Contains(DemoMenuId.ToString(CultureInfo.InvariantCulture), registry!.Detail);
    }

    [Fact]
    public async Task 开启演示时写入演示行并授权且调用模块演示种子()
    {
        var contributor = new DemoAwareContributor();
        var synchronizer = CreateSynchronizer(contributor);

        var result = await synchronizer.SyncAsync(_fsql, DemoFlaggedBundles(),
            new ModuleSeedSyncOptions("test", RunDemoData: true), CancellationToken.None);

        Assert.Empty(result.Errors);
        Assert.NotNull(await _fsql.Select<SysMenu>().Where(menu => menu.MenuId == DemoMenuId).FirstAsync());
        Assert.NotNull(await _fsql.Select<SysDictData>().Where(dict => dict.DictType == "demo_status").FirstAsync());
        Assert.True(contributor.DemoCalled);
        Assert.Contains(result.Modules, module => module.Message?.Contains("示例流程") == true);

        var selfScopeMenus = await _fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.SelfScopeRoleId)
            .ToListAsync(roleMenu => roleMenu.MenuId);
        Assert.Contains(DemoMenuId, selfScopeMenus);
    }

    private const long DemoFlagPlatformMenuId = 1761400000000020010L;

    private static List<SeedBundle> DemoFlaggedBundles() =>
    [
        new SeedBundle("Demo", new ModuleSeedData(
            [
                new MenuSeed(DemoFlagPlatformMenuId, 0, "平台菜单", 1, "M", "system", null, null, "lucide:settings"),
                new MenuSeed(DemoMenuId, 0, "演示菜单", 3, "C", "demo-module", "demo/module/index",
                    "demo:module:list", "#", Demo: true)
            ],
            [new DictTypeSeed(DemoDictTypeId, "演示状态", "demo_status", Demo: true)],
            [new DictDataSeed(DemoDictDataId, "demo_status", "正常", "1", 1, Demo: true)],
            [],
            [DemoMenuId]))
    ];

    /// <summary>模块自有表：平台种子与演示种子分别记录是否被调用。</summary>
    private sealed class DemoAwareContributor : IInstallSeedContributor
    {
        public bool DemoCalled { get; private set; }

        public string ModuleName => "Demo";

        public int Order => 10;

        public ModuleSeedData GetSeedData() => new([], [], [], [], []);

        public Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
            => Task.FromResult<string?>("平台种子已就绪");

        public Task<string?> SeedDemoAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
        {
            DemoCalled = true;
            return Task.FromResult<string?>("示例流程已创建");
        }
    }

    public void Dispose()
    {
        _fsql.Dispose();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }
}
