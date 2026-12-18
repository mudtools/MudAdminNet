using FreeSql;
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
}));

public Task InitializeAsync()
{
File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);
_repository = new FlowDefinitionRepository(_fsql, TimeProvider.System, Substitute.For<ITransactionState>());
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
        var transactional = new FlowDefinitionRepository(uowManager.Orm, TimeProvider.System, ActiveTransactionState());
        var locked = await transactional.GetForUpdateAsync(definition.Id);
        await transactional.LockFlowCodeAsync(definition.FlowCode);

        Assert.NotNull(locked);
        Assert.Equal(definition.Id, locked.Id);
        uow.Commit();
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
}
