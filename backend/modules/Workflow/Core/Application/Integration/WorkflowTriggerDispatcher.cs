using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;


/// <summary>
/// 触发器调度中心：Webhook、领域事件、定时扫描与失败重试共用幂等记录链路。
/// EVENT 先持久化投递快照；执行记录与流程实例在同一个事务提交，租约/CAS 防止多 worker 并发重复执行。
public sealed partial class WorkflowTriggerDispatcher(
    IWorkflowIntegrationRepository repository,
    IFlowDefinitionRepository definitions,
    WorkflowEngine engine,
    IWorkflowSpelBeanResolver beans,
    IOptions<WorkflowIntegrationOptions> options,
    TimeProvider timeProvider,
    IMediator mediator,
    ILogger<WorkflowTriggerDispatcher> logger,
    IRateLimiter? rateLimiter)
{
    /// <summary>
    /// 无限流器宿主（未装配 Redis 缓存时不注入限流能力）：显式声明该端口可选，语义等价于传入 null。
    /// </summary>
    public WorkflowTriggerDispatcher(
        IWorkflowIntegrationRepository repository,
        IFlowDefinitionRepository definitions,
        WorkflowEngine engine,
        IWorkflowSpelBeanResolver beans,
        IOptions<WorkflowIntegrationOptions> options,
        TimeProvider timeProvider,
        IMediator mediator,
        ILogger<WorkflowTriggerDispatcher> logger)
        : this(repository, definitions, engine, beans, options, timeProvider, mediator, logger, null)
    {
    }

    /// <summary>签名头（十六进制小写 HMAC-SHA256）。</summary>
    public const string SignatureHeader = "X-Workflow-Signature";

    /// <summary>时间戳头（Unix 秒）。</summary>
    public const string TimestampHeader = "X-Workflow-Timestamp";

    /// <summary>随机数头（同触发器内参与幂等）。</summary>
    public const string NonceHeader = "X-Workflow-Nonce";

    private const int DefaultMaxRetry = 5;
    private const int MaxTimerCatchUpPerRun = 1000;
    private static readonly TimeSpan RecordLease = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DeliveryLease = TimeSpan.FromMinutes(5);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly WorkflowIntegrationOptions _options = options.Value;
    private readonly string _workerId = $"workflow-trigger:{Environment.MachineName}:{Guid.NewGuid():N}";

    /// <summary>Webhook 入站处理结果。</summary>
    public sealed record WebhookResult(FlowTriggerRecord Record, bool Reused);

    private sealed record RecordAttempt(FlowTriggerRecord Record, bool Claimed);

    /// <summary>按原始请求字节处理 Webhook；HMAC 不经过 UTF-8 解码或 BOM 归一化。</summary>
    public async Task<WebhookResult> HandleWebhookAsync(string code, byte[] rawBody,
        IReadOnlyDictionary<string, string?> headers, CancellationToken ct)
    {
        var trigger = await repository.GetTriggerByCodeAsync(code.Trim(), ct)
                      ?? throw new DomainException("Webhook 触发器不存在或已删除");
        if (trigger.SourceType != WorkflowTriggerSourceType.Webhook)
        {
            throw new DomainException($"触发器【{trigger.Name}】不是 Webhook 类型");
        }
        if (trigger.Enabled != 1)
        {
            throw new DomainException($"触发器【{trigger.Name}】已停用");
        }
        if (string.IsNullOrWhiteSpace(trigger.WebhookSecret))
        {
            throw new DomainException($"触发器【{trigger.Name}】未配置签名密钥");
        }

        var timestampText = Header(headers, TimestampHeader);
        var nonce = Header(headers, NonceHeader);
        var signature = Header(headers, SignatureHeader);
        if (string.IsNullOrWhiteSpace(timestampText) || string.IsNullOrWhiteSpace(nonce)
            || string.IsNullOrWhiteSpace(signature))
        {
            throw new DomainException($"缺少 Webhook 签名头（{SignatureHeader}/{TimestampHeader}/{NonceHeader}）");
        }
        if (nonce.Length > 128)
        {
            throw new DomainException("Webhook nonce 过长");
        }
        if (!long.TryParse(timestampText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timestamp))
        {
            throw new DomainException("Webhook 时间戳格式不合法（Unix 秒）");
        }

        var now = timeProvider.GetUtcNow();
        var nowSeconds = now.ToUnixTimeSeconds();
        var allowedSkew = Math.Max(1, _options.WebhookMaxSkewSeconds);
        if (timestamp < nowSeconds - allowedSkew || timestamp > nowSeconds + allowedSkew)
        {
            throw new DomainException("Webhook 时间戳超出允许窗口");
        }

        EnsureSignature(trigger, timestampText, nonce, rawBody, signature);

        var limit = _options.WebhookRateLimitPerMinute;
        if (rateLimiter is not null && limit > 0
            && !await rateLimiter.TryAcquireAsync($"workflow:hook:{trigger.Code}", TimeSpan.FromMinutes(1), limit, ct))
        {
            throw new DomainException("Webhook 请求过于频繁，请稍后重试");
        }

        string body;
        try
        {
            body = StrictUtf8.GetString(rawBody);
            if (body.StartsWith('\uFEFF'))
            {
                body = body[1..];
            }
        }
        catch (DecoderFallbackException)
        {
            throw new DomainException("请求体不是合法的 UTF-8 编码");
        }

        var context = BuildContext(body, trigger, nonce, null, null, now.UtcDateTime);
        AttachHeaders(headers, context);
        var dedupeKey = WorkflowInputMapping.RenderDedupeKey(trigger.DedupeKey, context, $"nonce:{nonce}");
        var (record, inserted) = await IngestAsync(trigger, context, body, dedupeKey, "Webhook", ct);
        var attempt = await TryExecuteRecordAsync(record.Id, "Webhook", ct);
        return new WebhookResult(attempt.Record, !inserted);
    }

    /// <summary>领域事件观察：先幂等持久化每个匹配触发器的投递记录，再尝试执行；入队失败向发件箱抛回。</summary>
    public async Task<int> DispatchEventAsync(DomainEventObserved observed, CancellationToken ct)
    {
        var triggers = await repository.ListEnabledEventTriggersAsync(observed.EventName, ct);
        if (triggers.Count == 0)
        {
            return 0;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var fallbackKey = $"evt:{observed.OutboxId}";
        var enqueued = 0;
        foreach (var trigger in triggers)
        {
            var context = BuildContext(observed.Payload, trigger, null, observed.EventName, observed.OutboxId, now);
            context["occurredAt"] = observed.OccurredAt;
            var dedupeKey = WorkflowInputMapping.RenderDedupeKey(trigger.DedupeKey, context, fallbackKey);
            var delivery = new FlowTriggerDelivery
            {
                OutboxId = observed.OutboxId,
                TriggerId = trigger.Id,
                EventName = observed.EventName,
                EventType = observed.EventType,
                Payload = observed.Payload,
                OccurredAt = observed.OccurredAt,
                DedupeKey = dedupeKey,
                CreateTime = now,
                UpdateTime = now
            };
            var (inserted, _) = await repository.TryAddDeliveryAsync(delivery, ct);
            if (inserted)
            {
                enqueued++;
            }
        }

        if (enqueued > 0)
        {
            await RunDueDeliveriesAsync(now, 100, ct);
        }
        return enqueued;
    }

    /// <summary>扫描到期定时触发器；每个触发器的 CAS 推进与所有补发记录在同一事务提交。</summary>
    public async Task<int> RunDueTimersAsync(DateTime nowUtc, CancellationToken ct)
    {
        var triggers = await repository.ListDueTimerTriggersAsync(nowUtc, 100, ct);
        var fired = 0;
        foreach (var trigger in triggers)
        {
            try
            {
                var recordIds = await mediator.Send(new FireWorkflowTimerCommand(trigger.Id, nowUtc), ct);
                foreach (var recordId in recordIds)
                {
                    var attempt = await TryExecuteRecordAsync(recordId, "定时", ct);
                    if (attempt.Claimed && attempt.Record.Status is FlowTriggerRecord.StatusSuccess
                        or FlowTriggerRecord.StatusIgnored)
                    {
                        fired++;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning3(logger, ex, trigger.Code);
            }
        }
        return fired;
    }

    /// <summary>恢复 PENDING 崩溃记录并重试到期 FAILED 记录。</summary>
    public async Task<int> RetryFailedRecordsAsync(DateTime nowUtc, CancellationToken ct)
    {
        var records = await repository.ListDueRetryRecordsAsync(nowUtc, 100, ct);
        var retried = 0;
        foreach (var record in records)
        {
            var attempt = await TryExecuteRecordAsync(record.Id, "重试", ct);
            if (attempt.Claimed)
            {
                retried++;
            }
        }
        return retried;
    }

    /// <summary>独立扫描 EVENT 持久化投递；发件箱删除不影响投递恢复。</summary>
    public async Task<int> RunDueDeliveriesAsync(DateTime nowUtc, int limit, CancellationToken ct)
    {
        var deliveries = await repository.ListDueDeliveriesAsync(nowUtc, limit, ct);
        var handled = 0;
        foreach (var delivery in deliveries)
        {
            var owner = $"{_workerId}:{Guid.NewGuid():N}";
            if (!await repository.TryClaimDeliveryAsync(delivery.Id, owner, nowUtc + DeliveryLease, nowUtc, ct))
            {
                continue;
            }

            FlowTriggerDelivery current = delivery;
            try
            {
                current = await repository.GetDeliveryAsync(delivery.Id, ct)
                          ?? throw new DomainException("事件投递记录不存在");
                var trigger = await repository.GetTriggerAsync(current.TriggerId, ct);
                if (trigger is null || trigger.Enabled != 1)
                {
                    current.Status = FlowTriggerDelivery.StatusSuccess;
                    current.RecordId = null;
                    current.LastError = trigger is null ? "触发器已删除" : "触发器已停用";
                }
                else
                {
                    var context = BuildContext(current.Payload, trigger, null, current.EventName, current.OutboxId,
                        timeProvider.GetUtcNow().UtcDateTime);
                    context["occurredAt"] = current.OccurredAt;
                    var (record, _) = await IngestAsync(trigger, context, current.Payload, current.DedupeKey,
                        "事件", ct);
                    current.RecordId = record.Id;
                    var attempt = await TryExecuteRecordAsync(record.Id, "事件", ct);
                    current.LastError = attempt.Record.Error;
                    current.Status = attempt.Record.Status is FlowTriggerRecord.StatusSuccess
                        or FlowTriggerRecord.StatusIgnored
                        ? FlowTriggerDelivery.StatusSuccess
                        : attempt.Record.NextRetryAt is null
                            ? FlowTriggerDelivery.StatusFailed
                            : FlowTriggerDelivery.StatusPending;
                    current.NextRetryAt = attempt.Record.NextRetryAt;
                }

                current.LockOwner = null;
                current.LockUntil = null;
                current.UpdateTime = timeProvider.GetUtcNow().UtcDateTime;
                if (await repository.UpdateClaimedDeliveryAsync(current, owner, ct))
                {
                    handled++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                current.RetryCount++;
                current.LastError = Truncate(ex.Message, 2000);
                current.NextRetryAt = current.RetryCount >= DefaultMaxRetry
                    ? null
                    : timeProvider.GetUtcNow().UtcDateTime + ComputeRetryDelay(current.RetryCount);
                current.Status = current.NextRetryAt is null
                    ? FlowTriggerDelivery.StatusFailed
                    : FlowTriggerDelivery.StatusPending;
                current.LockOwner = null;
                current.LockUntil = null;
                current.UpdateTime = timeProvider.GetUtcNow().UtcDateTime;
                await repository.UpdateClaimedDeliveryAsync(current, owner, ct);
                Log.LogWarning6(logger, ex, current.TriggerId, current.OutboxId);
            }
        }
        return handled;
    }
}
