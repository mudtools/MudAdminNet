using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Domain.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Persistence.UserDepts;

/// <summary>
/// 一人多部门仓储用例（sys_user_dept）：主部门置首、不变量拒绝、空集合清空、子树展开、工号唯一键。
/// </summary>
public sealed class SysUserDeptRepositoryTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_udept_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _raw = null!;
    private SysUserRepository _repository = null!;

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
        _raw.CodeFirst.SyncStructure<SysUser>();
        _raw.CodeFirst.SyncStructure<SysDept>();
        _raw.CodeFirst.SyncStructure<SysUserDept>();

        _raw.Insert(new List<SysDept>
        {
            new() { DeptId = 10, ParentId = 0, Ancestors = "0", DeptName = "总公司", OrderNum = 1 },
            new() { DeptId = 11, ParentId = 10, Ancestors = "0,10", DeptName = "研发部", OrderNum = 1 },
            new() { DeptId = 12, ParentId = 10, Ancestors = "0,10", DeptName = "市场部", OrderNum = 2 }
        }).ExecuteAffrows();
        _raw.Insert(new SysUser
        {
            UserId = 100,
            UserName = "tester",
            NickName = "测试员",
            DeptId = 10,
            EmployeeNo = "E100",
            Status = "0",
            Version = 1
        }).ExecuteAffrows();

        _repository = new SysUserRepository(_raw,
            Substitute.For<ICurrentUser>(), Substitute.For<IDataScopeService>());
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
    public async Task 重建部门集合后应主部门置首且回写冗余列()
    {
        await _repository.ReplaceDeptsAsync(100, [11, 12, 10], 10);

        var ids = await _repository.GetDeptIdsAsync(100);
        Assert.Equal([10L, 11L, 12L], ids);

        var primary = await _repository.GetPrimaryDeptIdAsync(100);
        Assert.Equal(10, primary);

        var user = await _raw.Select<SysUser>().Where(a => a.UserId == 100).FirstAsync();
        Assert.Equal(10, user.DeptId);
    }

    [Fact]
    public async Task 部门集合去重且保持首次出现顺序()
    {
        await _repository.ReplaceDeptsAsync(100, [12, 12, 11], 12);

        Assert.Equal([12L, 11L], await _repository.GetDeptIdsAsync(100));
    }

    [Fact]
    public async Task 主部门不在集合内应拒绝()
    {
        await Assert.ThrowsAsync<ServiceException>(
            () => _repository.ReplaceDeptsAsync(100, [11, 12], 10));

        var rows = await _raw.Select<SysUserDept>().Where(a => a.UserId == 100).ToListAsync();
        Assert.Empty(rows);
    }

    [Fact]
    public async Task 部门不存在应拒绝()
    {
        await Assert.ThrowsAsync<ServiceException>(
            () => _repository.ReplaceDeptsAsync(100, [11, 999], 11));
    }

    [Fact]
    public async Task 提交部门集合但未给主部门应拒绝()
    {
        await Assert.ThrowsAsync<ServiceException>(
            () => _repository.ReplaceDeptsAsync(100, [11, 12], null));

        var rows = await _raw.Select<SysUserDept>().Where(a => a.UserId == 100).ToListAsync();
        Assert.Empty(rows);
        var user = await _raw.Select<SysUser>().Where(a => a.UserId == 100).FirstAsync();
        Assert.Equal(10, user.DeptId);
    }

    [Fact]
    public async Task 空集合应清空关联并置空主部门()
    {
        await _repository.ReplaceDeptsAsync(100, [10], 10);
        await _repository.ReplaceDeptsAsync(100, [], null);

        Assert.Empty(await _repository.GetDeptIdsAsync(100));
        Assert.Null(await _repository.GetPrimaryDeptIdAsync(100));

        var user = await _raw.Select<SysUser>().Where(a => a.UserId == 100).FirstAsync();
        Assert.Null(user.DeptId);
    }

    [Theory]
    [InlineData(false, new long[] { 100 })]
    [InlineData(true, new long[] { 100, 200 })]
    public async Task 按部门取用户应在含子树时并入下级(bool includeChildren, long[] expected)
    {
        _raw.Insert(new SysUser
        {
            UserId = 200,
            UserName = "tester2",
            NickName = "测试二",
            DeptId = 11,
            Status = "0",
            Version = 1
        }).ExecuteAffrows();
        await _repository.ReplaceDeptsAsync(100, [10], 10);
        await _repository.ReplaceDeptsAsync(200, [11], 11);

        var ids = await _repository.GetUserIdsByDeptIdAsync(10, includeChildren);
        Assert.Equal(expected.OrderBy(id => id), ids.OrderBy(id => id));
    }

    [Fact]
    public async Task 按部门取用户应包含兼职归属()
    {
        await _repository.ReplaceDeptsAsync(100, [10, 11], 10);
        await _repository.ReplaceDeptsAsync(200, [11], 11);

        var ids = await _repository.GetUserIdsByDeptIdAsync(11, includeChildren: false);

        Assert.Equal([100L, 200L], ids.OrderBy(id => id));
    }

    [Fact]
    public async Task 工号唯一键应按排除自身判定()
    {
        Assert.True(await _repository.ExistsByEmployeeNoAsync("E100"));
        Assert.False(await _repository.ExistsByEmployeeNoAsync("E100", 100));
        Assert.False(await _repository.ExistsByEmployeeNoAsync("E999"));
    }
}
