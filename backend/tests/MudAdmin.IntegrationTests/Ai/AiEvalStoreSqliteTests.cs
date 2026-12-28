using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Persistence.FreeSql.Persistence;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 评测三表存储（免装数据库）：Sqlite 临时库承载 sys_ai_eval_set / sys_ai_eval_case / sys_ai_eval_run
/// 真实映射，覆盖归属人可见性、用例主键序、评测运行 CAS 与终态不可逆、JSON 明细保真与错误信息截断。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiEvalStoreSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_eval_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IAiEvalSetStore _sets = null!;
    private IAiEvalCaseStore _cases = null!;
    private IAiEvalRunStore _runs = null!;
    private IFreeSql _fsql = null!;

    public AiEvalStoreSqliteTests(ITestOutputHelper output) => _output = output;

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
        services.AddMudAdminAiOrchestrationModule(configuration);

        _provider = services.BuildServiceProvider();
        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysAiEvalSet>();
        _fsql.CodeFirst.SyncStructure<SysAiEvalCase>();
        _fsql.CodeFirst.SyncStructure<SysAiEvalRun>();
        _sets = _provider.GetRequiredService<IAiEvalSetStore>();
        _cases = _provider.GetRequiredService<IAiEvalCaseStore>();
        _runs = _provider.GetRequiredService<IAiEvalRunStore>();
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
    public async Task 评测集应按归属人过滤且同步用例数()
    {
        var mine = await CreateSetAsync(IdSeed(), "我的回归", ownerUserId: 9,
            new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        var other = await CreateSetAsync(IdSeed(), "他人回归", ownerUserId: 8,
            new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc));

        await CreateCaseAsync(IdSeed(), mine.Id, """{"query":"在吗","variables":{"city":"杭州"}}""");
        await CreateCaseAsync(IdSeed(), mine.Id, """{"query":"在吗","variables":{}}""");

        Assert.True(await _sets.SetCasesCountAsync(mine.Id, 2, DateTime.UtcNow));
        Assert.False(await _sets.SetCasesCountAsync(mine.Id + 1, 2, DateTime.UtcNow));

        var stored = await _sets.GetAsync(mine.Id);
        Assert.Equal(2, stored!.CasesCount);

        var visible = await _sets.ListByOwnerAsync(9, 10);
        Assert.Contains(visible, item => item.Id == mine.Id);
        Assert.DoesNotContain(visible, item => item.Id == other.Id);

        var all = await _sets.ListByOwnerAsync(null, 10);
        Assert.Equal(2, all.Count);
        Assert.True(all[0].CreateTime >= all[1].CreateTime);

        var limited = await _sets.ListByOwnerAsync(null, 1);
        Assert.Single(limited);
    }

    [Fact]
    public async Task 用例应按主键升序稳定读取()
    {
        var set = await CreateSetAsync(IdSeed(), "排序", ownerUserId: 1, DateTime.UtcNow);
        await CreateCaseAsync(set.Id + 30, set.Id, "{}");
        await CreateCaseAsync(set.Id + 10, set.Id, "{}");
        await CreateCaseAsync(set.Id + 20, set.Id, "{}");
        await CreateCaseAsync(set.Id + 40, set.Id + 1, "{}");

        var rows = await _cases.ListBySetAsync(set.Id);

        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { set.Id + 10, set.Id + 20, set.Id + 30 },
            rows.Select(static item => item.Id));
    }

    [Fact]
    public async Task 评测运行开跑只成功一次且终态不可逆()
    {
        var run = await CreateRunAsync(IdSeed(), setId: 1);
        var now = new DateTime(2026, 2, 3, 0, 0, 0, DateTimeKind.Utc);

        Assert.True(await _runs.TryStartAsync(run.Id, now));
        Assert.False(await _runs.TryStartAsync(run.Id, now.AddMinutes(1)));

        var running = await _runs.GetAsync(run.Id);
        Assert.Equal(AiEvalRunStatuses.Running, running!.Status);
        Assert.Equal(now, running.StartedAt);

        var report = """{"strategies":[{"label":"基线"}],"cases":[]}""";
        Assert.True(await _runs.CompleteAsync(run.Id, AiEvalRunStatuses.Succeeded, 2, 1, 0.6, report,
            null, null, now.AddMinutes(2)));
        Assert.False(await _runs.CompleteAsync(run.Id, AiEvalRunStatuses.Failed, 2, 1, 0.6, report,
            "EVAL_BATCH_FAILED", "重复收口", now.AddMinutes(3)));
        Assert.False(await _runs.TryStartAsync(run.Id, now.AddMinutes(4)));

        var finished = await _runs.GetAsync(run.Id);
        Assert.Equal(AiEvalRunStatuses.Succeeded, finished!.Status);
        Assert.Equal(report, finished.ReportJson);
        Assert.Null(finished.ErrorCode);
        Assert.Null(await _runs.GetAsync(run.Id + 1));
    }

    [Fact]
    public async Task 失败收口应截断超长错误信息()
    {
        var run = await CreateRunAsync(IdSeed(), setId: 1);
        var now = new DateTime(2026, 2, 4, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(await _runs.TryStartAsync(run.Id, now));

        var longMessage = new string('长', SysAiEvalRun.ErrorMessageMaxLength + 120);
        Assert.True(await _runs.CompleteAsync(run.Id, AiEvalRunStatuses.Failed, 3, 0, 0, null,
            "EVAL_BATCH_FAILED", longMessage, now.AddSeconds(1)));

        var stored = await _runs.GetAsync(run.Id);
        Assert.Equal(SysAiEvalRun.ErrorMessageMaxLength, stored!.ErrorMessage!.Length);
        Assert.Equal("EVAL_BATCH_FAILED", stored.ErrorCode);
        Assert.Equal(AiEvalRunStatuses.Failed, stored.Status);
    }

    [Fact]
    public async Task JSON明细列应原样读写()
    {
        var set = await CreateSetAsync(IdSeed(), "明细", ownerUserId: 1, DateTime.UtcNow);
        var inputJson = "{\"query\":\"第一行\\n第二行\",\"variables\":{\"nested\":{\"ok\":true},\"list\":[1,2,3]}}";
        await CreateCaseAsync(IdSeed(), set.Id, inputJson, expectationJson: "{\"expected\":\"回答含 \\\"引号\\\" 与中文\"}");

        var row = await _cases.ListBySetAsync(set.Id);
        var single = Assert.Single(row);
        Assert.Equal(inputJson, single.InputJson);
        Assert.Contains("引号", single.ExpectationJson);
    }

    private async Task<SysAiEvalSet> CreateSetAsync(long id, string name, long? ownerUserId, DateTime createTime)
    {
        return await _sets.CreateAsync(new SysAiEvalSet
        {
            Id = id,
            Name = name,
            OwnerUserId = ownerUserId,
            AgentId = 1,
            AgentVersionId = 2,
            CreateTime = createTime,
        });
    }

    private async Task<SysAiEvalCase> CreateCaseAsync(long id, long setId, string inputJson,
        string expectationJson = "{\"expected\":\"回答\"}")
    {
        return await _cases.CreateAsync(new SysAiEvalCase
        {
            Id = id,
            SetId = setId,
            Title = $"用例 {id}",
            InputJson = inputJson,
            ExpectationJson = expectationJson,
            Threshold = SysAiEvalCase.DefaultThreshold,
        });
    }

    private async Task<SysAiEvalRun> CreateRunAsync(long id, long setId)
    {
        return await _runs.CreateAsync(new SysAiEvalRun
        {
            Id = id,
            EvalSetId = setId,
            StrategyLabel = "基线 model-a",
            StrategyJson = "[{\"label\":\"基线\",\"modelKey\":\"model-a\",\"replayMode\":\"recorded\"}]",
            Status = AiEvalRunStatuses.Pending,
        });
    }

    private static long IdSeed()
    {
        var tick = DateTime.UtcNow.Ticks;
        var counter = Interlocked.Increment(ref _idCounter);
        return Math.Abs(tick % 1_000_000_000 + counter * 7919) + 10_000;
    }

    private static int _idCounter;
}
