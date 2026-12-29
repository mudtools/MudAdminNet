using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 办理人兜底回归用例：节点 ext.ApproverFallback 的三类取值
/// 静态兜底（user:/dept:…）、候选池（candidate，认领后办理）、挂起（suspend，由改派接手）。
/// 待办节点固定用 dept:9999 触发「解析为空」，覆盖无办理人路径。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const string EmptyDeptFlag = "dept:9999";
    private const long FallbackUser = 106;

    /// <summary>三个兜底流程：start → apply → review(ApproverFallback) → end</summary>
    private static void SeedFallbackDefinitions(IFreeSql raw)
    {
        SeedFallbackDefinition(raw, 15, "demo_fallback_static", 300, "user:106");
        SeedFallbackDefinition(raw, 16, "demo_fallback_candidate", 310, "candidate");
        SeedFallbackDefinition(raw, 17, "demo_fallback_suspend", 320, "suspend");
    }

    private static void SeedFallbackDefinition(IFreeSql raw, long definitionId, string flowCode,
        long baseNodeId, string fallback)
    {
        raw.Insert(new FlowDefinition
        {
            Id = definitionId,
            FlowCode = flowCode,
            FlowName = $"兜底流程-{fallback}",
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
                NodeName = "无人可审审批", NodeRatio = "0", PermissionFlag = EmptyDeptFlag,
                Ext = $"[{{\"code\":\"ApproverFallback\",\"value\":\"{fallback}\"}}]"
            },
            new() { Id = baseNodeId + 3, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = baseNodeId + 10, DefinitionId = definitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = baseNodeId + 11, DefinitionId = definitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "review", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = baseNodeId + 12, DefinitionId = definitionId, NowNodeCode = "review", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();
    }

    private static async Task<List<FlowTaskUser>> TaskUsersAsync(IFreeSql fsql, long taskId)
        => await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == taskId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();

    [Fact]
    public async Task 静态兜底_原办理人解析为空时落到兜底用户()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_fallback_static",
            BusinessId = "FB0001"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var reviewTask = await SingleTaskAsync(fsql, instanceId, "review");
        Assert.Equal([FallbackUser],
            (await TaskUsersAsync(fsql, reviewTask.Id)).Select(user => user.UserId));

        _currentUser.LoginUser = User(FallbackUser);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = reviewTask.Id, SkipType = WorkflowSkipType.Pass, Message = "兜底办理"
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 候选池_无办理人待办由首位认领人接手办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_fallback_candidate",
            BusinessId = "FB0002"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        // 无办理人待办：实例停在 review，候选池里没有权限行
        var reviewTask = await SingleTaskAsync(fsql, instanceId, "review");
        Assert.Empty(await TaskUsersAsync(fsql, reviewTask.Id));
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 全部待办列表回填可认领标记
        var waitPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();
        var page = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, true), default);
        Assert.True(Assert.Single(page.Rows).Claimable);

        // 用户 A 认领成功，写入办理人与 claimed_by
        _currentUser.LoginUser = User(CounterSign1);
        Assert.True(await engine.ClaimTaskAsync(reviewTask.Id, default));
        Assert.Equal([CounterSign1],
            (await TaskUsersAsync(fsql, reviewTask.Id)).Select(user => user.UserId));
        var claimed = await fsql.Select<FlowTask>().Where(a => a.Id == reviewTask.Id).FirstAsync();
        Assert.Equal(CounterSign1, claimed!.ClaimedBy);
        page = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, true), default);
        Assert.False(Assert.Single(page.Rows).Claimable);

        // 用户 B 再认领被拒
        _currentUser.LoginUser = User(CounterSign2);
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.ClaimTaskAsync(reviewTask.Id, default));
        Assert.Contains("任务已被认领", ex.Message);

        // 认领人可正常办结
        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = reviewTask.Id, SkipType = WorkflowSkipType.Pass, Message = "认领后办理"
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 挂起兜底_无办理人待办不可认领且可由管理员改派()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_fallback_suspend",
            BusinessId = "FB0003"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var reviewTask = await SingleTaskAsync(fsql, instanceId, "review");
        Assert.Empty(await TaskUsersAsync(fsql, reviewTask.Id));

        // 挂起任务不出认领标记
        var waitPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();
        var page = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, true), default);
        Assert.False(Assert.Single(page.Rows).Claimable);

        // 挂起任务不是候选池：认领被拒
        _currentUser.LoginUser = User(CounterSign1);
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.ClaimTaskAsync(reviewTask.Id, default));
        Assert.Contains("不支持认领", ex.Message);

        // 管理员改派后由新办理人办结
        Assert.True(await engine.UpdateAssigneeAsync([reviewTask.Id], CounterSign2.ToString(CultureInfo.InvariantCulture), default));
        Assert.Equal([CounterSign2],
            (await TaskUsersAsync(fsql, reviewTask.Id)).Select(user => user.UserId));
        _currentUser.LoginUser = User(CounterSign2);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = reviewTask.Id, SkipType = WorkflowSkipType.Pass, Message = "改派后办理"
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }
}
