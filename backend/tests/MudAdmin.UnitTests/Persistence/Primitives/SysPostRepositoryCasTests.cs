using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Persistence.Primitives;

/// <summary>乐观锁仓储 CAS 实库测试（Sqlite 临时库：版本匹配递增、不匹配拒绝且数据不变）。</summary>
public sealed class SysPostRepositoryCasTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_cas_{Guid.NewGuid():N}.db");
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

    private SysPostRepository Repository()
        => new(_raw, AdminUser(), Substitute.For<IDataScopeService>());

    private async Task<SysPost> InsertPostAsync()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        entity.PostId = 9;
        entity.Version = 1;
        await _raw.Insert(entity).ExecuteAffrowsAsync();
        return entity;
    }

    [Fact]
    public async Task 版本匹配的更新应成功且递增版本()
    {
        await InsertPostAsync();
        var repository = Repository();

        var loaded = await _raw.Select<SysPost>().Where(a => a.PostId == 9).FirstAsync();
        loaded.PostName = "总裁";
        Assert.True(await repository.UpdateAsync(loaded));

        // 内存实体版本同步递增（后续 MarkSaved/事件消费可见新版本）
        Assert.Equal(2, loaded.Version);
        var row = await _raw.Select<SysPost>().Where(a => a.PostId == 9).FirstAsync();
        Assert.Equal(2, row.Version);
        Assert.Equal("总裁", row.PostName);
    }

    [Fact]
    public async Task 版本不匹配的更新应失败且数据不变()
    {
        await InsertPostAsync();
        var repository = Repository();

        // 伪造过期版本（他人已修改，库中已是更高版本）
        var stale = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        stale.PostId = 9;
        stale.Version = 99;
        Assert.False(await repository.UpdateAsync(stale));

        var row = await _raw.Select<SysPost>().Where(a => a.PostId == 9).FirstAsync();
        Assert.Equal(1, row.Version);
        Assert.Equal("董事长", row.PostName);
    }
}
