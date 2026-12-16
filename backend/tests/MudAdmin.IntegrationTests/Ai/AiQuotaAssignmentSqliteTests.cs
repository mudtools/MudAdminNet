using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.Ai;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 额度策略与绑定的持久化约束（免装数据库）：Sqlite 临时库承载两张真实映射，验证
/// 「解绑即物理删除，同组合可重建」「策略删除后同名可重建」「快照投影取到策略数值」，
/// 这三条正是旧逻辑删除实现会撞唯一索引的缺陷点。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiQuotaAssignmentSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_quota_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _fsql = null!;

    public AiQuotaAssignmentSqliteTests(ITestOutputHelper output) => _output = output;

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
        services.AddMudAdminInfrastructure(configuration);

        _provider = services.BuildServiceProvider();
        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysAiQuotaPolicy>();
        _fsql.CodeFirst.SyncStructure<SysAiQuotaAssignment>();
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
    public async Task 解绑为物理删除因此同主体同模型可再次绑定()
    {
        var policyRepository = new SysAiQuotaPolicyRepository(_fsql);
        var assignmentRepository = new SysAiQuotaAssignmentRepository(_fsql);
        var policy = await AddPolicyAsync(policyRepository, "标准", 10, 1000);

        var first = SysAiQuotaAssignment.Create(policy.Id, SysAiQuotaAssignment.UserSubjectType, 7, "chat");
        await assignmentRepository.AddAsync(first);
        await assignmentRepository.DeleteAsync([first.Id]);

        // 逻辑删除实现会残留 del_flag 行并占住唯一索引，这一步直接撞键
        var second = SysAiQuotaAssignment.Create(policy.Id, SysAiQuotaAssignment.UserSubjectType, 7, "chat");
        await assignmentRepository.AddAsync(second);

        var store = new AiQuotaStore(_fsql);
        var entries = await store.ListAllAsync();
        var entry = Assert.Single(entries);
        Assert.Equal(second.Id, entry.Id);
        Assert.Equal(10, entry.DailyCallLimit);
        Assert.Equal(1000, entry.DailyTokenLimit);
    }

    [Fact]
    public async Task 策略物理删除后允许同名重建()
    {
        var policyRepository = new SysAiQuotaPolicyRepository(_fsql);
        var first = await AddPolicyAsync(policyRepository, "试用期", 5, 500);

        await policyRepository.DeleteAsync([first.Id]);
        var second = await AddPolicyAsync(policyRepository, "试用期", 8, 800);

        Assert.NotEqual(first.Id, second.Id);
        Assert.True(await policyRepository.ExistsByNameAsync("试用期", null));
    }

    [Fact]
    public async Task 同一策略被多个主体引用时按策略统计引用数()
    {
        var policyRepository = new SysAiQuotaPolicyRepository(_fsql);
        var assignmentRepository = new SysAiQuotaAssignmentRepository(_fsql);
        var policy = await AddPolicyAsync(policyRepository, "标准", 10, 1000);
        var other = await AddPolicyAsync(policyRepository, "宽松", 100, 100_000);

        await assignmentRepository.AddRangeAsync(
        [
            SysAiQuotaAssignment.Create(policy.Id, SysAiQuotaAssignment.RoleSubjectType, 3, "chat"),
            SysAiQuotaAssignment.Create(policy.Id, SysAiQuotaAssignment.DeptSubjectType, 10, ""),
            SysAiQuotaAssignment.Create(policy.Id, SysAiQuotaAssignment.GlobalSubjectType,
                SysAiQuotaAssignment.GlobalSubjectId, ""),
            SysAiQuotaAssignment.Create(other.Id, SysAiQuotaAssignment.UserSubjectType, 7, "chat")
        ]);

        var counts = await assignmentRepository.CountByPolicyIdsAsync([policy.Id, other.Id]);

        Assert.Equal(3, counts[policy.Id]);
        Assert.Equal(1, counts[other.Id]);
    }

    [Fact]
    public async Task 批量绑定能识别同主体同模型的既有绑定()
    {
        var policyRepository = new SysAiQuotaPolicyRepository(_fsql);
        var assignmentRepository = new SysAiQuotaAssignmentRepository(_fsql);
        var policy = await AddPolicyAsync(policyRepository, "标准", 10, 1000);
        var existing = SysAiQuotaAssignment.Create(policy.Id, SysAiQuotaAssignment.RoleSubjectType, 5, "chat");
        await assignmentRepository.AddAsync(existing);

        var found = await assignmentRepository.FindExistingAsync(SysAiQuotaAssignment.RoleSubjectType, [5, 6],
            "chat");

        Assert.Single(found);
        Assert.Equal(policy.Id, found[5].PolicyId);
    }

    private static async Task<SysAiQuotaPolicy> AddPolicyAsync(SysAiQuotaPolicyRepository repository,
        string name, int callLimit, int tokenLimit)
    {
        var policy = SysAiQuotaPolicy.Create(name, callLimit, tokenLimit, null);
        await repository.AddAsync(policy);
        return policy;
    }
}
