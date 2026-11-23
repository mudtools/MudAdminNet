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
using MudAdmin.Infrastructure;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests;

/// <summary>乐观锁领域行为测试（W8/B7：MarkExpectedVersion 缺失/非法拒绝，合法赋值）。</summary>
public class ConcurrencyEntityTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void 期望版本缺失或非法应抛领域异常(int? expectedVersion)
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);

        Assert.Throws<DomainException>(() => entity.MarkExpectedVersion(expectedVersion));
    }

    [Fact]
    public void 合法期望版本应赋值()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        entity.Version = 5;

        entity.MarkExpectedVersion(3);

        Assert.Equal(3, entity.Version);
    }
}

/// <summary>乐观锁仓储 CAS 实库测试（W8/B7，Sqlite 临时库：版本匹配递增、不匹配拒绝且数据不变）。</summary>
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

/// <summary>乐观锁 Handler 测试（W8/B7：编辑主链过期版本报冲突、缺失版本被领域拒绝、行内操作弱 CAS）。</summary>
public class ConcurrencyHandlerTests
{
    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        return user;
    }

    private static SysPost Post()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        entity.PostId = 9;
        entity.Version = 5;
        return entity;
    }

    [Fact]
    public async Task 编辑岗位传过期版本应报并发冲突()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(Post());
        repository.UpdateAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>()).Returns(false);
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, Status = SystemConstants.Normal });

        var handler = new UpdateSysPostCommandHandler(repository, deptRepository,
            Substitute.For<ISysUserReader>(), AdminUser());
        var ex = await Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await handler.Handle(new UpdateSysPostCommand(new SysPostBo
            {
                PostId = 9,
                DeptId = 100,
                PostCode = "ceo",
                PostName = "总裁",
                PostSort = 1,
                Version = 4
            }), CancellationToken.None));

        Assert.Equal("数据已被他人修改，请刷新后重试", ex.Message);
    }

    [Fact]
    public async Task 编辑主链缺失版本应被领域拒绝()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(Post());

        var handler = new UpdateSysPostCommandHandler(repository, Substitute.For<ISysDeptRepository>(),
            Substitute.For<ISysUserReader>(), AdminUser());
        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new UpdateSysPostCommand(new SysPostBo
            {
                PostId = 9,
                DeptId = 100,
                PostCode = "ceo",
                PostName = "总裁",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("数据版本缺失或非法，请刷新后重试", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 行内操作不传版本应正常走弱CAS()
    {
        // 修改角色状态（行内操作）：不调 MarkExpectedVersion，以加载版本为期望
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.RoleId = 9;
        role.Version = 5;
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(role);
        repository.UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>()).Returns(true);

        var handler = new ChangeSysRoleStatusCommandHandler(repository, Substitute.For<ISysUserReader>(), AdminUser());
        await handler.Handle(new ChangeSysRoleStatusCommand(new SysRoleBo
        {
            RoleId = 9,
            Status = SystemConstants.Normal
        }), CancellationToken.None);

        // 未标记期望版本：实体版本保持加载值（弱 CAS）
        Assert.Equal(5, role.Version);
        await repository.Received(1).UpdateAsync(role, Arg.Any<CancellationToken>());
    }
}