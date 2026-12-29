using FreeSql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Domain.System;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Testing;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 监听器体系（源 warm-flow Listener / GlobalListener）：
/// 节点 → 定义 → 全局的执行顺序、<c>@@</c> 路径与括号参数、内置全局监听器的变量注入与办理人改派。
/// </summary>
public sealed class WorkflowListenerTests : IAsyncLifetime
{
    private const long Initiator = 100;
    private const long Approver = 105;
    private const long ShortApprover = 101;
    private const long LongApprover = 102;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_listener_{Guid.NewGuid():N}.db");
    private readonly FakeCurrentUser _currentUser = new();
    private readonly Recorder _recorder = new();
    private ServiceProvider? _provider;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false",
                ["Workflow:StartScope:UnconfiguredPolicy"] = WorkflowStartScopeOptions.Everyone
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminTestWeb(configuration, [WorkflowModule.Assembly]);
// 对象存储独立装配（Platform.Storage）：与生产宿主同构，避免 OSS 端口缺席
services.AddMudAdminStorage(configuration);
        services.AddMudAdminWorkflowModule(configuration);
        services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
        });
        services.AddSingleton<ICurrentUser>(_currentUser);

        // 测试监听器：节点级与定义级两条路径，记录每次回调的类型/节点/参数
        services.AddSingleton(_recorder);
        services.AddSingleton<IWorkflowListener>(new RecordingListener(_recorder, "test.node"));
        services.AddSingleton<IWorkflowListener>(new RecordingListener(_recorder, "test.definition"));

        _provider = services.BuildServiceProvider();

        var raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        raw.CodeFirst.SyncStructure<FlowDefinition>();
        raw.CodeFirst.SyncStructure<FlowCategory>();
        raw.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        raw.CodeFirst.SyncStructure<FlowNode>();
        raw.CodeFirst.SyncStructure<FlowSkip>();
        raw.CodeFirst.SyncStructure<FlowInstance>();
        raw.CodeFirst.SyncStructure<FlowTask>();
        raw.CodeFirst.SyncStructure<FlowTaskUser>();
        raw.CodeFirst.SyncStructure<FlowHisTask>();
        raw.CodeFirst.SyncStructure<FlowEventWait>();
raw.CodeFirst.SyncStructure<SysUser>();
        raw.CodeFirst.SyncStructure<FlowToken>();
        raw.CodeFirst.SyncStructure<FlowCc>();

        Seed(raw);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略
        }
    }

    /// <summary>
    /// 流程 1：start → apply(申请人) → approve(105, 节点监听器) → end，定义监听器 create；
    /// 流程 2：start → apply(ext: days=5) → gw(互斥) → short / long → end。
    /// </summary>
    private static void Seed(IFreeSql raw)
    {
        raw.Insert(new SysUser
        {
            UserId = Initiator,
            UserName = "listener_user",
            NickName = "监听器发起人",
            Status = SystemConstants.Normal,
            DelFlag = "0"
        }).ExecuteAffrows();
        raw.Insert(new List<FlowDefinition>
        {
            new()
            {
                Id = 1, FlowCode = "demo_listener", FlowName = "监听器流程", ModelValue = "MIMIC",
                Version = "1", IsPublish = WorkflowPublishStatus.Published,
                ActivityStatus = WorkflowActivityStatus.Active, CreateBy = Initiator,
                ListenerType = "create", ListenerPath = "test.definition"
            },
            new()
            {
                Id = 2, FlowCode = "demo_listener_gw", FlowName = "监听器网关流程", ModelValue = "MIMIC",
                Version = "1", IsPublish = WorkflowPublishStatus.Published,
                ActivityStatus = WorkflowActivityStatus.Active, CreateBy = Initiator
            }
        }).ExecuteAffrows();

        raw.Insert(new List<FlowNode>
        {
            new() { Id = 10, DefinitionId = 1, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 11, DefinitionId = 1, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new()
            {
                Id = 12, DefinitionId = 1, NodeType = WorkflowNodeType.Between, NodeCode = "approve", NodeName = "审批",
                PermissionFlag = Approver.ToString(CultureInfo.InvariantCulture), NodeRatio = "0",
                ListenerType = "start,finish", ListenerPath = "test.node@@test.node({\"k\":\"v\"})"
            },
            new() { Id = 13, DefinitionId = 1, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" },

            new() { Id = 20, DefinitionId = 2, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = 21, DefinitionId = 2, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人",
                PermissionFlag = "${initiator}", NodeRatio = "0",
                Ext = "[{\"code\":\"VariablesEnum\",\"value\":\"days=5\"}]"
            },
            new() { Id = 22, DefinitionId = 2, NodeType = WorkflowNodeType.Serial, NodeCode = "gw", NodeName = "天数网关", NodeRatio = "0" },
            new() { Id = 23, DefinitionId = 2, NodeType = WorkflowNodeType.Between, NodeCode = "short", NodeName = "主管审批", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 24, DefinitionId = 2, NodeType = WorkflowNodeType.Between, NodeCode = "long", NodeName = "总经理审批", PermissionFlag = LongApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 25, DefinitionId = 2, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();

        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 30, DefinitionId = 1, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 31, DefinitionId = 1, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "approve", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 32, DefinitionId = 1, NowNodeCode = "approve", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },

            new() { Id = 40, DefinitionId = 2, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 41, DefinitionId = 2, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "gw", NextNodeType = 3, SkipType = WorkflowSkipType.Pass },
            new() { Id = 42, DefinitionId = 2, NowNodeCode = "gw", NowNodeType = 3, NextNodeCode = "short", NextNodeType = 1, SkipType = WorkflowSkipType.Pass, SkipCondition = "le@@days|2" },
            new() { Id = 43, DefinitionId = 2, NowNodeCode = "gw", NowNodeType = 3, NextNodeCode = "long", NextNodeType = 1, SkipType = WorkflowSkipType.Pass, SkipCondition = "gt@@days|2" },
            new() { Id = 44, DefinitionId = 2, NowNodeCode = "short", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
            new() { Id = 45, DefinitionId = 2, NowNodeCode = "long", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();
    }

    [Fact]
    public async Task 节点与定义监听器_按类型派发并透出路径参数()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_listener", BusinessId = "L1"
        }, default);

        // 发起：定义监听器 create（下一节点 apply）
        var created = Assert.Single(_recorder.Entries);
        Assert.Equal((WorkflowListenerTypes.Create, "test.definition", "apply"), (created.Type, created.Path, created.Node));

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        // 办理 apply：定义 create（approve 节点新建）
        Assert.Equal(2, _recorder.Entries.Count);
        Assert.Equal("approve", _recorder.Entries[1].Node);

        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");
        _currentUser.LoginUser = User(Approver);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveTask.Id, SkipType = WorkflowSkipType.Pass, Message = "同意"
        }, default);

        // 办理 approve：节点 start → 节点 finish（参数取自 listener_path 括号内原文）
        var nodeEntries = _recorder.Entries
            .Where(entry => entry.Path == "test.node")
            .ToList();
        Assert.Equal(2, nodeEntries.Count);
        Assert.Equal(WorkflowListenerTypes.Start, nodeEntries[0].Type);
        Assert.Equal(WorkflowListenerTypes.Finish, nodeEntries[1].Type);
        Assert.All(nodeEntries, entry => Assert.Equal("approve", entry.Node));
        // 路径按类型下标对齐：start 用不带参数的路径，finish 用括号内参数
        Assert.Null(nodeEntries[0].Parameters);
        Assert.Equal("{\"k\":\"v\"}", nodeEntries[1].Parameters);
    }

    [Fact]
    public async Task 未注册的监听器路径_忽略且不影响流转()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        await fsql.Update<FlowNode>()
            .Set(a => a.ListenerType, "start")
            .Set(a => a.ListenerPath, "test.missing")
            .Where(a => a.Id == 11)
            .ExecuteAffrowsAsync();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_listener", BusinessId = "L2"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        Assert.True(await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default));
        await SingleTaskAsync(fsql, instanceId, "approve");
    }

    [Fact]
    public async Task 全局监听器_开始节点参数注入后可参与网关条件求值()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_listener_gw", BusinessId = "L3"
        }, default);

        // apply 节点 ext 声明 days=5，由内置全局监听器在 start 阶段注入变量
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var tasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal(["long"], tasks.Select(task => task.NodeCode));
        Assert.Equal("5", WorkflowVariables.ReadString((await InstanceAsync(fsql, instanceId))!.Variable, "days"));
    }

    [Fact]
    public async Task 全局监听器_按变量指定办理人且通过后只消费一次()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_listener", BusinessId = "L4"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        // pass:approve 覆盖节点配置的办理人
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass,
            Message = "提交",
            Variables = new Dictionary<string, object?> { ["pass:approve"] = "777" }
        }, default);

        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == approveTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([777], users.Select(user => user.UserId));

        // 通过场景的指定人变量只消费一次，不落到实例变量里
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Null(WorkflowVariables.ReadString(instance!.Variable, "pass:approve"));
    }

    [Fact]
    public async Task 全局监听器_退回指定人变量保留给后续重复退回()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_listener", BusinessId = "L5"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        // 审批人退回申请节点并指定办理人 888
        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");
        _currentUser.LoginUser = User(Approver);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveTask.Id,
            SkipType = WorkflowSkipType.Reject,
            Message = "驳回",
            Variables = new Dictionary<string, object?> { ["back:apply"] = "888" }
        }, default);

        var backTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == backTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([888], users.Select(user => user.UserId));

        // 驳回变量保留（源端语义：可重复驳回）
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal("888", WorkflowVariables.ReadString(instance!.Variable, "back:apply"));
    }

    [Fact]
    public async Task 监听器下拉_列出已注册实现()
    {
        using var scope = _provider!.CreateScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetListenerListQuery, IReadOnlyList<ListenerVo>>>();

        var list = await handler.Handle(new GetListenerListQuery(), default);
        Assert.Equal(["test.definition", "test.node"], list.Select(item => item.Path));
    }

    private static LoginUser User(long userId)
        => new() { UserId = userId, Username = $"u{userId}", Nickname = $"用户{userId}" };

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

    /// <summary>监听器回调记录（类型 / 路径 / 节点 / 路径参数）</summary>
    private sealed class Recorder
    {
        public List<(string Type, string Path, string? Node, string? Parameters)> Entries { get; } = [];
    }

    private sealed class RecordingListener(Recorder recorder, string path) : IWorkflowListener
    {
        public string Path => path;

        public string? Description => $"测试监听器[{path}]";

        public Task NotifyAsync(string type, WorkflowListenerContext context, CancellationToken ct)
        {
            recorder.Entries.Add((type, path, context.Node?.NodeCode, context.ListenerParams));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser? LoginUser { get; set; }
    }
}
