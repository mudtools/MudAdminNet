using System.Globalization;
using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

// 单据读侧用例（复用 FlowEngineSqliteTests 的 Sqlite 装配）：筛选 + 数据权限叠加、详情双重校验、状态统计。

public sealed partial class FlowEngineSqliteTests
{
    private static async Task SeedFormDataAsync(IFreeSql fsql, long id, string businessId, string title,
        long createBy, long createDept, long instanceId, string status)
    {
        await fsql.Insert(new FlowFormData
        {
            Id = id,
            FormId = 1,
            FormVersionId = 11,
            DefinitionId = 7,
            InstanceId = instanceId,
            BusinessId = businessId,
            BusinessTitle = title,
            Data = "{\"reason\":\"事假\",\"days\":2}",
            CreateBy = createBy,
            CreateDept = createDept,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
        await fsql.Insert(new FlowInstance
        {
            Id = instanceId,
            DefinitionId = 7,
            BusinessId = businessId,
            NodeType = WorkflowNodeType.Between,
            NodeCode = "approve",
            NodeName = "部门负责人",
            FlowStatus = status,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = createBy,
            CreateTime = DateTime.UtcNow
        }).ExecuteAffrowsAsync();
    }

    private static async Task SeedFormDataHandlerAsync(IFreeSql fsql, long taskId, long instanceId, long userId)
    {
        await fsql.Insert(new FlowHisTask
        {
            Id = taskId,
            TaskId = taskId,
            DefinitionId = 7,
            InstanceId = instanceId,
            NodeCode = "approve",
            NodeName = "部门负责人",
            NodeType = WorkflowNodeType.Between,
            Approver = userId.ToString(CultureInfo.InvariantCulture),
            SkipType = WorkflowSkipType.Pass,
            FlowStatus = WorkflowTaskStatus.Pass
        }).ExecuteAffrowsAsync();
    }

    private static LoginUser ScopedUser(long userId, long deptId, string dataScope)
    {
        var user = User(userId);
        user.DeptId = deptId;
        user.Roles.Add(new RoleDto(1, "角色", "role", dataScope, "0"));
        return user;
    }

    [Fact]
    public async Task 单据列表_状态筛选与本人数据权限叠加()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var page = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowFormDataPageQuery, PageResult<FlowFormDataVo>>>();

        await SeedFormDataAsync(fsql, 9001, "f_demo-1", "本人的待审", 100, 10, 8001, WorkflowStatus.Waiting);
        await SeedFormDataAsync(fsql, 9002, "f_demo-2", "同事的待审", 200, 20, 8002, WorkflowStatus.Waiting);
        await SeedFormDataAsync(fsql, 9003, "f_demo-3", "本人的已完", 100, 10, 8003, WorkflowStatus.Finish);
        await SeedFormDataHandlerAsync(fsql, 8002, 8002, Initiator);

        // 仅本人（5）：数据权限先收窄到本人两行，再叠加状态筛选
        _currentUser.LoginUser = ScopedUser(100, 10, "5");
        var waiting = await page.Handle(new GetFlowFormDataPageQuery(1, new PageQuery(),
            new FlowFormDataQueryBo { Status = WorkflowStatus.Waiting }), default);
        var row = Assert.Single(waiting.Rows);
        Assert.Equal(1, waiting.Total);
        Assert.Equal("f_demo-1", row.BusinessId);
        Assert.Equal(WorkflowStatus.Waiting, row.Status);
        Assert.Equal("部门负责人", row.NodeName);
        Assert.Equal(100, row.CreateBy);
        var data = Assert.IsType<JsonElement>(row.Data);
        Assert.Equal("事假", data.GetProperty("reason").GetString());

        // 本部门（3）：只看到创建部门=10 的两行（同事在部门 20 不可见）
        _currentUser.LoginUser = ScopedUser(100, 10, "3");
        var dept = await page.Handle(new GetFlowFormDataPageQuery(1, new PageQuery(),
            new FlowFormDataQueryBo()), default);
        Assert.Equal(2, dept.Total);
        Assert.Equal(["f_demo-3", "f_demo-1"], dept.Rows.Select(item => item.BusinessId));

        // 全部（1）：三行均可见，标题模糊筛选生效
        _currentUser.LoginUser = ScopedUser(100, 10, "1");
        var all = await page.Handle(new GetFlowFormDataPageQuery(1, new PageQuery(),
            new FlowFormDataQueryBo { BusinessTitle = "待审" }), default);
        Assert.Equal(2, all.Total);
        Assert.Equal(["f_demo-2", "f_demo-1"], all.Rows.Select(item => item.BusinessId));
    }

    [Fact]
    public async Task 单据详情_数据范围与参与人双重校验()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var detail = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowFormDataDetailQuery, FlowFormDataDetailVo>>();

        await SeedFormDataAsync(fsql, 9101, "f_demo-9101", "发起人的单据", 100, 10, 8101, WorkflowStatus.Waiting);

        // 发起人 + 全部数据权限：可看，表单内容随详情返回
        _currentUser.LoginUser = ScopedUser(100, 10, "1");
        var vo = await detail.Handle(new GetFlowFormDataDetailQuery(9101), default);
        Assert.Equal("发起人的单据", vo.BusinessTitle);
        Assert.Equal(WorkflowStatus.Waiting, vo.Status);
        Assert.Equal(1, vo.Form!.Id);
        Assert.NotNull(vo.Form.FormContent);

        // 有数据权限但不在流程里：参与人校验拒绝
        _currentUser.LoginUser = ScopedUser(300, 30, "1");
        var denied = await Assert.ThrowsAsync<DomainException>(() =>
            detail.Handle(new GetFlowFormDataDetailQuery(9101), default).AsTask());
        Assert.Contains("单据不存在", denied.Message);

        // 数据范围不可见：等价不存在（不暴露存在性）
        _currentUser.LoginUser = ScopedUser(300, 30, "5");
        var hidden = await Assert.ThrowsAsync<DomainException>(() =>
            detail.Handle(new GetFlowFormDataDetailQuery(9101), default).AsTask());
        Assert.Contains("单据不存在", hidden.Message);
    }

    [Fact]
    public async Task 单据统计_按实例状态分布且受数据权限约束()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var statistics = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowFormDataStatisticsQuery, FlowFormDataStatisticsVo>>();

        await SeedFormDataAsync(fsql, 9201, "f_demo-9201", "待审1", 100, 10, 8201, WorkflowStatus.Waiting);
        await SeedFormDataAsync(fsql, 9202, "f_demo-9202", "待审2", 200, 20, 8202, WorkflowStatus.Waiting);
        await SeedFormDataAsync(fsql, 9203, "f_demo-9203", "已完", 100, 10, 8203, WorkflowStatus.Finish);
        await SeedFormDataHandlerAsync(fsql, 8202, 8202, Initiator);

        _currentUser.LoginUser = ScopedUser(100, 10, "1");
        var all = await statistics.Handle(new GetFlowFormDataStatisticsQuery(1), default);
        Assert.Equal(3, all.Total);
        Assert.Equal(2, all.Statuses.Single(item => item.Status == WorkflowStatus.Waiting).Count);
        Assert.Equal(1, all.Statuses.Single(item => item.Status == WorkflowStatus.Finish).Count);

        _currentUser.LoginUser = ScopedUser(100, 10, "5");
        var own = await statistics.Handle(new GetFlowFormDataStatisticsQuery(1), default);
        Assert.Equal(2, own.Total);
        Assert.Equal(1, own.Statuses.Single(item => item.Status == WorkflowStatus.Waiting).Count);
    }

    [Fact]
    public async Task 单据导出_动态表头与数据权限叠加且超限拒绝()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var dataScope = scope.ServiceProvider.GetRequiredService<IDataScopeService>();
        var forms = scope.ServiceProvider.GetRequiredService<IFlowFormRepository>();
        var directory = scope.ServiceProvider.GetRequiredService<ISystemDirectory>();

        await SeedFormDataAsync(fsql, 9301, "f_demo-9301", "待审1", 100, 10, 8301, WorkflowStatus.Waiting);
        await SeedFormDataAsync(fsql, 9302, "f_demo-9302", "待审2", 200, 20, 8302, WorkflowStatus.Waiting);
        await SeedFormDataAsync(fsql, 9303, "f_demo-9303", "已完", 100, 10, 8303, WorkflowStatus.Finish);
        await SeedFormDataHandlerAsync(fsql, 8302, 8302, Initiator);

        var dict = Substitute.For<IDictService>();
        dict.GetAllDictAsync("wf_business_status", Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string>
            {
                ["waiting"] = "待审核",
                ["finish"] = "已完成"
            });

        GetFlowFormDataExportQueryHandler Handler(int? maxRows = null)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(maxRows is null
                    ? new Dictionary<string, string?>()
                    : new Dictionary<string, string?>
                    {
                        ["Workflow:FormData:ExportMaxRows"] = maxRows.Value.ToString(CultureInfo.InvariantCulture)
                    })
                .Build();
            return new GetFlowFormDataExportQueryHandler(fsql, _currentUser, dataScope, forms, directory, dict,
                configuration);
        }

        // 全部数据权限：表头 = 业务列 + 表单字段列 + 固定尾列；值来自投影 json 与实例派生
        _currentUser.LoginUser = ScopedUser(100, 10, "1");
        var result = await Handler().Handle(new GetFlowFormDataExportQuery(1, new FlowFormDataQueryBo()), default);
        Assert.Equal(["业务单号", "业务标题", "事由", "天数", "合计", "申请人", "流程状态", "当前节点", "提交时间"],
            result.Headers);
        Assert.Equal(3, result.Rows.Count);
        var latest = result.Rows[0];
        Assert.Equal("f_demo-9303", latest[0]);
        Assert.Equal("已完", latest[1]);
        Assert.Equal("事假", latest[2]);
        Assert.Equal(2L, latest[3]);
        Assert.Equal("已完成", latest[6]);
        Assert.Equal("部门负责人", latest[7]);

        // 本人数据权限：仅本人两行
        _currentUser.LoginUser = ScopedUser(100, 10, "5");
        var own = await Handler().Handle(new GetFlowFormDataExportQuery(1, new FlowFormDataQueryBo()), default);
        Assert.Equal(2, own.Rows.Count);

        // 上限 2 行：直接拒绝并提示缩小范围
        _currentUser.LoginUser = ScopedUser(100, 10, "1");
        var limited = await Assert.ThrowsAsync<ServiceException>(() =>
            Handler(2).Handle(new GetFlowFormDataExportQuery(1, new FlowFormDataQueryBo()), default).AsTask());
        Assert.Contains("超过单次上限 2 行", limited.Message);
    }

    [Fact]
    public async Task 办理轨迹_按留痕快照计算字段变更且驳回留痕保留()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var timeline = new GetFlowHisTaskTimelineQueryHandler(fsql, _currentUser,
            scope.ServiceProvider.GetRequiredService<IDataScopeService>());

        var baseTime = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
        await fsql.Insert(new FlowInstance
        {
            Id = 8401,
            DefinitionId = 7,
            BusinessId = "f_demo-8401",
            NodeType = WorkflowNodeType.Between,
            NodeCode = "approve",
            NodeName = "部门负责人",
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator,
            CreateTime = baseTime
        }).ExecuteAffrowsAsync();
        await fsql.Insert(new FlowFormData
        {
            Id = 9401,
            FormId = 1,
            FormVersionId = 11,
            DefinitionId = 7,
            InstanceId = 8401,
            BusinessId = "f_demo-8401",
            BusinessTitle = "变更留痕",
            Data = "{\"reason\":\"病假\",\"days\":3,\"note\":\"补交材料\"}",
            CreateBy = Initiator,
            CreateDept = 10,
            CreateTime = baseTime
        }).ExecuteAffrowsAsync();
        // 三次留痕：发起基线 → 办理改天数 → 驳回改事由/天数并补字段
        await fsql.Insert(new List<FlowHisTask>
        {
            new()
            {
                Id = 9501, DefinitionId = 7, InstanceId = 8401, TaskId = 8501, NodeCode = "apply", NodeName = "申请人",
                NodeType = WorkflowNodeType.Between, Approver = Initiator.ToString(CultureInfo.InvariantCulture),
                SkipType = WorkflowSkipType.Pass, FlowStatus = WorkflowTaskStatus.Pass,
                Variable = "{\"formData\":{\"reason\":\"事假\",\"days\":2}}",
                CreateTime = baseTime, UpdateTime = baseTime.AddHours(1)
            },
            new()
            {
                Id = 9502, DefinitionId = 7, InstanceId = 8401, TaskId = 8502, NodeCode = "approve", NodeName = "部门负责人",
                NodeType = WorkflowNodeType.Between, Approver = ShortApprover.ToString(CultureInfo.InvariantCulture),
                SkipType = WorkflowSkipType.Pass, FlowStatus = WorkflowTaskStatus.Pass, Message = "同意",
                Variable = "{\"formData\":{\"reason\":\"事假\",\"days\":3}}",
                CreateTime = baseTime.AddHours(1), UpdateTime = baseTime.AddHours(2)
            },
            new()
            {
                Id = 9503, DefinitionId = 7, InstanceId = 8401, TaskId = 8503, NodeCode = "approve", NodeName = "部门负责人",
                NodeType = WorkflowNodeType.Between, Approver = LongApprover.ToString(CultureInfo.InvariantCulture),
                SkipType = WorkflowSkipType.Reject, FlowStatus = WorkflowTaskStatus.Back, Message = "材料不全",
                Variable = "{\"formData\":{\"reason\":\"病假\",\"days\":4,\"note\":\"补交材料\"}}",
                CreateTime = baseTime.AddHours(2), UpdateTime = baseTime.AddHours(3)
            }
        }).ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var result = await timeline.Handle(new GetFlowHisTaskTimelineQuery(null, "f_demo-8401"), default);

        Assert.Equal(3, result.List.Count);
        Assert.Equal([9503L, 9502L, 9501L], result.List.Select(item => item.Id));

        // 最近一条：一次改 3 个字段 → 3 条 diff；表单字段在前（标题来自表单），表单外的键回退字段路径
        var latest = result.List[0];
        Assert.Equal(WorkflowTaskStatus.Back, latest.FlowTaskStatus);
        Assert.Equal(3, latest.FieldChanges.Count);
        Assert.Equal(["事由", "天数", "note"], latest.FieldChanges.Select(change => change.Label));
        Assert.Equal(("事假", "病假"), (latest.FieldChanges[0].OldValue, latest.FieldChanges[0].NewValue));
        Assert.Equal(("3", "4"), (latest.FieldChanges[1].OldValue, latest.FieldChanges[1].NewValue));
        Assert.Equal((null, "补交材料"), (latest.FieldChanges[2].OldValue, latest.FieldChanges[2].NewValue));

        // 中间一条：只改天数；首条发起留痕作为基线不出变更
        var middle = Assert.Single(result.List[1].FieldChanges);
        Assert.Equal(("天数", "2", "3"), (middle.Label, middle.OldValue, middle.NewValue));
        Assert.Empty(result.List[2].FieldChanges);
    }
}
