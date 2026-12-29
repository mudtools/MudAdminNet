using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 实例版本迁移：在途待办按同编码或显式映射改写定义/节点/令牌，校验失败不产生任何写入；
/// 迁移后按目标版本的跳转继续办理。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const long MigrateTargetDefinitionId = 7710;
    private const long MigrateMissingNodeDefinitionId = 7711;
    private const long MigrateDraftDefinitionId = 7712;

    [Fact]
    public async Task 迁移_按映射改写待办并继续办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        SeedMigrateVersions(fsql);

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            DefinitionId = DefinitionId,
            BusinessId = "T1801",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        Assert.True(await engine.MigrateInstanceAsync(instanceId, MigrateTargetDefinitionId,
            new Dictionary<string, string> { ["apply"] = "apply_new" }, default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(MigrateTargetDefinitionId, instance!.DefinitionId);
        Assert.Equal("2", instance.DefinitionVersion);
        Assert.Equal("apply_new", instance.NodeCode);
        Assert.Equal("申请人V2", instance.NodeName);

        var migratedTask = await fsql.Select<FlowTask>().Where(a => a.Id == applyTask.Id).FirstAsync();
        Assert.Equal(MigrateTargetDefinitionId, migratedTask!.DefinitionId);
        Assert.Equal("apply_new", migratedTask.NodeCode);
        Assert.Equal("申请人V2", migratedTask.NodeName);

        var token = await fsql.Select<FlowToken>()
            .Where(a => a.InstanceId == instanceId && a.Status == WorkflowTokenStatus.Active)
            .FirstAsync();
        Assert.Equal("apply_new", token!.NodeCode);

        // 目标版本内继续办理：v2 的 apply_new → short，节点名来自 v2
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "迁移后提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        Assert.Equal("主管审批V2", shortTask.NodeName);
        Assert.Equal(MigrateTargetDefinitionId, shortTask.DefinitionId);
    }

    [Fact]
    public async Task 迁移_应改写表单绑定并按目标版本重建边界与超时等待()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        SeedMigrateVersions(fsql);
        await fsql.Update<FlowNode>().Where(a => a.Id == 7720)
            .Set(a => a.FormBinding, WorkflowFormBinding.Business("/v1/apply").ToStorageJson())
            .ExecuteAffrowsAsync();
        await fsql.Update<FlowNode>().Where(a => a.Id == 7721)
            .Set(a => a.FormBinding, WorkflowFormBinding.Business("/v2/apply").ToStorageJson())
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            DefinitionId = DefinitionId,
            BusinessId = "T1804",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var task = await SingleTaskAsync(fsql, instanceId, "apply");
        var oldWait = new FlowEventWait
        {
            DefinitionId = DefinitionId,
            InstanceId = instanceId,
            NodeCode = "apply",
            EventType = WorkflowEventType.TimerTask,
            AttachedTaskId = task.Id,
            TriggerType = WorkflowEventTriggerType.After,
            TriggerInterval = "PT1H",
            NextTriggerAt = DateTime.UtcNow.AddHours(1),
            Status = WorkflowEventWaitStatus.Waiting,
            Version = 1
        };
        await repository.AddEventWaitAsync(oldWait, default);

        Assert.True(await engine.MigrateInstanceAsync(instanceId, MigrateTargetDefinitionId,
            new Dictionary<string, string> { ["apply"] = "apply_new" }, default));

        var migrated = await fsql.Select<FlowTask>().Where(a => a.Id == task.Id).FirstAsync();
        Assert.Equal(WorkflowFormBinding.Business("/v2/apply").ToStorageJson(),
            migrated!.FormBinding);
        Assert.Equal(WorkflowEventWaitStatus.Cancelled,
            (await repository.GetEventWaitAsync(oldWait.Id, default))!.Status);

        var waits = await repository.GetEventWaitsByInstanceAsync(instanceId, default);
        var active = waits.Where(wait => wait.Status == WorkflowEventWaitStatus.Waiting).ToList();
        Assert.Equal(2, active.Count);
        Assert.All(active, wait => Assert.Equal(MigrateTargetDefinitionId, wait.DefinitionId));
        Assert.Contains(active, wait => wait.EventType == WorkflowEventType.TimerTask
                                        && wait.NodeCode == "apply_new");
        Assert.Contains(active, wait => wait.EventType == WorkflowEventType.MessageBoundary
                                        && wait.NodeCode == "apply_boundary");
        var audit = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.CooperateType == "migrate")
            .ToListAsync());
        Assert.Equal("apply_new", audit.NodeCode);
    }

    [Fact]
    public async Task 迁移_目标版本缺少待办节点时拒绝且不产生写入()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        SeedMigrateVersions(fsql);

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            DefinitionId = DefinitionId,
            BusinessId = "T1802",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.MigrateInstanceAsync(instanceId, MigrateMissingNodeDefinitionId, null, default));
        Assert.Contains("请补充节点映射", ex.Message);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(DefinitionId, instance!.DefinitionId);
        Assert.Equal("1", instance.DefinitionVersion);
        Assert.Equal("apply", instance.NodeCode);

        var task = await fsql.Select<FlowTask>().Where(a => a.Id == applyTask.Id).FirstAsync();
        Assert.Equal(DefinitionId, task!.DefinitionId);
        Assert.Equal("apply", task.NodeCode);

        // 未发布版本同样被拒（校验先于任何写入）
        await Assert.ThrowsAsync<DomainException>(() =>
            engine.MigrateInstanceAsync(instanceId, MigrateDraftDefinitionId, null, default));
    }

    [Fact]
    public async Task 迁移_目标版本新引入在线表单时拒绝且不产生写入()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        SeedMigrateVersions(fsql);
        await fsql.Update<FlowNode>().Where(a => a.Id == 7721)
            .Set(a => a.FormBinding, WorkflowFormBinding.Online(1, 11).ToStorageJson())
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            DefinitionId = DefinitionId,
            BusinessId = "T1805"
        }, default);
        var task = await SingleTaskAsync(fsql, instanceId, "apply");
        var originalBinding = task.FormBinding;

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.MigrateInstanceAsync(instanceId, MigrateTargetDefinitionId,
                new Dictionary<string, string> { ["apply"] = "apply_new" }, default));
        Assert.Contains("不支持在途切换表单", ex.Message);
        Assert.Equal(DefinitionId, (await InstanceAsync(fsql, instanceId))!.DefinitionId);
        var unchanged = await fsql.Select<FlowTask>().Where(a => a.Id == task.Id).FirstAsync();
        Assert.Equal(DefinitionId, unchanged!.DefinitionId);
        Assert.Equal(originalBinding, unchanged.FormBinding);
    }

    [Fact]
    public async Task 迁移_目标在线表单与实例固化表单不同时拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var start = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>>();
        SeedMigrateVersions(fsql);
        await fsql.Update<FlowDefinition>().Where(a => a.Id == MigrateTargetDefinitionId)
            .Set(a => a.FlowCode, "demo_form")
            .ExecuteAffrowsAsync();
        await fsql.Update<FlowNode>().Where(a => a.Id == 7721)
            .Set(a => a.FormBinding, WorkflowFormBinding.Online(3, 13).ToStorageJson())
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var result = await InTransactionAsync(scope.ServiceProvider,
            () => start.Handle(new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = 7,
                BusinessTitle = "固化表单一",
                FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
            }), default).AsTask());
        var task = await SingleTaskAsync(fsql, result.ProcessInstanceId, "approve");
        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).ToListAsync());
        Assert.Equal(1L, projection.FormId);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.MigrateInstanceAsync(result.ProcessInstanceId, MigrateTargetDefinitionId,
                new Dictionary<string, string> { ["approve"] = "apply_new" }, default));
        Assert.Contains("不支持在途切换表单", ex.Message);
        Assert.Equal(7L, (await InstanceAsync(fsql, result.ProcessInstanceId))!.DefinitionId);
        var unchanged = await fsql.Select<FlowTask>().Where(a => a.Id == task.Id).FirstAsync();
        Assert.Equal(7L, unchanged!.DefinitionId);
        Assert.Equal("approve", unchanged.NodeCode);
        Assert.Equal(1L, (await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).FirstAsync())!.FormId);
    }

    [Fact]
    public async Task 迁移_同一在线表单保留固化版本并可继续办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var start = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>>();
        var handle = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ExecuteFlowFormCommand, object?>>();
        var binding = WorkflowFormBinding.Online(1, 11).ToStorageJson();
        SeedMigrateVersions(fsql);
        await fsql.Update<FlowDefinition>().Where(a => a.Id == MigrateTargetDefinitionId)
            .Set(a => a.FlowCode, "demo_form")
            .ExecuteAffrowsAsync();
        await fsql.Update<FlowNode>().Where(a => a.Id == 7721 || a.Id == 142)
            .Set(a => a.FormBinding, binding)
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var result = await InTransactionAsync(scope.ServiceProvider,
            () => start.Handle(new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = 7,
                BusinessTitle = "迁移后继续办理",
                FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
            }), default).AsTask());
        var task = await SingleTaskAsync(fsql, result.ProcessInstanceId, "approve");

        Assert.True(await engine.MigrateInstanceAsync(result.ProcessInstanceId, MigrateTargetDefinitionId,
            new Dictionary<string, string> { ["approve"] = "apply_new" }, default));
        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).ToListAsync());
        Assert.Equal(1L, projection.FormId);
        Assert.Equal(11L, projection.FormVersionId);
        Assert.Equal(MigrateTargetDefinitionId, projection.DefinitionId);

        _currentUser.LoginUser = User(SpelLeader);
        await handle.Handle(new ExecuteFlowFormCommand(task.Id, WorkflowSkipType.Pass, "迁移后同意", null,
            new FlowExecuteHandleBo
            {
                FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
            }), default);
        Assert.NotNull(await SingleTaskAsync(fsql, result.ProcessInstanceId, "short"));
        Assert.Equal("迁移后继续办理", (await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).FirstAsync())!.BusinessTitle);
    }

    [Fact]
    public async Task 迁移选项_仅返回已发布版本与当前待办节点()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowMigrateInfoQuery, FlowMigrateInfoVo>>();
        SeedMigrateVersions(fsql);

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            DefinitionId = DefinitionId,
            BusinessId = "T1803",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);

        var info = await handler.Handle(new GetFlowMigrateInfoQuery(instanceId), default);

        Assert.Equal("demo_leave", info.FlowCode);
        Assert.Equal("1", info.DefinitionVersion);
        var pending = Assert.Single(info.Nodes);
        Assert.Equal("apply", pending.NodeCode);
        Assert.Equal(2, info.Versions.Count);
        var version = Assert.Single(info.Versions, item => item.DefinitionId == MigrateTargetDefinitionId);
        Assert.Equal("2", version.Version);
        Assert.Contains(version.Nodes, node => node.NodeCode == "apply_new");
        Assert.DoesNotContain(version.Nodes, node => node.NodeCode == "start");
    }

    /// <summary>同编码 v2（已发布，apply 改名 apply_new）与未发布 v3，用于迁移用例</summary>
    private static void SeedMigrateVersions(IFreeSql fsql)
    {
        fsql.Insert(new FlowDefinition
        {
            Id = MigrateTargetDefinitionId,
            FlowCode = "demo_leave",
            FlowName = "请假流程",
            ModelValue = "MIMIC",
            Version = "2",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowNode>
        {
            new() { Id = 7720, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 7721, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply_new", NodeName = "申请人V2", PermissionFlag = "${initiator}", NodeRatio = "0", Ext = "[{\"code\":\"timeout\",\"value\":\"PT2H\"}]" },
            new() { Id = 7722, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "short", NodeName = "主管审批V2", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 7723, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" },
            new() { Id = 7724, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply_boundary", NodeName = "消息边界", AttachedToNodeCode = "apply_new", EventType = WorkflowEventType.MessageBoundary, EventName = "apply_changed" }
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowSkip>
        {
            new() { Id = 7740, DefinitionId = MigrateTargetDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply_new", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7741, DefinitionId = MigrateTargetDefinitionId, NowNodeCode = "apply_new", NowNodeType = 1, NextNodeCode = "short", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7742, DefinitionId = MigrateTargetDefinitionId, NowNodeCode = "short", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7743, DefinitionId = MigrateTargetDefinitionId, NowNodeCode = "apply_boundary", NowNodeType = 1, NextNodeCode = "short", NextNodeType = 1, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        fsql.Insert(new FlowDefinition
        {
            Id = MigrateMissingNodeDefinitionId,
            FlowCode = "demo_leave",
            FlowName = "请假流程",
            ModelValue = "MIMIC",
            Version = "3",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowNode>
        {
            new() { Id = 7730, DefinitionId = MigrateMissingNodeDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 7731, DefinitionId = MigrateMissingNodeDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply_new", NodeName = "申请人V3", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 7733, DefinitionId = MigrateMissingNodeDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "approve", NodeName = "审批", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 7732, DefinitionId = MigrateMissingNodeDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowSkip>
        {
            new() { Id = 7750, DefinitionId = MigrateMissingNodeDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply_new", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7751, DefinitionId = MigrateMissingNodeDefinitionId, NowNodeCode = "apply_new", NowNodeType = 1, NextNodeCode = "approve", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7752, DefinitionId = MigrateMissingNodeDefinitionId, NowNodeCode = "approve", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        fsql.Insert(new FlowDefinition
        {
            Id = MigrateDraftDefinitionId,
            FlowCode = "demo_leave",
            FlowName = "请假流程",
            ModelValue = "MIMIC",
            Version = "4",
            IsPublish = WorkflowPublishStatus.Unpublished,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
    }
}
