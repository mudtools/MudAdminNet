using Microsoft.Data.Sqlite;

using FreeSql.DataAnnotations;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;

namespace MudAdmin.UnitTests.Persistence.DataPermission;

/// <summary>
/// 数据权限逐角色 OR 合成测试（docs/需求说明-02-组织机构权限架构.md，Sqlite 临时库真实翻译表达式）：
/// 多角色并集、ALL 短路、CUSTOM 逐角色、权限码映射收窄、空部门/未知编码拒绝、仅部门列退化。
/// </summary>
public sealed class DataPermissionExtensionsTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_dp_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _raw = null!;
    private IDataScopeService _scope = null!;

    [Table(Name = "dp_test_row")]
    private sealed class TestRow
    {
        [Column(IsPrimary = true)]
        public long Id { get; set; }

        public long? DeptId { get; set; }

        public long? UserId { get; set; }
    }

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
        services.AddMudAdminTestWeb(configuration, []);
        _provider = services.BuildServiceProvider();

        _raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _raw.CodeFirst.SyncStructure<TestRow>();
        _raw.Insert(new List<TestRow>
        {
            new() { Id = 1, DeptId = 10, UserId = 999 },
            new() { Id = 2, DeptId = 20, UserId = 100 },
            new() { Id = 3, DeptId = 30, UserId = 999 },
            new() { Id = 4, DeptId = 11, UserId = 888 }
        }).ExecuteAffrows();

        _scope = Substitute.For<IDataScopeService>();
        _scope.GetDeptAndChildAsync(10, Arg.Any<CancellationToken>())
            .Returns(new List<long> { 10, 11 });
        _scope.GetRoleCustomAsync(2, Arg.Any<CancellationToken>()).Returns(new List<long> { 10 });
        _scope.GetRoleCustomAsync(3, Arg.Any<CancellationToken>()).Returns(new List<long> { 20 });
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

    private static RoleDto Role(long id, string? scope) => new(id, "角色" + id, "key" + id, scope, "0");

    private static ICurrentUser Current(LoginUser? user, bool admin = false)
    {
        var current = Substitute.For<ICurrentUser>();
        current.LoginUser.Returns(user);
        current.IsAdmin.Returns(admin);
        return current;
    }

    private static LoginUser User(params RoleDto[] roles) => new()
    {
        UserId = 100,
        DeptId = 10,
        UserType = "sys_user",
        Roles = roles.ToList()
    };

    private async Task<List<long>> VisibleIdsAsync(LoginUser? user, string? permissionKey = null, bool admin = false)
    {
        var select = await _raw.Select<TestRow>().ApplyDataPermissionAsync(Current(user, admin), _scope,
            a => a.DeptId, a => a.UserId, permissionKey);
        return await select.ToListAsync(a => a.Id);
    }

    [Fact]
    public async Task 多角色应取OR并集而非最严格范围()
    {
        // SELF 仅本人行（Id=2），DEPT 本部门行（Id=1）：并集应两者可见
        var ids = await VisibleIdsAsync(User(Role(1, "5"), Role(2, "3")));

        Assert.Equal([1L, 2L], ids.OrderBy(v => v));
    }

    [Fact]
    public async Task 任一参与角色为ALL应整体放行()
    {
        var ids = await VisibleIdsAsync(User(Role(1, "1"), Role(2, "5")));

        Assert.Equal(4, ids.Count);
    }

    [Fact]
    public async Task CUSTOM应逐角色取自定义部门并集()
    {
        var ids = await VisibleIdsAsync(User(Role(2, "2"), Role(3, "2")));

        Assert.Equal([1L, 2L], ids.OrderBy(v => v));
        await _scope.Received(1).GetRoleCustomAsync(2, Arg.Any<CancellationToken>());
        await _scope.Received(1).GetRoleCustomAsync(3, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 权限码映射应收窄参与角色()
    {
        var user = User(Role(1, "1"), Role(2, "5"));
        user.DataScopeRoleMap["system:user:list"] = new List<long> { 2 };

        // 映射仅含 SELF 角色：ALL 角色不参与，不得放大
        var scoped = await VisibleIdsAsync(user, "system:user:list");
        Assert.Equal([2L], scoped);

        // 无权限码：回退全部角色，ALL 短路放行
        var all = await VisibleIdsAsync(user);
        Assert.Equal(4, all.Count);
    }

    [Fact]
    public async Task 空部门不应抛异常且拒绝可见行()
    {
        var user = User(Role(1, "4"));
        user.DeptId = null;
        Assert.Empty(await VisibleIdsAsync(user));

        var deptUser = User(Role(1, "3"));
        deptUser.DeptId = null;
        Assert.Empty(await VisibleIdsAsync(deptUser));
    }

    [Fact]
    public async Task 未知数据范围编码应仅拒绝该角色()
    {
        var ids = await VisibleIdsAsync(User(Role(1, "9"), Role(2, "5")));

        Assert.Equal([2L], ids);
    }

    [Fact]
    public async Task 部门及以下应仅取子树不含本人()
    {
        var ids = await VisibleIdsAsync(User(Role(1, "4")));

        // 子树 dept 10/11（Id=1,4）；本人行（Id=2，dept 20）不参与
        Assert.Equal([1L, 4L], ids.OrderBy(v => v));
    }

    [Fact]
    public async Task 部门及以下或本人应取子树与本人并集()
    {
        var ids = await VisibleIdsAsync(User(Role(1, "6")));

        // 子树 dept 10/11（Id=1,4）+ 本人行（Id=2）
        Assert.Equal([1L, 2L, 4L], ids.OrderBy(v => v));
    }

    [Fact]
    public async Task 仅部门列查询SELF应拒绝()
    {
        var select = await _raw.Select<TestRow>().ApplyDeptDataPermissionAsync(Current(User(Role(1, "5"))), _scope,
            a => a.DeptId);

        Assert.Empty(await select.ToListAsync());
    }

    [Fact]
    public async Task 仅部门列查询OR_SELF应退化为部门及以下()
    {
        var select = await _raw.Select<TestRow>().ApplyDeptDataPermissionAsync(Current(User(Role(1, "6"))), _scope,
            a => a.DeptId);

        var ids = await select.ToListAsync(a => a.Id);
        Assert.Equal([1L, 4L], ids.OrderBy(v => v));
    }

    [Fact]
    public async Task 兼职部门集合不应参与数据权限谓词()
    {
        // 一人多部门：主部门 10 + 兼职 20；DEPT 范围只应匹配主部门行（Id=1）
        var user = User(Role(1, "3"));
        user.DeptIds = [10, 20];

        var ids = await VisibleIdsAsync(user);

        Assert.Equal([1L], ids);
    }

    [Fact]
    public async Task 超管与匿名不应拦截()
    {
        Assert.Equal(4, (await VisibleIdsAsync(User(Role(1, "5")), admin: true)).Count);
        Assert.Equal(4, (await VisibleIdsAsync(null)).Count);
    }
}