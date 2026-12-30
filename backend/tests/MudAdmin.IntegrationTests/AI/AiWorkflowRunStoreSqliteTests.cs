using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Persistence.FreeSql.Persistence;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 编排运行态与检查点存储（免装数据库）：Sqlite 临时库承载 sys_ai_workflow_run / sys_ai_workflow_checkpoint
/// 真实映射，覆盖创建读取、开跑 CAS、挂起/恢复状态机、终态不可逆、租约回收扫描与会话时间线。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiWorkflowRunStoreSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_workflow_run_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IAiWorkflowRunStore _runs = null!;
    private IAiWorkflowCheckpointStore _checkpoints = null!;
    private IFreeSql _fsql = null!;

    public AiWorkflowRunStoreSqliteTests(ITestOutputHelper output) => _output = output;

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
        _fsql.CodeFirst.SyncStructure<SysAiWorkflowRun>();
        _fsql.CodeFirst.SyncStructure<SysAiWorkflowCheckpoint>();
        _runs = _provider.GetRequiredService<IAiWorkflowRunStore>();
        _checkpoints = _provider.GetRequiredService<IAiWorkflowCheckpointStore>();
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
    public async Task 运行记录应按主键与幂等键读取()
    {
        var run = await CreateRunAsync("session-a", "chat-1");
        var byId = await _runs.GetAsync(run.Id);
        var byKey = await _runs.GetByRunKeyAsync(run.RunKey);

        Assert.NotNull(byId);
        Assert.Equal(run.Id, byKey!.Id);
        Assert.Equal(AiWorkflowRunStatuses.Pending, byId.Status);
        Assert.Null(await _runs.GetAsync(run.Id + 1));
    }

    [Fact]
    public async Task 开跑CAS只成功一次且写入租约()
    {
        var run = await CreateRunAsync("session-a", "chat-2");
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.True(await _runs.TryStartAsync(run.Id, now, TimeSpan.FromSeconds(30)));
        Assert.False(await _runs.TryStartAsync(run.Id, now, TimeSpan.FromSeconds(30)));

        var stored = await _runs.GetAsync(run.Id);
        Assert.Equal(AiWorkflowRunStatuses.Running, stored!.Status);
        Assert.Equal(now, stored.StartedAt);
        Assert.Equal(now.AddSeconds(30), stored.LeaseExpireAt);
    }

    [Fact]
    public async Task 挂起恢复状态机应按WaitingForUser单飞()
    {
        var run = await CreateRunAsync("session-a", "chat-3");
        var now = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(await _runs.TryStartAsync(run.Id, now, TimeSpan.FromSeconds(30)));
        Assert.True(await _runs.SuspendAsync(run.Id, "node-1", 9L, 1, 10, null, now));

        var suspended = await _runs.GetAsync(run.Id);
        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, suspended!.Status);
        Assert.Equal("node-1", suspended.CurrentNodeId);
        Assert.Equal(9L, suspended.CheckpointId);
        Assert.Null(suspended.LeaseExpireAt);

        // WaitingForUser 只能被 CAS 接管一次：首次成功，并发重复提交失败
        Assert.True(await _runs.TryResumeAsync(run.Id, now.AddMinutes(1), TimeSpan.FromSeconds(30)));
        Assert.False(await _runs.TryResumeAsync(run.Id, now.AddMinutes(2), TimeSpan.FromSeconds(30)));
        Assert.Equal(AiWorkflowRunStatuses.Running, (await _runs.GetAsync(run.Id))!.Status);

        var pending = await CreateRunAsync("session-a", "chat-4");
        Assert.False(await _runs.TryResumeAsync(pending.Id, now, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task 终态不可逆且拒绝再迁移()
    {
        var run = await CreateRunAsync("session-a", "chat-5");
        var now = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(await _runs.TryStartAsync(run.Id, now, TimeSpan.FromSeconds(30)));
        Assert.True(await _runs.CompleteAsync(run.Id, AiWorkflowRunStatuses.Succeeded, null, null,
            2, 20, null, now.AddSeconds(5)));

        var finished = await _runs.GetAsync(run.Id);
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, finished!.Status);
        Assert.Null(finished.LeaseExpireAt);

        Assert.False(await _runs.CompleteAsync(run.Id, AiWorkflowRunStatuses.Failed, "x", null,
            2, 20, null, now.AddSeconds(6)));
        Assert.False(await _runs.TryResumeAsync(run.Id, now.AddSeconds(7), TimeSpan.FromSeconds(30)));
        Assert.False(await _runs.TryStartAsync(run.Id, now.AddSeconds(8), TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task 叫停CAS活动运行应成功并释放租约()
    {
        var run = await CreateRunAsync("session-a", "chat-cancel-1");
        var now = new DateTime(2026, 1, 6, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(await _runs.TryStartAsync(run.Id, now, TimeSpan.FromSeconds(30)));

        var cancelledAt = now.AddMinutes(1);
        Assert.True(await _runs.TryCancelAsync(run.Id, cancelledAt));

        var stored = await _runs.GetAsync(run.Id);
        Assert.Equal(AiWorkflowRunStatuses.Cancelled, stored!.Status);
        Assert.Equal(AiOrchestrationRunCodes.ExecutionCancelled, stored.ErrorCode);
        Assert.Equal(cancelledAt, stored.FinishedAt);
        Assert.Null(stored.LeaseExpireAt);

        // 终态不可逆：二次叫停不再迁移
        Assert.False(await _runs.TryCancelAsync(run.Id, cancelledAt.AddMinutes(1)));
    }

    [Fact]
    public async Task 叫停WaitingForUser应成功且补写挂起节点定位()
    {
        var run = await CreateRunAsync("session-a", "chat-cancel-2");
        var now = new DateTime(2026, 1, 7, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(await _runs.TryStartAsync(run.Id, now, TimeSpan.FromSeconds(30)));
        Assert.True(await _runs.SuspendAsync(run.Id, "node-9", 9L, 1, 10, null, now));

        Assert.True(await _runs.TryCancelAsync(run.Id, now.AddMinutes(1)));

        var stored = await _runs.GetAsync(run.Id);
        Assert.Equal(AiWorkflowRunStatuses.Cancelled, stored!.Status);
        Assert.Equal(AiOrchestrationRunCodes.ExecutionCancelled, stored.ErrorCode);
        Assert.Null(stored.LeaseExpireAt);
    }

    [Fact]
    public async Task 叫停非活动状态应返回false且不迁移()
    {
        var pending = await CreateRunAsync("session-a", "chat-cancel-3");
        var now = new DateTime(2026, 1, 8, 0, 0, 0, DateTimeKind.Utc);
        Assert.False(await _runs.TryCancelAsync(pending.Id, now));
        Assert.Equal(AiWorkflowRunStatuses.Pending, (await _runs.GetAsync(pending.Id))!.Status);

        var finished = await CreateRunAsync("session-a", "chat-cancel-4");
        Assert.True(await _runs.TryStartAsync(finished.Id, now, TimeSpan.FromSeconds(30)));
        Assert.True(await _runs.CompleteAsync(finished.Id, AiWorkflowRunStatuses.Succeeded, null, null,
            1, 1, null, now.AddSeconds(1)));
        Assert.False(await _runs.TryCancelAsync(finished.Id, now.AddMinutes(1)));
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, (await _runs.GetAsync(finished.Id))!.Status);
    }

    [Fact]
    public async Task 并发叫停只允许一方成功()
    {
        var run = await CreateRunAsync("session-a", "chat-cancel-5");
        var now = new DateTime(2026, 1, 9, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(await _runs.TryStartAsync(run.Id, now, TimeSpan.FromSeconds(30)));

        var first = _runs.TryCancelAsync(run.Id, now.AddSeconds(1));
        var second = _runs.TryCancelAsync(run.Id, now.AddSeconds(2));
        var results = await Task.WhenAll(first, second);

        Assert.Single(results, static result => result);
        Assert.Equal(AiWorkflowRunStatuses.Cancelled, (await _runs.GetAsync(run.Id))!.Status);
    }

    [Fact]
    public async Task 回收扫描只列出租约过期的Running记录()
    {
        var now = new DateTime(2026, 1, 4, 0, 0, 0, DateTimeKind.Utc);
        var expired = await CreateRunAsync("session-b", "chat-6");
        Assert.True(await _runs.TryStartAsync(expired.Id, now.AddMinutes(-10), TimeSpan.FromMinutes(5)));

        var fresh = await CreateRunAsync("session-b", "chat-7");
        Assert.True(await _runs.TryStartAsync(fresh.Id, now, TimeSpan.FromMinutes(5)));

        var waiting = await CreateRunAsync("session-b", "chat-8");
        Assert.True(await _runs.TryStartAsync(waiting.Id, now, TimeSpan.FromMinutes(5)));
        Assert.True(await _runs.SuspendAsync(waiting.Id, "n", 1L, 1, 1, null, now));

        var reclaimed = await _runs.ListExpiredRunningAsync(now, 10);

        Assert.Contains(reclaimed, run => run.Id == expired.Id);
        Assert.DoesNotContain(reclaimed, run => run.Id == fresh.Id);
        Assert.DoesNotContain(reclaimed, run => run.Id == waiting.Id);
    }

    [Fact]
    public async Task 会话时间线按创建时间倒序并受limit约束()
    {
        var first = await CreateRunAsync("session-c", "chat-9", new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc));
        var second = await CreateRunAsync("session-c", "chat-10", new DateTime(2026, 1, 5, 0, 0, 1, DateTimeKind.Utc));
        await CreateRunAsync("session-d", "chat-11");

        var rows = await _runs.ListBySessionIdAsync("session-c", 1);

        var list = Assert.Single(rows);
        Assert.Equal(second.Id, list.Id);
        Assert.NotEqual(first.Id, list.Id);
    }

    [Fact]
    public async Task 检查点按游标取最近一条且列表升序()
    {
        var runId = (await CreateRunAsync("session-e", "chat-12")).Id;
        await _checkpoints.AppendAsync(new SysAiWorkflowCheckpoint
        {
            RunId = runId, NodeId = "a", Cursor = 1, StateJson = "{}", DslHash = "h1",
            WorkflowSchemaVersion = 1, CompilerVersion = "c1"
        });
        await _checkpoints.AppendAsync(new SysAiWorkflowCheckpoint
        {
            RunId = runId, NodeId = "b", Cursor = 3, StateJson = "{}", DslHash = "h1",
            WorkflowSchemaVersion = 1, CompilerVersion = "c1"
        });
        await _checkpoints.AppendAsync(new SysAiWorkflowCheckpoint
        {
            RunId = runId, NodeId = "c", Cursor = 2, StateJson = "{}", DslHash = "h1",
            WorkflowSchemaVersion = 1, CompilerVersion = "c1"
        });

        var latest = await _checkpoints.GetLatestAsync(runId);
        Assert.Equal("b", latest!.NodeId);

        var all = await _checkpoints.ListByRunAsync(runId);
        Assert.Equal(["a", "c", "b"], all.Select(static item => item.NodeId));
        Assert.Null(await _checkpoints.GetLatestAsync(runId + 1));
    }

    private async Task<SysAiWorkflowRun> CreateRunAsync(string sessionId, string runKey,
        DateTime? createTime = null)
    {
        var run = new SysAiWorkflowRun
        {
            CreateTime = createTime,
            Id = IdSeed(),
            RunKey = runKey,
            Source = SysAiWorkflowRun.SourceChat,
            SessionId = sessionId,
            AgentId = 1,
            AgentVersionId = 1,
            OrchestrationMode = AiOrchestrationModes.Graph,
            Status = AiWorkflowRunStatuses.Pending
        };
        return await _runs.CreateAsync(run);
    }

    private static long IdSeed()
    {
        var tick = DateTime.UtcNow.Ticks;
        var counter = Interlocked.Increment(ref _idCounter);
        return Math.Abs(tick % 1_000_000_000 + counter * 7919) + 10_000;
    }

    private static int _idCounter;
}
