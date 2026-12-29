using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Domain.System;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 干预与超时回归用例：强制跳转白名单、已结束实例复活、任务超时（提前提醒 / 自动通过 /
/// 转办 / 转办失败走审批人兜底 / 挂起）与实例 definition_version 快照。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    /// <summary>干预链流程：start → apply → a(105) → b(106) → end</summary>
    private static void SeedInterventionDefinitions(IFreeSql raw)
    {
        SeedInterventionDefinition(raw, 18, "demo_intervene", 400);

        // 超时：提前 1 小时提醒 + 2 小时最终时限（默认自动通过）
        SeedInterventionDefinition(raw, 19, "demo_timeout_autopass", 420,
            TimeoutExt("PT2H"), RemindExt("PT1H"));

        // 超时转办：找人成功
        SeedInterventionDefinition(raw, 20, "demo_timeout_transfer", 440,
            TimeoutExt("PT2H"), ActionExt("transferTo:106"));

        // 超时转办：找人失败 → 节点审批人兜底为候选池（待办留空可认领）
        SeedInterventionDefinition(raw, 21, "demo_timeout_transfer_fail", 460,
            TimeoutExt("PT2H"), ActionExt("transferTo:dept:9999"), FallbackExt("candidate"));

        // 超时挂起
        SeedInterventionDefinition(raw, 22, "demo_timeout_suspend", 480,
            TimeoutExt("PT2H"), ActionExt("suspend"));
    }

    private static void SeedInterventionDefinition(IFreeSql raw, long definitionId, string flowCode,
        long baseNodeId, params string[] reviewExt)
    {
        raw.Insert(new FlowDefinition
        {
            Id = definitionId,
            FlowCode = flowCode,
            FlowName = $"干预流程-{flowCode}",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = baseNodeId, DefinitionId = definitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = baseNodeId + 1, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new()
            {
                Id = baseNodeId + 2, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "review",
                NodeName = "部门审批", NodeRatio = "0", PermissionFlag = ParallelApprover.ToString(CultureInfo.InvariantCulture),
                Ext = reviewExt.Length == 0 ? null : "[" + string.Join(',', reviewExt) + "]"
            },
            new() { Id = baseNodeId + 3, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "final", NodeName = "复核", NodeRatio = "0", PermissionFlag = SpelLeader.ToString(CultureInfo.InvariantCulture) },
            new() { Id = baseNodeId + 4, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = baseNodeId + 10, DefinitionId = definitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = baseNodeId + 11, DefinitionId = definitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "review", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = baseNodeId + 12, DefinitionId = definitionId, NowNodeCode = "review", NowNodeType = 1, NextNodeCode = "final", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = baseNodeId + 13, DefinitionId = definitionId, NowNodeCode = "final", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();
    }

    private static string TimeoutExt(string duration) => $"{{\"code\":\"timeout\",\"value\":\"{duration}\"}}";

    private static string RemindExt(string durations) => $"{{\"code\":\"remind\",\"value\":\"{durations}\"}}";

    private static string ActionExt(string action) => $"{{\"code\":\"timeoutAction\",\"value\":\"{action}\"}}";

    private static string FallbackExt(string fallback) => $"{{\"code\":\"ApproverFallback\",\"value\":\"{fallback}\"}}";

    /// <summary>发起并提交申请节点，返回 (实例 id, review 待办)</summary>
    private static async Task<(long InstanceId, FlowTask Review)> StartToReviewAsync(WorkflowEngine engine,
        IFreeSql fsql, string flowCode, string businessId)
    {
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = flowCode,
            BusinessId = businessId
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        return (instanceId, await SingleTaskAsync(fsql, instanceId, "review"));
    }

    [Fact]
    public async Task 发起实例_应冗余记录定义版本快照()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_intervene",
            BusinessId = "P4000"
        }, default);

        Assert.Equal("1", (await InstanceAsync(fsql, instanceId))!.DefinitionVersion);
    }

    [Fact]
    public async Task 强制跳转_应跳过当前待办落到指定审批节点()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, reviewTask) = await StartToReviewAsync(engine, fsql, "demo_intervene", "P4001");

        Assert.True(await engine.JumpAsync(reviewTask.Id, "final", "管理员跳过部门审批", default));

        // 原待办失效并留 JUMP 痕迹，目标节点生成新待办
        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "review"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        var jumpHis = Assert.Single(his);
        Assert.Equal(WorkflowSkipType.Jump, jumpHis.SkipType);
        Assert.Equal(WorkflowTaskStatus.Jump, jumpHis.FlowStatus);
        Assert.Equal("final", jumpHis.TargetNodeCode);

        var finalTask = await SingleTaskAsync(fsql, instanceId, "final");
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, instance!.FlowStatus);
        Assert.Equal("final", instance.NodeCode);

        // 目标节点待办按正常审批办理
        _currentUser.LoginUser = User(SpelLeader);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = finalTask.Id, SkipType = WorkflowSkipType.Pass, Message = "复核通过"
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("end")]
    [InlineData("review")]
    public async Task 强制跳转_目标不在白名单应拒绝(string target)
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var (_, reviewTask) = await StartToReviewAsync(engine, fsql, "demo_intervene", $"P4JUMP{target}");

        await Assert.ThrowsAsync<DomainException>(() =>
            engine.JumpAsync(reviewTask.Id, target == "missing" ? "not_exists" : target, null, default));
    }

    [Fact]
    public async Task 强制跳转_自动化节点不应产生待办或关闭原任务()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, reviewTask) = await StartToReviewAsync(engine, fsql, "demo_intervene", "P4JUMPAUTO");
        await fsql.Update<FlowNode>().Where(a => a.DefinitionId == 18 && a.NodeCode == "final")
            .Set(a => a.Ext, "[{\"code\":\"NodeKindEnum\",\"value\":\"automation\"}]")
            .ExecuteAffrowsAsync();

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.JumpAsync(reviewTask.Id, "final", null, default));
        Assert.Contains("可产生待办", ex.Message);
        await SingleTaskAsync(fsql, instanceId, "review");
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 复活_已结束实例应按指定节点重建待办()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, reviewTask) = await StartToReviewAsync(engine, fsql, "demo_intervene", "P4002");
        _currentUser.LoginUser = User(ParallelApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = reviewTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var finalTask = await SingleTaskAsync(fsql, instanceId, "final");
        _currentUser.LoginUser = User(SpelLeader);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = finalTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 复活到部门审批节点
        _currentUser.LoginUser = User(Initiator);
        Assert.True(await engine.ReviveInstanceAsync(instanceId, "review", "补充材料后重新审批", default));

        var revived = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, revived!.FlowStatus);
        Assert.Equal(WorkflowActivityStatus.Active, revived.ActivityStatus);
        Assert.Equal("review", revived.NodeCode);
        var reopened = await SingleTaskAsync(fsql, instanceId, "review");
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == reopened.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([ParallelApprover], users.Select(user => user.UserId));
    }

    [Fact]
    public async Task 复活_未结束实例应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, _) = await StartToReviewAsync(engine, fsql, "demo_intervene", "P4003");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.ReviveInstanceAsync(instanceId, "review", null, default));
        Assert.Contains("仅已结束的流程支持复活", ex.Message);
    }

    [Fact]
    public async Task 超时提醒_到点应通知办理人且不流转()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, _) = await StartToReviewAsync(engine, fsql, "demo_timeout_autopass", "P4010");

        var waits = await repository.GetEventWaitsByInstanceAsync(instanceId, default);
        Assert.Equal(2, waits.Count(wait => wait.EventType == WorkflowEventType.TimerTask));
        var remind = Assert.Single(waits, wait => wait.TriggerType == WorkflowEventTriggerType.Remind);
        Assert.True(remind.NextTriggerAt > DateTime.UtcNow.AddMinutes(50));

        var before = await fsql.Select<SysMessage>().CountAsync();
        Assert.True(await engine.FireEventAsync(remind.Id, null, default));

        // 提醒行消耗，待办与实例保持原状
        Assert.Equal(WorkflowEventWaitStatus.Dead, (await repository.GetEventWaitAsync(remind.Id, default))!.Status);
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, instance!.FlowStatus);
        Assert.Equal("review", instance.NodeCode);
        await SingleTaskAsync(fsql, instanceId, "review");

        // 办理人收到站内提醒
        var approverText = ParallelApprover.ToString(CultureInfo.InvariantCulture);
        var notices = await fsql.Select<SysMessage>()
            .Where(a => a.SendUserIds == approverText)
            .ToListAsync();
        Assert.True(notices.Count >= 1);
        Assert.True(await fsql.Select<SysMessage>().CountAsync() > before);
        Assert.Contains(notices, item => item.Message != null && item.Message.Contains("超时提醒"));
    }

    [Fact]
    public async Task 超时自动通过_到点应按系统身份办结并流转()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, _) = await StartToReviewAsync(engine, fsql, "demo_timeout_autopass", "P4011");

        var timeout = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default),
            wait => wait.EventType == WorkflowEventType.TimerTask
                    && wait.TriggerType == WorkflowEventTriggerType.After);
        Assert.True(await engine.FireEventAsync(timeout.Id, null, default));

        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "review"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        var autoPass = Assert.Single(his);
        Assert.Equal(WorkflowTaskStatus.AutoPass, autoPass.FlowStatus);
        Assert.Equal("system", autoPass.Approver);

        var finalTask = await SingleTaskAsync(fsql, instanceId, "final");
        Assert.NotEqual(0, finalTask.Id);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 超时转办_找人成功应改派给目标人()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, reviewTask) = await StartToReviewAsync(engine, fsql, "demo_timeout_transfer", "P4012");

        var timeout = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default),
            wait => wait.EventType == WorkflowEventType.TimerTask);
        Assert.True(await engine.FireEventAsync(timeout.Id, null, default));

        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == reviewTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([SpelLeader], users.Select(user => user.UserId));

        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "review"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        var transfer = Assert.Single(his);
        Assert.Equal("transfer", transfer.CooperateType);
        Assert.Equal("system", transfer.Approver);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 超时转办_找人失败应按审批人兜底转为候选池()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, reviewTask) = await StartToReviewAsync(engine, fsql, "demo_timeout_transfer_fail", "P4013");

        var timeout = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default),
            wait => wait.EventType == WorkflowEventType.TimerTask);
        Assert.True(await engine.FireEventAsync(timeout.Id, null, default));

        // 原办理人已清空，节点为候选池 → 待办在「全部待办」中可认领
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == reviewTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Empty(users);

        var waitPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();
        var page = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, true), default);
        Assert.True(Assert.Single(page.Rows).Claimable);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 超时挂起_到点应挂起实例且保留待办()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();

        _currentUser.LoginUser = User(Initiator);
        var (instanceId, reviewTask) = await StartToReviewAsync(engine, fsql, "demo_timeout_suspend", "P4014");

        var timeout = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default),
            wait => wait.EventType == WorkflowEventType.TimerTask);
        Assert.True(await engine.FireEventAsync(timeout.Id, null, default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowActivityStatus.Suspended, instance!.ActivityStatus);
        Assert.Equal(WorkflowStatus.Waiting, instance.FlowStatus);
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == reviewTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([ParallelApprover], users.Select(user => user.UserId));
    }
}
