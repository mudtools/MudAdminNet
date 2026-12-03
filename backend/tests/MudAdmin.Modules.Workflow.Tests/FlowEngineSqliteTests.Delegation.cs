using System.Globalization;

using FreeSql;

using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// P9 委托代理回归用例：有效窗口内替换办理人、窗口外/停用/范围不匹配不替换、
/// 只替换一跳、退回原办理人不替换，以及规则与重叠校验。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const long DelegateDefinitionId = 93;
    private const long Delegator = 121;
    private const long FinalApprover = 122;
    private const long Agent = 201;
    private const long SecondAgent = 202;
    private const long DelegateCategoryId = 600;

    /// <summary>委托链流程：start → apply → review(121) → final(122) → end</summary>
    private static void SeedDelegateDefinitions(IFreeSql raw)
    {
        raw.Insert(new FlowDefinition
        {
            Id = DelegateDefinitionId,
            FlowCode = "demo_delegate",
            FlowName = "委托代理流程",
            ModelValue = "MIMIC",
            Version = "1",
            Category = DelegateCategoryId.ToString(CultureInfo.InvariantCulture),
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 930, DefinitionId = DelegateDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 931, DefinitionId = DelegateDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 932, DefinitionId = DelegateDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "review", NodeName = "委托审批", PermissionFlag = Delegator.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 933, DefinitionId = DelegateDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "final", NodeName = "复核", PermissionFlag = FinalApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 934, DefinitionId = DelegateDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 930, DefinitionId = DelegateDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 931, DefinitionId = DelegateDefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "review", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 932, DefinitionId = DelegateDefinitionId, NowNodeCode = "review", NowNodeType = 1, NextNodeCode = "final", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 933, DefinitionId = DelegateDefinitionId, NowNodeCode = "final", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();
    }

    private static FlowDelegation DelegateRow(long delegatorId, long delegateId, string scopeType, long? scopeId,
        DateTime startAt, DateTime endAt, int enabled = 1) => new()
    {
        Id = SnowflakeId.NextId(),
        DelegatorId = delegatorId,
        DelegateId = delegateId,
        ScopeType = scopeType,
        ScopeId = scopeId,
        StartAt = startAt,
        EndAt = endAt,
        Enabled = enabled
    };

    /// <summary>发起并提交申请节点，返回 review 待办</summary>
    private async Task<(long InstanceId, FlowTask Review)> StartToReviewAsync(IFreeSql fsql, WorkflowEngine engine,
        string businessId)
    {
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_delegate",
            BusinessId = businessId
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        return (instanceId, await SingleTaskAsync(fsql, instanceId, "review"));
    }

    private static async Task<List<long>> TaskUserIdsAsync(IFreeSql fsql, long taskId)
        => await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == taskId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.UserId);

    [Fact]
    public async Task 委托_有效窗口内待办转代理人且代理人可办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var now = DateTime.UtcNow;
        await fsql.Insert(DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null,
            now.AddHours(-1), now.AddHours(1))).ExecuteAffrowsAsync();

        var (instanceId, review) = await StartToReviewAsync(fsql, engine, "9001");
        Assert.Equal([Agent], await TaskUserIdsAsync(fsql, review.Id));

        _currentUser.LoginUser = User(Agent);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = review.Id, SkipType = WorkflowSkipType.Pass, Message = "代理人同意"
        }, default);

        var final = await SingleTaskAsync(fsql, instanceId, "final");
        Assert.Equal([FinalApprover], await TaskUserIdsAsync(fsql, final.Id));
    }

    [Theory]
    [InlineData("EXPIRED")]
    [InlineData("DISABLED")]
    public async Task 委托_窗口外或停用不替换(string state)
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var now = DateTime.UtcNow;
        var row = state == "EXPIRED"
            ? DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null, now.AddHours(-3), now.AddHours(-1))
            : DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null, now.AddHours(-1), now.AddHours(1), 0);
        await fsql.Insert(row).ExecuteAffrowsAsync();

        var (_, review) = await StartToReviewAsync(fsql, engine, "9002");
        Assert.Equal([Delegator], await TaskUserIdsAsync(fsql, review.Id));
    }

    [Theory]
    [InlineData("CATEGORY", DelegateCategoryId)]
    [InlineData("DEFINITION", DelegateDefinitionId)]
    public async Task 委托_范围匹配时替换(string scopeType, long scopeId)
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var now = DateTime.UtcNow;
        await fsql.Insert(DelegateRow(Delegator, Agent, scopeType, scopeId, now.AddHours(-1), now.AddHours(1)))
            .ExecuteAffrowsAsync();

        var (_, review) = await StartToReviewAsync(fsql, engine, "9003");
        Assert.Equal([Agent], await TaskUserIdsAsync(fsql, review.Id));
    }

    [Theory]
    [InlineData("CATEGORY", 999L)]
    [InlineData("DEFINITION", 998L)]
    public async Task 委托_范围不匹配不替换(string scopeType, long scopeId)
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var now = DateTime.UtcNow;
        await fsql.Insert(DelegateRow(Delegator, Agent, scopeType, scopeId, now.AddHours(-1), now.AddHours(1)))
            .ExecuteAffrowsAsync();

        var (_, review) = await StartToReviewAsync(fsql, engine, "9004");
        Assert.Equal([Delegator], await TaskUserIdsAsync(fsql, review.Id));
    }

    [Fact]
    public async Task 委托_只替换一跳不级联()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var now = DateTime.UtcNow;
        await fsql.Insert(new List<FlowDelegation>
        {
            DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null, now.AddHours(-1), now.AddHours(1)),
            DelegateRow(Agent, SecondAgent, WorkflowDelegateScope.All, null, now.AddHours(-1), now.AddHours(1))
        }).ExecuteAffrowsAsync();

        var (_, review) = await StartToReviewAsync(fsql, engine, "9005");
        Assert.Equal([Agent], await TaskUserIdsAsync(fsql, review.Id));
    }

    [Fact]
    public async Task 委托_退回原办理人时不替换()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var now = DateTime.UtcNow;
        await fsql.Insert(DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null,
            now.AddHours(-1), now.AddHours(1))).ExecuteAffrowsAsync();

        var (instanceId, review) = await StartToReviewAsync(fsql, engine, "9006");
        _currentUser.LoginUser = User(Agent);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = review.Id, SkipType = WorkflowSkipType.Pass, Message = "同意"
        }, default);

        var final = await SingleTaskAsync(fsql, instanceId, "final");
        _currentUser.LoginUser = User(FinalApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = final.Id,
            SkipType = WorkflowSkipType.Reject,
            TargetNodeCode = "review",
            Message = "退回补充材料"
        }, default);

        var backTask = await SingleTaskAsync(fsql, instanceId, "review");
        Assert.Equal([Delegator], await TaskUserIdsAsync(fsql, backTask.Id));
    }

    [Fact]
    public void 委托规则_自委托与非法时间窗被拒()
    {
        var now = DateTime.UtcNow;

        var self = DelegateRow(Delegator, Delegator, WorkflowDelegateScope.All, null, now, now.AddHours(1));
        Assert.Throws<DomainException>(() => FlowDelegateRules.EnsureValid(self));

        var inverted = DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null, now.AddHours(1), now);
        Assert.Throws<DomainException>(() => FlowDelegateRules.EnsureValid(inverted));

        var missingScope = DelegateRow(Delegator, Agent, WorkflowDelegateScope.Category, null, now, now.AddHours(1));
        Assert.Throws<DomainException>(() => FlowDelegateRules.EnsureValid(missingScope));

        var allScope = DelegateRow(Delegator, Agent, "all", 888, now, now.AddHours(1));
        FlowDelegateRules.EnsureValid(allScope);
        Assert.Equal(WorkflowDelegateScope.All, allScope.ScopeType);
        Assert.Null(allScope.ScopeId);
    }

    [Fact]
    public async Task 委托仓储_时间窗重叠检测()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowDelegateRepository>();
        var now = DateTime.UtcNow;
        var existing = DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null,
            now.AddHours(-1), now.AddHours(1));
        await repository.AddAsync(existing);

        Assert.True(await repository.OverlapsAsync(Delegator, now.AddMinutes(30), now.AddHours(2)));
        // 首尾相接不算重叠（EndAt 为开区间）
        Assert.False(await repository.OverlapsAsync(Delegator, now.AddHours(1), now.AddHours(2)));
        // 排除自身后不再命中
        Assert.False(await repository.OverlapsAsync(Delegator, now.AddMinutes(30), now.AddHours(2),
            existing.Id));
        Assert.False(await repository.OverlapsAsync(SecondAgent, now, now.AddHours(2)));

        var disabled = DelegateRow(Delegator, Agent, WorkflowDelegateScope.All, null,
            now.AddHours(3), now.AddHours(4), 0);
        await repository.AddAsync(disabled);
        Assert.False(await repository.OverlapsAsync(Delegator, now.AddHours(3), now.AddHours(4)));
    }
}
