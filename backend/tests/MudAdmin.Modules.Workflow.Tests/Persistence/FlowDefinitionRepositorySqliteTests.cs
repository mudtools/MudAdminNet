using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Persistence.FreeSql.Persistence;
using NSubstitute;


using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>流程定义 revision CAS、发布状态递增与 SQLite 事务锁兼容回归</summary>
public sealed class FlowDefinitionRepositorySqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_definition_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowDefinitionRepository _repository = null!;

private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
"flow_definition_repository",
fsql =>
{
new WorkflowEntityMappings().Apply(fsql);
fsql.CodeFirst.SyncStructure<FlowDefinition>();
fsql.CodeFirst.SyncStructure<FlowNode>();
fsql.CodeFirst.SyncStructure<FlowSkip>();
}));

public Task InitializeAsync()
{
File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);
var user = (ICurrentUser)CurrentUser();
Assert.Equal(1L, user.UserId);
_repository = new FlowDefinitionRepository(_fsql, TimeProvider.System,
    Substitute.For<ITransactionState>(), user);
return Task.CompletedTask;
}

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 更新_按修订号CAS成功递增且过期实体冲突()
    {
        var definition = await InsertAsync(1, "leave");
        var stale = (await _repository.GetAsync(definition.Id))!;

        definition.FlowName = "第一次修改";
        Assert.True(await _repository.UpdateAsync(definition));
        Assert.Equal(1L, definition.DesignRevision);

        stale.FlowName = "过期页面修改";
        var error = await Assert.ThrowsAsync<ConcurrencyConflictException>(() => _repository.UpdateAsync(stale));

        Assert.Contains("刷新", error.Message, StringComparison.Ordinal);
        var current = (await _repository.GetAsync(definition.Id))!;
        Assert.Equal("第一次修改", current.FlowName);
        Assert.Equal(1L, current.DesignRevision);
    }

    [Fact]
    public async Task 发布状态_仅实际变化行递增修订号()
    {
        var definition = await InsertAsync(2, "overtime");

        Assert.Equal(1, await _repository.UpdatePublishStatusAsync([definition.Id], WorkflowPublishStatus.Published));
        var published = (await _repository.GetAsync(definition.Id))!;
        Assert.Equal(WorkflowPublishStatus.Published, published.IsPublish);
        Assert.Equal(1L, published.DesignRevision);

        Assert.Equal(0, await _repository.UpdatePublishStatusAsync([definition.Id], WorkflowPublishStatus.Published));
        var unchanged = (await _repository.GetAsync(definition.Id))!;
        Assert.Equal(1L, unchanged.DesignRevision);
    }

    [Fact]
    public async Task 锁定读取_必须存在事务且SQLite事务内可用()
    {
        var definition = await InsertAsync(3, "locked");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _repository.GetForUpdateAsync(definition.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _repository.LockFlowCodeAsync(definition.FlowCode));

        using var uowManager = new UnitOfWorkManager(_fsql);
        using var uow = uowManager.Begin(Propagation.Required);
        uow.GetOrBeginTransaction();
        var transactional = new FlowDefinitionRepository(uowManager.Orm, TimeProvider.System,
            ActiveTransactionState(), CurrentUser());
        var locked = await transactional.GetForUpdateAsync(definition.Id);
        await transactional.LockFlowCodeAsync(definition.FlowCode);

        Assert.NotNull(locked);
        Assert.Equal(definition.Id, locked.Id);
        uow.Commit();
    }

    [Fact]
    public async Task 差异同步_未变行保留主键且仅变化行写审计()
    {
        var definition = await InsertAsync(4, "sync");

        var start = new FlowNode
        {
            Id = 9001, DefinitionId = definition.Id, NodeType = WorkflowNodeType.Start,
            NodeCode = "start", NodeName = "开始"
        };
        var end = new FlowNode
        {
            Id = 9002, DefinitionId = definition.Id, NodeType = WorkflowNodeType.End,
            NodeCode = "end", NodeName = "结束"
        };
        await _repository.AddNodesAsync([start, end]);
        var skip = new FlowSkip
        {
            Id = 9101, DefinitionId = definition.Id, NowNodeCode = "start",
            NextNodeCode = "end", SkipType = WorkflowSkipType.Pass
        };
        await _repository.AddSkipsAsync([skip]);

        end.NodeName = "结束（改）";
        var next = new FlowNode
        {
            Id = 9003, DefinitionId = definition.Id, NodeType = WorkflowNodeType.Between,
            NodeCode = "next", NodeName = "审批"
        };
        await _repository.SyncGraphAsync(definition.Id, [start, next, end], [skip]);

        var nodes = await _fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == definition.Id)
            .ToListAsync();
        Assert.Equal(3, nodes.Count);
        Assert.DoesNotContain(nodes, row => row.DelFlag == "1");

        var startRow = nodes.Single(row => row.NodeCode == "start");
        Assert.Equal(9001L, startRow.Id);
        Assert.Null(startRow.UpdateBy);

        var endRow = nodes.Single(row => row.NodeCode == "end");
        Assert.Equal(9002L, endRow.Id);
        Assert.Equal("结束（改）", endRow.NodeName);
        Assert.Equal(1L, endRow.UpdateBy);
        Assert.NotNull(endRow.UpdateTime);

        var skips = await _fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == definition.Id)
            .ToListAsync();
        var skipRow = Assert.Single(skips);
        Assert.Equal(9101L, skipRow.Id);
        Assert.Null(skipRow.UpdateBy);

        // 再次以同一结构同步：不产生新行、不产生软删累积
        await _repository.SyncGraphAsync(definition.Id, [start, next, end], [skip]);
        Assert.Equal(3, await _fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == definition.Id).CountAsync());
        Assert.Equal(1, await _fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == definition.Id).CountAsync());
    }

    private async Task<FlowDefinition> InsertAsync(long id, string flowCode)
    {
        var definition = new FlowDefinition
        {
            Id = id,
            FlowCode = flowCode,
            FlowName = flowCode,
            Version = "1",
            IsPublish = WorkflowPublishStatus.Unpublished,
            DesignRevision = 0
        };
        await _repository.AddAsync(definition);
        return definition;
    }

    private static ITransactionState ActiveTransactionState()
    {
        var state = Substitute.For<ITransactionState>();
        state.IsActive.Returns(true);
        return state;
    }

    private static FakeCurrentUser CurrentUser()
        => new FakeCurrentUser { LoginUser = new LoginUser { UserId = 1 } };

    // NSubstitute 未路由默认接口属性（UserId 返回 null），仓储测试改用显式假实现
    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser? LoginUser { get; set; }
    }
}
