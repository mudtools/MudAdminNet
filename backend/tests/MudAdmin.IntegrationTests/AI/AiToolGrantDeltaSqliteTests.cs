using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using FreeSql;

using Mediator;

using MudAdmin.Api.AI;
using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 工具授权差集写入与默认事务回滚（免装数据库）：Sqlite 临时库承载 sys_ai_tool_authorization 真实映射，
/// 覆盖差集幂等、孤儿清理与事务管道真实回滚。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiToolGrantDeltaSqliteTests : IAsyncLifetime
{
    private const string ToolA = "business:tool_a";
    private const string ToolB = "business:tool_b";

    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_toolgrant_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;

    public AiToolGrantDeltaSqliteTests(ITestOutputHelper output) => _output = output;

    public Task InitializeAsync()
    {
        _provider = BuildProvider();
        var fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        fsql.CodeFirst.SyncStructure<SysAiToolGrant>();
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
        catch (IOException ex)
        {
            _output.WriteLine($"临时库文件未能删除：{ex.Message}");
        }
    }

    [Fact]
    public async Task 差集写入应按净变化计数且重复执行幂等()
    {
        await SeedAsync((ToolA, [1]), (ToolB, [2]));

        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<AiToolGrantRepository>();

        var first = await repository.ApplyDeltasAsync([
            new AiToolGrantDelta(ToolA, [2], [1]),
            new AiToolGrantDelta(ToolB, [3], [])
        ]);

        Assert.Equal(new AiToolGrantDeltaSummary(2, 2, 1), first);
        await AssertRolesAsync(ToolA, 2L);
        await AssertRolesAsync(ToolB, 2L, 3L);

        var second = await repository.ApplyDeltasAsync([
            new AiToolGrantDelta(ToolA, [2], [1]),
            new AiToolGrantDelta(ToolB, [3], [])
        ]);

        Assert.Equal(new AiToolGrantDeltaSummary(0, 0, 0), second);
        await AssertRolesAsync(ToolA, 2L);
        await AssertRolesAsync(ToolB, 2L, 3L);
    }

    [Fact]
    public async Task 移除已删除或停用角色的残留授权应生效()
    {
        await SeedAsync((ToolA, [1, 9]));

        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<AiToolGrantRepository>();

        var summary = await repository.ApplyDeltasAsync([
            new AiToolGrantDelta(ToolA, [], [9])
        ]);

        Assert.Equal(new AiToolGrantDeltaSummary(1, 0, 1), summary);
        await AssertRolesAsync(ToolA, 1L);
    }

    [Fact]
    public async Task 命令写入后抛异常时事务管道应回滚全部授权变更()
    {
        await SeedAsync((ToolA, [1]), (ToolB, [2]));
        using var scope = _provider!.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await sender.Send(new ApplyAiToolGrantDeltaCommand(
                [
                    new AiToolGrantDeltaItem(ToolA, [2], [1]),
                    new AiToolGrantDeltaItem(ToolB, [3], [])
                ])).AsTask());

        await AssertRolesAsync(ToolA, 1L);
        await AssertRolesAsync(ToolB, 2L);
    }

    [Fact]
    public async Task 命令应通过默认事务提交并返回实际变更计数()
    {
        await SeedAsync((ToolA, [1]));
        using var scope = _provider!.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var failureSwitch = scope.ServiceProvider.GetRequiredService<ApplyFailureSwitch>();
        failureSwitch.ThrowAfterApply = false;
        try
        {
            var result = await sender.Send(new ApplyAiToolGrantDeltaCommand(
                [
                    new AiToolGrantDeltaItem(ToolA, [2], [1])
                ])).AsTask();

            Assert.Equal(new AiToolGrantDeltaResult(1, 1, 1), result);
            await AssertRolesAsync(ToolA, 2L);
        }
        finally
        {
            failureSwitch.ThrowAfterApply = true;
        }
    }

    [Fact]
    public async Task 重叠角色差集应整体拒绝且不改数据()
    {
        await SeedAsync((ToolA, [1]));
        using var scope = _provider!.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await sender.Send(new ApplyAiToolGrantDeltaCommand(
                [
                    new AiToolGrantDeltaItem(ToolA, [2], [2])
                ])).AsTask());

        await AssertRolesAsync(ToolA, 1L);
    }

    private ServiceProvider BuildProvider()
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
        services.AddMudAdminApplication();
        services.AddMediator(options =>
        {
            options.ServiceLifetime = ServiceLifetime.Scoped;
            options.GenerateTypesAsInternal = false;
        });
        services.AddMudAdminInfrastructure(configuration);
        services.AddScoped<ICommandHandler<ApplyAiToolGrantDeltaCommand, AiToolGrantDeltaResult>,
            ApplyAiToolGrantDeltaCommandHandler>();
        services.AddScoped<AiToolGrantRepository>();
        services.RemoveAll<IAiToolGrantProvider>();
        services.AddSingleton<ApplyFailureSwitch>();
        services.AddScoped<IAiToolGrantProvider>(provider => new ThrowingAfterApplyProvider(
            provider.GetRequiredService<AiToolGrantRepository>(),
            provider.GetRequiredService<ApplyFailureSwitch>()));
        services.RemoveAll<IAiToolCatalog>();
        services.AddSingleton(BuildCatalog());
        services.RemoveAll<ISystemDirectory>();
        services.AddSingleton(BuildDirectory());
        return services.BuildServiceProvider();
    }

    private static IAiToolCatalog BuildCatalog()
    {
        var catalog = Substitute.For<IAiToolCatalog>();
        catalog.ListAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AiToolDescriptor>>([
            new AiToolDescriptor("tool_a", "工具A", "说明", "业务", ToolA, RequiresGrant: true),
            new AiToolDescriptor("tool_b", "工具B", "说明", "业务", ToolB, RequiresGrant: true)
        ]));
        return catalog;
    }

    private static ISystemDirectory BuildDirectory()
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetEnabledRoleIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(
                call.Arg<IReadOnlyCollection<long>>().Where(roleId => roleId is 1 or 2 or 3).Distinct().ToArray()));
        return directory;
    }

    private async Task SeedAsync(params (string ToolKey, long[] RoleIds)[] grants)
    {
        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<AiToolGrantRepository>();
        foreach (var (toolKey, roleIds) in grants)
        {
            await repository.ReplaceAsync(toolKey, roleIds);
        }
    }

    private async Task<long[]> RoleIdsAsync(string toolKey)
    {
        var fsql = _provider!.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        return (await fsql.Select<SysAiToolGrant>().Where(grant => grant.ToolKey == toolKey).ToListAsync())
            .Select(row => row.RoleId)
            .Order()
            .ToArray();
    }

    private async Task AssertRolesAsync(string toolKey, params long[] expected)
    {
        var actual = await RoleIdsAsync(toolKey);
        Assert.Equal(expected, actual);
    }

    /// <summary>控制装饰器是否在真实写入后抛异常，用于同一套 DI 验证提交与回滚两条路径。</summary>
    private sealed class ApplyFailureSwitch
    {
        public bool ThrowAfterApply { get; set; } = true;
    }

    /// <summary>先真实写入再抛异常，用于验证默认事务管道确实回滚了删除与插入。</summary>
    private sealed class ThrowingAfterApplyProvider(
        AiToolGrantRepository inner,
        ApplyFailureSwitch failureSwitch) : IAiToolGrantProvider
    {
        public Task<IReadOnlySet<string>> GetGrantedToolKeysAsync(IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => inner.GetGrantedToolKeysAsync(roleIds, ct);

        public Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
            => inner.ListAsync(ct);

        public Task ReplaceAsync(string toolKey, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
            => inner.ReplaceAsync(toolKey, roleIds, ct);

        public async Task<AiToolGrantDeltaSummary> ApplyDeltasAsync(IReadOnlyCollection<AiToolGrantDelta> deltas,
            CancellationToken ct = default)
        {
            var summary = await inner.ApplyDeltasAsync(deltas, ct);
            if (failureSwitch.ThrowAfterApply)
            {
                throw new InvalidOperationException("模拟批量写入后的失败");
            }

            return summary;
        }
    }
}
