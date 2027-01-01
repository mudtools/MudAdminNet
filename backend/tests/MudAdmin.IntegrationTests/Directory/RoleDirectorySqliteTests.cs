using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using FreeSql;

using MudAdmin.Api.Composition;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Directory;

/// <summary>
/// 启用角色目录分页（免装数据库）：Sqlite 临时库承载 sys_role 真实映射，
/// 验证停用过滤、关键字同时匹配名称与权限字符、页大小钳制与稳定排序。
/// </summary>
[Trait("Category", "Component")]
public sealed class RoleDirectorySqliteTests : IAsyncLifetime
{
    private static readonly long[] FirstPageIds = [1L, 2L];
    private static readonly long[] SecondPageIds = [3L, 5L];

    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_roledir_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private RoleDirectory _directory = null!;

    public RoleDirectorySqliteTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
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
        services.AddMudAdminInfrastructure(configuration);
        _provider = services.BuildServiceProvider();
        var fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        fsql.CodeFirst.SyncStructure<SysRole>();
        await SeedAsync(fsql);
        _directory = new RoleDirectory(fsql);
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
        catch (IOException ex)
        {
            _output.WriteLine($"临时库文件未能删除：{ex.Message}");
        }
    }

    [Fact]
    public async Task 列表只返回启用角色且关键字同时匹配名称与权限字符()
    {
        var all = await _directory.ListEnabledRolesAsync(null, 1, 20);
        Assert.Equal(4, all.Total);
        Assert.DoesNotContain(all.Items, item => item.Id == 4);

        var byName = await _directory.ListEnabledRolesAsync("运营", 1, 20);
        Assert.Equal(1, byName.Total);
        Assert.Equal(1, byName.Items.Single().Id);

        var byKey = await _directory.ListEnabledRolesAsync("role_ops", 1, 20);
        Assert.Equal(1, byKey.Total);
        Assert.Equal(1, byKey.Items.Single().Id);

        var miss = await _directory.ListEnabledRolesAsync("不存在", 1, 20);
        Assert.Equal(0, miss.Total);
        Assert.Empty(miss.Items);
    }

    [Fact]
    public async Task 分页大小被钳制且排序稳定不重不漏()
    {
        var first = await _directory.ListEnabledRolesAsync(null, 1, 2);
        var second = await _directory.ListEnabledRolesAsync(null, 2, 2);
        Assert.Equal(4, first.Total);
        var firstIds = first.Items.Select(item => item.Id).ToArray();
        var secondIds = second.Items.Select(item => item.Id).ToArray();
        Assert.Equal(FirstPageIds, firstIds);
        Assert.Equal(SecondPageIds, secondIds);

        var clamped = await _directory.ListEnabledRolesAsync(null, 0, 500);
        Assert.Equal(4, clamped.Items.Count);
    }

    [Fact]
    public async Task 角色编码与名称投影到目录条目()
    {
        var page = await _directory.ListEnabledRolesAsync("运营", 1, 20);

        var item = Assert.Single(page.Items);
        Assert.Equal("运营专员", item.Name);
        Assert.Equal("role_ops", item.Code);
    }

    private static async Task SeedAsync(IFreeSql fsql)
    {
        await fsql.Insert(new[]
        {
            Role(1, "运营专员", "role_ops", 1, SystemConstants.Normal),
            Role(2, "研发工程师", "role_dev", 2, SystemConstants.Normal),
            Role(3, "测试工程师", "role_qa", 2, SystemConstants.Normal),
            Role(4, "停用运营", "role_ops_disabled", 3, SystemConstants.Disable),
            Role(5, "运维工程师", "role_sre", 4, SystemConstants.Normal)
        }).ExecuteAffrowsAsync();
    }

    private static SysRole Role(long id, string name, string key, int sort, string status)
    {
        var role = SysRole.Create(name, key, sort, null, null, null, status, null);
        role.RoleId = id;
        return role;
    }
}
