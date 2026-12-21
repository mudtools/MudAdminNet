using FreeSql;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>技能引用存储：活动引用只统计草稿与已发布智能体版本，归档引用仅出现在全量影响面。</summary>
[Trait("Category", "Component")]
public sealed class AiAgentSkillStoreTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_skill_ref_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql? _fsql;
    private AiAgentSkillStore? _store;

    public AiAgentSkillStoreTests(ITestOutputHelper output) => _output = output;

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
        _fsql.CodeFirst.SyncStructure<SysAiAgent>();
        _fsql.CodeFirst.SyncStructure<SysAiAgentVersion>();
        _fsql.CodeFirst.SyncStructure<SysAiSkill>();
        _fsql.CodeFirst.SyncStructure<SysAiSkillVersion>();
        _fsql.CodeFirst.SyncStructure<AgentSkillRef>();
        _store = new AiAgentSkillStore(_fsql);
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
    public async Task 活动引用排除归档版本且全量引用保留()
    {
        var fsql = _fsql!;
        var store = _store!;
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        fsql.Insert(new SysAiAgent { Id = 1, Name = "报表助手", AgentKey = "report-agent" }).ExecuteAffrows();
        fsql.Insert(new SysAiAgentVersion
        {
            Id = 11, AgentId = 1, VersionNo = 2, Status = SysAiAgentVersion.Published
        }).ExecuteAffrows();
        fsql.Insert(new SysAiAgentVersion
        {
            Id = 12, AgentId = 1, VersionNo = 1, Status = SysAiAgentVersion.Archived
        }).ExecuteAffrows();
        fsql.Insert(new SysAiAgentVersion
        {
            Id = 13, AgentId = 1, VersionNo = 3, Status = SysAiAgentVersion.Draft
        }).ExecuteAffrows();
        fsql.Insert(new SysAiSkill
        {
            Id = 100, Name = "data-report", Status = SystemConstants.Normal, DelFlag = "0", CreateTime = now
        }).ExecuteAffrows();
        fsql.Insert(Version(201, 100, 2, now)).ExecuteAffrows();
        fsql.Insert(Version(101, 100, 1, now)).ExecuteAffrows();
        fsql.Insert(AgentSkillRef.Create(11, 101)).ExecuteAffrows();
        fsql.Insert(AgentSkillRef.Create(12, 101)).ExecuteAffrows();
        fsql.Insert(AgentSkillRef.Create(13, 201)).ExecuteAffrows();

        var active = await store.ListActiveReferencesBySkillVersionIdsAsync([101, 201, 999]);
        var all = await store.ListReferencesBySkillVersionIdsAsync([101, 201, 999]);
        var activeCount = await store.CountActiveReferencesAsync(101);

        Assert.Equal(2, active.Count);
        Assert.DoesNotContain(active, item => item.Status == SysAiAgentVersion.Archived);
        Assert.Equal([13, 11], active.Select(item => item.AgentVersionId).OrderByDescending(id => id));
        Assert.Equal(3, all.Count);
        Assert.Single(all, item => item.AgentVersionId == 12
                                  && item.Status == SysAiAgentVersion.Archived
                                  && item.SkillVersionNo == 1);
        Assert.Equal(1, activeCount);
        Assert.Equal(2, active.Single(item => item.SkillVersionId == 201).SkillVersionNo);
        Assert.DoesNotContain(active, item => item.SkillVersionId == 999);
    }

    private static SysAiSkillVersion Version(long id, long skillId, int versionNo, DateTime createTime)
    {
        var version = SysAiSkillVersion.Create(skillId, versionNo, "描述", "正文", null, id,
            new string('a', 24) + new string('b', 40), 10, null, AiSkillVersionSources.Upload);
        version.Id = id;
        version.CreateTime = createTime;
        return version;
    }
}
