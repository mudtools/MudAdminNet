using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using FreeSql;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Controllers;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Persistence;

using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// P7 触发与连接器回归用例：Webhook 签名/时间窗/幂等收敛、事件观察匹配、定时 CAS 抢占、
/// 失败记录退避重试。与主链路用例共用同一套 Sqlite 夹具。
/// </summary>
public sealed partial class FlowEngineSqliteTests
{
    private const long TriggerDefinitionId = 50;
    private const string WebhookSecret = "mudadmin-webhook-secret";

    /// <summary>触发器专用流程：start → apply → review(105) → end</summary>
    private static void SeedIntegrationDefinitions(IFreeSql raw)
    {
        raw.Insert(new FlowDefinition
        {
            Id = TriggerDefinitionId,
            FlowCode = "demo_trigger",
            FlowName = "触发器发起流程",
            ModelValue = "MIMIC",
            Version = "1",
            IsPublish = WorkflowPublishStatus.Published,
            ActivityStatus = WorkflowActivityStatus.Active
        }).ExecuteAffrows();
        raw.Insert(new List<FlowNode>
        {
            new() { Id = 500, DefinitionId = TriggerDefinitionId, NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始" },
            new() { Id = 501, DefinitionId = TriggerDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "apply", NodeName = "申请人", NodeRatio = "0", PermissionFlag = "${initiator}" },
            new() { Id = 502, DefinitionId = TriggerDefinitionId, NodeType = WorkflowNodeType.Between, NodeCode = "review", NodeName = "集成审批", NodeRatio = "0", PermissionFlag = ShortApprover.ToString(CultureInfo.InvariantCulture) },
            new() { Id = 503, DefinitionId = TriggerDefinitionId, NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束" }
        }).ExecuteAffrows();
        raw.Insert(new List<FlowSkip>
        {
            new() { Id = 510, DefinitionId = TriggerDefinitionId, NowNodeCode = "start", NowNodeType = 0, NextNodeCode = "apply", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 511, DefinitionId = TriggerDefinitionId, NowNodeCode = "apply", NowNodeType = 1, NextNodeCode = "review", NextNodeType = 1, SkipType = WorkflowSkipType.Pass },
            new() { Id = 512, DefinitionId = TriggerDefinitionId, NowNodeCode = "review", NowNodeType = 1, NextNodeCode = "end", NextNodeType = 2, SkipType = WorkflowSkipType.Pass }
        }).ExecuteAffrows();
    }

    private static async Task<FlowTrigger> AddTriggerAsync(IServiceProvider provider, FlowTrigger trigger)
    {
        trigger.CreateBy ??= Initiator;
        if (string.IsNullOrEmpty(trigger.Name))
        {
            trigger.Name = trigger.Code;
        }
        var repository = provider.GetRequiredService<IWorkflowIntegrationRepository>();
        await repository.AddTriggerAsync(trigger);
        return trigger;
    }

    private static Dictionary<string, string?> SignedHeaders(string secret, string body, long? timestamp = null)
    {
        var stamp = (timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ToString(CultureInfo.InvariantCulture);
        var nonce = Guid.NewGuid().ToString("N");
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var signature = Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{stamp}\n{nonce}\n{body}")));
        return new Dictionary<string, string?>
        {
            [WorkflowTriggerDispatcher.SignatureHeader] = signature,
            [WorkflowTriggerDispatcher.TimestampHeader] = stamp,
            [WorkflowTriggerDispatcher.NonceHeader] = nonce
        };
    }

    private static Task<List<FlowTriggerRecord>> RecordsAsync(IFreeSql fsql, long triggerId)
        => fsql.Select<FlowTriggerRecord>().Where(a => a.TriggerId == triggerId).ToListAsync();

    [Fact]
    public async Task 触发器发起_不经过人工发起范围授权()
    {
        using var scope = _provider!.CreateScope();
        var services = scope.ServiceProvider;
        var denied = Substitute.For<IWorkflowStartAuthorizer>();
        denied.EnsureCanStartAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ServiceException("人工发起范围拒绝")));
        var starter = new WorkflowInstanceStarter(
            services.GetRequiredService<IFlowDefinitionRepository>(),
            new WorkflowDefinitionStartGuard(services.GetRequiredService<IFlowDefinitionRepository>()),
            services.GetRequiredService<IFlowEngineRepository>(),
            services.GetRequiredService<WorkflowTaskWriter>(),
            services.GetRequiredService<WorkflowNextTaskPlanner>(),
            services.GetRequiredService<WorkflowAdvancementService>(),
            services.GetRequiredService<WorkflowNotifier>(),
            services.GetRequiredService<WorkflowListenerDispatcher>(),
            services.GetRequiredService<WorkflowFormStartService>(),
            services.GetRequiredService<WorkflowTriggerInitiatorDirectory>(),
            denied,
            services.GetRequiredService<ICurrentUser>(),
            TimeProvider.System,
            services.GetRequiredService<IUnitOfWork>());
        var definition = await services.GetRequiredService<IFlowDefinitionRepository>()
            .GetAsync(TriggerDefinitionId, CancellationToken.None);

        var instanceId = await starter.StartFromTriggerAsync(definition!, "AUTO-SCOPE-BYPASS",
            null, Initiator, "范围回归", CancellationToken.None);

        Assert.True(instanceId > 0);
        await denied.DidNotReceive().EnsureCanStartAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        var instance = await InstanceAsync(services.GetRequiredService<IFreeSql>(), instanceId);
        Assert.Equal(TriggerDefinitionId, instance!.DefinitionId);
    }

    [Fact]
    public async Task 定时或消息等待触发_不经过人工发起范围授权()
    {
        using var scope = _provider!.CreateScope();
        var services = scope.ServiceProvider;
        var fsql = services.GetRequiredService<IFreeSql>();
        _currentUser.LoginUser = User(Initiator);
        var denied = Substitute.For<IWorkflowStartAuthorizer>();
        denied.EnsureCanStartAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ServiceException("人工发起范围拒绝")));
        var starter = new WorkflowInstanceStarter(
            services.GetRequiredService<IFlowDefinitionRepository>(),
            new WorkflowDefinitionStartGuard(services.GetRequiredService<IFlowDefinitionRepository>()),
            services.GetRequiredService<IFlowEngineRepository>(),
            services.GetRequiredService<WorkflowTaskWriter>(),
            services.GetRequiredService<WorkflowNextTaskPlanner>(),
            services.GetRequiredService<WorkflowAdvancementService>(),
            services.GetRequiredService<WorkflowNotifier>(),
            services.GetRequiredService<WorkflowListenerDispatcher>(),
            services.GetRequiredService<WorkflowFormStartService>(),
            services.GetRequiredService<WorkflowTriggerInitiatorDirectory>(),
            denied,
            services.GetRequiredService<ICurrentUser>(),
            TimeProvider.System,
            services.GetRequiredService<IUnitOfWork>());
        var wait = new FlowEventWait
        {
            Id = 9200,
            DefinitionId = TriggerDefinitionId,
            NodeCode = "start",
            EventType = WorkflowEventType.TimerStart,
            TriggerType = WorkflowEventTriggerType.Fixed,
            TriggerInterval = "R1/PT1M",
            MaxRepeatCount = 1,
            Status = WorkflowEventWaitStatus.Waiting
        };
        await fsql.Insert(wait).ExecuteAffrowsAsync();

        var instanceId = await starter.TryStartFromWaitAsync(wait.Id, "AUTO-WAIT-SCOPE-BYPASS",
            null, advanceWait: true, CancellationToken.None);

        Assert.True(instanceId > 0);
        var startedId = Assert.IsType<long>(instanceId);
        await denied.DidNotReceive().EnsureCanStartAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        var instance = await InstanceAsync(fsql, startedId);
        Assert.Equal(TriggerDefinitionId, instance!.DefinitionId);
    }

    [Fact]
    public async Task Webhook触发_签名正确应发起实例且同一业务键幂等收敛()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();
        _currentUser.LoginUser = User(Initiator);

        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "hook_order",
            Name = "订单回调",
            SourceType = WorkflowTriggerSourceType.Webhook,
            DefinitionId = TriggerDefinitionId,
            DedupeKey = "{{payload.orderNo}}",
            InputMapping = "{\"businessId\":\"{{payload.orderNo}}\",\"amount\":\"{{payload.amount}}\"}",
            WebhookSecret = WebhookSecret
        });

        const string body = "{\"orderNo\":\"SO-1\",\"amount\":120}";
        var result = await dispatcher.HandleWebhookAsync(trigger.Code, Encoding.UTF8.GetBytes(body),
            SignedHeaders(WebhookSecret, body), default);

        Assert.False(result.Reused);
        Assert.Equal(FlowTriggerRecord.StatusSuccess, result.Record.Status);
        Assert.NotNull(result.Record.InstanceId);
        var instance = await InstanceAsync(fsql, result.Record.InstanceId!.Value);
        Assert.Equal("SO-1", instance!.BusinessId);
        await SingleTaskAsync(fsql, instance.Id, "review");

        // 换 nonce 重放同一业务键：收敛到既有记录，不重复发起
        var replay = await dispatcher.HandleWebhookAsync(trigger.Code, Encoding.UTF8.GetBytes(body),
            SignedHeaders(WebhookSecret, body), default);
        Assert.True(replay.Reused);
        Assert.Equal(result.Record.Id, replay.Record.Id);
        Assert.Single(await RecordsAsync(fsql, trigger.Id));
        Assert.Equal(1L, await fsql.Select<FlowInstance>().Where(a => a.BusinessId == "SO-1").CountAsync());
    }

    [Fact]
    public async Task Webhook触发_签名错误应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();
        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "hook_bad_sign",
            SourceType = WorkflowTriggerSourceType.Webhook,
            DefinitionId = TriggerDefinitionId,
            WebhookSecret = WebhookSecret
        });

        const string body = "{\"orderNo\":\"SO-2\"}";
        var headers = SignedHeaders("another-secret-at-least-16", body);
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            dispatcher.HandleWebhookAsync(trigger.Code, Encoding.UTF8.GetBytes(body), headers, default));
        Assert.Contains("签名校验失败", ex.Message);
    }

    [Fact]
    public async Task Webhook触发_时间戳超窗与缺签名头应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();
        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "hook_skew",
            SourceType = WorkflowTriggerSourceType.Webhook,
            DefinitionId = TriggerDefinitionId,
            WebhookSecret = WebhookSecret
        });

        const string body = "{}";
        var stale = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds();
        var skew = await Assert.ThrowsAsync<DomainException>(() =>
            dispatcher.HandleWebhookAsync(trigger.Code, Encoding.UTF8.GetBytes(body), SignedHeaders(WebhookSecret, body, stale), default));
        Assert.Contains("时间戳超出允许窗口", skew.Message);

        var headers = SignedHeaders(WebhookSecret, body);
        headers.Remove(WorkflowTriggerDispatcher.NonceHeader);
        var missing = await Assert.ThrowsAsync<DomainException>(() =>
            dispatcher.HandleWebhookAsync(trigger.Code, Encoding.UTF8.GetBytes(body), headers, default));
        Assert.Contains("缺少 Webhook 签名头", missing.Message);
    }

    [Fact]
    public async Task Webhook触发_非Webhook类型应拒绝()
    {
        using var scope = _provider!.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();
        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "hook_wrong_type",
            SourceType = WorkflowTriggerSourceType.Event,
            EventKey = "leave.submitted",
            DefinitionId = TriggerDefinitionId
        });

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            dispatcher.HandleWebhookAsync(trigger.Code, Encoding.UTF8.GetBytes("{}"),
                SignedHeaders(WebhookSecret, "{}"), default));
        Assert.Contains("不是 Webhook 类型", ex.Message);
    }

    [Fact]
    public async Task 事件触发_按事件名匹配且同一发件箱只发起一次()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();
        _currentUser.LoginUser = User(Initiator);

        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "evt_leave",
            SourceType = WorkflowTriggerSourceType.Event,
            EventKey = "leave.submitted",
            DefinitionId = TriggerDefinitionId,
            InputMapping = "{\"businessId\":\"{{payload.bizId}}\"}"
        });

        var observed = new DomainEventObserved(77, "leave.submitted", "Demo.LeaveSubmitted",
            "{\"bizId\":\"E-1\"}", DateTime.UtcNow);
        Assert.Equal(1, await dispatcher.DispatchEventAsync(observed, default));
        Assert.Equal(0, await dispatcher.DispatchEventAsync(observed, default));

        var record = await fsql.Select<FlowTriggerRecord>().Where(a => a.TriggerId == trigger.Id).FirstAsync();
        Assert.Equal(FlowTriggerRecord.StatusSuccess, record!.Status);
        Assert.Equal(1L, await fsql.Select<FlowInstance>().Where(a => a.BusinessId == "E-1").CountAsync());
    }

    [Fact]
    public async Task 事件触发_过滤不命中应记为忽略()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();

        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "evt_filtered",
            SourceType = WorkflowTriggerSourceType.Event,
            EventKey = "leave.submitted",
            Filter = "eq@@kind|leave",
            DefinitionId = TriggerDefinitionId
        });

        var observed = new DomainEventObserved(88, "leave.submitted", "Demo.LeaveSubmitted",
            "{\"kind\":\"expense\"}", DateTime.UtcNow);
        Assert.Equal(1, await dispatcher.DispatchEventAsync(observed, default));

        var record = await fsql.Select<FlowTriggerRecord>().Where(a => a.TriggerId == trigger.Id).FirstAsync();
        Assert.Equal(FlowTriggerRecord.StatusIgnored, record!.Status);
        Assert.Contains("未通过过滤条件", record.Error);
        var delivery = Assert.Single(await fsql.Select<FlowTriggerDelivery>()
            .Where(a => a.TriggerId == trigger.Id && a.OutboxId == observed.OutboxId).ToListAsync());
        Assert.Equal(FlowTriggerDelivery.StatusSuccess, delivery.Status);
        Assert.Equal(record.Id, delivery.RecordId);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "short")]
    public async Task 密钥写入_加密未就绪应拒绝且不落库(bool enabled, string? password)
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = new WorkflowIntegrationRepository(fsql, Options.Create(new EncryptionOptions
        {
            Enabled = enabled,
            Password = password
        }));

        await Assert.ThrowsAsync<DomainException>(() => repository.AddTriggerAsync(new FlowTrigger
        {
            Code = "hook_unencrypted",
            Name = "未加密触发器",
            SourceType = WorkflowTriggerSourceType.Webhook,
            DefinitionId = TriggerDefinitionId,
            WebhookSecret = WebhookSecret
        }));
        await Assert.ThrowsAsync<DomainException>(() => repository.AddConnectorAsync(new FlowConnector
        {
            Code = "connector_unencrypted",
            Name = "未加密连接器",
            BaseUrl = "https://example.com",
            CredentialType = WorkflowConnectorCredentialType.Bearer,
            CredentialSecret = "token"
        }));

        Assert.Equal(0, await fsql.Select<FlowTrigger>().CountAsync());
        Assert.Equal(0, await fsql.Select<FlowConnector>().CountAsync());
    }

    [Fact]
    public async Task 历史清理_只删除终态且无待重试或有效租约的记录()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var repository = scope.ServiceProvider.GetRequiredService<IWorkflowIntegrationRepository>();
        var old = DateTime.UtcNow.AddDays(-60);
        var future = DateTime.UtcNow.AddDays(1);
        fsql.Insert(new List<FlowTriggerRecord>
        {
            new() { Id = 1, TriggerId = 1, DedupeKey = "success-old", Status = FlowTriggerRecord.StatusSuccess, CreateTime = old },
            new() { Id = 2, TriggerId = 1, DedupeKey = "retry-future", Status = FlowTriggerRecord.StatusFailed, NextRetryAt = future, CreateTime = old },
            new() { Id = 3, TriggerId = 1, DedupeKey = "failed-terminal", Status = FlowTriggerRecord.StatusFailed, CreateTime = old },
            new() { Id = 4, TriggerId = 1, DedupeKey = "locked", Status = FlowTriggerRecord.StatusFailed, LockUntil = future, CreateTime = old },
            new() { Id = 5, TriggerId = 1, DedupeKey = "success-recent", Status = FlowTriggerRecord.StatusSuccess, CreateTime = DateTime.UtcNow }
        }).ExecuteAffrows();
        fsql.Insert(new List<FlowTriggerDelivery>
        {
            new() { Id = 1, OutboxId = 1, TriggerId = 1, DedupeKey = "delivery-success", Status = FlowTriggerDelivery.StatusSuccess, CreateTime = old },
            new() { Id = 2, OutboxId = 2, TriggerId = 1, DedupeKey = "delivery-retry", Status = FlowTriggerDelivery.StatusFailed, NextRetryAt = future, CreateTime = old },
            new() { Id = 3, OutboxId = 3, TriggerId = 1, DedupeKey = "delivery-terminal", Status = FlowTriggerDelivery.StatusFailed, CreateTime = old },
            new() { Id = 4, OutboxId = 4, TriggerId = 1, DedupeKey = "delivery-locked", Status = FlowTriggerDelivery.StatusFailed, LockUntil = future, CreateTime = old }
        }).ExecuteAffrows();

        var deleted = await repository.CleanupTriggerRecordsAsync(DateTime.UtcNow.AddDays(-30), 500);
        deleted += await repository.CleanupTriggerDeliveriesAsync(DateTime.UtcNow.AddDays(-30), 500);

        Assert.Equal(4, deleted);
        Assert.Equal([2L, 4L, 5L], await fsql.Select<FlowTriggerRecord>().OrderBy(a => a.Id).ToListAsync(a => a.Id));
        Assert.Equal([2L, 4L], await fsql.Select<FlowTriggerDelivery>().OrderBy(a => a.Id).ToListAsync(a => a.Id));
    }

    [Fact]
    public async Task 定时触发_到点发起并CAS推进下次时间()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();
        var repository = scope.ServiceProvider.GetRequiredService<IWorkflowIntegrationRepository>();
        _currentUser.LoginUser = User(Initiator);

        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "timer_5m",
            SourceType = WorkflowTriggerSourceType.Timer,
            DefinitionId = TriggerDefinitionId,
            TimerCron = "0 0/5 * * * ?",
            TimerTimezone = "UTC",
            NextFireAt = null
        });

        var now = new DateTime(2026, 1, 1, 0, 0, 30, DateTimeKind.Utc);
        Assert.Equal(1, await dispatcher.RunDueTimersAsync(now, default));
        Assert.Equal(0, await dispatcher.RunDueTimersAsync(now, default));

        var reloaded = await repository.GetTriggerAsync(trigger.Id);
        Assert.Equal((DateTime?)new DateTime(2026, 1, 1, 0, 5, 0, DateTimeKind.Utc), reloaded!.NextFireAt);
        var record = await fsql.Select<FlowTriggerRecord>().Where(a => a.TriggerId == trigger.Id).FirstAsync();
        Assert.Equal(FlowTriggerRecord.StatusSuccess, record!.Status);
        Assert.Equal(1L, await fsql.Select<FlowInstance>().Where(a => a.Id == record.InstanceId).CountAsync());
    }

    [Fact]
    public async Task 失败记录_修复配置后按退避重试成功()
    {
        using var scope = _provider!.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WorkflowTriggerDispatcher>();
        var repository = scope.ServiceProvider.GetRequiredService<IWorkflowIntegrationRepository>();

        var trigger = await AddTriggerAsync(scope.ServiceProvider, new FlowTrigger
        {
            Code = "hook_retry",
            SourceType = WorkflowTriggerSourceType.Webhook,
            DefinitionId = 9999,
            WebhookSecret = WebhookSecret
        });

        const string body = "{\"orderNo\":\"R-1\"}";
        var first = await dispatcher.HandleWebhookAsync(trigger.Code, Encoding.UTF8.GetBytes(body), SignedHeaders(WebhookSecret, body), default);
        Assert.Equal(FlowTriggerRecord.StatusFailed, first.Record.Status);
        Assert.Equal(1, first.Record.RetryCount);
        Assert.NotNull(first.Record.NextRetryAt);

        // 修复绑定定义并把退避时间拨到过去，重试批次应成功发起
        trigger.DefinitionId = TriggerDefinitionId;
        Assert.True(await repository.UpdateTriggerAsync(trigger));
        var failed = (await repository.GetRecordAsync(first.Record.Id))!;
        failed.NextRetryAt = DateTime.UtcNow.AddMinutes(-1);
        Assert.True(await repository.UpdateRecordAsync(failed));

        Assert.Equal(1, await dispatcher.RetryFailedRecordsAsync(DateTime.UtcNow, default));
        var retried = await repository.GetRecordAsync(first.Record.Id);
        Assert.Equal(FlowTriggerRecord.StatusSuccess, retried!.Status);
        Assert.NotNull(retried.InstanceId);
        Assert.Null(retried.NextRetryAt);
        Assert.Equal(1L, await fsql.Select<FlowTriggerRecord>().Where(a => a.TriggerId == trigger.Id).CountAsync());
    }
}
