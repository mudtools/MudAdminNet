using FreeSql;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 技能效果指标读模型：按 [begin, end) 聚合装载 / 去重会话 / 引导工具调用 / 裁剪计数。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiSkillEventMetricsSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_skill_event_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql? _fsql;

    public AiSkillEventMetricsSqliteTests(ITestOutputHelper output) => _output = output;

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
        _fsql.CodeFirst.SyncStructure<SysAiSkillEvent>();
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

    private Task<int> RecordAsync(long skillId, long versionId, string? sessionId, string eventType,
        string? toolName, int? chars, DateTime createTime)
    {
        var fsql = _fsql!;
        return fsql.Insert(new SysAiSkillEvent
        {
            SkillId = skillId,
            SkillVersionId = versionId,
            SessionId = sessionId,
            EventType = eventType,
            ToolName = toolName,
            Chars = chars,
            CreateTime = createTime
        }).ExecuteAffrowsAsync();
    }

    [Fact]
    public async Task 按半开区间统计四类计数且会话去重()
    {
        var fsql = _fsql!;
        var begin = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc);

        // 装载：两次同会话（应去重为 1）+ 一次其他会话 + 区间外两条
        await RecordAsync(100, 201, "session-a", SysAiSkillEvent.TypeLoad, null, 10, begin.AddHours(1));
        await RecordAsync(100, 201, "session-a", SysAiSkillEvent.TypeLoad, null, 12, begin.AddHours(2));
        await RecordAsync(100, 201, "session-b", SysAiSkillEvent.TypeLoad, null, 9, begin.AddHours(3));
        await RecordAsync(100, 201, null, SysAiSkillEvent.TypeLoad, null, 5, begin.AddHours(-1));
        await RecordAsync(100, 201, "session-c", SysAiSkillEvent.TypeLoad, null, 5, end);

        // 引导调用与裁剪：各一条命中，一条区间外
        await RecordAsync(100, 201, "session-a", SysAiSkillEvent.TypeGuidedTool, "doc:search", null,
            begin.AddHours(4));
        await RecordAsync(100, 201, "session-b", SysAiSkillEvent.TypeGuidedTool, "doc:read", null,
            end.AddHours(1));
        await RecordAsync(100, 202, null, SysAiSkillEvent.TypeTrimmed, null, 7, begin.AddHours(5));

        // 其他技能的事件不串入统计
        await RecordAsync(200, 301, "session-x", SysAiSkillEvent.TypeLoad, null, 1, begin.AddHours(6));

        var metrics = await new GetSysAiSkillMetricsQueryHandler(fsql).Handle(
            new GetAiSkillMetricsQuery(100, begin, end), CancellationToken.None);

        Assert.Equal(100, metrics.SkillId);
        Assert.Equal(3, metrics.LoadCount);
        Assert.Equal(2, metrics.SessionCount);
        Assert.Equal(1, metrics.GuidedToolCallCount);
        Assert.Equal(1, metrics.TrimmedCount);
    }

    [Fact]
    public async Task 区间无事件时返回全零()
    {
        var metrics = await new GetSysAiSkillMetricsQueryHandler(_fsql!).Handle(
            new GetAiSkillMetricsQuery(100, null, null), CancellationToken.None);

        Assert.Equal(100, metrics.SkillId);
        Assert.Equal(0, metrics.LoadCount);
        Assert.Equal(0, metrics.SessionCount);
        Assert.Equal(0, metrics.GuidedToolCallCount);
        Assert.Equal(0, metrics.TrimmedCount);
    }
}
