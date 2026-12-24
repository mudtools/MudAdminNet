using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Controllers;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Models;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 评测端点行为用例（免装数据库）：真实 SQLite 存储 + 控制器直调，守护列表/详情归属可见性、
/// 由轨迹创建评测集、批跑聚合报告解析与回放时间线/diff 只读口径。
/// </summary>
[Trait("Category", "Integration")]
public sealed class AiEvalEndpointTests : IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_eval_endpoint_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _fsql = null!;
    private IAiEvalSetStore _sets = null!;
    private IAiEvalCaseStore _cases = null!;
    private IAiEvalRunStore _runs = null!;
    private IExecutionEventStore _events = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false",
                [$"{AiReplayOptions.SectionName}:Enabled"] = "true",
                [$"{AiReplayOptions.SectionName}:MaxEvalParallel"] = "2"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration);
        services.AddMudAdminAiOrchestrationModule(configuration);
        // 模块内 TryAdd 兜底之后追加替身：解析单服务时后者覆盖（与宿主 AI 层适配器同口径）
        services.AddScoped<IAiEvalExecutionPort, FakeEvalExecutor>();
        services.AddScoped<IAiNodeModelInvoker, FakeJudgeInvoker>();

        _provider = services.BuildServiceProvider();
        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysAiEvalSet>();
        _fsql.CodeFirst.SyncStructure<SysAiEvalCase>();
        _fsql.CodeFirst.SyncStructure<SysAiEvalRun>();
        _fsql.CodeFirst.SyncStructure<SysAiExecutionEvent>();
        _sets = _provider.GetRequiredService<IAiEvalSetStore>();
        _cases = _provider.GetRequiredService<IAiEvalCaseStore>();
        _runs = _provider.GetRequiredService<IAiEvalRunStore>();
        _events = _provider.GetRequiredService<IExecutionEventStore>();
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
        catch (IOException)
        {
            // 临时库被占用时忽略：不影响用例结论
        }
    }

    [Fact]
    public async Task 评测集列表应按归属人过滤且超管可见全部()
    {
        await CreateSetAsync(IdSeed(), "我的回归", ownerUserId: 9,
            new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc));
        await CreateSetAsync(IdSeed(), "他人回归", ownerUserId: 8,
            new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));

        var mine = await CreateController(user: 9).Sets(null, CancellationToken.None);
        Assert.True(R.IsSuccess(mine));
        var single = Assert.Single(mine.Data!);
        Assert.Equal("我的回归", single.Name);
        Assert.Equal(9, single.OwnerUserId);

        var all = await CreateController(admin: true).Sets(null, CancellationToken.None);
        Assert.True(R.IsSuccess(all));
        Assert.Equal(2, all.Data!.Count);
        Assert.True(all.Data[0].CreateTime >= all.Data[1].CreateTime);

        var limited = await CreateController(admin: true).Sets(1, CancellationToken.None);
        Assert.True(R.IsSuccess(limited));
        Assert.Single(limited.Data!);
    }

    [Fact]
    public async Task 评测集详情应对不存在与越权返回失败()
    {
        var set = await CreateSetAsync(IdSeed(), "归属", ownerUserId: 9, DateTime.UtcNow);
        await CreateCaseAsync(IdSeed(), set.Id);

        var found = await CreateController(user: 9).SetDetail(set.Id, CancellationToken.None);
        Assert.True(R.IsSuccess(found));
        Assert.Equal(set.Id, found.Data!.Set.Id);
        Assert.Single(found.Data.Cases);

        var missing = await CreateController(user: 9).SetDetail(set.Id + 1, CancellationToken.None);
        Assert.True(R.IsError(missing));

        var forbidden = await CreateController(user: 8).SetDetail(set.Id, CancellationToken.None);
        Assert.True(R.IsError(forbidden));

        var admin = await CreateController(admin: true).SetDetail(set.Id, CancellationToken.None);
        Assert.True(R.IsSuccess(admin));
    }

    [Fact]
    public async Task 由轨迹创建评测集应取当前用户为归属人()
    {
        var runId = IdSeed();
        await _events.AppendAsync(new AiExecutionEventWrite(runId, AiExecutionEventTypes.NodeFinished, "end",
            null, """{"nodeId":"end","content":"杭州明日晴","terminal":true}"""));

        var created = await CreateController(user: 9).CreateFromRuns(
            new AiEvalSetCreateRequest("天气回归", "线上轨迹", AgentId: 1, AgentVersionId: 2,
                SourceRunIds: [runId], Threshold: 0.6),
            CancellationToken.None);

        Assert.True(R.IsSuccess(created));
        Assert.Equal(9, created.Data!.Set.OwnerUserId);
        var single = Assert.Single(created.Data.Cases);
        Assert.Equal(runId, single.SourceRunId);
        using var input = System.Text.Json.JsonDocument.Parse(single.InputJson);
        Assert.Equal(runId, input.RootElement.GetProperty("sourceRunId").GetInt64());
        using var expectation = System.Text.Json.JsonDocument.Parse(single.ExpectationJson);
        Assert.Equal("杭州明日晴", expectation.RootElement.GetProperty("expected").GetString());
    }

    [Fact]
    public async Task 批跑应执行并写回可解析的回归报告()
    {
        var set = await CreateSetAsync(IdSeed(), "批跑", ownerUserId: 9, DateTime.UtcNow);
        await CreateCaseAsync(IdSeed(), set.Id);

        var run = await CreateController(user: 9).BatchRun(set.Id,
            new AiEvalBatchRunRequest(
            [
                new AiEvalStrategyRequest("基线", "model-a"),
                new AiEvalStrategyRequest("对照", "model-b", FreezeTools: false)
            ]),
            CancellationToken.None);

        Assert.True(R.IsSuccess(run));
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Data!.Status);
        Assert.Equal(2, run.Data.TotalCases);
        Assert.Equal(2, run.Data.PassedCases);
        Assert.NotNull(run.Data.Report);
        Assert.Equal(2, run.Data.Report!.Strategies.Count);
        Assert.All(run.Data.Report.Cases, item => Assert.True(item.Passed));
    }

    [Fact]
    public async Task 运行详情与时间线diff应只读回放生产事件()
    {
        var leftRunId = IdSeed();
        var rightRunId = IdSeed();
        await _events.AppendAsync(new AiExecutionEventWrite(leftRunId, AiExecutionEventTypes.NodeStarted, "a",
            null, """{"nodeId":"a"}"""));
        await _events.AppendAsync(new AiExecutionEventWrite(leftRunId, AiExecutionEventTypes.NodeFinished, "a",
            null, """{"nodeId":"a","content":"相同回答","nextNodeId":"b"}"""));
        await _events.AppendAsync(new AiExecutionEventWrite(rightRunId, AiExecutionEventTypes.NodeFinished, "a",
            null, """{"nodeId":"a","content":"漂移回答","nextNodeId":"c"}"""));

        var controller = CreateController(user: 9);
        var timeline = await controller.Timeline(leftRunId, afterSeq: null, CancellationToken.None);
        Assert.True(R.IsSuccess(timeline));
        Assert.Equal(2, timeline.Data!.Count);

        var incremental = await controller.Timeline(leftRunId, afterSeq: 1, CancellationToken.None);
        Assert.True(R.IsSuccess(incremental));
        var single = Assert.Single(incremental.Data!);
        Assert.Equal(AiExecutionEventTypes.NodeFinished, single.EventType);

        var diff = await controller.Diff(leftRunId, rightRunId, CancellationToken.None);
        Assert.True(R.IsSuccess(diff));
        var difference = Assert.Single(diff.Data!.Differences);
        Assert.True(difference.ContentChanged);
        Assert.True(difference.RouteChanged);
    }

    [Fact]
    public async Task 评测集运行记录应按归属可见且倒序返回()
    {
        var setId = IdSeed();
        await CreateSetAsync(setId, "运行记录集", 9, DateTime.UtcNow.AddMinutes(-10));
        await _runs.CreateAsync(new SysAiEvalRun
        {
            Id = IdSeed(),
            EvalSetId = setId,
            StrategyLabel = "baseline",
            Status = AiEvalRunStatuses.Succeeded,
            TotalCases = 2,
            PassedCases = 1,
            AvgScore = 0.5,
            CreateTime = DateTime.UtcNow.AddMinutes(-5),
        });
        await _runs.CreateAsync(new SysAiEvalRun
        {
            Id = IdSeed(),
            EvalSetId = setId,
            StrategyLabel = "candidate",
            Status = AiEvalRunStatuses.Failed,
            TotalCases = 2,
            PassedCases = 0,
            AvgScore = 0,
            ErrorCode = "MODEL_TIMEOUT",
            CreateTime = DateTime.UtcNow.AddMinutes(-1),
        });

        var owner = CreateController(user: 9);
        var runs = await owner.SetRuns(setId, limit: null, CancellationToken.None);
        Assert.True(R.IsSuccess(runs));
        Assert.Equal(2, runs.Data!.Count);
        Assert.Equal("candidate", runs.Data[0].StrategyLabel);

        var stranger = CreateController(user: 10);
        var denied = await stranger.SetRuns(setId, limit: null, CancellationToken.None);
        Assert.False(R.IsSuccess(denied));

        var admin = CreateController(admin: true);
        var all = await admin.SetRuns(setId, limit: 1, CancellationToken.None);
        Assert.True(R.IsSuccess(all));
        Assert.Single(all.Data!);
    }

    private AiEvalController CreateController(long user = 0, bool admin = false)
    {
        var loginUser = new LoginUser { UserId = user };
        if (admin)
        {
            loginUser.UserId = SystemConstants.SuperAdminUserId;
        }

        var provider = _provider ?? throw new InvalidOperationException("宿主未初始化");
        return new AiEvalController(
            _sets,
            _cases,
            provider.GetRequiredService<IAiEvalRunStore>(),
            provider.GetRequiredService<AiEvalService>(),
            provider.GetRequiredService<AiReplayService>(),
            _events,
            provider.GetRequiredService<IAiWorkflowRunStore>(),
            new FakeCurrentUser(loginUser));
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

    private async Task<SysAiEvalCase> CreateCaseAsync(long id, long setId)
    {
        return await _cases.CreateAsync(new SysAiEvalCase
        {
            Id = id,
            SetId = setId,
            Title = $"用例 {id}",
            InputJson = """{"query":"在吗","variables":{},"sourceRunId":null}""",
            ExpectationJson = """{"expected":"回答"}""",
            Threshold = SysAiEvalCase.DefaultThreshold,
        });
    }

    private static long IdSeed()
    {
        var tick = DateTime.UtcNow.Ticks;
        var counter = Interlocked.Increment(ref _idCounter);
        return Math.Abs(tick % 1_000_000_000 + counter * 7919) + 10_000;
    }

    private static int _idCounter;

    private sealed class FakeCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser => user;

        public bool IsLoggedIn => user is not null;

        public long? UserId => user?.UserId;

        public long? DeptId => user?.DeptId;

        public string? ClientId => user?.ClientId;

        public bool IsAdmin => user?.IsSuperAdmin ?? false;
    }

    private sealed class FakeEvalExecutor : IAiEvalExecutionPort
    {
        public Task<AiEvalExecutionResult> ExecuteAsync(long agentId, long agentVersionId,
            AiEvalCaseInput input, AiEvalStrategy strategy, CancellationToken ct = default)
            => Task.FromResult(new AiEvalExecutionResult("Succeeded", "回答内容", null, 3, 4));
    }

    private sealed class FakeJudgeInvoker : IAiNodeModelInvoker
    {
        public Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
            => Task.FromResult(new AiNodeModelResult("""{"score":0.9,"reason":"达标"}""", null, 1, 2,
                request.ModelKey, null, false));

        public IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
