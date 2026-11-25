using System.Globalization;
using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 规则集（E18）：首条命中即写变量并按规则路由；无命中走 else；
/// 规则集是穿透节点，不产生待办。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const long DecisionDefinitionId = 66;

    /// <summary>规则集流程：start → apply → decide(规则集) → fast/slow → end</summary>
    private static void SeedDecisionDefinitions(IFreeSql raw)
    {
        raw.Insert(new FlowDefinition
        {
            Id = DecisionDefinitionId,
            FlowCode = "demo_decision",
            FlowName = "金额分级流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 660, DefinitionId = DecisionDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = 661, DefinitionId = DecisionDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply",
                NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}"
            },
            new()
            {
                Id = 662, DefinitionId = DecisionDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "decide",
                NodeName = "金额分级", NodeRatio = "0", Ext = DecisionExt(
                    "[{\"when\":\"#{leaveDays >= 3}\",\"target\":\"fast\","
                    + "\"then\":[{\"variable\":\"level\",\"expression\":\"'fast'\"},"
                    + "{\"variable\":\"doubleDays\",\"expression\":\"#{leaveDays * 2}\"}]},"
                    + "{\"when\":\"\",\"target\":\"slow\","
                    + "\"then\":[{\"variable\":\"level\",\"expression\":\"'slow'\"}]}]")
            },
            new()
            {
                Id = 663, DefinitionId = DecisionDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "fast",
                NodeName = "快速审批", NodeRatio = "0", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture)
            },
            new()
            {
                Id = 664, DefinitionId = DecisionDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "slow",
                NodeName = "常规审批", NodeRatio = "0", PermissionFlag = LongApprover.ToString(CultureInfo.InvariantCulture)
            },
            new() { Id = 665, DefinitionId = DecisionDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 670, DefinitionId = DecisionDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 671, DefinitionId = DecisionDefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "decide", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 672, DefinitionId = DecisionDefinitionId, NowNodeCode = "decide", NowNodeType = 1, NextNodeCode = "fast", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 673, DefinitionId = DecisionDefinitionId, NowNodeCode = "decide", NowNodeType = 1, NextNodeCode = "slow", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 674, DefinitionId = DecisionDefinitionId, NowNodeCode = "fast", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
            new() { Id = 675, DefinitionId = DecisionDefinitionId, NowNodeCode = "slow", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();
    }

    private static string DecisionExt(string rulesJson)
        => "[{\"code\":\"NodeKindEnum\",\"value\":\"decision\"},"
           + "{\"code\":\"DecisionEnum\",\"value\":" + JsonSerializer.Serialize(rulesJson) + "}]";

    [Fact]
    public async Task 规则集_首条命中写变量并按规则路由()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_decision",
            BusinessId = "8101",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 5 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, instance!.FlowStatus);
        Assert.Equal("fast", instance.NodeCode);
        Assert.Equal("fast", WorkflowVariables.ReadString(instance.Variable, "level"));
        Assert.Equal(10m, Convert.ToDecimal(WorkflowVariables.ToMap(instance.Variable)["doubleDays"], CultureInfo.InvariantCulture));

        // 规则集不产生待办，待办直接落到命中目标节点
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "decide" && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        var fastTask = await SingleTaskAsync(fsql, instanceId, "fast");
        Assert.Equal([ShortApprover],
            (await repository.GetTaskUsersAsync([fastTask.Id], default)).Select(user => user.UserId));

        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = fastTask.Id, SkipType = WorkflowSkipType.Pass, Message = "同意"
        }, default);
        instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
    }

    [Fact]
    public async Task 规则集_无命中走else()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_decision",
            BusinessId = "8102",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, instance!.FlowStatus);
        Assert.Equal("slow", instance.NodeCode);
        Assert.Equal("slow", WorkflowVariables.ReadString(instance.Variable, "level"));
        var slowTask = await SingleTaskAsync(fsql, instanceId, "slow");
        Assert.Equal([LongApprover],
            (await repository.GetTaskUsersAsync([slowTask.Id], default)).Select(user => user.UserId));
    }
}
