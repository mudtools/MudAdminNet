using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;

namespace MudAdmin.UnitTests.Persistence.Schema;

/// <summary>
/// 唯一索引与墓碑清理测试（Sqlite 临时库实库验证）：
/// 墓碑行（del_flag='1'）占用复合唯一键 → 插入冲突；PurgeDeletedAsync 物理清理后同名重建成功。
/// </summary>
public sealed class SysUniqueIndexTombstoneTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_uk_{Guid.NewGuid():N}.db");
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
        services.AddMudAdminInfrastructure(configuration, []);
        _provider = services.BuildServiceProvider();

        _raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _raw.CodeFirst.SyncStructure(typeof(SysPost));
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

    private static SysPost Post(long id, string code, string delFlag = "0")
        => new() { PostId = id, DeptId = 100, PostCode = code, PostName = "岗位" + id, PostSort = 1, DelFlag = delFlag };

    [Fact]
    public async Task 墓碑行应占用唯一索引且清理后同名可重建()
    {
        // 与 UniqueIndexInstaller 相同的 DDL（SQLite 方言）
        await _raw.Ado.ExecuteNonQueryAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS uk_sys_post_post_code_del_flag ON sys_post (post_code, del_flag)");

        var raw = _raw;

        // 第一轮：插入岗位并逻辑删除，形成墓碑行（post_code='ceo', del_flag='1'）
        await raw.Insert(Post(1, "ceo")).ExecuteAffrowsAsync();
        await raw.Update<SysPost>().Set(a => a.DelFlag, "1").Where(a => a.PostId == 1).ExecuteAffrowsAsync();

        // 复合唯一键含 del_flag：墓碑 ('ceo','1') 与有效行 ('ceo','0') 不冲突，删除后可直接重建（设计意图）
        await raw.Insert(Post(2, "ceo")).ExecuteAffrowsAsync();

        // 第二轮删除将形成第二行 ('ceo','1') → 唯一索引冲突（墓碑占位，数据库层兜底）
        var ex = await Assert.ThrowsAsync<Exception>(async () =>
            await raw.Update<SysPost>().Set(a => a.DelFlag, "1").Where(a => a.PostId == 2).ExecuteAffrowsAsync());
        Assert.Contains("UNIQUE constraint failed", ex.ToString(), StringComparison.OrdinalIgnoreCase);

        // 墓碑清理（物理删除第一轮墓碑）后，第二轮删除成功
        var repository = new SysPostRepository(raw, AdminUser(), Substitute.For<IDataScopeService>());
        await repository.PurgeDeletedAsync("ceo");

        await raw.Update<SysPost>().Set(a => a.DelFlag, "1").Where(a => a.PostId == 2).ExecuteAffrowsAsync();
        var tombstones = await raw.Select<SysPost>().DisableGlobalFilter()
            .Where(a => a.PostCode == "ceo" && a.DelFlag == "1").ToListAsync();
        var tombstone = Assert.Single(tombstones);
        Assert.Equal(2, tombstone.PostId);
    }

    [Fact]
    public async Task 墓碑清理应只删除同业务键的已删行()
    {
        await _raw.Ado.ExecuteNonQueryAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS uk_sys_post_post_code_del_flag ON sys_post (post_code, del_flag)");

        // 同编码墓碑 + 不同编码墓碑 + 同编码有效行
        await _raw.Insert(Post(1, "ceo", "1")).ExecuteAffrowsAsync();
        await _raw.Insert(Post(2, "cto", "1")).ExecuteAffrowsAsync();
        await _raw.Insert(Post(3, "cfo")).ExecuteAffrowsAsync();

        var repository = new SysPostRepository(_raw, AdminUser(), Substitute.For<IDataScopeService>());
        await repository.PurgeDeletedAsync("ceo");

        var remaining = await _raw.Select<SysPost>().DisableGlobalFilter().ToListAsync();
        Assert.DoesNotContain(remaining, p => p.PostId == 1);
        Assert.Contains(remaining, p => p.PostId == 2);
        Assert.Contains(remaining, p => p.PostId == 3);
    }
}