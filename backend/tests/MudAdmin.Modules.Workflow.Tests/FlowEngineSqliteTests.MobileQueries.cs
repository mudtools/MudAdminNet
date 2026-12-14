using System.Globalization;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Domain.System;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

public sealed partial class FlowEngineSqliteTests
{
    [Fact]
    public async Task 移动详情_待办返回版本动作与直属部门转办目标()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var query = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetMobileTaskQuery, MobileTaskDetailVo>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "mobile-query-pending",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);
        var task = await SingleTaskAsync(fsql, instanceId, "short");
        await fsql.Insert(new List<SysUser>
        {
            new()
            {
                UserId = ShortApprover, UserName = "short", NickName = "主管", DeptId = SpelDeptId,
                Status = SystemConstants.Normal
            },
            new()
            {
                UserId = LongApprover, UserName = "long", NickName = "总经理", DeptId = SpelDeptId,
                Status = SystemConstants.Normal
            },
            new()
            {
                UserId = 107, UserName = "other_dept", NickName = "其他部门", DeptId = SpelDeptId + 1,
                Status = SystemConstants.Normal
            },
            new()
            {
                UserId = 108, UserName = "disabled", NickName = "停用用户", DeptId = SpelDeptId,
                Status = SystemConstants.Disable
            }
        }).ExecuteAffrowsAsync();
        // 部门筛选走 sys_user_dept 关联表（含兼职），主部门冗余列不再单独生效
        await fsql.Insert(new List<SysUserDept>
        {
            new() { UserId = ShortApprover, DeptId = SpelDeptId, IsPrimary = SysUserDept.PrimaryFlag },
            new() { UserId = LongApprover, DeptId = SpelDeptId, IsPrimary = SysUserDept.PrimaryFlag },
            new() { UserId = 107, DeptId = SpelDeptId + 1, IsPrimary = SysUserDept.PrimaryFlag },
            new() { UserId = 108, DeptId = SpelDeptId, IsPrimary = SysUserDept.PrimaryFlag }
        }).ExecuteAffrowsAsync();
        _currentUser.LoginUser = ScopedUser(ShortApprover, SpelDeptId, "1");

        var detail = await query.Handle(new GetMobileTaskQuery(task.Id), default);

        Assert.Equal(task.Id, detail.Id);
        Assert.Equal(task.Id, detail.TaskId);
        Assert.Equal("1", detail.DefinitionVersion);
        Assert.Equal(1, detail.Version);
        Assert.False(detail.ReadOnly);
        Assert.Null(detail.InvalidReason);
        Assert.Equal(["approve", "transfer", "addSignature"], detail.Actions.Select(item => item.Code));
        Assert.Equal(detail.Actions.Select(item => item.Code), detail.AvailableActions.Select(item => item.Code));
        Assert.All(detail.Actions, item => Assert.True(item.Enabled));
        var transfer = Assert.Single(detail.Actions, item => item.Code == "transfer");
        Assert.Equal(["userId"], transfer.RequiredFields);
        var target = Assert.Single(transfer.Targets!);
        Assert.Equal(LongApprover.ToString(CultureInfo.InvariantCulture), target.UserId);
        Assert.Equal("总经理", target.UserName);
        // 单人待办没有可减目标：减签后至少保留一位办理人，引擎会直接拒绝，故不下发
        Assert.DoesNotContain(detail.Actions, item => item.Code == "reductionSignature");
        var addSignature = Assert.Single(detail.Actions, item => item.Code == "addSignature");
        Assert.Equal(["userIds"], addSignature.RequiredFields);
        Assert.Equal([LongApprover.ToString(CultureInfo.InvariantCulture)],
            addSignature.Targets!.Select(item => item.UserId));
        Assert.NotEmpty(detail.Timeline);
    }

    [Fact]
    public async Task 移动详情_多人待办下发减签且加签排除已有办理人()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var query = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetMobileTaskQuery, MobileTaskDetailVo>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "mobile-query-reduce",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);
        var task = await SingleTaskAsync(fsql, instanceId, "short");
        await fsql.Insert(new SysUser
        {
            UserId = LongApprover, UserName = "long", NickName = "总经理", DeptId = SpelDeptId,
            Status = SystemConstants.Normal
        }).ExecuteAffrowsAsync();
        // 追加一位同部门审批人，构造「可减签」的多人待办
        await fsql.Insert(new FlowTaskUser
        {
            Id = 9701, TaskId = task.Id, UserId = LongApprover, Type = WorkflowUserType.Approver
        }).ExecuteAffrowsAsync();
        _currentUser.LoginUser = ScopedUser(ShortApprover, SpelDeptId, "1");

        var detail = await query.Handle(new GetMobileTaskQuery(task.Id), default);

        var reduce = Assert.Single(detail.Actions, item => item.Code == "reductionSignature");
        Assert.Equal(["userIds"], reduce.RequiredFields);
        Assert.Equal([LongApprover.ToString(CultureInfo.InvariantCulture)],
            reduce.Targets!.Select(item => item.UserId));
        // 唯一候选目标已是审批人，加签必然被引擎判「已是办理人」，故不下发
        Assert.DoesNotContain(detail.Actions, item => item.Code == "addSignature");
    }

    [Fact]
    public async Task 移动详情_候选池任务下发认领且不误标为非办理人()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var query = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetMobileTaskQuery, MobileTaskDetailVo>>();

        var task = await StartCandidateTaskAsync(engine, fsql, "mobile-query-claim");
        // 候选池任务没有任何办理人行：发起人（参与人守卫放行）看到的只能是「认领」
        _currentUser.LoginUser = ScopedUser(Initiator, SpelDeptId, "1");

        var detail = await query.Handle(new GetMobileTaskQuery(task.Id), default);

        Assert.False(detail.ReadOnly);
        Assert.Null(detail.InvalidReason);
        var claim = Assert.Single(detail.Actions);
        Assert.Equal("claim", claim.Code);
        Assert.Equal("claim", claim.Type);
        Assert.True(claim.Enabled);
        Assert.Empty(claim.RequiredFields);
        Assert.Null(claim.Targets);
    }

    [Fact]
    public async Task 移动详情_已办与抄送历史可读且非参与人不可见()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var query = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetMobileTaskQuery, MobileTaskDetailVo>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "mobile-query-history",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id,
            SkipType = WorkflowSkipType.Pass,
            Message = "同意"
        }, default);
        var history = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(item => item.TaskId == shortTask.Id && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync());

        _currentUser.LoginUser = ScopedUser(ShortApprover, SpelDeptId, "1");
        var done = await query.Handle(new GetMobileTaskQuery(history.Id), default);
        Assert.Equal(shortTask.Id, done.Id);
        Assert.Equal(0, done.Version);
        Assert.True(done.ReadOnly);
        Assert.Empty(done.Actions);
        Assert.NotNull(done.InvalidReason);
        Assert.Equal(WorkflowTaskStatus.Pass, done.FlowTaskStatus);

        await fsql.Insert(new FlowCc
        {
            Id = 9901,
            InstanceId = instanceId,
            HisTaskId = history.Id,
            UserId = CounterSign1,
            ReadStatus = WorkflowCcReadStatus.Unread
        }).ExecuteAffrowsAsync();
        _currentUser.LoginUser = ScopedUser(CounterSign1, SpelDeptId, "1");
        var copied = await query.Handle(new GetMobileTaskQuery(history.Id), default);
        Assert.True(copied.CcUnread);
        // 抄送已读接口按 flow_cc.his_task_id 定位：详情 id 是原待办 id，必须单独下发 hisTaskId
        Assert.Equal(history.Id, copied.HisTaskId);
        Assert.True(copied.ReadOnly);
        Assert.Empty(copied.Actions);

        _currentUser.LoginUser = ScopedUser(999999, SpelDeptId, "1");
        var denied = await Assert.ThrowsAsync<DomainException>(() =>
            query.Handle(new GetMobileTaskQuery(history.Id), default).AsTask());
        Assert.Contains("任务不存在", denied.Message);
    }

    [Fact]
    public async Task 移动详情_发起人可查看待办但不是办理人时不可操作()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var query = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetMobileTaskQuery, MobileTaskDetailVo>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "mobile-query-initiator",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);
        var task = await SingleTaskAsync(fsql, instanceId, "short");
        _currentUser.LoginUser = ScopedUser(Initiator, SpelDeptId, "1");

        var detail = await query.Handle(new GetMobileTaskQuery(task.Id), default);

        Assert.True(detail.ReadOnly);
        Assert.Empty(detail.Actions);
        Assert.Equal("当前用户不是该任务的办理人", detail.InvalidReason);
    }
}