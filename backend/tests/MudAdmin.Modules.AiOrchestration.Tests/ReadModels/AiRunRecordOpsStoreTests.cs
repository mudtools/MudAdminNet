using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dtos;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.Modules.AiOrchestration.Tests.ReadModels;

/// <summary>
/// 运行记录运维读模型（编排图运行 / 评测运行）：真实 sqlite 映射下验证筛选、排序、分页与可见性口径。
/// </summary>
public sealed class AiRunRecordOpsStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-run-ops-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiWorkflowRunOpsQueries _workflowRuns;
    private readonly AiEvalRunOpsQueries _evalRuns;
    private readonly AiWorkflowRunStore _runStore;
    private readonly AiEvalRunStore _evalStore;

    public AiRunRecordOpsStoreTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        new AiOrchestrationEntityMappings().Apply(_fsql);
        _fsql.CodeFirst.SyncStructure(typeof(SysAiWorkflowRun), typeof(SysAiEvalRun), typeof(SysAiEvalSet));
        var ids = new SequentialIdGenerator(1_000);
        var runStore = new AiWorkflowRunStore(_fsql, ids, TimeProvider.System,
            NullLogger<AiWorkflowRunStore>.Instance);
        var evalStore = new AiEvalRunStore(_fsql, ids, TimeProvider.System, NullLogger<AiEvalRunStore>.Instance);
        _workflowRuns = new AiWorkflowRunOpsQueries(_fsql);
        _evalRuns = new AiEvalRunOpsQueries(_fsql);
        _runStore = runStore;
        _evalStore = evalStore;
    }

    public void Dispose()
    {
        _fsql.Dispose();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task 编排运行运维列表应按来源状态智能体过滤并按触发时刻倒序分页()
    {
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await _runStore.CreateAsync(NewRun(1, AiWorkflowRunSources.Automation, AiWorkflowRunStatuses.Failed,
            agentId: 7, baseTime.AddMinutes(1)));
        await _runStore.CreateAsync(NewRun(2, AiWorkflowRunSources.Automation, AiWorkflowRunStatuses.Failed,
            agentId: 7, baseTime.AddMinutes(2)));
        await _runStore.CreateAsync(NewRun(3, AiWorkflowRunSources.Chat, AiWorkflowRunStatuses.Succeeded,
            agentId: 7, baseTime.AddMinutes(3)));
        await _runStore.CreateAsync(NewRun(4, AiWorkflowRunSources.Chat, AiWorkflowRunStatuses.Failed,
            agentId: 9, baseTime.AddMinutes(4)));

        var page = await _workflowRuns.ListAsync(new AiWorkflowRunOpsFilter(
            Source: AiWorkflowRunSources.Automation, Status: AiWorkflowRunStatuses.Failed, AgentId: 7,
            BeginUtc: baseTime.AddMinutes(1), EndExclusiveUtc: baseTime.AddMinutes(2), PageNum: 1, PageSize: 20));

        var row = Assert.Single(page.Rows);
        Assert.Equal(1, page.Total);
        Assert.Equal(1, row.Id);
        Assert.Equal(7, row.AgentId);

        var all = await _workflowRuns.ListAsync(new AiWorkflowRunOpsFilter(PageNum: 2, PageSize: 2));
        Assert.Equal(4, all.Total);
        Assert.Equal([2L, 1L], all.Rows.Select(item => item.Id).ToArray());
        Assert.Equal(2, AiRunRecordViews.ToWorkflowOpsItem(all.Rows.First()).UsedNodes);
    }

    [Fact]
    public async Task 评测运行运维列表应按评测集归属过滤并回填集合名称()
    {
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var sets = new AiEvalSetStore(_fsql, new SequentialIdGenerator(100), TimeProvider.System);
        await sets.CreateAsync(new SysAiEvalSet
        {
            Id = 11, Name = "集合甲", AgentId = 1, AgentVersionId = 1, OwnerUserId = 10, CreateTime = baseTime
        });
        await sets.CreateAsync(new SysAiEvalSet
        {
            Id = 12, Name = "集合乙", AgentId = 1, AgentVersionId = 1, OwnerUserId = 20, CreateTime = baseTime
        });
        await _evalStore.CreateAsync(NewEvalRun(101, 11, AiEvalRunStatuses.Succeeded, baseTime.AddMinutes(1)));
        await _evalStore.CreateAsync(NewEvalRun(102, 12, AiEvalRunStatuses.Failed, baseTime.AddMinutes(2)));
        await _evalStore.CreateAsync(NewEvalRun(103, 12, AiEvalRunStatuses.Succeeded, baseTime.AddMinutes(3)));

        var owned = await _evalRuns.ListAsync(new AiEvalRunOpsFilter(), ownerUserId: 10);
        Assert.Equal(1, owned.Total);
        var ownedRow = Assert.Single(owned.Rows);
        Assert.Equal(101, ownedRow.Run.Id);
        Assert.Equal("集合甲", ownedRow.EvalSetName);

        var all = await _evalRuns.ListAsync(new AiEvalRunOpsFilter(), ownerUserId: null);
        Assert.Equal(3, all.Total);
        Assert.Equal([103L, 102L, 101L], all.Rows.Select(item => item.Run.Id).ToArray());

        var filtered = await _evalRuns.ListAsync(
            new AiEvalRunOpsFilter(Status: AiEvalRunStatuses.Failed, EvalSetId: 12,
                BeginUtc: baseTime.AddMinutes(1), EndExclusiveUtc: baseTime.AddMinutes(3)), ownerUserId: null);
        var filteredRow = Assert.Single(filtered.Rows);
        Assert.Equal(102, filteredRow.Run.Id);
        Assert.Equal("集合乙", filteredRow.EvalSetName);

        var nobody = await _evalRuns.ListAsync(new AiEvalRunOpsFilter(), ownerUserId: 999);
        Assert.Equal(0, nobody.Total);
    }

    private static SysAiWorkflowRun NewRun(long id, string source, string status, long agentId, DateTime createTime)
        => new()
        {
            Id = id,
            RunKey = $"run-{id}",
            Source = source,
            AgentId = agentId,
            AgentVersionId = agentId * 10,
            OrchestrationMode = AiOrchestrationModes.Graph,
            Status = status,
            UsedNodes = (int)id,
            BudgetNodes = 10,
            CreateTime = createTime,
            UpdateTime = createTime,
        };

    private static SysAiEvalRun NewEvalRun(long id, long setId, string status, DateTime createTime)
        => new()
        {
            Id = id,
            EvalSetId = setId,
            StrategyLabel = "基线",
            StrategyJson = "[]",
            Status = status,
            TotalCases = 3,
            PassedCases = 2,
            AvgScore = 0.8,
            CreateTime = createTime,
            UpdateTime = createTime,
        };

    /// <summary>顺序主键生成器：测试内可控、不依赖时钟。</summary>
    private sealed class SequentialIdGenerator(long start) : IIdGenerator
    {
        private long _next = start;

        public long NextId() => Interlocked.Increment(ref _next);
    }
}
