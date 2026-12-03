using System.Globalization;
using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Domain.System;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 工作流缺陷修复的回归用例（T-01～T-16）：退回可见性、并发幂等、落点白名单、
/// 事件抢占与重试、定义占用保护、挂起语义、协作留痕、变量口径与级联清理。
/// 与主链路用例共用同一套 Sqlite 夹具（同一份种子流程图）。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    // ── T-01 退回后申请人待办可见（W-01） ────────────────────────────────

    [Fact]
    public async Task T01_退回后申请人待办应包含退回任务()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var waitPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "T0100",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        // 主管退回（不指定目标节点，走历史落点）
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id,
            SkipType = WorkflowSkipType.Reject,
            Message = "材料不全",
            MessageType = [WorkflowConstants.MessageTypeSystem]
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Back, instance!.FlowStatus);

        // 退回时给发起人一条「已退回」站内信（待办可见之外的通知兜底）
        var initiatorText = Initiator.ToString(CultureInfo.InvariantCulture);
        var backMessage = await fsql.Select<SysMessage>()
            .Where(a => a.SendUserIds != null
                        && a.SendUserIds.Contains(initiatorText)
                        && a.Path == WorkflowConstants.TaskWaitingPath)
            .ToListAsync();
        Assert.NotEmpty(backMessage);
        var backTask = await SingleTaskAsync(fsql, instanceId, "apply");
        Assert.NotEqual(applyTask.Id, backTask.Id);

        // 申请人「我的待办」必须能看到退回任务
        _currentUser.LoginUser = User(Initiator);
        var page = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, false), default);
        var row = Assert.Single(page.Rows);
        Assert.Equal(backTask.Id, row.Id);
        Assert.Equal(WorkflowStatus.Back, row.FlowStatus);
        Assert.Equal("1", row.Version);
        Assert.Equal(backTask.Version, row.TaskVersion);

        // 重新提交后回到主管待办
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = backTask.Id, SkipType = WorkflowSkipType.Pass, Message = "已补充"
        }, default);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
        await SingleTaskAsync(fsql, instanceId, "short");

        // 已结束实例不再出现在待办列表
        _currentUser.LoginUser = User(ShortApprover);
        var finishedPage = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = 999999 }, false), default);
        Assert.Empty(finishedPage.Rows);
    }

    // ── T-02 会签第一人签完后其待办为空（V-01） ─────────────────────────

    [Fact]
    public async Task T02_会签第一人签完后其待办应为空()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var waitPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();

        var instanceId = await StartLeaveToParallelAsync(engine, fsql, "T0200");
        var c1Task = await SingleTaskAsync(fsql, instanceId, "c1");

        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = c1Task.Id, SkipType = WorkflowSkipType.Pass, Message = "会签同意"
        }, default);

        var page = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, false), default);
        Assert.DoesNotContain(page.Rows, row => row.Id == c1Task.Id);

        // 未签的第二人仍能看到该待办
        _currentUser.LoginUser = User(CounterSign2);
        var second = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, false), default);
        Assert.Contains(second.Rows, row => row.Id == c1Task.Id);
    }

    // ── T-03 抄送/协作留痕不得成为退回落点（W-03） ───────────────────────

    [Fact]
    public async Task T03_加签后再退回应回到上一节点而非自己()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        const long newSigner = 230;

        // demo_form：apply(申请人) → approve(106) → end
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await StartFormFlowAsync(engine, fsql, "T0300");
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");

        // 当前节点加签：写入一条 NodeCode=approve、skip_type=NONE 的协作留痕
        await SeedUserAsync(fsql, newSigner, SpelDeptId);
        _currentUser.LoginUser = User(SpelLeader);
        await engine.AddSignatureAsync(approveTask.Id, [newSigner.ToString(CultureInfo.InvariantCulture)], "加签", default);

        // 不指定目标节点退回：不得落到 approve（自己）
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveTask.Id, SkipType = WorkflowSkipType.Reject, Message = "退回"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal("apply", instance!.NodeCode);
        Assert.Equal(WorkflowStatus.Back, instance.FlowStatus);
        var backTask = await SingleTaskAsync(fsql, instanceId, "apply");
        Assert.Empty(await TasksByNodeAsync(fsql, instanceId, "approve"));

        // 再次提交、再次退回：落点仍是申请人节点（历史累积不错位）
        _currentUser.LoginUser = User(Initiator);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = backTask.Id, SkipType = WorkflowSkipType.Pass, Message = "再提交"
        }, default);
        var approveAgain = await SingleTaskAsync(fsql, instanceId, "approve");
        _currentUser.LoginUser = User(SpelLeader);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveAgain.Id, SkipType = WorkflowSkipType.Reject, Message = "再退回"
        }, default);
        Assert.Equal("apply", (await InstanceAsync(fsql, instanceId))!.NodeCode);
        await SingleTaskAsync(fsql, instanceId, "apply");
    }

    // ── T-04 「全部待办」不含已结束实例的残留任务（W-02） ────────────────

    [Fact]
    public async Task T04_全部待办不应包含已结束实例的残留任务()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var waitPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timeout", BusinessId = "T0400"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");
        _currentUser.LoginUser = User(106);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 人为留下一条未关闭的待办行（模拟并行分支残留）
        var stray = new FlowTask
        {
            DefinitionId = 8,
            InstanceId = instanceId,
            NodeCode = "apply",
            NodeName = "残留待办",
            NodeType = WorkflowNodeType.Between,
            FlowStatus = WorkflowTaskStatus.Pending,
            DelFlag = "0"
        };
        await fsql.Insert(stray).ExecuteAffrowsAsync();

        var page = await waitPage.Handle(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = 1, PageSize = 20 }, new FlowTaskBo { InstanceId = instanceId }, true), default);
        Assert.DoesNotContain(page.Rows, row => row.Id == stray.Id);
    }

    // ── T-05 并发办理幂等（W-05） ────────────────────────────────────────

    [Fact]
    public async Task T05_并发办理同一任务应只有一次成功()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<Application.Ports.IFlowEngineRepository>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timeout", BusinessId = "T0500"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        // 条件关闭只允许命中一次（后到者拿到 false）
        Assert.True(await repository.CloseTaskAsync(applyTask.Id, default));
        Assert.False(await repository.CloseTaskAsync(applyTask.Id, default));

        // 任务已关闭后再办理：拒绝，且不产生第二份历史
        await Assert.ThrowsAsync<DomainException>(() => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "重复点击"
        }, default));
        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Empty(his);
        Assert.Empty(await TasksByNodeAsync(fsql, instanceId, "approve"));
    }

    [Fact]
    public async Task T05b_两个请求同时办理同一任务应只有一人成功()
    {
        var provider = _provider;
        Assert.NotNull(provider);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var fsql = first.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await first.ServiceProvider.GetRequiredService<WorkflowEngine>().StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timeout", BusinessId = "T0501"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        var successes = 0;
        var failures = 0;
        var tasks = new[]
        {
            CompleteInScopeAsync(first, applyTask.Id),
            CompleteInScopeAsync(second, applyTask.Id)
        };
        foreach (var outcome in await Task.WhenAll(tasks))
        {
            if (outcome)
            {
                successes++;
            }
            else
            {
                failures++;
            }
        }

        Assert.Equal(1, successes);
        Assert.Equal(1, failures);
        Assert.Single(await TasksByNodeAsync(fsql, instanceId, "approve"));
        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Single(his);

        async Task<bool> CompleteInScopeAsync(IServiceScope scope, long taskId)
        {
            try
            {
                await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().CompleteAsync(new FlowCompleteBo
                {
                    TaskId = taskId, SkipType = WorkflowSkipType.Pass, Message = "并发办理"
                }, default);
                return true;
            }
            catch (DomainException)
            {
                return false;
            }
        }
    }

    // ── T-06/T-07/T-08 事件抢占、失败回滚与重试上限（W-06） ──────────────

    [Fact]
    public async Task T06_并发扫描同一定时事件只应触发一次()
    {
        var provider = _provider;
        Assert.NotNull(provider);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var fsql = first.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = first.ServiceProvider.GetRequiredService<Application.Ports.IFlowEngineRepository>();
        var scanner = first.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await first.ServiceProvider.GetRequiredService<WorkflowEngine>().StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = "T0600"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await first.ServiceProvider.GetRequiredService<WorkflowEngine>().CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default));
        wait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        var secondScanner = second.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();
        var fired = await Task.WhenAll(
            scanner.Handle(new ScanEventTimersCommand(50), default).AsTask(),
            secondScanner.Handle(new ScanEventTimersCommand(50), default).AsTask());

        // 无论谁先抢到，只有一次真正推进；另一次要么抢占失败要么已无到期行
        Assert.Equal(1, fired.Sum());
        var after = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Dead, after!.Status);
        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "timer"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Single(his);
    }

    [Fact]
    public async Task T07_事件处理异常应整行回滚并置重试()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<Application.Ports.IFlowEngineRepository>();
        var scanner = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();

        var instanceId = await StartTimerFlowAsync(engine, fsql, "T0700");
        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default));

        // 定义被删除 → 事件处理抛业务异常（此时待办已定位，用于验证"半截写入不落库"）
        await fsql.Update<FlowDefinition>()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.Id == 2)
            .ExecuteAffrowsAsync();
        wait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        Assert.Equal(0, await scanner.Handle(new ScanEventTimersCommand(50), default));

        var after = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Retry, after!.Status);
        Assert.Equal(1, after.RetryCount);
        Assert.Contains("流程定义不存在", after.LastError);
        Assert.Null(after.LockOwner);
        Assert.NotNull(after.RetryAt);

        // 实例与待办保持原状：没有半截关闭、没有半截流转
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, instance!.FlowStatus);
        Assert.Equal("timer", instance.NodeCode);
        await SingleTaskAsync(fsql, instanceId, "timer");
        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "timer"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Empty(his);
    }

    [Fact]
    public async Task T08_重试超过上限应置为已死()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<Application.Ports.IFlowEngineRepository>();
        var scanner = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();

        var instanceId = await StartTimerFlowAsync(engine, fsql, "T0800");
        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default));
        wait.MaxRetryCount = 2;
        wait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        await fsql.Update<FlowDefinition>()
            .Set(a => a.DelFlag, "1")
            .Where(a => a.Id == 2)
            .ExecuteAffrowsAsync();

        // 第一次失败 → RETRY 1
        Assert.Equal(0, await scanner.Handle(new ScanEventTimersCommand(50), default));
        var first = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Retry, first!.Status);
        Assert.Equal(1, first.RetryCount);

        // 第二次失败 → 达到上限置 DEAD 且不再排期
        first.RetryAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(first, default));
        Assert.Equal(0, await scanner.Handle(new ScanEventTimersCommand(50), default));

        var dead = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Dead, dead!.Status);
        Assert.Equal(2, dead.RetryCount);
        Assert.Null(dead.NextTriggerAt);
        Assert.Null(dead.LockOwner);
    }

    // ── T-09 任意跳转白名单（W-07） ──────────────────────────────────────

    [Fact]
    public async Task T09_跳转到未授权节点应被拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave", BusinessId = "T0900",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        // apply 的直接后继是网关 gw_c，跳到 end 不在白名单
        var ex = await Assert.ThrowsAsync<DomainException>(() => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, TargetNodeCode = "end", Message = "跳转"
        }, default));
        Assert.Contains("可跳转范围", ex.Message);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
        await SingleTaskAsync(fsql, instanceId, "apply");

        // 节点显式配置 anyNodeSkip 后放行
        await fsql.Update<FlowNode>()
            .Set(a => a.AnyNodeSkip, "end")
            .Where(a => a.Id == 11)
            .ExecuteAffrowsAsync();
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, TargetNodeCode = "end", Message = "跳转"
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    // ── T-10 已产生实例的定义禁止原地编辑（W-08） ────────────────────────

    [Fact]
    public async Task T10_已产生实例的定义不允许原地编辑()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<Application.Ports.IFlowDefinitionRepository>();
        var mediator = scope.ServiceProvider.GetRequiredService<Mediator.IMediator>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        await engine.StartAsync(new FlowStartBo { FlowCode = "demo_timer", BusinessId = "T1000" }, default);

        // 已发布定义禁止原地编辑；随后模拟回到未发布态，验证实例占用保护仍然生效。
        var published = await repository.GetAsync(2, default);
        var publishedJson = await BuildDefJsonAsync(repository, 2);
        var publishedError = await Assert.ThrowsAsync<DomainException>(async () => await mediator.Send(
            new SaveDesignerDefinitionCommand(new DesignerSaveBo
            {
                ExpectedRevision = published!.DesignRevision.ToString(CultureInfo.InvariantCulture),
                Definition = publishedJson,
                Form = new DesignerSaveFormBo { Mode = "NONE" }
            }), default));
        Assert.Contains("复制为新版本", publishedError.Message);

        await fsql.Update<FlowDefinition>()
            .Set(a => a.IsPublish, WorkflowPublishStatus.Unpublished)
            .SetRaw("design_revision = design_revision + 1")
            .Where(a => a.Id == 2)
            .ExecuteAffrowsAsync();
        var used = await BuildDefJsonAsync(repository, 2);
        var ex = await Assert.ThrowsAsync<DomainException>(async () => await mediator.Send(
            new SaveDesignerDefinitionCommand(new DesignerSaveBo
            {
                // published 在上方已取到且测试流程保证非空，容忍空引用
                ExpectedRevision = (published!.DesignRevision + 1).ToString(CultureInfo.InvariantCulture),
                Definition = used,
                Form = new DesignerSaveFormBo { Mode = "NONE" }
            }), default));
        Assert.Contains(WorkflowMessages.DefinitionInUse, ex.Message);
    }

    // ── T-13 挂起语义（W-11） ───────────────────────────────────────────

    [Fact]
    public async Task T13_挂起期间定时事件顺延且已结束实例不可再挂起()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<Application.Ports.IFlowEngineRepository>();
        var scanner = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();

        var instanceId = await StartTimerFlowAsync(engine, fsql, "T1300");
        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default));

        _currentUser.LoginUser = User(Initiator);
        Assert.True(await engine.ActivateAsync(instanceId, false, default));

        wait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        // 挂起期间：不流转、不消耗、不报错
        Assert.Equal(0, await scanner.Handle(new ScanEventTimersCommand(50), default));
        var deferred = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, deferred!.Status);
        Assert.NotNull(deferred.NextTriggerAt);
        Assert.True(deferred.NextTriggerAt > DateTime.UtcNow);
        Assert.Null(deferred.LastError);
        Assert.Equal("timer", (await InstanceAsync(fsql, instanceId))!.NodeCode);

        // 激活后按新排期触发 → 流程结束
        Assert.True(await engine.ActivateAsync(instanceId, true, default));
        deferred.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(deferred, default));
        Assert.Equal(1, await scanner.Handle(new ScanEventTimersCommand(50), default));
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 已结束实例不允许再挂起/激活
        var ex = await Assert.ThrowsAsync<DomainException>(() => engine.ActivateAsync(instanceId, false, default));
        Assert.Contains("已结束", ex.Message);
    }

    // ── T-14 改派留痕与委派优先级（W-12） ───────────────────────────────

    [Fact]
    public async Task T14_改派应留痕且新办理人可继续办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        const long newHandler = 231;

        var instanceId = await StartFormFlowToApproveAsync(engine, fsql, "T1400");
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");

        _currentUser.LoginUser = User(SpelLeader);
        Assert.True(await engine.UpdateAssigneeAsync([approveTask.Id], newHandler.ToString(CultureInfo.InvariantCulture), default));

        var his = await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == approveTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        var trace = Assert.Single(his);
        Assert.Equal("change_assignee", trace.CooperateType);
        Assert.Equal(newHandler.ToString(CultureInfo.InvariantCulture), trace.Collaborator);
        Assert.Equal(WorkflowSkipType.None, trace.SkipType);

        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == approveTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([newHandler], users.Select(user => user.UserId));

        _currentUser.LoginUser = User(newHandler);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveTask.Id, SkipType = WorkflowSkipType.Pass, Message = "改派后办理"
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 对已结束任务改派：明确拒绝而不是静默返回 false
        await Assert.ThrowsAsync<DomainException>(() =>
            engine.UpdateAssigneeAsync([approveTask.Id], newHandler.ToString(CultureInfo.InvariantCulture), default));
    }

    [Fact]
    public async Task T14b_同时是审批人与受托人时应按审批办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        const long delegatee = 232;

        var instanceId = await StartFormFlowToApproveAsync(engine, fsql, "T1401");
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");

        // 106 委派给 232：106 失去待办，232 成为受托人
        await SeedUserAsync(fsql, delegatee, SpelDeptId);
        await SeedUserAsync(fsql, SpelLeader, SpelDeptId);
        _currentUser.LoginUser = User(SpelLeader);
        Assert.True(await engine.DeputeAsync(approveTask.Id, [delegatee.ToString(CultureInfo.InvariantCulture)], "出差", default));

        // 受托人把 106 加回为审批人 → 106 同时具备 APPROVER 与 DEPUTE 身份
        _currentUser.LoginUser = User(delegatee);
        Assert.True(await engine.AddSignatureAsync(approveTask.Id, [SpelLeader.ToString(CultureInfo.InvariantCulture)], "回归审批", default));

        _currentUser.LoginUser = User(SpelLeader);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveTask.Id, SkipType = WorkflowSkipType.Pass, Message = "审批通过"
        }, default);

        // 按审批处理：流程推进到结束，而不是"回到委托人"原地停留
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    // ── T-15 变量字典大小写口径（W-12） ─────────────────────────────────

    [Fact]
    public async Task T15_变量字典应大小写不敏感且内置变量不被覆盖()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "T1500",
            Variables = new Dictionary<string, object?> { ["INITIATOR"] = 999, ["LeaveDays"] = 1 }
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.NotNull(instance);
        var variable = instance.Variable;
        Assert.NotNull(variable);
        Assert.Equal(Initiator, WorkflowVariables.ReadLong(variable, "initiator"));
        using var document = JsonDocument.Parse(variable);
        var initiatorKeys = document.RootElement.EnumerateObject()
            .Count(property => string.Equals(property.Name, "initiator", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, initiatorKeys);

        // 条件 DSL 按大小写不敏感取值：LeaveDays=1 命中 short 分支
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        await SingleTaskAsync(fsql, instanceId, "short");
    }

    // ── T-16 删除实例的级联清理（W-06-4 / W-12-5） ──────────────────────

    [Fact]
    public async Task T16_删除实例应取消等待行并清理抄送接收行()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<Application.Ports.IFlowEngineRepository>();
        var delete = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<DeleteFlowInstancesCommand, bool>>();
        const long copyUser = 233;

        // 实例 A：定时等待行
        var timerInstanceId = await StartTimerFlowAsync(engine, fsql, "T1600");
        Assert.Single(await repository.GetEventWaitsByInstanceAsync(timerInstanceId, default));

        // 实例 B：抄送接收行（flow_cc 按 instance_id 归属）
        _currentUser.LoginUser = User(Initiator);
        var leaveInstanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave", BusinessId = "T1601",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, leaveInstanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass,
            FlowCopyList = [new FlowCopyUserBo { UserId = copyUser.ToString(CultureInfo.InvariantCulture), NickName = "抄送人" }]
        }, default);
        var copyRows = await fsql.Select<FlowCc>()
            .Where(a => a.UserId == copyUser && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Single(copyRows);

        Assert.True(await delete.Handle(
            new DeleteFlowInstancesCommand([timerInstanceId, leaveInstanceId]), default));

        var waits = await repository.GetEventWaitsByInstanceAsync(timerInstanceId, default);
        Assert.All(waits, wait => Assert.Equal(WorkflowEventWaitStatus.Cancelled, wait.Status));

        // 已删行被全局过滤器屏蔽，按主键验证逻辑删除结果需显式关闭该过滤器
        var orphan = await fsql.Select<FlowCc>()
            .DisableGlobalFilter("DelFlag")
            .Where(a => a.Id == copyRows[0].Id)
            .FirstAsync();
        Assert.Equal("1", orphan!.DelFlag);
    }

    // ── T-17/18 权限与登录语义（WF-BUG-04 / WF-BUG-06 回归） ────────────

    [Fact]
    public async Task T17_非办理人转办应抛无权限异常()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        var instanceId = await StartFormFlowToApproveAsync(engine, fsql, "T1700");
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");

        // 与待办无关的第三人发起转办：403（NotPermissionException）而不是 500
        _currentUser.LoginUser = User(999);
        await Assert.ThrowsAsync<NotPermissionException>(() =>
            engine.TransferAsync(approveTask.Id, ["231"], "越权转办", default));
    }

    [Fact]
    public async Task T17b_办理前置守卫对非办理人应抛无权限异常()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var guard = scope.ServiceProvider.GetRequiredService<WorkflowTaskAccessGuard>();

        var instanceId = await StartFormFlowToApproveAsync(engine, fsql, "T1701");
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");

        _currentUser.LoginUser = User(999);
        await Assert.ThrowsAsync<NotPermissionException>(() => guard.EnsureAsync(approveTask.Id));
    }

    [Fact]
    public async Task T18_未登录办理应抛未登录异常()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        var instanceId = await StartFormFlowToApproveAsync(engine, fsql, "T1800");
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");

        _currentUser.LoginUser = null;
        try
        {
            // 未登录是 401（NotLoginException），不能被当成通用业务异常（500）
            await Assert.ThrowsAsync<NotLoginException>(() => engine.CompleteAsync(new FlowCompleteBo
            {
                TaskId = approveTask.Id, SkipType = WorkflowSkipType.Pass
            }, default));
        }
        finally
        {
            _currentUser.LoginUser = User(Initiator);
        }
    }

    // ── 用例内复用的编排辅助 ────────────────────────────────────────────

    /// <summary>发起 demo_leave（1 天）并推进到并行分支，返回实例 id</summary>
    private async Task<long> StartLeaveToParallelAsync(WorkflowEngine engine, IFreeSql fsql, string businessId)
    {
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = businessId,
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        return instanceId;
    }

    /// <summary>发起 demo_timer 并推进到定时等待节点（等待行已到期），返回实例 id</summary>
    private async Task<long> StartTimerFlowAsync(WorkflowEngine engine, IFreeSql fsql, string businessId)
    {
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = businessId
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        return instanceId;
    }

    /// <summary>通过共享表单准备管线发起 demo_form，保留申请任务供表单办理用例编排</summary>
    private async Task<long> StartFormFlowAsync(WorkflowEngine engine, IFreeSql fsql, string businessId,
        long definitionId = 7)
    {
        _currentUser.LoginUser = User(Initiator);
        using var scope = _provider!.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<
            Application.Ports.IFlowDefinitionRepository>();
        var formStarts = scope.ServiceProvider.GetRequiredService<WorkflowFormStartService>();
        var definition = await definitions.GetAsync(definitionId, default)
                        ?? throw new InvalidOperationException("表单流程定义不存在");
        var nodes = await definitions.GetNodesAsync(definition.Id, default);
        var skips = await definitions.GetSkipsAsync(definition.Id, default);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var preparation = await formStarts.PrepareAsync(definition, applyNode,
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                [WorkflowVariables.FormData] = new Dictionary<string, object?>()
            }, ct: default) ?? throw new InvalidOperationException("表单流程未绑定在线表单");
        var instanceId = await engine.StartPreparedAsync(new FlowStartBo
        {
            DefinitionId = definition.Id,
            BusinessId = businessId,
            Variables = preparation.Variables
        }, preparation, default);
        // 与在线表单发起命令一致：发起即固化版本并落单据投影，首次待办加载据此取表单
        await formStarts.ProjectAsync(definition, instanceId, businessId, preparation, default);
        return instanceId;
    }

    /// <summary>发起 demo_form 并推进到 approve 节点（办理人 106），返回实例 id</summary>
    private async Task<long> StartFormFlowToApproveAsync(WorkflowEngine engine, IFreeSql fsql, string businessId)
    {
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await StartFormFlowAsync(engine, fsql, businessId);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        return instanceId;
    }

    /// <summary>按定义 id 导出 DefJson（保存命令入参）</summary>
    private static async Task<DefJson> BuildDefJsonAsync(
        Application.Ports.IFlowDefinitionRepository repository, long definitionId)
    {
        var definition = await repository.GetAsync(definitionId, default);
        var nodes = await repository.GetNodesAsync(definitionId, default);
        var skips = await repository.GetSkipsAsync(definitionId, default);
        return FlowDefinitionJson.FromEntities(definition!, nodes, skips);
    }

    private static async Task<List<FlowTask>> TasksByNodeAsync(IFreeSql fsql, long instanceId, string nodeCode)
        => await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.NodeCode == nodeCode
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
}
