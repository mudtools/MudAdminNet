using MudAdmin.Persistence.FreeSql.Persistence.DataPermission;
using Microsoft.Data.Sqlite;

using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.DataPermission;

/// <summary>
/// 数据权限服务缓存测试（docs/需求说明-02-组织机构权限架构.md，Sqlite 临时库 + HybridCache + 内存缓存版本号）：
/// 部门子树缓存命中、版本号递增整体失效、角色自定义部门单表查询。
/// </summary>
public sealed class DataScopeServiceTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_dss_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _raw = null!;
    private MemoryCacheStore _cache = null!;
    private DataScopeService _service = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration, []);
        _provider = services.BuildServiceProvider();

        _raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _raw.CodeFirst.SyncStructure<SysDept>();
        _raw.CodeFirst.SyncStructure<SysRoleDept>();

        _cache = new MemoryCacheStore();
        _service = new DataScopeService(_raw, _provider.GetRequiredService<HybridCache>(), _cache);

        _raw.Insert(new List<SysDept>
        {
            new() { DeptId = 10, ParentId = 0, Ancestors = "0", DeptName = "总公司" },
            new() { DeptId = 11, ParentId = 10, Ancestors = "0,10", DeptName = "研发部" },
            new() { DeptId = 20, ParentId = 0, Ancestors = "0", DeptName = "分公司" },
            new() { DeptId = 21, ParentId = 20, Ancestors = "0,20", DeptName = "市场部" }
        }).ExecuteAffrows();
        _raw.Insert(new List<SysRoleDept>
        {
            new() { RoleId = 2, DeptId = 10 },
            new() { RoleId = 2, DeptId = 20 },
            new() { RoleId = 3, DeptId = 11 }
        }).ExecuteAffrows();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略
        }
    }

    [Fact]
    public async Task 部门子树应包含自身与全部后代()
    {
        var subtree = await _service.GetDeptAndChildAsync(10);

        Assert.Equal([10L, 11L], subtree.Order().ToArray());
    }

    [Fact]
    public async Task 子树缓存应命中且版本递增后整体失效()
    {
        var first = await _service.GetDeptAndChildAsync(10);
        Assert.Equal([10L, 11L], first.Order().ToArray());

        // 新增子部门：版本未变，缓存命中仍返回旧子树
        _raw.Insert(new SysDept { DeptId = 12, ParentId = 10, Ancestors = "0,10", DeptName = "研发二组" })
            .ExecuteAffrows();
        var cached = await _service.GetDeptAndChildAsync(10);
        Assert.Equal([10L, 11L], cached.Order().ToArray());

        // 部门写命令递增全局版本号：缓存键变化，整体失效后读到新子树
        await _cache.IncrementAsync(CacheConstants.DeptScopeVersionKey);
        var fresh = await _service.GetDeptAndChildAsync(10);
        Assert.Equal([10L, 11L, 12L], fresh.Order().ToArray());
    }

    [Fact]
    public async Task 自定义数据范围应返回角色关联部门()
    {
        var role2 = await _service.GetRoleCustomAsync(2);
        var role3 = await _service.GetRoleCustomAsync(3);
        Assert.Equal([10L, 20L], role2.Order().ToArray());
        Assert.Equal([11L], role3.Order().ToArray());
        Assert.Empty(await _service.GetRoleCustomAsync(999));
    }
}