using FreeSql;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using NSubstitute;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 监控概览（Sqlite 临时库）与 AI 表单生成 Handler 的门禁：
/// 计数口径（进行中/已结束/待办/到期事件/自动通过率）与生成结果二次校验。
/// </summary>
public sealed class WorkflowMonitorSqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_monitor_{Guid.NewGuid():N}.db");
    private readonly FixedTimeProvider _time = new(new DateTime(2026, 11, 24, 10, 0, 0, DateTimeKind.Utc));
    private IFreeSql _fsql = null!;

private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
"workflow_monitor",
fsql =>
{
new WorkflowEntityMappings().Apply(fsql);
fsql.CodeFirst.SyncStructure<FlowInstance>();
fsql.CodeFirst.SyncStructure<FlowTask>();
fsql.CodeFirst.SyncStructure<FlowHisTask>();
fsql.CodeFirst.SyncStructure<FlowEventWait>();
}));

public async Task InitializeAsync()
{
File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
_fsql = new FreeSqlBuilder()
.UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
.Build();
new WorkflowEntityMappings().Apply(_fsql);

var today = _time.GetUtcNow().UtcDateTime.Date;
        await _fsql.Insert(new List<FlowInstance>
        {
            new()
            {
                Id = 1,
                DefinitionId = 1,
                BusinessId = "finish-1",
                FlowStatus = WorkflowStatus.Finish,
                NodeType = 2,
                NodeCode = "end",
                CreateTime = today.AddDays(-2).AddHours(8),
                UpdateTime = today.AddDays(-1).AddHours(8)
            },
            new()
            {
                Id = 2,
                DefinitionId = 1,
                BusinessId = "waiting-1",
                FlowStatus = WorkflowStatus.Waiting,
                NodeType = 1,
                NodeCode = "review",
                CreateTime = today.AddHours(9),
                UpdateTime = today.AddHours(9)
            }
        }).ExecuteAffrowsAsync();

        await _fsql.Insert(new FlowTask
        {
            Id = 10,
            DefinitionId = 1,
            InstanceId = 2,
            NodeCode = "review",
            NodeType = 1,
            FlowStatus = WorkflowTaskStatus.Pending,
            CreateTime = today.AddHours(9)
        }).ExecuteAffrowsAsync();

        await _fsql.Insert(new List<FlowHisTask>
        {
            new()
            {
                Id = 20,
                DefinitionId = 1,
                InstanceId = 1,
                TaskId = 200,
                NodeCode = "review",
                FlowStatus = WorkflowTaskStatus.AutoPass,
                CreateTime = today.AddDays(-2).AddHours(9)
            },
            new()
            {
                Id = 21,
                DefinitionId = 1,
                InstanceId = 1,
                TaskId = 201,
                NodeCode = "review",
                FlowStatus = WorkflowTaskStatus.Pass,
                CreateTime = today.AddDays(-1).AddHours(9)
            }
        }).ExecuteAffrowsAsync();

        await _fsql.Insert(new FlowEventWait
        {
            Id = 30,
            EventType = WorkflowEventType.TimerCatch,
            Status = WorkflowEventWaitStatus.Waiting,
            NextTriggerAt = today.AddHours(-1),
            CreateTime = today.AddDays(-1)
        }).ExecuteAffrowsAsync();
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

    [Fact]
    public async Task 概览_计数口径与趋势正确()
    {
        var dictService = Substitute.For<IDictService>();
        dictService.GetAllDictAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<string, string>>(
                new Dictionary<string, string> { ["finish"] = "已完成" }));
        var handler = new GetWorkflowMonitorOverviewQueryHandler(_fsql, _time, dictService);
        var overview = await handler.Handle(new GetWorkflowMonitorOverviewQuery(7), CancellationToken.None);

        Assert.Equal(2, overview.TotalInstances);
        Assert.Equal(1, overview.ActiveInstances);
        Assert.Equal(1, overview.FinishedInstances);
        Assert.Equal(1, overview.PendingTasks);
        Assert.Equal(1, overview.DueEventWaits);
        Assert.Equal(1, overview.TodayStarted);
        Assert.Equal(0, overview.TodayFinished);
        Assert.Equal(0.5, overview.AutoPassRate);
        Assert.Equal(1440, overview.AvgDurationMinutes);

        var finish = Assert.Single(overview.StatusDistribution.Where(item => item.Status == WorkflowStatus.Finish).ToList());
        Assert.Equal(1, finish.Count);
        Assert.Equal(7, overview.DailyTrend.Count);
        Assert.Equal(_time.GetUtcNow().UtcDateTime.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            overview.DailyTrend[^1].Date);
        Assert.Equal(1, overview.DailyTrend[^1].Started);
    }
}

/// <summary>AI 生成 Handler：成功结果必须通过结构校验，失败结果透传原因</summary>
public sealed class WorkflowFormAiSchemaTests
{
    [Fact]
    public async Task 生成成功_返回通过校验的结构()
    {
        const string schema =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[{\"type\":\"input\",\"field\":\"title\",\"title\":\"标题\"}]}";
        var handler = new GenerateFormSchemaCommandHandler(null!, new FakeGenerator(true, schema, "m"), []);

        var result = await handler.Handle(
            new GenerateFormSchemaCommand(null, new() { Prompt = "生成一个请假申请表单" }), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(schema, result.Schema);
        Assert.Equal("m", result.ModelKey);
    }

    [Fact]
    public async Task 生成结果未通过校验_按失败返回()
    {
        var handler = new GenerateFormSchemaCommandHandler(null!,
            new FakeGenerator(true, "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[{\"type\":\"script\"}]}", null), []);

        var result = await handler.Handle(
            new GenerateFormSchemaCommand(null, new() { Prompt = "生成一个请假申请表单" }), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("未通过校验", result.Message);
    }

    [Fact]
    public async Task 描述过短_拒绝()
    {
        var handler = new GenerateFormSchemaCommandHandler(null!, new FakeGenerator(true, "{}", null), []);
        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() => handler.Handle(
            new GenerateFormSchemaCommand(null, new() { Prompt = "短" }), CancellationToken.None).AsTask());
    }

    private sealed class FakeGenerator(bool success, string? schema, string? modelKey) : IFormSchemaGenerator
    {
        public Task<FormSchemaGenerationResult> GenerateAsync(FormSchemaGenerationRequest request,
            CancellationToken ct = default)
            => Task.FromResult(new FormSchemaGenerationResult(success, schema, null, modelKey));
    }
}

/// <summary>固定时间源（UTC）</summary>
internal sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
}
