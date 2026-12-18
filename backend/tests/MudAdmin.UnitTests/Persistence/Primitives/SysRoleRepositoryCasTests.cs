using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.Testing;

namespace MudAdmin.UnitTests.Persistence.Primitives;

/// <summary>
/// 角色仓储 CAS 实库测试（Sqlite 临时库）：
/// 版本匹配时显式列更新必须覆盖全部业务字段并递增版本；版本不匹配时拒绝且数据不变。
/// </summary>
public sealed class SysRoleRepositoryCasTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_role_cas_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _raw = null!;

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
        _raw.CodeFirst.SyncStructure(typeof(SysRole));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略
        }
    }

    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        return user;
    }

    private SysRoleRepository Repository()
        => new(_raw, AdminUser(), Substitute.For<IDataScopeService>());

    private async Task InsertRoleAsync()
    {
        var entity = SysRole.Create("初始角色", "init_role", 1, "1", true, true, SystemConstants.Normal, "旧备注");
        entity.RoleId = 9;
        entity.Version = 1;
        await _raw.Insert(entity).ExecuteAffrowsAsync();
    }

    [Fact]
    public async Task 版本匹配的更新应覆盖全部业务字段并递增版本()
    {
        await InsertRoleAsync();
        var repository = Repository();

        var loaded = await _raw.Select<SysRole>().Where(a => a.RoleId == 9).FirstAsync();
        loaded.RoleName = "新角色名";
        loaded.RoleKey = "new_role";
        loaded.RoleSort = 5;
        loaded.DataScope = "4";
        loaded.MenuCheckStrictly = false;
        loaded.DeptCheckStrictly = false;
        loaded.Status = SystemConstants.Disable;
        loaded.Remark = "新备注";

        Assert.True(await repository.UpdateAsync(loaded));
        Assert.Equal(2, loaded.Version);

        var row = await _raw.Select<SysRole>().Where(a => a.RoleId == 9).FirstAsync();
        Assert.Equal(2, row.Version);
        Assert.Equal("新角色名", row.RoleName);
        Assert.Equal("new_role", row.RoleKey);
        Assert.Equal(5, row.RoleSort);
        Assert.Equal("4", row.DataScope);
        Assert.False(row.MenuCheckStrictly);
        Assert.False(row.DeptCheckStrictly);
        Assert.Equal(SystemConstants.Disable, row.Status);
        Assert.Equal("新备注", row.Remark);
    }

    [Fact]
    public async Task 版本不匹配的更新应失败且数据不变()
    {
        await InsertRoleAsync();
        var repository = Repository();

        var stale = SysRole.Create("过期修改", "stale_role", 9, "2", false, false, SystemConstants.Disable, "过期备注");
        stale.RoleId = 9;
        stale.Version = 99;
        Assert.False(await repository.UpdateAsync(stale));

        var row = await _raw.Select<SysRole>().Where(a => a.RoleId == 9).FirstAsync();
        Assert.Equal(1, row.Version);
        Assert.Equal("初始角色", row.RoleName);
        Assert.Equal("init_role", row.RoleKey);
        Assert.Equal("旧备注", row.Remark);
    }
}
