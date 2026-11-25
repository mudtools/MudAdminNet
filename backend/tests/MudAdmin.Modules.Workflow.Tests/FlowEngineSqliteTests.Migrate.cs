using System.Globalization;

using FreeSql;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

using DomainException = MudAdmin.SharedKernel.Exceptions.DomainException;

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
            new() { Id = 7721, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply_new", NodeName = "申请人V2", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 7722, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "short", NodeName = "主管审批V2", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 7723, DefinitionId = MigrateTargetDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowSkip>
        {
            new() { Id = 7740, DefinitionId = MigrateTargetDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply_new", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7741, DefinitionId = MigrateTargetDefinitionId, NowNodeCode = "apply_new", NowNodeType = 1, NextNodeCode = "short", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 7742, DefinitionId = MigrateTargetDefinitionId, NowNodeCode = "short", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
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
            new() { Id = 7731, DefinitionId = MigrateMissingNodeDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "approve", NodeName = "审批", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 7732, DefinitionId = MigrateMissingNodeDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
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
