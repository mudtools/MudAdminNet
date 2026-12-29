using FreeSql;
using Mediator;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application;
using MudAdmin.Domain.System;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.Testing;
using NSubstitute;
using System.Globalization;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>引擎主链路集成测试（Sqlite 临时库 + 真实映射 + 审计 AOP，免装数据库）：发起 → 条件网关 → 并行 → 会签(2 人) → 汇合结束。</summary>
public sealed partial class FlowEngineSqliteTests : IAsyncLifetime
{
    private const long DefinitionId = 1;
    private const long Initiator = 100;
    private const long ShortApprover = 101;
    private const long LongApprover = 102;
    private const long CounterSign1 = 103;
    private const long CounterSign2 = 104;
    private const long ParallelApprover = 105;
    private const long SpelDeptId = 500;
    private const long SpelLeader = 106;
    private const string TestEncryptionPassword = "0123456789abcdef";

    private static readonly JsonSerializerOptions WebSerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_{Guid.NewGuid():N}.db");
    private readonly FakeCurrentUser _currentUser = new();
    private ServiceProvider? _provider;

    /// <summary>
    /// 表结构模板（进程内只建一次）：xUnit 每个用例都会新建测试类实例并跑一遍
    /// 24 张表 + 3 个唯一索引的 SQLite DDL（实测约 0.9s/次，占本套件绝大部分耗时）。
    /// 各用例复制独立文件，保持与原实现一致的数据隔离。
    /// </summary>
    private static readonly Lazy<string> SchemaTemplatePath = new(BuildSchemaTemplate);

    public Task InitializeAsync()
    {
        // 模板已含表结构与种子数据：复制即得与原先「建表 + Seed」等价的干净库，用例间互不可见。
        File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
        _provider = CreateEngineProvider(_dbPath, _currentUser, new AutoStartListener());
        return Task.CompletedTask;
    }

    private static ServiceProvider CreateEngineProvider(
        string dbPath, ICurrentUser currentUser, IWorkflowGlobalListener listener)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={dbPath}",
                // 用例显式 SyncStructure；关闭自动同步，避免首次 Select 在事务内触发 DDL 造成 SQLite 锁等待
                ["FreeSql:AutoSyncStructure"] = "false",
                // 集成密钥必须经过真实字段级 AES；同时覆盖密文落库与读取解密。
                ["Encryption:Enabled"] = "true",
                ["Encryption:Algorithm"] = "AES",
                ["Encryption:Password"] = TestEncryptionPassword,
                // Webhook 限流依赖 Redis；离线用例关闭限流，其余安全校验照常
                ["Workflow:Integration:WebhookRateLimitPerMinute"] = "0",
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
        // 用例级校验与事务管道（与宿主同构：命令经 mediator 发送时具备事务边界）
        services.AddMudAdminApplication();
        services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
        });
        services.AddSingleton(currentUser);
        services.AddSingleton(listener);
        // 事件等待查询经 IDictService 回填事件类型/状态标签，离线用例用固定字典替身避免依赖 Redis
        services.AddSingleton(CreateDictService());
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// 事件等待查询的字典替身：仅提供 wf_event_type / wf_event_wait_status，未知类型返回空表。
    /// </summary>
    private static IDictService CreateDictService()
    {
        var labels = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["wf_event_type"] = new Dictionary<string, string>
            {
                ["MESSAGE_START"] = "消息启动",
                ["TIMER_START"] = "定时启动",
                ["TIMER_CATCH"] = "定时捕获",
                ["MESSAGE_CATCH"] = "消息捕获",
                ["MESSAGE_THROW"] = "消息抛出",
                ["TIMER_BOUNDARY"] = "定时边界",
                ["TIMER_TASK"] = "任务超时",
                ["MESSAGE_BOUNDARY"] = "消息边界",
                ["TERMINATE_END"] = "终止结束",
                ["MESSAGE_END"] = "消息结束",
                ["ERROR_CATCH"] = "错误捕获",
                ["ERROR_BOUNDARY"] = "错误边界"
            },
            ["wf_event_wait_status"] = new Dictionary<string, string>
            {
                ["WAITING"] = "待触发",
                ["RETRY"] = "重试中",
                ["RUNNING"] = "执行中",
                ["CANCELLED"] = "已取消",
                ["DEAD"] = "已死"
            }
        };
        var service = Substitute.For<IDictService>();
        service.GetAllDictAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                labels.GetValueOrDefault(call.ArgAt<string>(0), new Dictionary<string, string>())));
        return service;
    }

    private static string BuildSchemaTemplate()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_engine_schema_{Guid.NewGuid():N}.db");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteQuietly(path);

        using (var provider = CreateEngineProvider(path, new FakeCurrentUser(), new AutoStartListener()))
        {
            var raw = provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
            ApplyEngineSchema(raw);
            Seed(raw);
        }

        SqliteConnection.ClearAllPools();
        return path;
    }

    private static void ApplyEngineSchema(IFreeSql raw)
    {
        raw.CodeFirst.SyncStructure<FlowDefinition>();
        raw.CodeFirst.SyncStructure<FlowCategory>();
        raw.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        raw.CodeFirst.SyncStructure<FlowNode>();
        raw.CodeFirst.SyncStructure<FlowSkip>();
        raw.CodeFirst.SyncStructure<FlowInstance>();
        raw.CodeFirst.SyncStructure<FlowTask>();
        raw.CodeFirst.SyncStructure<FlowTaskWriteReceipt>();
        raw.CodeFirst.SyncStructure<FlowStartWriteReceipt>();
        raw.CodeFirst.SyncStructure<FlowTaskUser>();
        raw.CodeFirst.SyncStructure<FlowHisTask>();
        raw.CodeFirst.SyncStructure<FlowCc>();
        raw.CodeFirst.SyncStructure<FlowEventWait>();
        raw.CodeFirst.SyncStructure<FlowToken>();
        raw.CodeFirst.SyncStructure<TestLeave>();
        // 流程图悬浮提示经 ISystemDirectory 取用户昵称
        raw.CodeFirst.SyncStructure<MudAdmin.Domain.System.SysUser>();
        raw.CodeFirst.SyncStructure<SysDept>();
        raw.CodeFirst.SyncStructure<FlowForm>();
        raw.CodeFirst.SyncStructure<FlowFormVersionRecord>();
        raw.CodeFirst.SyncStructure<FlowFormData>();
        // 待办/抄送通知经 SysMessageService 落消息盒子
        raw.CodeFirst.SyncStructure<SysMessage>();
        // 集成子系统：触发器 / 执行记录 / 连接器
        raw.CodeFirst.SyncStructure<FlowTrigger>();
        raw.CodeFirst.SyncStructure<FlowTriggerRecord>();
        raw.CodeFirst.SyncStructure<FlowTriggerDelivery>();
        raw.CodeFirst.SyncStructure<FlowConnector>();
        // 与生产 UniqueIndexInstaller 对齐，验证数据库原子幂等而非仅依赖仓储预查。
        raw.Ado.ExecuteNonQuery(
            "CREATE UNIQUE INDEX IF NOT EXISTS uk_flow_task_write_receipt_user_key ON flow_task_write_receipt(user_id, idempotency_key)");
        raw.Ado.ExecuteNonQuery(
            "CREATE UNIQUE INDEX IF NOT EXISTS uk_flow_start_write_receipt_user_key ON flow_start_write_receipt(user_id, idempotency_key)");
        raw.Ado.ExecuteNonQuery(
            "CREATE UNIQUE INDEX IF NOT EXISTS uk_flow_trigger_record_dedupe ON flow_trigger_record(trigger_id, dedupe_key)");
        raw.Ado.ExecuteNonQuery(
            "CREATE UNIQUE INDEX IF NOT EXISTS uk_flow_trigger_delivery_outbox_trigger ON flow_trigger_delivery(outbox_id, trigger_id)");
        // 打印模板（绑定表单版本）
        raw.CodeFirst.SyncStructure<FlowPrintTemplate>();
        // 委托代理
        raw.CodeFirst.SyncStructure<FlowDelegation>();
        raw.CodeFirst.SyncStructure<FlowDelegateLock>();
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 退出期清理失败无碍测试结果
        }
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
            // 临时库文件被占用时忽略（测试环境清理不阻断结果）
        }
    }

    /// <summary>直接调用引擎/处理器时补上与命令管道一致的根事务（定义锁定依赖事务上下文）。</summary>
    private static async Task<T> InTransactionAsync<T>(IServiceProvider services, Func<Task<T>> action)
    {
        var unitOfWork = services.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
        if (unitOfWork.Depth > 0)
        {
            return await action();
        }

        await unitOfWork.BeginAsync(default);
        try
        {
            var result = await action();
            await unitOfWork.CommitAsync(default);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(default);
            throw;
        }
    }

    /// <summary>流程图：start → apply → gw_c(天数≤2 → short，否则 long) → par → c1(会签 2 人, nodeRatio=100)/c2(单人) → end</summary>
    private static void Seed(IFreeSql raw)
    {
        raw.Insert(new SysUser
        {
            UserId = Initiator,
            UserName = "initiator",
            NickName = "流程发起人",
            Status = SystemConstants.Normal,
            DelFlag = "0"
        }).ExecuteAffrows();
        raw.Insert(new FlowDefinition
        {
            Id = DefinitionId,
            FlowCode = "demo_leave",
            FlowName = "请假流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();

        raw.Insert(new List<FlowNode>
        {
            new() { Id = 10, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 11, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 12, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Serial, NodeCode = "gw_c", NodeName = "天数网关", NodeRatio = "0" },
            new() { Id = 13, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "short", NodeName = "主管审批", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 14, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "long", NodeName = "总经理审批", PermissionFlag = LongApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 15, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Parallel, NodeCode = "par", NodeName = "并行网关", NodeRatio = "0" },
            new() { Id = 16, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "c1", NodeName = "会签审批", PermissionFlag = $"{CounterSign1},{CounterSign2}", NodeRatio = "100" },
            new() { Id = 17, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "c2", NodeName = "并行审批", PermissionFlag = ParallelApprover.ToString(CultureInfo.InvariantCulture), NodeRatio = "0" },
            new() { Id = 18, DefinitionId = DefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();

        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 20, DefinitionId = DefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 21, DefinitionId = DefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "gw_c", NextNodeType = 3, SkipType = WorkflowSkipType.Pass },
            new() { Id = 22, DefinitionId = DefinitionId, NowNodeCode = "gw_c", NowNodeType = 3, NextNodeCode = "short", NextNodeType = 1, SkipType = WorkflowSkipType.Pass, SkipCondition = "le@@leaveDays|2" },
            new() { Id = 23, DefinitionId = DefinitionId, NowNodeCode = "gw_c", NowNodeType = 3, NextNodeCode = "long", NextNodeType = 1, SkipType = WorkflowSkipType.Pass, SkipCondition = "gt@@leaveDays|2" },
            new() { Id = 24, DefinitionId = DefinitionId, NowNodeCode = "short", NowNodeType = 1, NextNodeCode = "par", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 25, DefinitionId = DefinitionId, NowNodeCode = "long", NowNodeType = 1, NextNodeCode = "par", NextNodeType = 4, SkipType = WorkflowSkipType.Pass },
            new() { Id = 26, DefinitionId = DefinitionId, NowNodeCode = "par", NowNodeType = 4, NextNodeCode = "c1", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 27, DefinitionId = DefinitionId, NowNodeCode = "par", NowNodeType = 4, NextNodeCode = "c2", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 28, DefinitionId = DefinitionId, NowNodeCode = "c1", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
            new() { Id = 29, DefinitionId = DefinitionId, NowNodeCode = "c2", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 定时事件流程：start → apply → timer(TIMER_CATCH, AFTER 30 分钟) → end
        raw.Insert(new FlowDefinition
        {
            Id = 2,
            FlowCode = "demo_timer",
            FlowName = "定时流转流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 40, DefinitionId = 2, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 41, DefinitionId = 2, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new()
            {
                Id = 42, DefinitionId = 2, NodeType = WorkflowNodeType.Between, NodeCode = "timer", NodeName = "等待 30 分钟",
                NodeRatio = "0", EventType = WorkflowEventType.TimerCatch,
                Ext = "[{\"code\":\"eventTriggerType\",\"value\":\"AFTER\"},{\"code\":\"eventTriggerInterval\",\"value\":\"PT30M\"}]"
            },
            new() { Id = 43, DefinitionId = 2, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 50, DefinitionId = 2, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 51, DefinitionId = 2, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "timer", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 52, DefinitionId = 2, NowNodeCode = "timer", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 定时启动流程（未发布，由发布用例驱动）：start(TIMER_START PT1M) → apply → approve(106) → end
        raw.Insert(new FlowDefinition
        {
            Id = 3,
            FlowCode = "demo_timer_start",
            FlowName = "定时启动流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Unpublished,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new()
            {
                Id = 60, DefinitionId = 3, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始",
                EventType = WorkflowEventType.TimerStart,
                Ext = "[{\"code\":\"eventTriggerType\",\"value\":\"FIXED\"},{\"code\":\"eventTriggerInterval\",\"value\":\"R2/PT1M\"},{\"code\":\"VariablesEnum\",\"value\":\"taskName=月度巡检\"}]"
            },
            new() { Id = 61, DefinitionId = 3, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 62, DefinitionId = 3, NodeType = WorkflowNodeType.Between, NodeCode = "approve", NodeName = "巡检审批", PermissionFlag = "106", NodeRatio = "0" },
            new() { Id = 63, DefinitionId = 3, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 70, DefinitionId = 3, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 71, DefinitionId = 3, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "approve", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 72, DefinitionId = 3, NowNodeCode = "approve", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 消息启动流程（未发布，由发布用例驱动）：start(MESSAGE_START leave.submitted) → apply → approve(107) → end
        raw.Insert(new FlowDefinition
        {
            Id = 4,
            FlowCode = "demo_message_start",
            FlowName = "消息启动流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Unpublished,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new()
            {
                Id = 80, DefinitionId = 4, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始",
                EventType = WorkflowEventType.MessageStart, EventName = "leave.submitted",
                Ext = "[{\"code\":\"VariablesEnum\",\"value\":\"leaveType=annual\"}]"
            },
            new() { Id = 81, DefinitionId = 4, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 82, DefinitionId = 4, NodeType = WorkflowNodeType.Between, NodeCode = "approve", NodeName = "消息审批", PermissionFlag = "107", NodeRatio = "0" },
            new() { Id = 83, DefinitionId = 4, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 90, DefinitionId = 4, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 91, DefinitionId = 4, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "approve", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 92, DefinitionId = 4, NowNodeCode = "approve", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 边界事件流程（未发布）：start → apply → review(108) → end
        //   review 上挂定时边界 timer_bd（AFTER PT10M）→ escalate(109) → end
        //   review 上挂消息边界 msg_bd（review.cancelled）→ end
        raw.Insert(new FlowDefinition
        {
            Id = 5,
            FlowCode = "demo_boundary",
            FlowName = "边界事件流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Unpublished,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 100, DefinitionId = 5, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 101, DefinitionId = 5, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new() { Id = 102, DefinitionId = 5, NodeType = WorkflowNodeType.Between, NodeCode = "review", NodeName = "主管审批", PermissionFlag = "108", NodeRatio = "0" },
            new() { Id = 103, DefinitionId = 5, NodeType = WorkflowNodeType.Between, NodeCode = "escalate", NodeName = "升级审批", PermissionFlag = "109", NodeRatio = "0" },
            new()
            {
                Id = 104, DefinitionId = 5, NodeType = WorkflowNodeType.Between, NodeCode = "timer_bd", NodeName = "超时边界",
                NodeRatio = "0", EventType = WorkflowEventType.TimerBoundary, AttachedToNodeCode = "review",
                Ext = "[{\"code\":\"eventTriggerType\",\"value\":\"AFTER\"},{\"code\":\"eventTriggerInterval\",\"value\":\"PT10M\"}]"
            },
            new()
            {
                Id = 105, DefinitionId = 5, NodeType = WorkflowNodeType.Between, NodeCode = "msg_bd", NodeName = "撤回边界",
                NodeRatio = "0", EventType = WorkflowEventType.MessageBoundary, EventName = "review.cancelled",
                AttachedToNodeCode = "review"
            },
            new() { Id = 106, DefinitionId = 5, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 110, DefinitionId = 5, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 111, DefinitionId = 5, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "review", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 112, DefinitionId = 5, NowNodeCode = "review", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
            new() { Id = 113, DefinitionId = 5, NowNodeCode = "timer_bd", NowNodeType = 1, NextNodeCode = "escalate", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 114, DefinitionId = 5, NowNodeCode = "escalate", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
            new() { Id = 115, DefinitionId = 5, NowNodeCode = "msg_bd", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 部门负责人（SpEL 内置 Bean spelRuleComponent.selectDeptLeaderById 的数据源）
        raw.Insert(new SysDept
        {
            DeptId = SpelDeptId,
            ParentId = 0,
            Ancestors = "0",
            DeptName = "研发部",
            OrderNum = 1,
            Leader = SpelLeader,
            Status = SystemConstants.Normal
        }).ExecuteAffrows();

        // SpEL 办理人流程：start → apply → leader(#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}) → end
        raw.Insert(new FlowDefinition
        {
            Id = 6,
            FlowCode = "demo_spel",
            FlowName = "表达式办理人流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 120, DefinitionId = 6, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 121, DefinitionId = 6, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", NodeRatio = "0" },
            new()
            {
                Id = 122, DefinitionId = 6, NodeType = WorkflowNodeType.Between, NodeCode = "leader", NodeName = "部门负责人",
                NodeRatio = "0", PermissionFlag = "#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}"
            },
            new() { Id = 123, DefinitionId = 6, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 130, DefinitionId = 6, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 131, DefinitionId = 6, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "leader", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 132, DefinitionId = 6, NowNodeCode = "leader", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 表单库（published=1 的 1/3 进下拉；2 为草稿用于内容保存用例）；结构在版本行，表头固定当前版本
        const string formRule = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[{\"type\":\"input\",\"field\":\"reason\",\"title\":\"事由\"},{\"type\":\"inputNumber\",\"field\":\"days\",\"title\":\"天数\"},{\"type\":\"inputNumber\",\"field\":\"total\",\"title\":\"合计\",\"calculate\":{\"expr\":\"days * 2\"}}],\"option\":{}}";
        raw.Insert(new List<FlowForm>
        {
            new() { Id = 1, FormCode = "f_demo", FormName = "请假表单", IsPublish = FlowForm.Published, FormType = FlowForm.TypeInternal, CurrentVersionId = 11, DelFlag = "0" },
            new() { Id = 2, FormCode = "f_draft", FormName = "草稿表单", IsPublish = 0, FormType = FlowForm.TypeInternal, DelFlag = "0" },
            new() { Id = 3, FormCode = "f_def", FormName = "定义级表单", IsPublish = FlowForm.Published, FormType = FlowForm.TypeInternal, CurrentVersionId = 13, DelFlag = "0" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowFormVersionRecord>
        {
            new() { Id = 11, FormId = 1, Version = 1, IsPublish = FlowFormVersionRecord.Published, FormContent = formRule, PublishedAt = DateTime.UtcNow },
            new() { Id = 12, FormId = 2, Version = 1, IsPublish = FlowFormVersionRecord.Draft, FormContent = formRule },
            new() { Id = 13, FormId = 3, Version = 1, IsPublish = FlowFormVersionRecord.Published, FormContent = formRule, PublishedAt = DateTime.UtcNow }
        }).ExecuteAffrows();

        // 表单流程：apply 节点绑定表单 1；approve 未单独配置时沿用实例的默认绑定快照
        raw.Insert(new FlowDefinition
        {
            Id = 7,
            FlowCode = "demo_form",
            FlowName = "表单流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 140, DefinitionId = 7, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new()
            {
                Id = 141, DefinitionId = 7, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人",
                NodeRatio = "0", PermissionFlag = "${initiator}",
                FormBinding = WorkflowFormBinding.Online(1, 11).ToStorageJson()
            },
            new()
            {
                Id = 142, DefinitionId = 7, NodeType = WorkflowNodeType.Between, NodeCode = "approve", NodeName = "部门负责人",
                NodeRatio = "0", PermissionFlag = SpelLeader.ToString(CultureInfo.InvariantCulture)
            },
            new() { Id = 143, DefinitionId = 7, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 150, DefinitionId = 7, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 151, DefinitionId = 7, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "approve", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 152, DefinitionId = 7, NowNodeCode = "approve", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 超时自动审批流程：start → apply → approve(timeout=PT1M) → end
        raw.Insert(new FlowDefinition
        {
            Id = 8,
            FlowCode = "demo_timeout",
            FlowName = "超时自动审批流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 160, DefinitionId = 8, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 161, DefinitionId = 8, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new()
            {
                Id = 162, DefinitionId = 8, NodeType = WorkflowNodeType.Between, NodeCode = "approve", NodeName = "主管审批",
                NodeRatio = "0", PermissionFlag = "106",
                Ext = "[{\"code\":\"timeout\",\"value\":\"PT1M\"}]"
            },
            new() { Id = 163, DefinitionId = 8, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 170, DefinitionId = 8, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 171, DefinitionId = 8, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "approve", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 172, DefinitionId = 8, NowNodeCode = "approve", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 历史经典画布定义（未发布）：开始节点两条 PASS 跳转，不满足 MIMIC 结构约束，
        // 用于锁定发布/复制路径对 CLASSICS 的拒绝（模型收口见 FlowDefinitionRules.Structure）
        raw.Insert(new FlowDefinition
        {
            Id = 9,
            FlowCode = "demo_classics",
            FlowName = "历史经典画布流程",
            ModelValue = "CLASSICS",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Unpublished,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 180, DefinitionId = 9, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 181, DefinitionId = 9, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new() { Id = 182, DefinitionId = 9, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 185, DefinitionId = 9, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 186, DefinitionId = 9, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass },
            new() { Id = 187, DefinitionId = 9, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 历史经典画布定义（线性拓扑恰好满足 MIMIC 约束）：复制出的新版本应归一为 MIMIC
        raw.Insert(new FlowDefinition
        {
            Id = 10,
            FlowCode = "demo_classics_linear",
            FlowName = "历史经典线性流程",
            ModelValue = "CLASSICS",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Unpublished,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = Initiator
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 190, DefinitionId = 10, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 191, DefinitionId = 10, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new() { Id = 192, DefinitionId = 10, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 195, DefinitionId = 10, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 196, DefinitionId = 10, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        // 顺签定义：start → apply → seq(三人顺签) → end
        raw.Insert(new FlowDefinition
        {
            Id = 11,
            FlowCode = "demo_sequence",
            FlowName = "顺签流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 200, DefinitionId = 11, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 201, DefinitionId = 11, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new() { Id = 202, DefinitionId = 11, NodeType = WorkflowNodeType.Between, NodeCode = "seq", NodeName = "顺签审批", NodeRatio = "0@sequence", PermissionFlag = $"{CounterSign1},{CounterSign2},{ParallelApprover}" },
            new() { Id = 203, DefinitionId = 11, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 205, DefinitionId = 11, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 206, DefinitionId = 11, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "seq", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 207, DefinitionId = 11, NowNodeCode = "seq", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        SeedJoinDefinitions(raw);
        SeedFallbackDefinitions(raw);
        SeedInterventionDefinitions(raw);
        SeedSubProcessDefinitions(raw);
        SeedIntegrationDefinitions(raw);
        SeedDelegateDefinitions(raw);
        SeedDecisionDefinitions(raw);
    }

    [Fact]
    public async Task 主链路_发起经条件分支并行与会签后结束()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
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
        var started = await InstanceAsync(fsql, instanceId);
        Assert.Equal("A9001", started!.BusinessCode);
        Assert.Equal("事假 1 天", started.BusinessTitle);
        Assert.Equal(WorkflowStatus.Waiting, started.FlowStatus);

        // 2) 申请人通过 → 互斥网关按条件走 short
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        // 3) 主管通过 → 并行网关展开 c1/c2 两条待办
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id, SkipType = WorkflowSkipType.Pass, Message = "同意"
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
            TaskId = c2Task.Id, SkipType = WorkflowSkipType.Pass, Message = "并行同意"
        }, default);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);

        // 5) 会签节点：第一人通过 → 未达阈值，任务保留在第二人名下
        var c1Task = parallelTasks.Single(task => task.NodeCode == "c1");
        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = c1Task.Id, SkipType = WorkflowSkipType.Pass, Message = "会签同意",
            Variables = new Dictionary<string, object?> { ["firstSignerNote"] = "补充材料已核对" }
        }, default);
        var afterFirstSign = await InstanceAsync(fsql, instanceId);
        Assert.Equal("补充材料已核对", WorkflowVariables.ReadString(afterFirstSign!.Variable, "firstSignerNote"));
        var countersignHis = await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == c1Task.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Single(countersignHis);
        Assert.Equal("countersign", countersignHis[0].CooperateType);
        var remainingUsers = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == c1Task.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([CounterSign2], remainingUsers.Select(user => user.UserId));

        // 6) 会签第二人通过 → 全部通过，流程结束
        _currentUser.LoginUser = User(CounterSign2);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = c1Task.Id, SkipType = WorkflowSkipType.Pass, Message = "会签同意"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
        Assert.Equal("end", instance.NodeCode);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 留痕：apply / short / c2 / 会签两条（第一人签 + 办结）
        var hisTasks = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal(5, hisTasks.Count);
        Assert.Contains(hisTasks, his => his.NodeCode == "apply" && his.SkipType == WorkflowSkipType.Pass);
        Assert.Contains(hisTasks, his => his.NodeCode == "c1" && his.SkipType == WorkflowSkipType.Pass);

        // 流程图着色：已办节点 DONE、结束节点 DONE，三原色顺序为「已办理/待办理/未办理」
        var chart = await scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowChartQuery, DefJson>>()
            .Handle(new GetFlowChartQuery(instanceId), default);
        Assert.Equal(["56,161,105", "245,158,11", "107,114,128"], chart.ChartStatusColor!);
        Assert.Equal(WorkflowChartStatus.Done, chart.NodeList.Single(node => node.NodeCode == "apply").Status);
        Assert.Equal(WorkflowChartStatus.Done, chart.NodeList.Single(node => node.NodeCode == "c1").Status);
        Assert.Equal(WorkflowChartStatus.Done, chart.NodeList.Single(node => node.NodeCode == "end").Status);
        Assert.NotNull(chart.TopText);
        Assert.True(chart.TopTextShow);
        Assert.NotEmpty(chart.NodeList.Single(node => node.NodeCode == "apply").PromptContent!.Info);
    }

    [Fact]
    public async Task 定时事件_到期扫描后自动流转至结束()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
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
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        // 定时节点：生成待办但无办理人，并落一条 WAITING 等待行
        var timerTask = await SingleTaskAsync(fsql, instanceId, "timer");
        var waits = await repository.GetEventWaitsByInstanceAsync(instanceId, default);
        var wait = Assert.Single(waits);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, wait.Status);
        Assert.Equal(timerTask.Id, wait.AttachedTaskId);
        Assert.NotNull(wait.NextTriggerAt);
        Assert.Empty(await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == timerTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 手动把触发时间提前，执行到期扫描 → 事件触发并流转到结束节点
        wait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        var scanner = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();
        var fired = await scanner.Handle(new ScanEventTimersCommand(50), default);
        Assert.Equal(1, fired);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
        Assert.Equal("end", instance.NodeCode);

        var waitAfter = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Dead, waitAfter!.Status);
        Assert.Equal(1, waitAfter.RepeatCount);

        var autoHis = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId
                        && a.FlowStatus == WorkflowTaskStatus.AutoPass
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Single(autoHis);
        Assert.Equal("system", autoHis[0].Approver);
    }

    [Fact]
    public async Task 条件分支_大天数应走总经理节点()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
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
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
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
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer",
            BusinessId = "9005"
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        const long newAssignee = 200;

        Assert.True(await engine.UpdateAssigneeAsync([applyTask.Id], newAssignee.ToString(CultureInfo.InvariantCulture), default));
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([newAssignee], users.Select(user => user.UserId));

        // 原办理人已无权限：403（NotPermissionException），不是 500
        _currentUser.LoginUser = User(Initiator);
        await Assert.ThrowsAsync<NotPermissionException>(async () => await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "越权"
        }, default));

        // 新办理人可办理
        _currentUser.LoginUser = User(newAssignee);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "改派后办理"
        }, default);
        await SingleTaskAsync(fsql, instanceId, "timer");
    }

    [Fact]
    public async Task 改派_应清空旧顺签队列并固化新办理人()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        const long newAssignee = 201;

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sequence", BusinessId = "9005-SEQUENCE"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var seqTask = await SingleTaskAsync(fsql, instanceId, "seq");
        Assert.NotNull(seqTask.PendingHandlers);

        Assert.True(await engine.UpdateAssigneeAsync([seqTask.Id], newAssignee.ToString(CultureInfo.InvariantCulture), default));
        var reassigned = await fsql.Select<FlowTask>().Where(a => a.Id == seqTask.Id).FirstAsync();
        Assert.Null(reassigned!.PendingHandlers);
        Assert.Null(reassigned.ClaimedBy);
        Assert.Equal(newAssignee.ToString(CultureInfo.InvariantCulture), reassigned.ApproverSnapshot);

        _currentUser.LoginUser = User(newAssignee);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = seqTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 驳回到申请人_任务回到申请人节点()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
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
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        // 主管驳回到申请人 → 生成申请人节点待办、实例置 back
        _currentUser.LoginUser = User(ShortApprover);
        Assert.True(await engine.BackProcessAsync(shortTask.Id, null, "材料不全", null, default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Back, instance!.FlowStatus);
        Assert.Equal("apply", instance.NodeCode);
        var backTask = await SingleTaskAsync(fsql, instanceId, "apply");
        Assert.NotEqual(applyTask.Id, backTask.Id);

        // 申请人节点不能再退回
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            engine.BackProcessAsync(backTask.Id, null, null, null, default));
        Assert.Contains("申请人节点", ex.Message);
    }

    [Fact]
    public async Task 驳回_显式目标节点生效且越界目标被拒()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9007",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        _currentUser.LoginUser = User(ShortApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id, SkipType = WorkflowSkipType.Pass, Message = "主管通过"
        }, default);
        var c2Task = await SingleTaskAsync(fsql, instanceId, "c2");

        // 越界目标（c1 与 c2 是并行兄弟分支，既未办理也不在 c2 上游）必须被落点白名单拒绝
        _currentUser.LoginUser = User(ParallelApprover);
        await Assert.ThrowsAsync<DomainException>(() =>
            engine.BackProcessAsync(c2Task.Id, "c1", "越界退回", null, default));

        // 上游网关在祖先白名单内，但不产生待办：退回到网关会把实例误置终态，必须拒绝
        var gatewayEx = await Assert.ThrowsAsync<DomainException>(() =>
            engine.BackProcessAsync(c2Task.Id, "gw_c", "退回网关", null, default));
        Assert.Contains("退回目标节点不是可产生待办", gatewayEx.Message);

        // 显式退到申请人节点（默认会退到 short），证明目标节点被尊重
        Assert.True(await engine.BackProcessAsync(c2Task.Id, "apply", "退到申请人", null, default));
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Back, instance!.FlowStatus);
        Assert.Equal("apply", instance.NodeCode);
    }

    [Fact]
    public async Task 任务详情_应返回按钮权限与节点参数()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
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
        Assert.Equal("1", applyVo.Version);
        Assert.Equal(applyTask.Version, applyVo.TaskVersion);
        // apply 节点未配置 ext：按设计器默认集兜底，不再返回空按钮集
        Assert.Equal(WorkflowConstants.DefaultButtonPermissions.ToArray(), applyVo.ButtonList!.ToArray());

        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");

        var shortVo = await handler.Handle(new GetFlowTaskQuery(shortTask.Id), default);
        Assert.False(shortVo!.ApplyNode);
        Assert.Equal(["back", "copy", "file"], shortVo.ButtonList!);
        Assert.Equal("1", shortVo.VarList!["leaveDays"]);
        Assert.Equal("1", shortVo.VarList!["leaveType"]);
        Assert.Equal("1", shortVo.Version);
        Assert.Equal(shortTask.Version, shortVo.TaskVersion);

        // 契约字段名保持 camelCase，且任务实体版本与流程定义版本互不覆盖。
        var json = JsonSerializer.Serialize(shortVo, WebSerializerOptions);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("1", document.RootElement.GetProperty("version").GetString());
        Assert.Equal(shortTask.Version, document.RootElement.GetProperty("taskVersion").GetInt32());

        // 无关用户读取任务详情应被拒绝
        _currentUser.LoginUser = User(999);
        var denied = await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new GetFlowTaskQuery(shortTask.Id), default));
        Assert.Equal("任务不存在！", denied.Message);
    }

    [Fact]
    public async Task 活跃业务唯一索引冲突应转换为友好业务异常()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        await fsql.Ado.ExecuteNonQueryAsync(
            "CREATE UNIQUE INDEX uk_flow_instance_active_business ON flow_instance (active_business_key)");

        FlowInstance NewInstance(long id) => new()
        {
            Id = id,
            DefinitionId = 2,
            BusinessId = "unique-active",
            NodeType = WorkflowNodeType.Between,
            NodeCode = "apply",
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active
        };
        await repository.AddInstanceAsync(NewInstance(9101), default);
        var error = await Assert.ThrowsAsync<DomainException>(() =>
            repository.AddInstanceAsync(NewInstance(9102), default));
        Assert.Contains("已存在进行中的流程实例", error.Message);
    }

    [Fact]
    public async Task 同一业务重复发起与挂起办理应被拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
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
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "挂起中"
        }, default));
        Assert.Contains("已挂起", suspended.Message);

        // 恢复后可继续办理
        Assert.True(await engine.ActivateAsync(instanceId, true, default));
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "恢复后办理"
        }, default);
        await SingleTaskAsync(fsql, instanceId, "timer");
    }

    [Fact]
    public async Task 复制流程应保留节点事件配置()
    {
        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowDefinitionRepository>();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        // 源 copyDef：定义 + 节点 + 跳转整体复制，事件节点配置不得丢失
        Assert.True(await mediator.Send(new CopyFlowDefinitionCommand(2), default));

        var definitions = await repository.GetByFlowCodeAsync("demo_timer", default);
        var copy = definitions.Where(definition => definition.Id != 2).OrderByDescending(item => item.Id).First();
        var copiedTimer = (await repository.GetNodesAsync(copy.Id, default))
            .Single(node => node.NodeCode == "timer");
        Assert.Equal(WorkflowEventType.TimerCatch, copiedTimer.EventType);
        Assert.Contains("eventTriggerType", copiedTimer.Ext);
        Assert.Equal(WorkflowPublishStatus.Unpublished, copy.IsPublish);
    }

    [Fact]
    public async Task 发布_历史经典画布定义应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();

        var ex = await Assert.ThrowsAsync<DomainException>(
            async () => await publish.Send(new PublishFlowDefinitionCommand(9, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));
        Assert.Contains("经典画布", ex.Message);
    }

    [Fact]
    public async Task 复制_历史经典画布任意拓扑应拒绝且不落库()
    {
        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowDefinitionRepository>();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        await Assert.ThrowsAsync<DomainException>(
            async () => await mediator.Send(new CopyFlowDefinitionCommand(9), default));

        // 结构校验先于落库：拒绝后不得产生新版本
        Assert.Single(await repository.GetByFlowCodeAsync("demo_classics", default));
    }

    [Fact]
    public async Task 复制_历史经典画布线性拓扑新版本归一为MIMIC()
    {
        using var scope = _provider!.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowDefinitionRepository>();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

        Assert.True(await mediator.Send(new CopyFlowDefinitionCommand(10), default));

        var definitions = await repository.GetByFlowCodeAsync("demo_classics_linear", default);
        var copy = definitions.Single(definition => definition.Id != 10);
        Assert.Equal(WorkflowConstants.DesignerModelMimic, copy.ModelValue);
        Assert.Equal(WorkflowPublishStatus.Unpublished, copy.IsPublish);
    }

    [Fact]
    public async Task 事件扫描_重试行到点后应重新触发()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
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
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default));
        wait.Status = WorkflowEventWaitStatus.Retry;
        wait.RetryAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        var scanner = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();
        Assert.Equal(1, await scanner.Handle(new ScanEventTimersCommand(50), default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
    }

    [Fact]
    public async Task 按实例id删除应级联清理待办办理人与历史()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = "9010"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        Assert.True(await engine.DeleteByInstanceIdsAsync([instanceId], default));

        Assert.Null(await InstanceAsync(fsql, instanceId));
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Empty(await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Empty(await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
    }

    [Fact]
    public async Task 实例详情_未发起业务返回空()
    {
        using var scope = _provider!.CreateScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowInstanceByBusinessIdQuery, FlowInstanceVo?>>();

        _currentUser.LoginUser = User(Initiator);
        Assert.Null(await handler.Handle(new GetFlowInstanceByBusinessIdQuery("not-started"), default));
    }

    [Fact]
    public async Task 发起_调用方不能伪造部门内置变量()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var user = User(Initiator);
        user.DeptId = SpelDeptId;
        _currentUser.LoginUser = user;

        var firstId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "DEPT-AUTHORITY-1",
            Variables = new Dictionary<string, object?>
            {
                [WorkflowConstants.InitiatorDeptId] = 999L,
                [WorkflowConstants.Initiator] = 999L
            }
        }, default);
        var first = await fsql.Select<FlowInstance>().Where(a => a.Id == firstId).FirstAsync();
        var firstVariables = WorkflowVariables.ToMap(first!.Variable);
        Assert.Equal(SpelDeptId, Assert.IsType<decimal>(firstVariables[WorkflowConstants.InitiatorDeptId]));
        Assert.Equal(Initiator, Assert.IsType<decimal>(firstVariables[WorkflowConstants.Initiator]));

        user.DeptId = null;
        var secondId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "DEPT-AUTHORITY-2",
            Variables = new Dictionary<string, object?>
            {
                ["INITIATORDEPTID"] = 999L
            }
        }, default);
        var second = await fsql.Select<FlowInstance>().Where(a => a.Id == secondId).FirstAsync();
        var secondVariables = WorkflowVariables.ToMap(second!.Variable);
        Assert.False(secondVariables.ContainsKey(WorkflowConstants.InitiatorDeptId));
    }

    [Fact]
    public async Task 未发布流程不允许发起()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();

        _currentUser.LoginUser = User(Initiator);
        var ex = await Assert.ThrowsAsync<DomainException>(() => engine.StartAsync(new FlowStartBo
        {
            FlowCode = "not_exists",
            BusinessId = "9003"
        }, default));
        Assert.Contains("未发布", ex.Message);

        var byId = await Assert.ThrowsAsync<DomainException>(() => engine.StartAsync(new FlowStartBo
        {
            DefinitionId = 3,
            BusinessId = "9003-ID"
        }, default));
        Assert.Contains("未发布", byId.Message);
    }

    [Fact]
    public async Task 定时启动_应经过共享表单管线并固化发布版本()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        await fsql.Update<FlowDefinition>()
            .Set(a => a.IsPublish, WorkflowPublishStatus.Published)
            .Where(a => a.Id == 3)
            .ExecuteAffrowsAsync();
        await fsql.Update<FlowNode>()
            .Set(a => a.FormBinding, WorkflowFormBinding.Online(1, 11).ToStorageJson())
            .Where(a => a.Id == 61)
            .ExecuteAffrowsAsync();
        await fsql.Update<SysUser>()
            .Set(a => a.DeptId, SpelDeptId)
            .Where(a => a.UserId == Initiator)
            .ExecuteAffrowsAsync();
        var wait = new FlowEventWait
        {
            Id = 9001,
            DefinitionId = 3,
            NodeCode = "start",
            EventType = WorkflowEventType.TimerStart,
            TriggerType = WorkflowEventTriggerType.Fixed,
            TriggerInterval = "R1/PT1M",
            MaxRepeatCount = 1,
            NextTriggerAt = DateTime.UtcNow.AddMinutes(-1),
            Status = WorkflowEventWaitStatus.Waiting
        };
        await fsql.Insert(wait).ExecuteAffrowsAsync();

        var instanceId = await engine.TryStartFromWaitAsync(wait.Id, "FORM-AUTO-1",
            new Dictionary<string, object?>
            {
                [WorkflowVariables.FormData] = new Dictionary<string, object?>
                {
                    ["reason"] = "定时巡检",
                    ["days"] = 3
                },
                [WorkflowConstants.InitiatorDeptId] = 999L,
                ["businessCode"] = "AUTO-CODE",
                ["businessTitle"] = "定时巡检单"
            }, advanceWait: true, default);

        Assert.NotNull(instanceId);
        var instance = await fsql.Select<FlowInstance>().Where(a => a.Id == instanceId).FirstAsync();
        Assert.NotNull(instance);
        var variables = WorkflowVariables.ToMap(instance!.Variable);
        Assert.Equal(SpelDeptId, Assert.IsType<decimal>(variables[WorkflowConstants.InitiatorDeptId]));
        Assert.True(Assert.IsType<bool>(variables["autoStartListened"]));
        Assert.Equal("AUTO-CODE", instance.BusinessCode);
        Assert.Equal("定时巡检单", instance.BusinessTitle);
        var formData = Assert.IsType<JsonElement>(variables[WorkflowVariables.FormData]);
        Assert.Equal(6, formData.GetProperty("total").GetInt32());
        var projection = await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == instanceId)
            .FirstAsync();
        Assert.NotNull(projection);
        Assert.Equal(1, projection.FormId);
        Assert.Equal(11, projection.FormVersionId);
    }

    [Fact]
    public async Task 定时启动_发布生成等待行且到点扫描自动通过申请节点()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();

        // 发布 → 开始节点上的 TIMER_START 生成等待行（无实例 按 FIXED 排期）
        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(3, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));
        var wait = Assert.Single(await fsql.Select<FlowEventWait>()
            .Where(a => a.DefinitionId == 3 && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(WorkflowEventType.TimerStart, wait.EventType);
        Assert.Equal("start", wait.NodeCode);
        Assert.Null(wait.InstanceId);
        Assert.Equal(2, wait.MaxRepeatCount);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, wait.Status);
        Assert.NotNull(wait.NextTriggerAt);

        // 到点扫描 → 新建实例：申请节点自动通过，待办落在配置的审批人上
        wait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        var scanner = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();
        Assert.Equal(1, await scanner.Handle(new ScanEventTimersCommand(50), default));

        var instance = await fsql.Select<FlowInstance>()
            .Where(a => a.DefinitionId == 3 && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync();
        Assert.NotNull(instance);
        Assert.StartsWith($"T{wait.Id}_", instance!.BusinessId);
        Assert.Equal(WorkflowStatus.Waiting, instance.FlowStatus);
        Assert.Equal("approve", instance.NodeCode);
        Assert.Equal(Initiator, instance.CreateBy);

        var applyHis = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal("apply", applyHis.NodeCode);
        Assert.Equal(WorkflowTaskStatus.AutoPass, applyHis.FlowStatus);
        Assert.Equal("system", applyHis.Approver);

        var approveTask = await SingleTaskAsync(fsql, instance.Id, "approve");
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == approveTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([106], users.Select(user => user.UserId));

        // 等待行按 FIXED 推进：已触发 1 次，仍待触发
        var advanced = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, advanced!.Status);
        Assert.Equal(1, advanced.RepeatCount);
        Assert.NotNull(advanced.NextTriggerAt);

        // 第二次到点 → 达到重复上限，等待行终结
        // 计划时间与首轮错开，避免生成相同的业务主键（源端业务键含计划时间，秒级精度）
        advanced.NextTriggerAt = DateTime.UtcNow.AddMinutes(-3);
        Assert.True(await repository.UpdateEventWaitAsync(advanced, default));
        Assert.Equal(1, await scanner.Handle(new ScanEventTimersCommand(50), default));

        var dead = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Dead, dead!.Status);
        Assert.Null(dead.NextTriggerAt);
        Assert.Equal(2, dead.RepeatCount);
    }

    [Fact]
    public async Task 定时启动_手动补发新建实例但不推进等待行()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();
        var trigger = scope.ServiceProvider
            .GetRequiredService<Mediator.ICommandHandler<TriggerTimerStartCommand, long>>();

        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(3, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));
        var wait = Assert.Single(await fsql.Select<FlowEventWait>()
            .Where(a => a.DefinitionId == 3 && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 补发使用登录用户作为发起人，业务主键由调用方指定
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await trigger.Handle(new TriggerTimerStartCommand(new FlowTimerTriggerBo
        {
            WaitId = wait.Id,
            BusinessId = "manual-1"
        }), default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal("manual-1", instance!.BusinessId);
        Assert.Equal("approve", instance.NodeCode);
        await SingleTaskAsync(fsql, instanceId, "approve");

        // 源端语义：补发不读写等待记录，下次定时触发时间不变
        var unchanged = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, unchanged!.Status);
        Assert.Equal(0, unchanged.RepeatCount);
        Assert.Equal(wait.NextTriggerAt, unchanged.NextTriggerAt);
    }

    [Fact]
    public async Task 定时启动_下架定义应取消等待行()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();
        var unPublish = scope.ServiceProvider.GetRequiredService<IMediator>();

        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(3, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));
        var wait = Assert.Single(await fsql.Select<FlowEventWait>()
            .Where(a => a.DefinitionId == 3 && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        Assert.True(await unPublish.Send(new UnPublishFlowDefinitionCommand(3, "1"), default));
        var cancelled = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Cancelled, cancelled!.Status);
        Assert.Null(cancelled.NextTriggerAt);
    }

    [Fact]
    public async Task 事件等待_已死记录复活后重新排期()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();
        var revive = scope.ServiceProvider
            .GetRequiredService<Mediator.ICommandHandler<ReviveEventWaitCommand, bool>>();

        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(3, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));
        var wait = Assert.Single(await fsql.Select<FlowEventWait>()
            .Where(a => a.DefinitionId == 3 && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        wait.Status = WorkflowEventWaitStatus.Dead;
        wait.NextTriggerAt = null;
        wait.LastError = "历史失败";
        Assert.True(await repository.UpdateEventWaitAsync(wait, default));

        Assert.True(await revive.Handle(new ReviveEventWaitCommand(wait.Id), default));
        var revived = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, revived!.Status);
        Assert.Null(revived.LastError);
        Assert.NotNull(revived.NextTriggerAt);
        Assert.True(revived.NextTriggerAt > DateTime.UtcNow);

        // 非 DEAD 状态不允许复活
        await Assert.ThrowsAsync<DomainException>(async () =>
            await revive.Handle(new ReviveEventWaitCommand(wait.Id), default));
    }

    [Fact]
    public async Task 事件等待查询_默认只查定时类并回填名称与状态文案()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var listHandler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowEventWaitListQuery, PageResult<FlowEventWaitVo>>>();
        var summaryHandler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowEventWaitSummaryQuery, IReadOnlyDictionary<string, long>>>();
        var detailHandler = scope.ServiceProvider
            .GetRequiredService<Mediator.IQueryHandler<GetFlowEventWaitDetailQuery, FlowEventWaitVo?>>();

        // 业务 id 由挂载实例回填：事件等待行只存 instance_id，列表必须补齐 business_id
        await fsql.Insert(new FlowInstance
        {
            Id = 987654321,
            DefinitionId = 3,
            BusinessId = "LEAVE-987654321",
            NodeType = WorkflowNodeType.Between,
            NodeCode = "start",
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            CreateBy = 7
        }).ExecuteAffrowsAsync();

        var timerWait = new FlowEventWait
        {
            DefinitionId = 3,
            InstanceId = 987654321,
            NodeCode = "start",
            EventType = WorkflowEventType.TimerStart,
            TriggerType = WorkflowEventTriggerType.Fixed,
            TriggerInterval = "R2/PT1M",
            NextTriggerAt = DateTime.UtcNow.AddMinutes(5),
            Status = WorkflowEventWaitStatus.Waiting,
            CreateTime = DateTime.UtcNow
        };
        await repository.AddEventWaitAsync(timerWait, default);
        await repository.AddEventWaitAsync(new FlowEventWait
        {
            DefinitionId = 2,
            InstanceId = 999999,
            NodeCode = "timer",
            EventType = WorkflowEventType.MessageCatch,
            EventName = "leave.approved",
            Status = WorkflowEventWaitStatus.Waiting,
            CreateTime = DateTime.UtcNow
        }, default);

        // 默认 timerOnly：只返回定时类事件
        var page = await listHandler.Handle(new GetFlowEventWaitListQuery(
            new MudAdmin.Api.Contracts.Querying.PageQuery { PageNum = 1, PageSize = 10 },
            new FlowEventWaitBo()), default);
        var row = Assert.Single(page.Rows);
        Assert.Equal(timerWait.Id, row.Id);
        Assert.Equal("定时启动", row.EventTypeName);
        Assert.Equal("待触发", row.StatusName);
        Assert.Equal("定时启动流程", row.FlowName);
        Assert.Equal("LEAVE-987654321", row.BusinessId);

        // 显式放开消息类事件后可查到消息等待行
        var all = await listHandler.Handle(new GetFlowEventWaitListQuery(
            new MudAdmin.Api.Contracts.Querying.PageQuery { PageNum = 1, PageSize = 10 },
            new FlowEventWaitBo { TimerOnly = false }), default);
        Assert.Contains(all.Rows, item => item.EventType == WorkflowEventType.MessageCatch);

        // 状态统计：至少 1 条待触发
        var summary = await summaryHandler.Handle(new GetFlowEventWaitSummaryQuery(new FlowEventWaitBo()), default);
        Assert.Equal(1, summary["waiting"]);
        Assert.Equal(0, summary["dead"]);

        var detail = await detailHandler.Handle(new GetFlowEventWaitDetailQuery(timerWait.Id), default);
        Assert.NotNull(detail);
        Assert.Equal("定时启动流程", detail!.FlowName);
        Assert.Equal("定时启动", detail.EventTypeName);
    }

    [Fact]
    public async Task 删除已结束实例_运行中实例不受影响()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var handler = scope.ServiceProvider
            .GetRequiredService<Mediator.ICommandHandler<DeleteHistoryFlowInstancesCommand, bool>>();

        _currentUser.LoginUser = User(Initiator);
        var runningId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timer", BusinessId = "9101"
        }, default);

        // 运行中实例不属于「历史实例」，删除请求应返回 false 且实例保留
        Assert.False(await handler.Handle(new DeleteHistoryFlowInstancesCommand([runningId]), default));
        Assert.NotNull(await InstanceAsync(fsql, runningId));
    }

    [Fact]
    public async Task 消息启动_发布生成订阅行且按事件名投递创建实例()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();
        var deliver = scope.ServiceProvider
            .GetRequiredService<Mediator.ICommandHandler<DeliverEventMessageCommand, int>>();

        // 发布 → 开始节点 MESSAGE_START 生成常驻订阅行（无实例、无排期时间）
        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(4, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));
        var wait = Assert.Single(await fsql.Select<FlowEventWait>()
            .Where(a => a.DefinitionId == 4 && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(WorkflowEventType.MessageStart, wait.EventType);
        Assert.Equal("leave.submitted", wait.EventName);
        Assert.Equal("start", wait.NodeCode);
        Assert.Null(wait.InstanceId);
        Assert.Null(wait.NextTriggerAt);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, wait.Status);

        // 按事件名投递（不指定实例/业务主键）→ 新建实例，申请节点自动通过
        _currentUser.LoginUser = User(Initiator);
        var fired = await deliver.Handle(new DeliverEventMessageCommand("leave.submitted",
            new FlowEventMessageBo { Payload = "{\"leaveId\":1}" }), default);
        Assert.Equal(1, fired);

        var instance = await fsql.Select<FlowInstance>()
            .Where(a => a.DefinitionId == 4 && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync();
        Assert.NotNull(instance);
        Assert.StartsWith($"M{wait.Id}_", instance!.BusinessId);
        Assert.Equal(WorkflowStatus.Waiting, instance.FlowStatus);
        Assert.Equal("approve", instance.NodeCode);
        Assert.Equal(Initiator, instance.CreateBy);

        var applyHis = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal("apply", applyHis.NodeCode);
        Assert.Equal(WorkflowTaskStatus.AutoPass, applyHis.FlowStatus);
        Assert.Equal("system", applyHis.Approver);

        var approveTask = await SingleTaskAsync(fsql, instance.Id, "approve");
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == approveTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([107], users.Select(user => user.UserId));

        // 订阅行常驻：已触发 1 次仍待触发，载荷留档
        var afterFirst = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, afterFirst!.Status);
        Assert.Equal(1, afterFirst.RepeatCount);
        Assert.Equal("{\"leaveId\":1}", afterFirst.Payload);
        Assert.Null(afterFirst.NextTriggerAt);

        // 同一事件再次投递并指定业务主键 → 再建一个实例（同事件可反复起流程）
        Assert.Equal(1, await deliver.Handle(new DeliverEventMessageCommand("leave.submitted",
            new FlowEventMessageBo { BusinessId = "msg-2" }), default));
        var second = await fsql.Select<FlowInstance>()
            .Where(a => a.BusinessId == "msg-2" && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync();
        Assert.Equal("approve", second!.NodeCode);
        await SingleTaskAsync(fsql, second.Id, "approve");
    }

    [Fact]
    public async Task 消息启动_手动补发不推进订阅行()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();
        var trigger = scope.ServiceProvider
            .GetRequiredService<Mediator.ICommandHandler<TriggerTimerStartCommand, long>>();

        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(4, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));
        var wait = Assert.Single(await fsql.Select<FlowEventWait>()
            .Where(a => a.DefinitionId == 4 && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await trigger.Handle(new TriggerTimerStartCommand(new FlowTimerTriggerBo
        {
            WaitId = wait.Id,
            BusinessId = "msg-manual"
        }), default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal("msg-manual", instance!.BusinessId);
        Assert.Equal("approve", instance.NodeCode);
        await SingleTaskAsync(fsql, instanceId, "approve");

        // 补发不读写订阅行：触发次数与状态保持原样
        var unchanged = await repository.GetEventWaitAsync(wait.Id, default);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, unchanged!.Status);
        Assert.Equal(0, unchanged.RepeatCount);
        Assert.Null(unchanged.NextTriggerAt);
    }

    [Fact]
    public async Task 边界事件_定时边界触发应中断附属待办并走边界分支()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();

        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(5, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_boundary", BusinessId = "9201"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);
        var reviewTask = await SingleTaskAsync(fsql, instanceId, "review");

        // 进入 review 时按 attached_to_node_code 生成定时/消息两条边界等待行
        var waits = await repository.GetEventWaitsByInstanceAsync(instanceId, default);
        Assert.Equal(2, waits.Count);
        var timerWait = Assert.Single(waits, wait => wait.EventType == WorkflowEventType.TimerBoundary);
        Assert.Equal("timer_bd", timerWait.NodeCode);
        Assert.Equal(reviewTask.Id, timerWait.AttachedTaskId);
        Assert.NotNull(timerWait.NextTriggerAt);
        var msgWait = Assert.Single(waits, wait => wait.EventType == WorkflowEventType.MessageBoundary);
        Assert.Equal("review.cancelled", msgWait.EventName);
        Assert.Equal(reviewTask.Id, msgWait.AttachedTaskId);

        // 定时到点 → 中断 review 待办，按边界节点跳到 escalate
        timerWait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateEventWaitAsync(timerWait, default));
        var scanner = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();
        Assert.Equal(1, await scanner.Handle(new ScanEventTimersCommand(50), default));

        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "review"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        var escalateTask = await SingleTaskAsync(fsql, instanceId, "escalate");
        var escalateUsers = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == escalateTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([109], escalateUsers.Select(user => user.UserId));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Waiting, instance!.FlowStatus);
        Assert.Equal("escalate", instance.NodeCode);

        var reviewHis = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == reviewTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(WorkflowTaskStatus.AutoPass, reviewHis.FlowStatus);
        Assert.Equal("system", reviewHis.Approver);
        Assert.Equal("escalate", reviewHis.TargetNodeCode);

        // 已触发的定时边界终结；同任务上的消息边界随待办关闭一并取消
        Assert.Equal(WorkflowEventWaitStatus.Dead,
            (await repository.GetEventWaitAsync(timerWait.Id, default))!.Status);
        Assert.Equal(WorkflowEventWaitStatus.Cancelled,
            (await repository.GetEventWaitAsync(msgWait.Id, default))!.Status);
    }

    [Fact]
    public async Task 边界事件_消息边界触发应中断附属待办并结束流程()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();
        var deliver = scope.ServiceProvider
            .GetRequiredService<Mediator.ICommandHandler<DeliverEventMessageCommand, int>>();

        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(5, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_boundary", BusinessId = "9202"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var reviewTask = await SingleTaskAsync(fsql, instanceId, "review");

        // 按实例投递消息 → 消息边界中断 review，边界节点直连结束节点
        Assert.Equal(1, await deliver.Handle(new DeliverEventMessageCommand("review.cancelled",
            new FlowEventMessageBo { InstanceId = instanceId }), default));

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
        Assert.Equal("end", instance.NodeCode);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        var reviewHis = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == reviewTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal("end", reviewHis.TargetNodeCode);

        var waits = await repository.GetEventWaitsByInstanceAsync(instanceId, default);
        var timerWait = Assert.Single(waits, wait => wait.EventType == WorkflowEventType.TimerBoundary);
        Assert.Equal(WorkflowEventWaitStatus.Cancelled, timerWait.Status);
        var msgWait = Assert.Single(waits, wait => wait.EventType == WorkflowEventType.MessageBoundary
                                                        && wait.Status == WorkflowEventWaitStatus.Dead);
        Assert.Equal(instanceId, msgWait.InstanceId);
    }

    [Fact]
    public async Task 边界事件_附属待办正常办结后边界等待行应取消()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var publish = scope.ServiceProvider.GetRequiredService<IMediator>();

        Assert.True(await publish.Send(new PublishFlowDefinitionCommand(5, new PublishFlowDefinitionBo { ExpectedRevision = "0" }), default));

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_boundary", BusinessId = "9203"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var reviewTask = await SingleTaskAsync(fsql, instanceId, "review");

        // 正常通过 review → 边界等待行取消，不走 escalate
        _currentUser.LoginUser = User(108);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = reviewTask.Id, SkipType = WorkflowSkipType.Pass, Message = "同意"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "escalate"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        var waits = await repository.GetEventWaitsByInstanceAsync(instanceId, default);
        Assert.Equal(2, waits.Count);
        Assert.All(waits, wait => Assert.Equal(WorkflowEventWaitStatus.Cancelled, wait.Status));
    }

    [Fact]
    public async Task Spel办理人_部门负责人规则应落到负责人()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();

        _currentUser.LoginUser = User(Initiator);
        _currentUser.LoginUser!.DeptId = SpelDeptId;

        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_spel", BusinessId = "9401"
        }, default);

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        Assert.Contains(await repository.GetTaskUsersAsync([applyTask.Id], default),
            user => user.UserId == Initiator);

        // 办理人取自 #{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var leaderTask = await SingleTaskAsync(fsql, instanceId, "leader");
        var approver = Assert.Single(await repository.GetTaskUsersAsync([leaderTask.Id], default));
        Assert.Equal(SpelLeader, approver.UserId);
    }

    [Fact]
    public async Task 表单_已发布列表与内容读写()
    {
        using var scope = _provider!.CreateScope();
        var published = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetPublishedFlowFormQuery, IReadOnlyList<FlowFormVo>>>();
        var detail = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowFormQuery, FlowFormVo?>>();
        var save = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<SaveFormContentCommand, object?>>();

        var forms = await published.Handle(new GetPublishedFlowFormQuery(), default);
        Assert.Equal([1L, 3L], forms.Select(form => form.Id));
        Assert.Contains("\"field\":\"reason\"", (await detail.Handle(new GetFlowFormQuery(1), default))!.FormContent);

        // 草稿表单可保存内容
        const string draftRule = "{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":[{\"type\":\"input\",\"field\":\"remark\",\"title\":\"备注\"}],\"option\":{}}";
        await save.Handle(new SaveFormContentCommand(new FlowFormContentBo
        {
            Id = 2, FormContent = draftRule
        }), default);
        Assert.Equal(draftRule, (await detail.Handle(new GetFlowFormQuery(2), default))!.FormContent);

        // 已发布表单拒绝改内容（源 FORM_ALREADY_PUBLISH 语义）
        var ex = await Assert.ThrowsAsync<DomainException>(() => save.Handle(
            new SaveFormContentCommand(new FlowFormContentBo { Id = 1, FormContent = draftRule }), default).AsTask());
        Assert.Contains("已发布", ex.Message);
    }

    [Fact]
    public async Task 表单执行_加载办理与已办回显()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var load = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetTaskFormQuery, FlowExecuteVo>>();
        var hisLoad = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetHisTaskFormQuery, FlowExecuteVo>>();
        var handle = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ExecuteFlowFormCommand, object?>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await StartFormFlowAsync(engine, fsql, "9501");

        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        var applyForm = await load.Handle(new GetTaskFormQuery(applyTask.Id), default);
        Assert.Equal(1L, applyForm.Form!.Id);
        // 发起时已落空表单投影：待办可加载表单，但尚无字段值
        Assert.Empty(Assert.IsType<JsonElement>(applyForm.Data).EnumerateObject());

        // 表单办理：formData 写入流程变量，流程流转到 approve
        await handle.Handle(new ExecuteFlowFormCommand(applyTask.Id, WorkflowSkipType.Pass, "提交", null,
            new FlowExecuteHandleBo { FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 1 } }), default);

        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");
        _currentUser.LoginUser = User(SpelLeader);
        var approveForm = await load.Handle(new GetTaskFormQuery(approveTask.Id), default);
        Assert.Equal(1L, approveForm.Form!.Id);
        var data = Assert.IsType<JsonElement>(approveForm.Data);
        Assert.Equal("事假", data.GetProperty("reason").GetString());

        // 已办回显：表单身取办理节点配置，数据取历史任务变量
        _currentUser.LoginUser = User(Initiator);
        var hisTask = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        var hisForm = await hisLoad.Handle(new GetHisTaskFormQuery(hisTask.Id), default);
        Assert.Equal(1L, hisForm.Form!.Id);
        var hisData = Assert.IsType<JsonElement>(hisForm.Data);
        Assert.Equal("事假", hisData.GetProperty("reason").GetString());

        // 实例只读：发起人可查看，字段权限取当前节点
        var instanceForm = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetInstanceFormQuery, FlowExecuteVo>>();
        var instanceView = await instanceForm.Handle(new GetInstanceFormQuery(instanceId), default);
        Assert.Equal(1L, instanceView.Form!.Id);
        Assert.NotNull(instanceView.Data);

        // 非参与人拒绝查看
        _currentUser.LoginUser = User(999999);
        await Assert.ThrowsAsync<DomainException>(() =>
            instanceForm.Handle(new GetInstanceFormQuery(instanceId), default).AsTask());

        // 在线表单节点不允许走 completeTask（否则绕过字段权限服务端兜底）
        _currentUser.LoginUser = User(Initiator);
        var complete = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<CompleteFlowTaskCommand, bool>>();
        var guard = await Assert.ThrowsAsync<DomainException>(() => complete.Handle(new CompleteFlowTaskCommand(
            new FlowCompleteBo { TaskId = approveTask.Id, SkipType = WorkflowSkipType.Pass }), default).AsTask());
        Assert.Contains("在线表单", guard.Message);

        // 办理后单据投影与实例变量 formData 同源（PASS/REJECT 同链路都写）
        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == instanceId).ToListAsync());
        Assert.Equal(1L, projection.FormId);
        Assert.Equal(11L, projection.FormVersionId);
        Assert.Equal("9501", projection.BusinessId);
        using var projected = JsonDocument.Parse(projection.Data!);
        Assert.Equal("事假", projected.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task 表单执行_后续节点切换在线表单应拒绝且不产生待办()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await StartFormFlowAsync(engine, fsql, "9502");
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        // 模拟绕过保存校验或在途定义被改写，运行期仍必须阻止单据串到另一张表单
        await fsql.Update<FlowNode>().Where(a => a.Id == 142)
            .Set(a => a.FormBinding,
                WorkflowFormBinding.Online(3, 13).ToStorageJson())
            .ExecuteAffrowsAsync();

        var error = await Assert.ThrowsAsync<DomainException>(() => engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default));

        Assert.Contains("不能切换在线表单", error.Message);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && a.NodeCode == "approve")
            .ToListAsync());
    }

    [Fact]
    public async Task 在线表单发起_业务单号为表单编码加雪花并落单据投影()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var start = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>>();

        _currentUser.LoginUser = User(Initiator);
        var result = await InTransactionAsync(scope.ServiceProvider,
            () => start.Handle(new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = 7,
                BusinessTitle = "请假申请",
                FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
            }), default).AsTask());

        var instance = await InstanceAsync(fsql, result.ProcessInstanceId);
        Assert.Matches("^f_demo-\\d+$", instance!.BusinessId);

        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).ToListAsync());
        Assert.Equal(1L, projection.FormId);
        Assert.Equal(11L, projection.FormVersionId);
        Assert.Equal(7L, projection.DefinitionId);
        Assert.Equal("请假申请", projection.BusinessTitle);
        Assert.Equal(instance.BusinessId, projection.BusinessId);
        using var projected = JsonDocument.Parse(projection.Data!);
        Assert.Equal("事假", projected.RootElement.GetProperty("reason").GetString());
        Assert.Equal(2, projected.RootElement.GetProperty("days").GetDecimal());
        // 公式字段由服务端按 days 重算（客户端未提交也能落值）
        Assert.Equal(4, projected.RootElement.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task 在线表单发起_服务端按公式覆盖客户端值()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var start = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>>();

        _currentUser.LoginUser = User(Initiator);
        var result = await InTransactionAsync(scope.ServiceProvider,
            () => start.Handle(new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = 7,
                BusinessTitle = "请假申请",
                FormData = new Dictionary<string, object?>
                {
                    ["reason"] = "事假", ["days"] = 3, ["total"] = 999
                }
            }), default).AsTask());

        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).ToListAsync());
        using var projected = JsonDocument.Parse(projection.Data!);
        Assert.Equal(6, projected.RootElement.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task 在线表单办理失败_单据投影保持原值()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var start = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>>();
        var handle = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ExecuteFlowFormCommand, object?>>();

        _currentUser.LoginUser = User(Initiator);
        var result = await InTransactionAsync(scope.ServiceProvider,
            () => start.Handle(new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = 7,
                BusinessTitle = "请假申请",
                FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
            }), default).AsTask());

        // 发起返回的是真实待办（approve，办理人 106）；切换为实际办理人验证越权字段被引擎拒绝并回滚
        _currentUser.LoginUser = User(SpelLeader);
        // 跳转到白名单外节点：引擎在办理链内抛错，事务回滚（投影不被覆盖）
        await Assert.ThrowsAsync<DomainException>(() => handle.Handle(new ExecuteFlowFormCommand(
            result.TaskId!.Value, WorkflowSkipType.Pass, "提交", "ghost",
            new FlowExecuteHandleBo { FormData = new Dictionary<string, object?> { ["reason"] = "篡改" } }), default).AsTask());

        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).ToListAsync());
        using var projected = JsonDocument.Parse(projection.Data!);
        Assert.Equal("事假", projected.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task 在线表单会签_首签未达阈值也应固化变量与单据标题()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        const long definitionId = 30_002;
        var binding = WorkflowFormBinding.Online(1, 11).ToStorageJson();
        fsql.Insert(new FlowDefinition
        {
            Id = definitionId,
            FlowCode = "demo_form_countersign",
            FlowName = "表单会签流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowNode>
        {
            new() { Id = 30_021, DefinitionId = definitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 30_022, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}", FormBinding = binding },
            new() { Id = 30_023, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "countersign", NodeName = "会签", PermissionFlag = $"{CounterSign1},{CounterSign2}", NodeRatio = "100", FormBinding = binding },
            new() { Id = 30_024, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowSkip>
        {
            new() { Id = 30_031, DefinitionId = definitionId, NowNodeCode = "start", NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 30_032, DefinitionId = definitionId, NowNodeCode = "apply", NextNodeCode = "countersign", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 30_033, DefinitionId = definitionId, NowNodeCode = "countersign", NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        _currentUser.LoginUser = User(Initiator);
        var start = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>>();
        var result = await InTransactionAsync(scope.ServiceProvider,
            () => start.Handle(new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = definitionId,
                BusinessTitle = "会签表单标题",
                FormData = new Dictionary<string, object?> { ["reason"] = "事假", ["days"] = 2 }
            }), default).AsTask());
        var task = await SingleTaskAsync(fsql, result.ProcessInstanceId, "countersign");

        _currentUser.LoginUser = User(CounterSign1);
        var handle = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ExecuteFlowFormCommand, object?>>();
        await handle.Handle(new ExecuteFlowFormCommand(task.Id, WorkflowSkipType.Pass, "首签同意", null,
            new FlowExecuteHandleBo
            {
                FormData = new Dictionary<string, object?>
                {
                    ["reason"] = "补充材料已核对",
                    ["days"] = 3
                }
            }), default);

        var projection = Assert.Single(await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == result.ProcessInstanceId).ToListAsync());
        Assert.Equal("会签表单标题", projection.BusinessTitle);
        using var data = JsonDocument.Parse(projection.Data!);
        Assert.Equal("补充材料已核对", data.RootElement.GetProperty("reason").GetString());
        Assert.Equal(3L, data.RootElement.GetProperty("days").GetInt64());
        // 会签中间签：首签提交的 formData 必须写回实例变量，供后续签次与条件表达式复用
        var persisted = Assert.IsType<JsonElement>(WorkflowVariables.ToMap(
            (await InstanceAsync(fsql, result.ProcessInstanceId))!.Variable)[WorkflowVariables.FormData]);
        Assert.Equal("补充材料已核对", persisted.GetProperty("reason").GetString());
        Assert.Equal(3L, persisted.GetProperty("days").GetInt64());
    }

    [Fact]
    public async Task 超时自动审批_到点系统通过并结束()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();
        var scan = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<ScanEventTimersCommand, int>>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timeout", BusinessId = "9601"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");
        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default),
            item => item.EventType == WorkflowEventType.TimerTask);
        Assert.Equal(approveTask.Id, wait.AttachedTaskId);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, wait.Status);

        // 提前到已到期，交给定时扫描（生产由 JobWorker 的 workflowEventTimer 周期扫描）
        wait.NextTriggerAt = DateTime.UtcNow.AddMinutes(-1);
        await repository.UpdateEventWaitAsync(wait, default);
        Assert.True(await scan.Handle(new ScanEventTimersCommand(50), default) >= 1);

        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
        var his = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == approveTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
        Assert.Equal(WorkflowTaskStatus.AutoPass, his.FlowStatus);
        Assert.Equal("system", his.Approver);
        Assert.Equal(WorkflowEventWaitStatus.Dead,
            (await repository.GetEventWaitAsync(wait.Id, default))!.Status);
    }

    [Fact]
    public async Task 超时等待_人工办理后应取消()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var repository = scope.ServiceProvider.GetRequiredService<IFlowEngineRepository>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_timeout", BusinessId = "9602"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);

        var approveTask = await SingleTaskAsync(fsql, instanceId, "approve");
        _currentUser.LoginUser = User(SpelLeader);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = approveTask.Id, SkipType = WorkflowSkipType.Pass, Message = "同意"
        }, default);

        var wait = Assert.Single(await repository.GetEventWaitsByInstanceAsync(instanceId, default),
            item => item.EventType == WorkflowEventType.TimerTask);
        Assert.Equal(WorkflowEventWaitStatus.Cancelled, wait.Status);
        Assert.Null(wait.NextTriggerAt);
        Assert.Equal(WorkflowStatus.Finish, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
    }

    [Fact]
    public async Task 发起命令_应返回实例与申请待办()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var start = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<StartFlowCommand, FlowStartVo>>();

        _currentUser.LoginUser = User(Initiator);
        var result = await start.Handle(new StartFlowCommand(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9701",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }), default);

        Assert.True(result.ProcessInstanceId > 0);
        var applyTask = await SingleTaskAsync(fsql, result.ProcessInstanceId, "apply");
        Assert.Equal(applyTask.Id, result.TaskId);
    }

    [Fact]
    public async Task 办理_指定办理人抄送与附件均生效()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var copyPage = scope.ServiceProvider.GetRequiredService<
            Mediator.IQueryHandler<GetFlowTaskCopyPageQuery, PageResult<FlowTaskVo>>>();

        const long nextApprover = 220;
        const long copyUser = 221;
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9702",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass,
            Message = "提交",
            FileId = "file-9702",
            AssigneeMap = new Dictionary<string, string> { ["short"] = nextApprover.ToString(CultureInfo.InvariantCulture) },
            FlowCopyList = [new FlowCopyUserBo { UserId = copyUser.ToString(CultureInfo.InvariantCulture), NickName = "抄送人" }],
            MessageType = [WorkflowConstants.MessageTypeSystem]
        }, default);

        // 弹窗指定下一节点办理人：写入待办办理人，变量按源 setPopAssigneeMap 一次性消费
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        var shortUsers = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == shortTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([nextApprover], shortUsers.Select(user => user.UserId));

        // 附件写入历史任务 ext；一次性的抄送/通知配置不残留在实例变量里
        var hisTask = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(), item => item.FlowStatus == WorkflowTaskStatus.Pass);
        Assert.Equal("file-9702", hisTask.Ext);
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Null(WorkflowVariables.ReadString(instance!.Variable, "pass:short"));
        Assert.Null(WorkflowVariables.ReadString(instance.Variable, WorkflowVariables.MessageType));

        // 指定了站内信：给新待办办理人落一条待办提醒，跳转我的待办
        var nextApproverText = nextApprover.ToString(CultureInfo.InvariantCulture);
        var notices = await fsql.Select<SysMessage>()
            .Where(a => a.SendUserIds == nextApproverText)
            .ToListAsync();
        var notice = Assert.Single(notices);
        Assert.Equal(WorkflowConstants.TaskWaitingPath, notice.Path);
        Assert.Contains("请假流程", notice.Message);

        // 抄送进入“我的抄送”，且只有本次新增的抄送人可见
        _currentUser.LoginUser = User(copyUser);
        var copyResult = await copyPage.Handle(new GetFlowTaskCopyPageQuery(
            new PageQuery { PageNum = 1, PageSize = 10 }, new FlowTaskBo()), default);
        var row = Assert.Single(copyResult.Rows);
        Assert.Equal(instanceId, row.InstanceId);
        Assert.Equal("1", row.Version);
        Assert.Null(row.TaskVersion);

        _currentUser.LoginUser = User(Initiator);
        var otherResult = await copyPage.Handle(new GetFlowTaskCopyPageQuery(
            new PageQuery { PageNum = 1, PageSize = 10 }, new FlowTaskBo()), default);
        Assert.Empty(otherResult.Rows);
    }

    [Fact]
    public async Task 任务操作命令_按路由操作类型转办()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var operation = scope.ServiceProvider.GetRequiredService<
            Mediator.ICommandHandler<FlowTaskOperationCommand, bool>>();

        const long newHandler = 230;
        await SeedUserAsync(fsql, newHandler, SpelDeptId);
        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9703",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");

        // 前端把操作类型放在路由段（/workflow/task/taskOperation/transferTask）
        Assert.True(await operation.Handle(new FlowTaskOperationCommand("transferTask",
            new FlowTaskOperationBo { TaskId = applyTask.Id, UserId = newHandler.ToString(CultureInfo.InvariantCulture), Message = "转办" }),
            default));

        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == applyTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([newHandler], users.Select(user => user.UserId));

        // 未知操作类型直接拒绝，避免静默不生效
        await Assert.ThrowsAsync<DomainException>(async () => await operation.Handle(
            new FlowTaskOperationCommand("unknownTask", new FlowTaskOperationBo { TaskId = applyTask.Id }),
            default));
    }

    // 拿回（源 TaskServiceImpl.revoke）

    private static async Task<FlowHisTask> SinglePassHisAsync(IFreeSql fsql, long taskId)
        => Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == taskId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(), item => item.FlowStatus == WorkflowTaskStatus.Pass);

    [Fact]
    public async Task 拿回应失效后续待办并回到原节点()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9801",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass,
            Message = "提交"
        }, default);

        var applyHis = await SinglePassHisAsync(fsql, applyTask.Id);
        Assert.True(await engine.TakeBackAsync(applyHis.Id, "填错了重新提交", default));

        // 实例回到申请人节点；后续待办失效并以 take_back 留痕
        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal("apply", instance!.NodeCode);
        Assert.Equal(WorkflowStatus.Waiting, instance.FlowStatus);

        var invalidated = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instanceId && a.FlowStatus == WorkflowTaskStatus.TakeBack)
            .ToListAsync();
        Assert.Single(invalidated);
        Assert.Equal("short", invalidated[0].NodeCode);

        // 原节点重建待办，办理人还原为原办理人
        var restored = await SingleTaskAsync(fsql, instanceId, "apply");
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == restored.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([Initiator], users.Select(user => user.UserId));

        var repeated = await Assert.ThrowsAsync<DomainException>(() =>
            engine.TakeBackAsync(applyHis.Id, "重复拿回", default));
        Assert.Contains("后续任务已办理", repeated.Message);
        Assert.Single(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 拿回后的待办可以正常再次办理
        Assert.True(await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = restored.Id,
            SkipType = WorkflowSkipType.Pass,
            Message = "重新提交"
        }, default));
        Assert.NotNull(await SingleTaskAsync(fsql, instanceId, "short"));
    }

    [Fact]
    public async Task 拿回应恢复会签完整办理人集合()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        const long definitionId = 30_001;
        fsql.Insert(new FlowDefinition
        {
            Id = definitionId,
            FlowCode = "demo_takeback_countersign",
            FlowName = "会签拿回流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowNode>
        {
            new() { Id = 30_011, DefinitionId = definitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 30_012, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", PermissionFlag = "${initiator}" },
            new() { Id = 30_013, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "countersign", NodeName = "会签", PermissionFlag = $"{CounterSign1},{CounterSign2}", NodeRatio = "100" },
            new() { Id = 30_014, DefinitionId = definitionId, NodeType = WorkflowNodeType.Between, NodeCode = "final", NodeName = "终审", PermissionFlag = SpelLeader.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 30_015, DefinitionId = definitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowSkip>
        {
            new() { Id = 30_021, DefinitionId = definitionId, NowNodeCode = "start", NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 30_022, DefinitionId = definitionId, NowNodeCode = "apply", NextNodeCode = "countersign", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 30_023, DefinitionId = definitionId, NowNodeCode = "countersign", NextNodeCode = "final", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 30_024, DefinitionId = definitionId, NowNodeCode = "final", NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            DefinitionId = definitionId,
            BusinessId = "9805"
        }, default);
        var apply = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo { TaskId = apply.Id, SkipType = WorkflowSkipType.Pass }, default);
        var countersign = await SingleTaskAsync(fsql, instanceId, "countersign");
        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo { TaskId = countersign.Id, SkipType = WorkflowSkipType.Pass }, default);
        await SingleTaskAsync(fsql, instanceId, "countersign");
        _currentUser.LoginUser = User(CounterSign2);
        await engine.CompleteAsync(new FlowCompleteBo { TaskId = countersign.Id, SkipType = WorkflowSkipType.Pass }, default);
        await SingleTaskAsync(fsql, instanceId, "final");

        var passHis = (await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == countersign.Id && a.FlowStatus == WorkflowTaskStatus.Pass)
            .OrderByDescending(a => a.Id)
            .ToListAsync()).First();
        Assert.True(await engine.TakeBackAsync(passHis.Id, "重新会签", default));

        var restored = await SingleTaskAsync(fsql, instanceId, "countersign");
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == restored.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([CounterSign1, CounterSign2], users.Select(user => user.UserId).OrderBy(id => id));
        Assert.Equal($"{CounterSign1},{CounterSign2}", restored.ApproverSnapshot);
        Assert.Null(restored.PendingHandlers);
    }

    [Fact]
    public async Task 后续已办理时拿回应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9802",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);

        // 下一节点已由主管办理 → 覆盖会丢失他人结论，拒绝拿回
        _currentUser.LoginUser = User(ShortApprover);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);

        _currentUser.LoginUser = User(Initiator);
        var applyHis = await SinglePassHisAsync(fsql, applyTask.Id);
        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await engine.TakeBackAsync(applyHis.Id, null, default));
        Assert.Contains("后续任务已办理", ex.Message);
    }

    [Fact]
    public async Task 非原办理人拿回应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9803",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);

        var applyHis = await SinglePassHisAsync(fsql, applyTask.Id);
        _currentUser.LoginUser = User(ShortApprover);

        var ex = await Assert.ThrowsAsync<NotPermissionException>(async () =>
            await engine.TakeBackAsync(applyHis.Id, null, default));
        Assert.Contains("只有原办理人", ex.Message);
    }

    [Fact]
    public async Task 退回记录不支持拿回()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_leave",
            BusinessId = "9804",
            Variables = new Dictionary<string, object?> { ["leaveDays"] = 1 }
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id,
            SkipType = WorkflowSkipType.Pass
        }, default);

        _currentUser.LoginUser = User(ShortApprover);
        var shortTask = await SingleTaskAsync(fsql, instanceId, "short");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = shortTask.Id,
            SkipType = WorkflowSkipType.Reject,
            TargetNodeCode = "apply",
            Message = "退回"
        }, default);

        var backHis = Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == shortTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(), item => item.FlowStatus == WorkflowTaskStatus.Back);

        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await engine.TakeBackAsync(backHis.Id, null, default));
        Assert.Contains("仅已通过的办理记录", ex.Message);
    }

    [Fact]
    public async Task 顺签_按配置顺序依次放行且不可越位办理()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sequence",
            BusinessId = "9901"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass, Message = "提交"
        }, default);

        // 首签待办只落在第一位办理人名下，其余进 pending_handlers 队列
        var seqTask = await SingleTaskAsync(fsql, instanceId, "seq");
        Assert.Equal($"{CounterSign2},{ParallelApprover}", seqTask.PendingHandlers);
        var firstUsers = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == seqTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync();
        Assert.Equal([CounterSign1], firstUsers.Select(user => user.UserId));

        // 越位办理被拒（后位办理人尚无待办权限）：403，不是 500
        _currentUser.LoginUser = User(CounterSign2);
        await Assert.ThrowsAsync<NotPermissionException>(async () => await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = seqTask.Id, SkipType = WorkflowSkipType.Pass
        }, default));

        // 第一位通过：任务保留，队列推进到第二位
        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = seqTask.Id, SkipType = WorkflowSkipType.Pass, Message = "顺签一",
            Variables = new Dictionary<string, object?> { ["sequenceNote"] = "首签意见已保存" }
        }, default);
        seqTask = await SingleTaskAsync(fsql, instanceId, "seq");
        Assert.Equal("首签意见已保存", WorkflowVariables.ReadString(
            (await InstanceAsync(fsql, instanceId))!.Variable, "sequenceNote"));
        Assert.Equal(ParallelApprover.ToString(CultureInfo.InvariantCulture), seqTask.PendingHandlers);
        Assert.Equal(WorkflowStatus.Waiting, (await InstanceAsync(fsql, instanceId))!.FlowStatus);
        Assert.Equal([CounterSign2], (await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == seqTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync()).Select(user => user.UserId));
        Assert.Single(await fsql.Select<FlowHisTask>()
            .Where(a => a.TaskId == seqTask.Id && a.CooperateType == "sequence"
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());

        // 第二、三位依次通过 → 最后一位办结后流程结束
        _currentUser.LoginUser = User(CounterSign2);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = seqTask.Id, SkipType = WorkflowSkipType.Pass, Message = "顺签二"
        }, default);
        seqTask = await SingleTaskAsync(fsql, instanceId, "seq");
        Assert.Null(seqTask.PendingHandlers);

        _currentUser.LoginUser = User(ParallelApprover);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = seqTask.Id, SkipType = WorkflowSkipType.Pass, Message = "顺签三"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Finish, instance!.FlowStatus);
        Assert.Equal("end", instance.NodeCode);
        Assert.Empty(await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
    }

    [Fact]
    public async Task 顺签_中途驳回即终止串行链路()
    {
        using var scope = _provider!.CreateScope();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        _currentUser.LoginUser = User(Initiator);
        var instanceId = await engine.StartAsync(new FlowStartBo
        {
            FlowCode = "demo_sequence",
            BusinessId = "9902"
        }, default);
        var applyTask = await SingleTaskAsync(fsql, instanceId, "apply");
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = applyTask.Id, SkipType = WorkflowSkipType.Pass
        }, default);
        var seqTask = await SingleTaskAsync(fsql, instanceId, "seq");

        _currentUser.LoginUser = User(CounterSign1);
        await engine.CompleteAsync(new FlowCompleteBo
        {
            TaskId = seqTask.Id,
            SkipType = WorkflowSkipType.Reject,
            TargetNodeCode = "apply",
            Message = "驳回"
        }, default);

        var instance = await InstanceAsync(fsql, instanceId);
        Assert.Equal(WorkflowStatus.Back, instance!.FlowStatus);
        Assert.Equal("apply", instance.NodeCode);
        // 退回后其余顺签人不再持有待办权限
        Assert.Empty(await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == seqTask.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync());
    }

    /// <summary>办理责任链：三个内置步骤按 Order 升序装配。</summary>
    [Fact]
    public void 办理责任链应按顺序装配()
    {
        using var scope = _provider!.CreateScope();
        var steps = scope.ServiceProvider.GetServices<
            MudAdmin.Modules.Workflow.Application.Completion.IWorkflowCompletionStep>()
            .OrderBy(step => step.Order)
            .ToList();

        Assert.Equal(3, steps.Count);
        Assert.Equal([100, 200, 300], steps.Select(step => step.Order));
        Assert.NotNull(scope.ServiceProvider
            .GetRequiredService<MudAdmin.Modules.Workflow.Application.Completion.WorkflowCompletionChain>());
    }

    private static LoginUser User(long userId) => new() { UserId = userId, Username = $"u{userId}", Nickname = $"用户{userId}" };

    private static async Task SeedUserAsync(IFreeSql fsql, long userId, long deptId,
        string status = SystemConstants.Normal)
    {
        await fsql.Insert(new SysUser
        {
            UserId = userId,
            UserName = $"u{userId}",
            NickName = $"用户{userId}",
            DeptId = deptId,
            Status = status
        }).ExecuteAffrowsAsync();
    }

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

    private sealed class AutoStartListener : IWorkflowGlobalListener
    {
        public Task OnStartAsync(WorkflowListenerContext context, CancellationToken ct)
        {
            if (context.Definition.Id == 3)
            {
                context.Variables["autoStartListened"] = true;
            }
            return Task.CompletedTask;
        }
    }

    /// <summary>可切换登录人的 ICurrentUser 桩（引擎按请求级用户鉴权）</summary>
    private sealed class FakeCurrentUser : ICurrentUser
    {
        public LoginUser? LoginUser { get; set; }
    }
}
