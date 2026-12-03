using System.Globalization;

using FreeSql;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 真汇聚（P2/P5）回归用例：并行/包容分支必须集齐才展开下游，退回/终止取消作用域，
/// 包容网关未命中的分支不进入期望值；汇聚状态落在 flow_token（作用域令牌 + 到达停放令牌）。
/// 与主链路用例共用同一套 Sqlite 夹具。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    /// <summary>
    /// 三分支并行 + 汇聚网关：start → apply → par3 → a/b/c → join → tail → end；
    /// 包容网关：start → apply → inc → a(空条件)/b(level=high) → join → tail → end
    /// </summary>
    private static void SeedJoinDefinitions(IFreeSql raw)
    {
        raw.Insert(new FlowDefinition
        {
            Id = 12,
            FlowCode = "demo_join3",
            FlowName = "三分支汇聚流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 210, DefinitionId = 12, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 211, DefinitionId = 12, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new() { Id = 212, DefinitionId = 12, NodeType = WorkflowNodeType.Parallel, NodeCode = "par3", NodeName = "并行网关", NodeRatio = "0" },
            new() { Id = 213, DefinitionId = 12, NodeType = WorkflowNodeType.Between, NodeCode = "a", NodeName = "分支A审批", NodeRatio = "0", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 214, DefinitionId = 12, NodeType = WorkflowNodeType.Between, NodeCode = "b", NodeName = "分支B审批", NodeRatio = "0", PermissionFlag = LongApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 215, DefinitionId = 12, NodeType = WorkflowNodeType.Between, NodeCode = "c", NodeName = "分支C审批", NodeRatio = "0", PermissionFlag = CounterSign2.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 216, DefinitionId = 12, NodeType = WorkflowNodeType.Parallel, NodeCode = "join", NodeName = "汇聚网关", NodeRatio = "0" },
            new() { Id = 217, DefinitionId = 12, NodeType = WorkflowNodeType.Between, NodeCode = "tail", NodeName = "汇聚后审批", NodeRatio = "0", PermissionFlag = ParallelApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 218, DefinitionId = 12, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 220, DefinitionId = 12, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 221, DefinitionId = 12, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "par3", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 222, DefinitionId = 12, NowNodeCode = "par3", NowNodeType = 4, NextNodeCode = "a", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 223, DefinitionId = 12, NowNodeCode = "par3", NowNodeType = 4, NextNodeCode = "b", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 224, DefinitionId = 12, NowNodeCode = "par3", NowNodeType = 4, NextNodeCode = "c", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 225, DefinitionId = 12, NowNodeCode = "a", NowNodeType = 1, NextNodeCode = "join", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 226, DefinitionId = 12, NowNodeCode = "b", NowNodeType = 1, NextNodeCode = "join", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 227, DefinitionId = 12, NowNodeCode = "c", NowNodeType = 1, NextNodeCode = "join", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 228, DefinitionId = 12, NowNodeCode = "join", NowNodeType = 4, NextNodeCode = "tail", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 229, DefinitionId = 12, NowNodeCode = "tail", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        raw.Insert(new FlowDefinition
        {
            Id = 13,
            FlowCode = "demo_inclusive_join",
            FlowName = "包容汇聚流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 230, DefinitionId = 13, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 231, DefinitionId = 13, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new() { Id = 232, DefinitionId = 13, NodeType = WorkflowNodeType.Inclusive, NodeCode = "inc", NodeName = "包容网关", NodeRatio = "0" },
            new() { Id = 233, DefinitionId = 13, NodeType = WorkflowNodeType.Between, NodeCode = "a", NodeName = "常规审批", NodeRatio = "0", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 234, DefinitionId = 13, NodeType = WorkflowNodeType.Between, NodeCode = "b", NodeName = "高风险审批", NodeRatio = "0", PermissionFlag = LongApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 235, DefinitionId = 13, NodeType = WorkflowNodeType.Inclusive, NodeCode = "join", NodeName = "包容汇聚", NodeRatio = "0" },
            new() { Id = 236, DefinitionId = 13, NodeType = WorkflowNodeType.Between, NodeCode = "tail", NodeName = "汇聚后审批", NodeRatio = "0", PermissionFlag = ParallelApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 237, DefinitionId = 13, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 240, DefinitionId = 13, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 241, DefinitionId = 13, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "inc", NextNodeType = 5, SkipType = WorkflowSkipType.Pass },
            new() { Id = 242, DefinitionId = 13, NowNodeCode = "inc", NowNodeType = 5, NextNodeCode = "a", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 243, DefinitionId = 13, NowNodeCode = "inc", NowNodeType = 5, NextNodeCode = "b", NextNodeType = 1, SkipType = WorkflowSkipType.Pass, SkipCondition = "eq@@level|high" },
            new() { Id = 244, DefinitionId = 13, NowNodeCode = "a", NowNodeType = 1, NextNodeCode = "join", NextNodeType = 5, SkipType = WorkflowSkipType.Pass },
            new() { Id = 245, DefinitionId = 13, NowNodeCode = "b", NowNodeType = 1, NextNodeCode = "join", NextNodeType = 5, SkipType = WorkflowSkipType.Pass },
            new() { Id = 246, DefinitionId = 13, NowNodeCode = "join", NowNodeType = 5, NextNodeCode = "tail", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 247, DefinitionId = 13, NowNodeCode = "tail", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 分支 A 内含互斥小菱形（只被该分支到达，不参与外层汇聚判定）
        raw.Insert(new FlowDefinition
        {
            Id = 14,
            FlowCode = "demo_join_nested",
            FlowName = "分支内条件汇聚流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 250, DefinitionId = 14, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 251, DefinitionId = 14, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new() { Id = 252, DefinitionId = 14, NodeType = WorkflowNodeType.Parallel, NodeCode = "par", NodeName = "并行网关", NodeRatio = "0" },
            new() { Id = 253, DefinitionId = 14, NodeType = WorkflowNodeType.Between, NodeCode = "a", NodeName = "分支A审批", NodeRatio = "0", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 254, DefinitionId = 14, NodeType = WorkflowNodeType.Serial, NodeCode = "gw_n", NodeName = "分支A条件", NodeRatio = "0" },
            new() { Id = 255, DefinitionId = 14, NodeType = WorkflowNodeType.Between, NodeCode = "x1", NodeName = "分支A短路径", NodeRatio = "0", PermissionFlag = CounterSign1.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 256, DefinitionId = 14, NodeType = WorkflowNodeType.Between, NodeCode = "x2", NodeName = "分支A长路径", NodeRatio = "0", PermissionFlag = CounterSign2.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 257, DefinitionId = 14, NodeType = WorkflowNodeType.Serial, NodeCode = "gw_n_end", NodeName = "分支A汇聚", NodeRatio = "0" },
            new() { Id = 258, DefinitionId = 14, NodeType = WorkflowNodeType.Between, NodeCode = "b", NodeName = "分支B审批", NodeRatio = "0", PermissionFlag = LongApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 259, DefinitionId = 14, NodeType = WorkflowNodeType.Parallel, NodeCode = "join", NodeName = "外层汇聚", NodeRatio = "0" },
            new() { Id = 260, DefinitionId = 14, NodeType = WorkflowNodeType.Between, NodeCode = "tail", NodeName = "汇聚后审批", NodeRatio = "0", PermissionFlag = ParallelApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 261, DefinitionId = 14, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 270, DefinitionId = 14, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 271, DefinitionId = 14, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "par", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 272, DefinitionId = 14, NowNodeCode = "par", NowNodeType = 4, NextNodeCode = "a", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 273, DefinitionId = 14, NowNodeCode = "par", NowNodeType = 4, NextNodeCode = "b", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 274, DefinitionId = 14, NowNodeCode = "a", NowNodeType = 1, NextNodeCode = "gw_n", NextNodeType = 3, SkipType = WorkflowSkipType.Pass },
            new() { Id = 275, DefinitionId = 14, NowNodeCode = "gw_n", NowNodeType = 3, NextNodeCode = "x1", NextNodeType = 1, SkipType = WorkflowSkipType.Pass, SkipCondition = "le@@days|3" },
            new() { Id = 276, DefinitionId = 14, NowNodeCode = "gw_n", NowNodeType = 3, NextNodeCode = "x2", NextNodeType = 1, SkipType = WorkflowSkipType.Pass, SkipCondition = "gt@@days|3" },
            new() { Id = 277, DefinitionId = 14, NowNodeCode = "x1", NowNodeType = 1, NextNodeCode = "gw_n_end", NextNodeType = 3, SkipType = WorkflowSkipType.Pass },
            new() { Id = 278, DefinitionId = 14, NowNodeCode = "x2", NowNodeType = 1, NextNodeCode = "gw_n_end", NextNodeType = 3, SkipType = WorkflowSkipType.Pass },
            new() { Id = 279, DefinitionId = 14, NowNodeCode = "gw_n_end", NowNodeType = 3, NextNodeCode = "join", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 280, DefinitionId = 14, NowNodeCode = "b", NowNodeType = 1, NextNodeCode = "join", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 281, DefinitionId = 14, NowNodeCode = "join", NowNodeType = 4, NextNodeCode = "tail", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 282, DefinitionId = 14, NowNodeCode = "tail", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();
    }

    private static async Task<List<FlowToken>> TokensAsync(IFreeSql fsql, long instanceId)
        => await fsql.Select<FlowToken>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync();

    private static async Task<FlowToken> TaskTokenAsync(IFreeSql fsql, FlowTask task)
    {
        Assert.NotNull(task.TokenId);
        var tokenId = task.TokenId!.Value;
        return await fsql.Select<FlowToken>().Where(a => a.Id == tokenId).FirstAsync();
    }

    private static async Task<FlowToken> JoinScopeAsync(IFreeSql fsql, long instanceId, string joinCode)
        => Assert.Single(await TokensAsync(fsql, instanceId),
            token => token.JoinGroup == joinCode && token.Status == WorkflowTokenStatus.Active);

    [Fact]
    public async Task 真汇聚_三分支全部办结后才创建下游待办()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_join3",
            BusinessId = "J0001"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        // 分裂登记：作用域期望 3，分支令牌各带谱系 par3#0..#2 并以作用域令牌为父
        var branchTasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal(3, branchTasks.Count);
        var branchTokens = new List<FlowToken>();
        foreach (var branchTask in branchTasks)
        {
            branchTokens.Add(await TaskTokenAsync(fsql, branchTask));
        }
        Assert.Equal(["par3#0", "par3#1", "par3#2"], branchTokens.Select(token => token.BranchKey!).Order());
        var scopeToken = await JoinScopeAsync(fsql, instanceId, "join");
        Assert.Equal("par3", scopeToken.NodeCode);
        Assert.Equal(WorkflowTokenKind.Gateway, scopeToken.NodeKind);
        Assert.Equal(3, scopeToken.JoinExpect);
        Assert.Equal(0, scopeToken.JoinArrived);
        Assert.DoesNotContain(await TokensAsync(fsql, instanceId),
            token => token.Status == WorkflowTokenStatus.WaitingJoin);

        // 第一条分支到达：不展开下游，实例停在汇聚网关，分支令牌在汇聚点停靠
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = branchTasks.Single(task => task.NodeCode == "a").Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, instance!.FlowStatus);
        Assert.Equal("join", instance.NodeCode);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "tail" && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(1, (await JoinScopeAsync(fsql, instanceId, "join")).JoinArrived);
        var parked = Assert.Single(await TokensAsync(fsql, instanceId),
            token => token.Status == WorkflowTokenStatus.WaitingJoin);
        Assert.Equal("par3#0", parked.BranchKey);
        Assert.Equal("join", parked.JoinGroup);

        // 第二条分支到达：仍在等待
        _currentUser.LoginUser = User(LongApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = branchTasks.Single(task => task.NodeCode == "b").Id, SkipType = WorkflowSkipType.Pass
        }, default);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "tail" && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(2, (await JoinScopeAsync(fsql, instanceId, "join")).JoinArrived);

        // 最后一条分支到达：只生成一个下游待办，作用域与停放令牌完成并释放汇聚分组
        _currentUser.LoginUser = User(CounterSign2);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = branchTasks.Single(task => task.NodeCode == "c").Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var tailTask = await SingleTaskAsync(fsql, instanceId, "tail");
        Assert.Null((await TaskTokenAsync(fsql, tailTask)).BranchKey);
        scopeToken = Assert.Single(await TokensAsync(fsql, instanceId),
            token => token.NodeCode == "par3" && token.NodeKind == WorkflowTokenKind.Gateway);
        Assert.Equal(WorkflowTokenStatus.Completed, scopeToken.Status);
        Assert.Null(scopeToken.JoinGroup);
        Assert.Equal(3, scopeToken.JoinArrived);
        var parkedTokens = (await TokensAsync(fsql, instanceId))
            .Where(token => token.JoinGroup is null && token.BranchKey != null && token.NodeCode == "join")
            .ToList();
        Assert.Equal(3, parkedTokens.Count);
        Assert.All(parkedTokens, token => Assert.Equal(WorkflowTokenStatus.Completed, token.Status));

        // 下游办结 → 结束，实例不再残留活跃/等待令牌
        _currentUser.LoginUser = User(ParallelApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = tailTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
        Assert.DoesNotContain(await TokensAsync(fsql, instanceId), token =>
            token.Status is WorkflowTokenStatus.Active or WorkflowTokenStatus.WaitingJoin
                or WorkflowTokenStatus.WaitingEvent);
    }

    [Fact]
    public async Task 真汇聚_分支退回取消作用域重走时重新登记()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_join3",
            BusinessId = "J0002"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        var branchTasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = branchTasks.Single(task => task.NodeCode == "a").Id, SkipType = WorkflowSkipType.Pass
        }, default);

        // 分支 B 退回 → 整个并行作用域作废，回到申请人
        _currentUser.LoginUser = User(LongApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = branchTasks.Single(task => task.NodeCode == "b").Id,
            SkipType = WorkflowSkipType.Reject,
            TargetNodeCode = "apply",
            Message = "材料不全"
        }, default);
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Back, instance!.FlowStatus);
        var cancelledScope = Assert.Single(await TokensAsync(fsql, instanceId),
            token => token.NodeCode == "par3" && token.NodeKind == WorkflowTokenKind.Gateway);
        Assert.Equal(WorkflowTokenStatus.Cancelled, cancelledScope.Status);
        Assert.Null(cancelledScope.JoinGroup);
        // 未办结分支与停放令牌全部作废，只剩回到申请人的新待办令牌（谱系为空）
        var remaining = await TokensAsync(fsql, instanceId);
        Assert.DoesNotContain(remaining, token => token.Status == WorkflowTokenStatus.WaitingJoin);
        Assert.DoesNotContain(remaining, token =>
            token.Status == WorkflowTokenStatus.Active && token.BranchKey is not null);
        Assert.Single(remaining, token => token.Status == WorkflowTokenStatus.Active && token.BranchKey is null);
        var backTask = await SingleTaskAsync(fsql, instanceId, "apply");

        // 重新提交：重走分裂，旧作用域保持取消，新作用域从 0 开始计数
        _currentUser.LoginUser = User(Initiator);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = backTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var scopes = (await TokensAsync(fsql, instanceId))
            .Where(token => token.NodeCode == "par3" && token.NodeKind == WorkflowTokenKind.Gateway)
            .ToList();
        Assert.Equal(2, scopes.Count);
        Assert.Single(scopes, token => token.Status == WorkflowTokenStatus.Cancelled);
        var active = await JoinScopeAsync(fsql, instanceId, "join");
        Assert.Equal(3, active.JoinExpect);
        Assert.Equal(0, active.JoinArrived);
    }

    [Fact]
    public async Task 真汇聚_终止流程取消作用域()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_join3",
            BusinessId = "J0003"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        var branchTasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = branchTasks.Single(task => task.NodeCode == "a").Id, SkipType = WorkflowSkipType.Pass
        }, default);
        await JoinScopeAsync(fsql, instanceId, "join");

        _currentUser.LoginUser = User(LongApprover);
        Assert.True(await engine.TerminateAsync(new FlowTerminateBo
        {
            TaskId = branchTasks.Single(task => task.NodeCode == "b").Id,
            Comment = "业务取消"
        }, default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Termination, instance!.FlowStatus);
        var tokens = await TokensAsync(fsql, instanceId);
        Assert.DoesNotContain(tokens, token =>
            token.Status is WorkflowTokenStatus.Active or WorkflowTokenStatus.WaitingJoin);
        Assert.Single(tokens, token => token.NodeCode == "par3" && token.NodeKind == WorkflowTokenKind.Gateway
                                       && token.Status == WorkflowTokenStatus.Cancelled);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
    }

    [Fact]
    public async Task 真汇聚_包容网关未命中分支不进入期望值()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_inclusive_join",
            BusinessId = "J0004",
            Variables = new Dictionary<string, object?> { ["level"] = "low" }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        // 只命中空条件分支：单条分支不登记作用域，直接可推进
        var onlyTask = await SingleTaskAsync(fsql, instanceId, "a");
        Assert.DoesNotContain(await TokensAsync(fsql, instanceId), token => token.JoinGroup != null);
        Assert.Null((await TaskTokenAsync(fsql, onlyTask)).BranchKey);

        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = onlyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        var tailTask = await SingleTaskAsync(fsql, instanceId, "tail");
        Assert.Null((await TaskTokenAsync(fsql, tailTask)).BranchKey);
        Assert.DoesNotContain(await TokensAsync(fsql, instanceId), token => token.JoinGroup != null);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 真汇聚_分支内互斥小菱形不影响外层计数()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_join_nested",
            BusinessId = "J0005",
            Variables = new Dictionary<string, object?> { ["days"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        // 外层并行只按两条分支计数：分支 A 内部再选路不改变期望值
        var scopeToken = await JoinScopeAsync(fsql, instanceId, "join");
        Assert.Equal("par", scopeToken.NodeCode);
        Assert.Equal(2, scopeToken.JoinExpect);

        _currentUser.LoginUser = User(ShortApprover);
        var branchATask = await SingleTaskAsync(fsql, instanceId, "a");
        Assert.Equal("par#0", (await TaskTokenAsync(fsql, branchATask)).BranchKey);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = branchATask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var nestedTask = await SingleTaskAsync(fsql, instanceId, "x1");
        Assert.Equal("par#0", (await TaskTokenAsync(fsql, nestedTask)).BranchKey);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "x2" && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 分支 A 走完内层汇聚到达外层汇聚：已到达 1，仍未放行下游
        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = nestedTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        Assert.Equal(1, (await JoinScopeAsync(fsql, instanceId, "join")).JoinArrived);
        Assert.Single(await TokensAsync(fsql, instanceId),
            token => token.Status == WorkflowTokenStatus.WaitingJoin && token.BranchKey == "par#0");
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "tail" && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 分支 B 到达：集齐后只生成一个下游待办，谱系回到外层父级（无）
        _currentUser.LoginUser = User(LongApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = (await SingleTaskAsync(fsql, instanceId, "b")).Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var tailTask = await SingleTaskAsync(fsql, instanceId, "tail");
        Assert.Null((await TaskTokenAsync(fsql, tailTask)).BranchKey);
        var completedScope = Assert.Single(await TokensAsync(fsql, instanceId),
            token => token.NodeCode == "par" && token.NodeKind == WorkflowTokenKind.Gateway);
        Assert.Equal(WorkflowTokenStatus.Completed, completedScope.Status);
    }
}
