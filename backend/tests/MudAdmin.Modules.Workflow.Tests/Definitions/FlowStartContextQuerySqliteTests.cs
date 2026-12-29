using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>发起上下文查询的 SQLite 回归：最新可发起版本、状态过滤与无可用定义错误。</summary>
public sealed class FlowStartContextQuerySqliteTests : IAsyncLifetime
{
    private const string FlowCode = "demo_leave";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_start_context_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private FlowDefinitionRepository _repository = null!;

private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
"flow_start_context",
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
_repository = new FlowDefinitionRepository(_fsql, TimeProvider.System,
    Substitute.For<ITransactionState>(), Substitute.For<ICurrentUser>());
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
    public async Task 发起上下文_按主键选择最新已发布且激活定义并跳过不可用版本()
    {
        await InsertAsync(1, FlowCode, WorkflowPublishStatus.Published, WorkflowActivityStatus.Active, 1, "99");
        await InsertAsync(2, FlowCode, WorkflowPublishStatus.Published, WorkflowActivityStatus.Active, 2, "2");
        await InsertAsync(3, FlowCode, WorkflowPublishStatus.Unpublished, WorkflowActivityStatus.Active, 3);
        await InsertAsync(4, FlowCode, WorkflowPublishStatus.Expired, WorkflowActivityStatus.Active, 4);
        await InsertAsync(5, FlowCode, WorkflowPublishStatus.Published, WorkflowActivityStatus.Suspended, 5);
        await InsertAsync(6, FlowCode, WorkflowPublishStatus.Published, WorkflowActivityStatus.Active, 6, "1");
        await InsertAsync(7, FlowCode, WorkflowPublishStatus.Published, WorkflowActivityStatus.Active, 7, delFlag: "1");
        await InsertAsync(8, "other_flow", WorkflowPublishStatus.Published, WorkflowActivityStatus.Active, 8);
        var handler = new GetFlowStartContextQueryHandler(_repository);

        var context = await handler.Handle(new GetFlowStartContextQuery($" {FlowCode} "), CancellationToken.None);

        Assert.Equal(6L, context.DefinitionId);
        Assert.Equal("6", context.DesignRevision);
        Assert.Equal(FlowCode, context.FlowCode);
    }

    [Fact]
    public async Task 发起上下文_无已发布且激活定义时返回中文领域错误()
    {
        await InsertAsync(1, FlowCode, WorkflowPublishStatus.Unpublished, WorkflowActivityStatus.Active, 1);
        await InsertAsync(2, FlowCode, WorkflowPublishStatus.Published, WorkflowActivityStatus.Suspended, 2);
        var handler = new GetFlowStartContextQueryHandler(_repository);

        var error = await Assert.ThrowsAsync<DomainException>(() =>
            handler.Handle(new GetFlowStartContextQuery(FlowCode), CancellationToken.None).AsTask());

        Assert.Equal($"流程【{FlowCode}】未发布或已挂起，无法发起", error.Message);
    }

    private async Task InsertAsync(long id, string flowCode, int publishStatus, int activityStatus,
        long designRevision, string version = "1", string? delFlag = null)
    {
        await _repository.AddAsync(new FlowDefinition
        {
            Id = id,
            FlowCode = flowCode,
            FlowName = flowCode,
            Version = version,
            IsPublish = publishStatus,
            ActivityStatus = activityStatus,
            DesignRevision = designRevision,
            DelFlag = delFlag
        });
    }
}
