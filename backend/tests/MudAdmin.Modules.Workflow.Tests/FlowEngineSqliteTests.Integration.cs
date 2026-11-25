using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using FreeSql;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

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
        var result = await dispatcher.HandleWebhookAsync(trigger.Code, body,
            SignedHeaders(WebhookSecret, body), default);

        Assert.False(result.Reused);
        Assert.Equal(FlowTriggerRecord.StatusSuccess, result.Record.Status);
        Assert.NotNull(result.Record.InstanceId);
        var instance = await InstanceAsync(fsql, result.Record.InstanceId!.Value);
        Assert.Equal("SO-1", instance!.BusinessId);
        await SingleTaskAsync(fsql, instance.Id, "review");

        // 换 nonce 重放同一业务键：收敛到既有记录，不重复发起
        var replay = await dispatcher.HandleWebhookAsync(trigger.Code, body,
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
            dispatcher.HandleWebhookAsync(trigger.Code, body, headers, default));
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
            dispatcher.HandleWebhookAsync(trigger.Code, body, SignedHeaders(WebhookSecret, body, stale), default));
        Assert.Contains("时间戳超出允许窗口", skew.Message);

        var headers = SignedHeaders(WebhookSecret, body);
        headers.Remove(WorkflowTriggerDispatcher.NonceHeader);
        var missing = await Assert.ThrowsAsync<DomainException>(() =>
            dispatcher.HandleWebhookAsync(trigger.Code, body, headers, default));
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
            dispatcher.HandleWebhookAsync(trigger.Code, "{}", SignedHeaders(WebhookSecret, "{}"), default));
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
        Assert.Equal(0, await dispatcher.DispatchEventAsync(observed, default));

        var record = await fsql.Select<FlowTriggerRecord>().Where(a => a.TriggerId == trigger.Id).FirstAsync();
        Assert.Equal(FlowTriggerRecord.StatusIgnored, record!.Status);
        Assert.Contains("未通过过滤条件", record.Error);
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
        var first = await dispatcher.HandleWebhookAsync(trigger.Code, body, SignedHeaders(WebhookSecret, body), default);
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
