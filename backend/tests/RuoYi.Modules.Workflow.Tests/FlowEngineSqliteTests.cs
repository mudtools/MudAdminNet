using System.Data.SQLite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;
using RuoYi.Infrastructure;
using RuoYi.Infrastructure.Persistence;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Modules.Workflow.Tests;

/// <summary>
/// 引擎主链路集成测试（Sqlite 临时库 + 真实映射 + 审计 AOP，免装数据库）：
/// 发起 → 条件网关分支 → 并行网关 → 会签（2 人）→ 汇合结束，断言实例状态、待办与办理留痕。
/// </summary>
public sealed class FlowEngineSqliteTests : IAsyncLifetime
{
    private const long DefinitionId = 1;
    private const long Initiator = 100;
    private const long ShortApprover = 101;
    private const long LongApprover = 102;
    private const long CounterSign1 = 103;
    private const long CounterSign2 = 104;
    private const long ParallelApprover = 105;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ruoyi_wf_{Guid.NewGuid():N}.db");
    private readonly FakeCurrentUser _currentUser = new();
    private ServiceProvider? _provider;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddRuoYiInfrastructure(configuration, [WorkflowModule.Assembly]);
        services.AddRuoYiWorkflowModule();
        services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
        });
        services.AddSingleton<ICurrentUser>(_currentUser);

        _provider = services.BuildServiceProvider();

        var raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        raw.CodeFirst.SyncStructure<FlowDefinition>();
        raw.CodeFirst.SyncStructure<FlowNode>();
        raw.CodeFirst.SyncStructure<FlowSkip>();
        raw.CodeFirst.SyncStructure<FlowInstance>();
        raw.CodeFirst.SyncStructure<FlowTask>();
        raw.CodeFirst.SyncStructure<FlowUser>();
        raw.CodeFirst.SyncStructure<FlowHisTask>();
        raw.CodeFirst.SyncStructure<FlowInstanceBizExt>();
        raw.CodeFirst.SyncStructure<FlowEventWait>();
        raw.CodeFirst.SyncStructure<TestLeave>();
        // 流程图悬浮提示经 ISystemDirectory 取用户昵称
        raw.CodeFirst.SyncStructure<RuoYi.Domain.System.SysUser>();

        Seed(raw);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SQLiteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略（测试环境清理不阻断结果）
        }
    }

    /// <summary>
    /// 流程图：
    /// start → apply(申请人) → gw_c(互斥: 天数≤2 → short, 否则 long) → par(并行)
    /// par → c1(会签, 2 人, nodeRatio=100) / c2(单人) → end
    /// </summary>
    private static void Seed(IFreeSql raw)
    {
        raw.Insert(new FlowDefinition
        {
            Id = DefinitionId,
            FlowCode = "demo_leave",
            FlowName = "请假流程",
            ModelValue = "CLASSICS",
            Version = "1",
            IsPublish = WorkflowPublishStatus.PUBLISHED,
            ActivityStatus = WorkflowActivityStatus.ACTIVE
        }).ExecuteAffrows();

        raw.Insert(new List<FlowNode>
        {
            new() { Id = 10, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.START, NodeCode = "start", NodeName = "开始" },
            new() { Id = 11, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.BETWEEN, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 12, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.SERIAL, NodeCode = "gw_c", NodeName = "天数网关", NodeRatio = "0" },
            new() { Id = 13, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.BETWEEN, NodeCode = "short", NodeName = "主管审批", PermissionFlag = ShortApprover.ToString(), NodeRatio = "0" },
            new() { Id = 14, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.BETWEEN, NodeCode = "long", NodeName = "总经理审批", PermissionFlag = LongApprover.ToString(), NodeRatio = "0" },
            new() { Id = 15, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.PARALLEL, NodeCode = "par", NodeName = "并行网关", NodeRatio = "0" },
            new() { Id = 16, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.BETWEEN, NodeCode = "c1", NodeName = "会签审批", PermissionFlag = $"{CounterSign1},{CounterSign2}", NodeRatio = "100" },
            new() { Id = 17, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.BETWEEN, NodeCode = "c2", NodeName = "并行审批", PermissionFlag = ParallelApprover.ToString(), NodeRatio = "0" },
            new() { Id = 18, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.END, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();

        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 20, DefinitionId = DefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.PASS },
            new() { Id = 21, DefinitionId = DefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "gw_c", NextNodeType = 3, SkipType = WorkflowSkipType.PASS },
            new() { Id = 22, DefinitionId = DefinitionId, NowNodeCode = "gw_c", NowNodeType = 3, NextNodeCode = "short", NextNodeType = 1, SkipType = WorkflowSkipType.PASS, SkipCondition = "le@@leaveDays|2" },
            new() { Id = 23, DefinitionId = DefinitionId, NowNodeCode = "gw_c", NowNodeType = 3, NextNodeCode = "long", NextNodeType = 1, SkipType = WorkflowSkipType.PASS, SkipCondition = "gt@@leaveDays|2" },
            new() { Id = 24, DefinitionId = DefinitionId, NowNodeCode = "short", NowNodeType = 1, NextNodeCode = "par", NextNodeType = 4, SkipType = WorkflowSkipType.PASS },
            new() { Id = 25, DefinitionId = DefinitionId, NowNodeCode = "long", NowNodeType = 1, NextNodeCode = "par", NextNodeType = 4, SkipType = WorkflowSkipType.PASS },
            new() { Id = 26, DefinitionId = DefinitionId, NowNodeCode = "par", NowNodeType = 4, NextNodeCode = "c1", NextNodeType = 1, SkipType = WorkflowSkipType.PASS },
            new() { Id = 27, DefinitionId = DefinitionId, NowNodeCode = "par", NowNodeType = 4, NextNodeCode = "c2", NextNodeType = 1, SkipType = WorkflowSkipType.PASS },
            new() { Id = 28, DefinitionId = DefinitionId, NowNodeCode = "c1", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.PASS },
            new() { Id = 29, DefinitionId = DefinitionId, NowNodeCode = "c2", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.PASS }
        }).ExecuteAffrows();

        // 定时事件流程：start → apply → timer(TIMER_CATCH, AFTER 30 分钟) → end
        raw.Insert(new FlowDefinition
        {
            Id = 2,
            FlowCode = "demo_timer",
            FlowName = "定时流转流程",
            ModelValue = "CLASSICS",
            Version = "1",
            IsPublish = WorkflowPublishStatus.PUBLISHED,
            ActivityStatus = WorkflowActivityStatus.ACTIVE
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 40, DefinitionId = 2, NodeType = WorkflowNodeType.START, NodeCode = "start", NodeName = "开始" },
            new() { Id = 41, DefinitionId = 2, NodeType = WorkflowNodeType.BETWEEN, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new()
            {
                Id = 42, DefinitionId = 2, NodeType = WorkflowNodeType.BETWEEN, NodeCode = "timer", NodeName = "等待 30 分钟",
                NodeRatio = "0", EventType = WorkflowEventType.TIMER_CATCH,
                Ext = "[{\"code\":\"eventTriggerType\",\"value\":\"AFTER\"},{\"code\":\"eventTriggerInterval\",\"value\":\"PT30M\"}]"
            },
            new() { Id = 43, DefinitionId = 2, NodeType = WorkflowNodeType.END, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 50, DefinitionId = 2, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.PASS },
            new() { Id = 51, DefinitionId = 2, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "timer", NextNodeType = 1, SkipType = WorkflowSkipType.PASS },
            new() { Id = 52, DefinitionId = 2, NowNodeCode = "timer", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.PASS }
        }).ExecuteAffrows();
    }

    [Fact]
    public async Task 主链路_发起经条件分支并行与会签后结束()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        // 1) 发起（leaveDays=1 → 命中 short 分支）
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9001",
            BusinessCode = "A9001",
            BusinessTitle = "事假 1 天",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        Assert.Equal(WorkflowStatus.WAITING, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 2) 申请人通过 → 互斥网关按条件走 short
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        // 3) 主管通过 → 并行网关展开 c1/c2 两条待办
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id, SkipType = WorkflowSkipType.PASS, Message = "同意"
        }, default);
        var parallelTasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal(2, parallelTasks.Count);
        Assert.Contains(parallelTasks, task => task.NodeCode == "c1");
        Assert.Contains(parallelTasks, task => task.NodeCode == "c2");

        // 4) 并行分支 c2 通过 → 另一分支未办结，实例保持运行中
        var c2Task = parallelTasks.Single(task => task.NodeCode == "c2");
        _currentUser.LoginUser = User(ParallelApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = c2Task.Id, SkipType = WorkflowSkipType.PASS, Message = "并行同意"
        }, default);
        Assert.Equal(WorkflowStatus.WAITING, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 5) 会签节点：第一人通过 → 未达阈值，任务保留在第二人名下
        var c1Task = parallelTasks.Single(task => task.NodeCode == "c1");
        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = c1Task.Id, SkipType = WorkflowSkipType.PASS, Message = "会签同意"
        }, default);
        var countersignHis = await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == c1Task.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Single(countersignHis);
        Assert.Equal("countersign", countersignHis[0].CooperateType);
        var remainingUsers = await fsql.Select<FlowUser>()
            .Where(a => a.Associated == c1Task.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([CounterSign2.ToString()], remainingUsers.Select(user => user.ProcessedBy));

        // 6) 会签第二人通过 → 全部通过，流程结束
        _currentUser.LoginUser = User(CounterSign2);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = c1Task.Id, SkipType = WorkflowSkipType.PASS, Message = "会签同意"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.FINISH, instance!.FlowStatus);
        Assert.Equal("end", instance.NodeCode);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 留痕：apply / short / c2 / 会签两条（第一人签 + 办结）
        var hisTasks = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal(5, hisTasks.Count);
        Assert.Contains(hisTasks, his => his.NodeCode == "apply" && his.SkipType == WorkflowSkipType.PASS);
        Assert.Contains(hisTasks, his => his.NodeCode == "c1" && his.SkipType == WorkflowSkipType.PASS);

        // 流程图着色：已办节点 DONE、结束节点 DONE，三原色顺序为「已办理/待办理/未办理」
        var chart = await scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetWarmFlowChartQuery, DefJson>>()
            .Handle(new GetWarmFlowChartQuery(instanceId), default);
        Assert.Equal(["56,161,105", "245,158,11", "107,114,128"], chart.ChartStatusColor!);
        Assert.Equal(WorkflowChartStatus.DONE, chart.NodeList.Single(node => node.NodeCode == "apply").Status);
        Assert.Equal(WorkflowChartStatus.DONE, chart.NodeList.Single(node => node.NodeCode == "c1").Status);
        Assert.Equal(WorkflowChartStatus.DONE, chart.NodeList.Single(node => node.NodeCode == "end").Status);
        Assert.NotNull(chart.TopText);
        Assert.NotEmpty(chart.NodeList.Single(node => node.NodeCode == "apply").PromptContent!.Info);
    }

    [Fact]
    public async Task 定时事件_到期扫描后自动流转至结束()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer",
            BusinessId = "9004"
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "提交"
        }, default);

        // 定时节点：生成待办但无办理人，并落一条 WAITING 等待行
        var timerTask = await SingleTaskAsync(fsql, instanceId, "timer");
        var waits = await repository.GetEventWaitsByInstanceAsync(instanceId, default);
        var wait = Assert.Single(waits);
        Assert.Equal(WorkflowEventWaitStatus.WAITING, wait.Status);
        Assert.Equal(timerTask.Id, wait.AttachedTaskId);
        Assert.NotNull(wait.NextTriggerAt);
        Assert.Empty(await fsql.Select<FlowUser>()
            .Where(a => a.Associated == timerTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 手动把触发时间提前，执行到期扫描 → 事件触发并流转到结束节点
        wait.NextTriggerAt = DateTime.Now.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        var scanner = new ScanEventTimersCommandHandler(repository, engine);
        var fired = await scanner.Handle(new ScanEventTimersCommand(50), default);
        Assert.Equal(1, fired);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.FINISH, instance!.FlowStatus);
        Assert.Equal("end", instance.NodeCode);

        var waitAfter = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.DEAD, waitAfter!.Status);
        Assert.Equal(1, waitAfter.RepeatCount);

        var autoHis = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.FlowStatus == WorkflowTaskStatus.AUTO_PASS
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Single(autoHis);
        Assert.Equal("system", autoHis[0].Approver);
    }

    [Fact]
    public async Task 条件分支_大天数应走总经理节点()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9002",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 5 }
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "提交"
        }, default);

        await SingleTaskAsync(fsql, instanceId, "long");
        var tasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.DoesNotContain(tasks, task => task.NodeCode == "short");
    }

    [Fact]
    public async Task 改派_新办理人可继续办理原办理人失去权限()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer",
            BusinessId = "9005"
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        const long newAssignee = 200;

        Assert.True(await engine.UpdateAssigneeAsync([applyTask.Id], newAssignee.ToString(), default));
        var users = await fsql.Select<FlowUser>()
            .Where(a => a.Associated == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([newAssignee.ToString()], users.Select(user => user.ProcessedBy));

        // 原办理人已无权限
        _currentUser.LoginUser = User(Initiator);
        await Assert.ThrowsAsync<ServiceException>(async () => await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "越权"
        }, default));

        // 新办理人可办理
        _currentUser.LoginUser = User(newAssignee);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "改派后办理"
        }, default);
        await SingleTaskAsync(fsql, instanceId, "timer");
    }

    [Fact]
    public async Task 驳回到申请人_任务回到申请人节点()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9006",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        // 主管驳回到申请人 → 生成申请人节点待办、实例置 back
        _currentUser.LoginUser = User(ShortApprover);
        Assert.True(await engine.BackProcessAsync(shortTask.Id, "材料不全", default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.BACK, instance!.FlowStatus);
        Assert.Equal("apply", instance.NodeCode);
        var backTask = await SingleTaskAsync(fsql, instanceId, "apply");
        Assert.NotEqual(applyTask.Id, backTask.Id);

        // 申请人节点不能再退回
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.BackProcessAsync(backTask.Id, null, default));
        Assert.Contains("申请人节点", ex.Message);
    }

    [Fact]
    public async Task 任务详情_应返回按钮权限与节点参数()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>>();

        // 给 short 节点补 ext（按钮权限 + 自定义参数），模拟设计器保存的节点扩展
        await fsql.Update<FlowNode>()
            .Set(a => a.Ext,
                "[{\"code\":\"ButtonPermissionEnum\",\"value\":\"back,copy,file\"},{\"code\":\"VariablesEnum\",\"value\":\"leaveDays=1,leaveType=1\"}]")
            .Where(a => a.Id == 13)
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9007",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);

        // 测试桩没有宿主登录上下文，审计 AOP 不会回填 create_by：手工补齐发起人以便读权限判定
        await fsql.Update<FlowInstance>()
            .Set(a => a.CreateBy, Initiator)
            .Where(a => a.Id == instanceId)
            .ExecuteAffrowsAsync();

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var applyVo = await handler.Handle(new GetFlowTaskQuery(applyTask.Id), default);
        Assert.True(applyVo!.ApplyNode);
        Assert.Empty(applyVo.ButtonList!);

        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        var shortVo = await handler.Handle(new GetFlowTaskQuery(shortTask.Id), default);
        Assert.False(shortVo!.ApplyNode);
        Assert.Equal(["back", "copy", "file"], shortVo.ButtonList!);
        Assert.Equal("1", shortVo.VarList!["leaveDays"]);
        Assert.Equal("1", shortVo.VarList!["leaveType"]);

        // 无关用户读取任务详情应被拒绝
        _currentUser.LoginUser = User(999);
        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetFlowTaskQuery(shortTask.Id), default));
    }

    [Fact]
    public async Task 同一业务重复发起与挂起办理应被拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = "9008"
        }, default);

        // 同一业务单据重复发起 → 拒绝
        var ex = await Assert.ThrowsAsync<DomainException>(() => engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = "9008"
        }, default));
        Assert.Contains("重复发起", ex.Message);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        // 挂起后不允许办理
        Assert.True(await engine.ActivateAsync(instanceId, false, default));
        var suspended = await Assert.ThrowsAsync<DomainException>(() => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "挂起中"
        }, default));
        Assert.Contains("已挂起", suspended.Message);

        // 恢复后可继续办理
        Assert.True(await engine.ActivateAsync(instanceId, true, default));
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "恢复后办理"
        }, default);
        await SingleTaskAsync(fsql, instanceId, "timer");
    }

    [Fact]
    public async Task 复制流程应保留节点事件配置()
    {
        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowDefinitionRepository>();
        var copyHandler = scope.ServiceProvider
            .GetRequiredService<Mediator.ICommandHandler<CopyFlowDefinitionCommand, bool>>();

        // 源 copyDef：定义 + 节点 + 跳转整体复制，事件节点配置不得丢失
        Assert.True(await copyHandler.Handle(new CopyFlowDefinitionCommand(2), default));

        var definitions = await repository.GetByFlowCodeAsync("demo_timer", default);
        var copy = definitions.Where(definition => definition.Id != 2).OrderByDescending(item => item.Id).First();
        var copiedTimer = (await repository.GetNodesAsync(copy.Id, default))
            .Single(node => node.NodeCode == "timer");
        Assert.Equal(WorkflowEventType.TIMER_CATCH, copiedTimer.EventType);
        Assert.Contains("eventTriggerType", copiedTimer.Ext);
        Assert.Equal(WorkflowPublishStatus.UNPUBLISHED, copy.IsPublish);
    }

    [Fact]
    public async Task 事件扫描_重试行到点后应重新触发()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = "9009"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "提交"
        }, default);

        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default));
        wait.Status = WorkflowEventWaitStatus.RETRY;
        wait.RetryAt = DateTime.Now.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        var scanner = new ScanEventTimersCommandHandler(repository, engine);
        Assert.Equal(1, await scanner.Handle(new ScanEventTimersCommand(50), default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.FINISH, instance!.FlowStatus);
    }

    [Fact]
    public async Task 按实例id删除应级联清理待办办理人与历史()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = "9010"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.PASS, Message = "提交"
        }, default);

        Assert.True(await engine.DeleteByInstanceIdsAsync([instanceId], default));

        Assert.Null(await InstanceAsync(fsql, instanceId));
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Empty(await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Empty(await fsql.Select<FlowUser>()
            .Where(a => a.Associated == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
    }

    [Fact]
    public async Task 实例详情_未发起业务返回空()
    {
        using var scope = _provider!.CreateScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowInstanceByBusinessIdQuery, FlowInstanceVo?>>();

        Assert.Null(await handler.Handle(new GetFlowInstanceByBusinessIdQuery("not-started"), default));
    }

    [Fact]
    public async Task 未发布流程不允许发起()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WarmFlowEngine>();

        _currentUser.LoginUser = User(Initiator);
        var ex = await Assert.ThrowsAsync<DomainException>(() => engine.StartAsync(new FlowStartBo
        {
            FlowCode = "not_exists",
            BusinessId = "9003"
        }, default));
        Assert.Contains("未发布", ex.Message);
    }

    private static LoginUser User(long userId) => new() { UserId = userId, Username = $"u{userId}", Nickname = $"用户{userId}" };

    private static async Task<FlowInstance?> InstanceAsync(IFreeSql fsql, long instanceId)
        => await fsql.Select<FlowInstance>().Where(a => a.Id == instanceId).FirstAsync();

    private static async Task<FlowTask> SingleTaskAsync(IFreeSql fsql, long instanceId, string nodeCode)
    {
        var tasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.NodeCode == nodeCode
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        return Assert.Single(tasks);
    }

    /// <summary>可切换登录人的 ICurrentUser 桩（引擎按请求级用户鉴权）</summary>
    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser? LoginUser { get; set; }
    }
}
