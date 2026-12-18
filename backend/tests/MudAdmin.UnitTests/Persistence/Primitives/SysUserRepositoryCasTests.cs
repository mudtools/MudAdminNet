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
/// 用户仓储 CAS 实库测试（Sqlite 临时库）：
/// 版本匹配时显式列更新必须覆盖全部业务字段并递增版本；版本不匹配时拒绝且数据不变。
/// </summary>
public sealed class SysUserRepositoryCasTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_user_cas_{Guid.NewGuid():N}.db");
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
        _raw.CodeFirst.SyncStructure(typeof(SysUser));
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

    private SysUserRepository Repository()
        => new(_raw, AdminUser(), Substitute.For<IDataScopeService>());

    private async Task InsertUserAsync()
    {
        var entity = new SysUser
        {
            UserId = 9,
            UserName = "cas_user",
            NickName = "初始昵称",
            DeptId = 1,
            ManagerId = null,
            UserType = "sys_user",
            Email = "old@example.com",
            PhoneNumber = "13800000000",
            Gender = "0",
            Avatar = null,
            Password = "old-pwd",
            Status = SystemConstants.Normal,
            LoginIp = "127.0.0.1",
            LoginDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Remark = "旧备注",
            Version = 1
        };
        await _raw.Insert(entity).ExecuteAffrowsAsync();
    }

    [Fact]
    public async Task 版本匹配的更新应覆盖全部业务字段并递增版本()
    {
        await InsertUserAsync();
        var repository = Repository();

        var loaded = await _raw.Select<SysUser>().Where(a => a.UserId == 9).FirstAsync();
        loaded.DeptId = 2;
        loaded.ManagerId = 10;
        loaded.UserName = "cas_user_updated";
        loaded.NickName = "新昵称";
        loaded.UserType = "sys_user";
        loaded.Email = "new@example.com";
        loaded.PhoneNumber = "13900000000";
        loaded.Gender = "1";
        loaded.Avatar = 5;
        loaded.Password = "new-pwd";
        loaded.Status = SystemConstants.Disable;
        loaded.LoginIp = "10.0.0.1";
        loaded.LoginDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        loaded.Remark = "新备注";

        Assert.True(await repository.UpdateAsync(loaded));
        Assert.Equal(2, loaded.Version);

        var row = await _raw.Select<SysUser>().Where(a => a.UserId == 9).FirstAsync();
        Assert.Equal(2, row.Version);
        Assert.Equal(2, row.DeptId);
        Assert.Equal(10, row.ManagerId);
        Assert.Equal("cas_user_updated", row.UserName);
        Assert.Equal("新昵称", row.NickName);
        Assert.Equal("new@example.com", row.Email);
        Assert.Equal("13900000000", row.PhoneNumber);
        Assert.Equal("1", row.Gender);
        Assert.Equal(5, row.Avatar);
        Assert.Equal("new-pwd", row.Password);
        Assert.Equal(SystemConstants.Disable, row.Status);
        Assert.Equal("10.0.0.1", row.LoginIp);
        Assert.Equal(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), row.LoginDate);
        Assert.Equal("新备注", row.Remark);
    }

    [Fact]
    public async Task 版本不匹配的更新应失败且数据不变()
    {
        await InsertUserAsync();
        var repository = Repository();

        var stale = new SysUser { UserId = 9, UserName = "cas_user", Version = 99, NickName = "被拒绝的修改" };
        Assert.False(await repository.UpdateAsync(stale));

        var row = await _raw.Select<SysUser>().Where(a => a.UserId == 9).FirstAsync();
        Assert.Equal(1, row.Version);
        Assert.Equal("初始昵称", row.NickName);
    }
}
