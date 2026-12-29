using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Demo;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using NSubstitute;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>请假详情回填流程编码：流程实例业务主键为 leave:{id}，不能按裸数字 id 命中。</summary>
public sealed class TestLeaveQuerySqliteTests : IAsyncLifetime
{
    private const long LeaveId = 12L;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_leave_query_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private GetTestLeaveQueryHandler _handler = null!;

private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
"test_leave_query",
fsql =>
{
new WorkflowEntityMappings().Apply(fsql);
fsql.CodeFirst.SyncStructure<TestLeave>();
fsql.CodeFirst.SyncStructure<FlowInstance>();
fsql.CodeFirst.SyncStructure<FlowDefinition>();
}));

public Task InitializeAsync()
{
File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);

var leave = TestLeave.Create("事假", new DateTime(2026, 11, 18), new DateTime(2026, 11, 19), "测试", WorkflowStatus.Draft);
        leave.Id = LeaveId;
        leave.ApplyCode = "LEAVE-20261118-0001";
        leave.CreateBy = 7;
        _fsql.Insert(leave).ExecuteAffrows();

        _fsql.Insert(new FlowDefinition
        {
            Id = 1,
            FlowCode = TestLeaveCodes.DefaultFlowCode,
            FlowName = "请假流程",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published
        }).ExecuteAffrows();
        _fsql.Insert(new FlowDefinition
        {
            Id = 2,
            FlowCode = "other_flow",
            FlowName = "其它流程",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published
        }).ExecuteAffrows();
        _fsql.Insert(new FlowInstance
        {
            Id = 1,
            DefinitionId = 1,
            BusinessId = TestLeaveCodes.BusinessIdOf(LeaveId),
            NodeType = WorkflowNodeType.Between,
            NodeCode = "apply",
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = 7
        }).ExecuteAffrows();
        // 裸数字主键的历史实例不应被命中
        _fsql.Insert(new FlowInstance
        {
            Id = 2,
            DefinitionId = 2,
            BusinessId = LeaveId.ToString(CultureInfo.InvariantCulture),
            NodeType = WorkflowNodeType.Between,
            NodeCode = "apply",
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = 7
        }).ExecuteAffrows();

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(new LoginUser { UserId = 7 });
        _handler = new GetTestLeaveQueryHandler(_fsql, currentUser, Substitute.For<IDataScopeService>());
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 详情_按业务主键回填请假流程编码()
    {
        var vo = await _handler.Handle(new GetTestLeaveQuery(LeaveId), CancellationToken.None);

        Assert.NotNull(vo);
        Assert.Equal("LEAVE-20261118-0001", vo.ApplyCode);
        Assert.Equal(TestLeaveCodes.DefaultFlowCode, vo.FlowCode);
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
        return Task.CompletedTask;
    }
}
