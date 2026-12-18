using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 令牌仓储语义（Sqlite 临时库）：同一汇聚组内分支唯一、到达计数原子消费作用域令牌、
/// 取消/级联删除释放唯一约束，供退回重走时重新分裂。
/// </summary>
public sealed class FlowTokenSqliteTests : IAsyncLifetime
{
    private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
        "flow_token",
        fsql =>
        {
            new WorkflowEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<FlowInstance>();
            fsql.CodeFirst.SyncStructure<FlowTask>();
            fsql.CodeFirst.SyncStructure<FlowTaskUser>();
            fsql.CodeFirst.SyncStructure<FlowHisTask>();
            fsql.CodeFirst.SyncStructure<FlowCc>();
            fsql.CodeFirst.SyncStructure<FlowEventWait>();
            fsql.CodeFirst.SyncStructure<FlowToken>();
            // 与 Infrastructure/Install/UniqueIndexInstaller 安装的索引一致
            fsql.Ado.ExecuteNonQuery(
                "CREATE UNIQUE INDEX uk_flow_token_join ON flow_token (instance_id, join_group, branch_key)");
            fsql.Ado.ExecuteNonQuery(
                "CREATE UNIQUE INDEX uk_flow_instance_active_business ON flow_instance (active_business_key)");
        }));

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_token_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowEngineRepository _repository = null!;

    public Task InitializeAsync()
    {
        File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new WorkflowEntityMappings().Apply(_fsql);
        _repository = new FlowEngineRepository(_fsql, TimeProvider.System);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
        return Task.CompletedTask;
    }

    private static FlowToken NewToken(long id, long instanceId, string nodeCode, string status,
        string? branchKey = null, string? joinGroup = null, int joinExpect = 0)
        => new()
        {
            Id = id,
            InstanceId = instanceId,
            NodeCode = nodeCode,
            NodeType = WorkflowNodeType.Between,
            NodeKind = "approval",
            Status = status,
            BranchKey = branchKey,
            JoinGroup = joinGroup,
            JoinExpect = joinExpect
        };

    private async Task<IReadOnlyList<FlowToken>> GetJoinWaitTokensAsync(long instanceId, string joinGroup)
        => (await _repository.GetTokensAsync(instanceId))
            .Where(token => token.JoinGroup == joinGroup && token.Status == WorkflowTokenStatus.WaitingJoin)
            .ToList();

    [Fact]
    public async Task 同一汇聚组同一分支_唯一约束拒绝重复等待令牌()
    {
        await _repository.AddTokensAsync([
            NewToken(1, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2)
        ]);

        await Assert.ThrowsAnyAsync<Exception>(async () => await _repository.AddTokensAsync([
            NewToken(2, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2)
        ]));
        Assert.Single(await GetJoinWaitTokensAsync(100, "join"));
    }

    [Fact]
    public async Task 完成置空汇聚组_同分支可再次登记()
    {
        var parked = NewToken(1, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2);
        await _repository.AddTokensAsync([parked]);

        parked.Status = WorkflowTokenStatus.Completed;
        parked.JoinGroup = null;
        Assert.True(await _repository.UpdateTokenAsync(parked));

        // 更新版本号已自增，再次登记同分支不触发唯一约束
        await _repository.AddTokensAsync([
            NewToken(2, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2)
        ]);
        Assert.Single(await GetJoinWaitTokensAsync(100, "join"));
    }

    [Fact]
    public async Task 到达汇聚_只有集齐期望值的一方继续放行()
    {
        await _repository.AddTokensAsync([
            NewToken(10, 100, "split", WorkflowTokenStatus.Active, null, "join", 2)
        ]);

        Assert.False(await _repository.ArriveJoinTokenAsync(10));
        Assert.True(await _repository.ArriveJoinTokenAsync(10));
        // 作用域令牌已消费（完成并退出汇聚组），重复到达不再放行
        Assert.False(await _repository.ArriveJoinTokenAsync(10));

        var scope = await _repository.GetTokenAsync(10);
        Assert.Equal(WorkflowTokenStatus.Completed, scope!.Status);
        Assert.Null(scope.JoinGroup);
        Assert.Equal(2, scope.JoinArrived);
    }

    [Fact]
    public async Task 汇聚获胜_集合更新完成全部等待令牌并自增版本()
    {
        await _repository.AddTokensAsync([
            NewToken(1, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2),
            NewToken(2, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#1", "join", 2)
        ]);

        Assert.Equal(2, await _repository.CompleteJoinWaitTokensAsync(100, "join"));
        Assert.Empty(await GetJoinWaitTokensAsync(100, "join"));
        Assert.All(await _repository.GetTokensAsync(100), token =>
        {
            Assert.Equal(WorkflowTokenStatus.Completed, token.Status);
            Assert.Null(token.JoinGroup);
            Assert.Equal(1, token.Version);
        });
        Assert.Equal(0, await _repository.CompleteJoinWaitTokensAsync(100, "join"));
    }

    [Fact]
    public async Task 更新令牌_版本冲突返回失败()
    {
        var token = NewToken(1, 100, "approve", WorkflowTokenStatus.Active);
        await _repository.AddTokensAsync([token]);

        var stale = await _repository.GetTokenAsync(1);
        token.Status = WorkflowTokenStatus.Completed;
        Assert.True(await _repository.UpdateTokenAsync(token));
        Assert.Equal(1, token.Version);

        stale!.Status = WorkflowTokenStatus.Cancelled;
        Assert.False(await _repository.UpdateTokenAsync(stale));
        Assert.Equal(WorkflowTokenStatus.Completed, (await _repository.GetTokenAsync(1))!.Status);
    }

    [Fact]
    public async Task 取消汇聚令牌_退出汇聚组并允许重新分裂()
    {
        await _repository.AddTokensAsync([
            NewToken(1, 100, "split", WorkflowTokenStatus.Active, null, "join", 2),
            NewToken(2, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2)
        ]);

        Assert.Equal(2, await _repository.CancelJoinTokensAsync(100, "join"));
        Assert.Empty(await GetJoinWaitTokensAsync(100, "join"));
        Assert.Null(await _repository.GetJoinScopeTokenAsync(100, "join"));
        Assert.All(await _repository.GetTokensAsync(100),
            token => Assert.Equal(WorkflowTokenStatus.Cancelled, token.Status));

        await _repository.AddTokensAsync([
            NewToken(3, 100, "split", WorkflowTokenStatus.Active, null, "join", 2),
            NewToken(4, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2)
        ]);
        Assert.Single(await GetJoinWaitTokensAsync(100, "join"));
    }

    [Fact]
    public async Task 级联删除实例_释放活跃业务唯一键()
    {
        FlowInstance NewInstance(long id) => new()
        {
            Id = id,
            DefinitionId = 1,
            BusinessId = "deleted-business",
            NodeCode = "apply",
            FlowStatus = WorkflowStatus.Waiting
        };
        await _repository.AddInstanceAsync(NewInstance(100));
        Assert.Equal(1, await _repository.DeleteInstancesCascadeAsync([100]));

        await _repository.AddInstanceAsync(NewInstance(101));
        Assert.Equal("deleted-business", (await _repository.GetInstanceAsync(101))!.BusinessId);
    }

    [Fact]
    public async Task 级联删除实例_令牌随实例逻辑删除并退出汇聚组()
    {
        _fsql.Insert(new FlowInstance
        {
            Id = 100, DefinitionId = 1, BusinessId = "b1", NodeCode = "join"
        }).ExecuteAffrows();
        await _repository.AddTokensAsync([
            NewToken(1, 100, "split", WorkflowTokenStatus.Active, null, "join", 2),
            NewToken(2, 100, "join", WorkflowTokenStatus.WaitingJoin, "split#0", "join", 2)
        ]);

        Assert.Equal(1, await _repository.DeleteInstancesCascadeAsync([100]));

        Assert.Empty(await _repository.GetTokensAsync(100));
        var raw = await _fsql.Select<FlowToken>().ToListAsync();
        Assert.All(raw, token => Assert.Equal("1", token.DelFlag));
        Assert.All(raw, token => Assert.Null(token.JoinGroup));
    }
}
