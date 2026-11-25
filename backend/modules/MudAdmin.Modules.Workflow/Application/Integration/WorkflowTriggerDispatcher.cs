using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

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
/// </summary>
public sealed partial class WorkflowTriggerDispatcher(
    IWorkflowIntegrationRepository repository,
    IFlowDefinitionRepository definitions,
    WorkflowEngine engine,
    IWorkflowSpelBeanResolver beans,
    IOptions<WorkflowIntegrationOptions> options,
    TimeProvider timeProvider,
    IMediator mediator,
    ILogger<WorkflowTriggerDispatcher> logger,
    IRateLimiter? rateLimiter = null)
{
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
    private static readonly JsonSerializerOptions JsonOptions = new();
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

    /// <summary>写入幂等执行记录；完整上下文与载荷不截断。</summary>
    private async Task<(FlowTriggerRecord Record, bool Inserted)> IngestAsync(FlowTrigger trigger,
        IReadOnlyDictionary<string, object?> context, string? payload, string dedupeKey, string sourceLabel,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var record = new FlowTriggerRecord
        {
            TriggerId = trigger.Id,
            SourceType = trigger.SourceType,
            DedupeKey = dedupeKey,
            Status = FlowTriggerRecord.StatusPending,
            Payload = payload,
            Context = JsonSerializer.Serialize(context, JsonOptions),
            CreateTime = now,
            UpdateTime = now
        };
        var (inserted, existing) = await repository.TryAddRecordAsync(record, ct);
        return (inserted ? record : existing!, inserted);
    }

    private async Task<RecordAttempt> TryExecuteRecordAsync(long recordId, string sourceLabel, CancellationToken ct)
    {
        var record = await repository.GetRecordAsync(recordId, ct)
                    ?? throw new DomainException("触发器执行记录不存在");
        if (record.Status is FlowTriggerRecord.StatusSuccess or FlowTriggerRecord.StatusIgnored)
        {
            return new RecordAttempt(record, false);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var owner = $"{_workerId}:{Guid.NewGuid():N}";
        if (!await repository.TryClaimRecordAsync(recordId, owner, now + RecordLease, now, ct))
        {
            return new RecordAttempt(record, false);
        }

        try
        {
            await mediator.Send(new ExecuteWorkflowTriggerRecordCommand(recordId, owner, sourceLabel), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 实例与成功状态的事务已回滚；单独回写失败排期，租约仍由 owner CAS 保护。
            var failed = await repository.GetRecordAsync(recordId, ct) ?? record;
            if (failed.LockOwner == owner)
            {
                failed.RetryCount++;
                failed.Status = FlowTriggerRecord.StatusFailed;
                failed.Error = Truncate(ex.Message, 2000);
                failed.NextRetryAt = failed.RetryCount >= DefaultMaxRetry
                    ? null
                    : timeProvider.GetUtcNow().UtcDateTime + ComputeRetryDelay(failed.RetryCount);
                failed.LockOwner = null;
                failed.LockUntil = null;
                failed.UpdateTime = timeProvider.GetUtcNow().UtcDateTime;
                await repository.UpdateClaimedRecordAsync(failed, owner, ct);
            }
            WorkflowTelemetry.RecordTriggerFired(failed.SourceType, false);
            Log.LogWarning5(logger, ex, failed.TriggerId, failed.DedupeKey);
            return new RecordAttempt(failed, true);
        }

        var completed = await repository.GetRecordAsync(recordId, ct) ?? record;
        return new RecordAttempt(completed, true);
    }

    /// <summary>事务内执行：任何异常交由命令管道回滚实例与记录，成功后一次性提交两者。</summary>
    internal async Task<bool> ExecuteRecordInTransactionAsync(long recordId, string lockOwner, string sourceLabel,
        CancellationToken ct)
    {
        var record = await repository.GetRecordAsync(recordId, ct)
                    ?? throw new DomainException("触发器执行记录不存在");
        if (record.LockOwner != lockOwner)
        {
            return false;
        }

        var trigger = await repository.GetTriggerAsync(record.TriggerId, ct);
        if (trigger is null || trigger.Enabled != 1)
        {
            record.Status = FlowTriggerRecord.StatusIgnored;
            record.Error = trigger is null ? "触发器已删除，停止重试" : "触发器已停用，停止重试";
            record.NextRetryAt = null;
            record.LockOwner = null;
            record.LockUntil = null;
            record.UpdateTime = timeProvider.GetUtcNow().UtcDateTime;
            await repository.UpdateClaimedRecordAsync(record, lockOwner, ct);
            return true;
        }

        var context = WorkflowInputMapping.ParseJsonObject(record.Context)
                      ?? throw new DomainException("触发器执行记录缺少完整上下文");
        if (!WorkflowCondition.Evaluate(trigger.Filter, WorkflowInputMapping.BuildFilterVariables(context), beans))
        {
            record.Status = FlowTriggerRecord.StatusIgnored;
            record.Error = "未通过过滤条件";
            record.NextRetryAt = null;
            record.LockOwner = null;
            record.LockUntil = null;
            record.UpdateTime = timeProvider.GetUtcNow().UtcDateTime;
            await repository.UpdateClaimedRecordAsync(record, lockOwner, ct);
            return true;
        }

        var definition = await ResolveDefinitionAsync(trigger, ct);
        var initiatorId = trigger.CreateBy ?? definition.CreateBy ?? 0;
        if (initiatorId <= 0)
        {
            throw new DomainException("触发器缺少发起人：请为触发器或流程定义保留创建人");
        }

        var variables = WorkflowInputMapping.Build(trigger.InputMapping, context);
        var businessId = ExtractBusinessId(variables) ?? $"TRG{record.Id}";
        var instanceId = await engine.StartFromTriggerAsync(definition, businessId,
            variables, initiatorId, $"触发器[{trigger.Name}]", ct);

        record.Status = FlowTriggerRecord.StatusSuccess;
        record.InstanceId = instanceId;
        record.Error = null;
        record.NextRetryAt = null;
        record.LockOwner = null;
        record.LockUntil = null;
        record.UpdateTime = timeProvider.GetUtcNow().UtcDateTime;
        if (!await repository.UpdateClaimedRecordAsync(record, lockOwner, ct))
        {
            throw new ConcurrencyConflictException();
        }
        WorkflowTelemetry.RecordTriggerFired(trigger.SourceType, true);
        Log.LogInformation4(logger, trigger.Code, sourceLabel, instanceId);
        return true;
    }

    /// <summary>事务内完成一个定时触发器的 CAS 推进与补发记录写入。</summary>
    internal async Task<IReadOnlyList<long>> FireTimerInTransactionAsync(long triggerId, DateTime nowUtc,
        CancellationToken ct)
    {
        var trigger = await repository.GetTriggerAsync(triggerId, ct)
                    ?? throw new DomainException("定时触发器不存在");
        var dueAt = trigger.NextFireAt ?? nowUtc;
        if (dueAt > nowUtc || trigger.Enabled != 1 || trigger.SourceType != WorkflowTriggerSourceType.Timer)
        {
            return [];
        }

        var fires = new List<DateTime>(Math.Min(MaxTimerCatchUpPerRun, 16));
        var cursor = dueAt;
        while (cursor <= nowUtc && fires.Count < MaxTimerCatchUpPerRun)
        {
            fires.Add(cursor);
            cursor = WorkflowTriggerSchedule.ComputeNextFire(trigger.TimerCron, trigger.TimerTimezone, cursor);
        }

        if (!await repository.AdvanceTimerAsync(trigger.Id, trigger.NextFireAt, cursor, ct))
        {
            return [];
        }

        var ids = new List<long>(fires.Count);
        foreach (var fireAt in fires)
        {
            var payload = $"{{\"fireAt\":\"{fireAt:O}\",\"triggerCode\":\"{trigger.Code}\"}}";
            var context = BuildContext(payload, trigger, null, null, null, nowUtc);
            context["fireAt"] = fireAt;
            var dedupeKey = WorkflowInputMapping.RenderDedupeKey(trigger.DedupeKey, context,
                $"timer:{fireAt:yyyyMMddHHmmssfff}");
            var (record, _) = await IngestAsync(trigger, context, payload, dedupeKey, "定时", ct);
            ids.Add(record.Id);
        }
        return ids;
    }

    private async Task<FlowDefinition> ResolveDefinitionAsync(FlowTrigger trigger, CancellationToken ct)
    {
        var bound = await definitions.GetAsync(trigger.DefinitionId, ct)
                    ?? throw new DomainException("触发器绑定的流程定义不存在");
        if (trigger.VersionPolicy == WorkflowTriggerVersionPolicy.Fixed)
        {
            return bound;
        }

        var siblings = await definitions.GetByFlowCodeAsync(bound.FlowCode, ct);
        return siblings.Where(item => item.IsPublish == WorkflowPublishStatus.Published)
                   .OrderByDescending(item => item.Id)
                   .FirstOrDefault()
               ?? throw new DomainException($"流程【{bound.FlowCode}】未发布，触发器无法发起");
    }

    private static string? ExtractBusinessId(Dictionary<string, object?> variables)
    {
        var key = variables.Keys.FirstOrDefault(item =>
            string.Equals(item, WorkflowConstants.BusinessId, StringComparison.OrdinalIgnoreCase));
        if (key is null)
        {
            return null;
        }

        var value = variables[key]?.ToString()?.Trim();
        variables.Remove(key);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static Dictionary<string, object?> BuildContext(string? payload, FlowTrigger trigger, string? nonce,
        string? eventName, long? outboxId, DateTime nowUtc)
    {
        var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["triggerCode"] = trigger.Code,
            ["receivedAt"] = nowUtc
        };
        if (nonce is not null)
        {
            context["nonce"] = nonce;
        }
        if (eventName is not null)
        {
            context["eventName"] = eventName;
        }
        if (outboxId is { } id)
        {
            context["outboxId"] = id;
        }

        var root = WorkflowInputMapping.ParseJsonObject(payload);
        if (root is not null)
        {
            context[WorkflowInputMapping.PayloadKey] = root;
            context["event"] = root;
            return context;
        }

        context["body"] = payload ?? string.Empty;
        return context;
    }

    /// <summary>额外注入请求头与业务幂等键（Webhook 端点调用前使用）。</summary>
    public static void AttachHeaders(IReadOnlyDictionary<string, string?> headers,
        Dictionary<string, object?> context)
    {
        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in headers)
        {
            if (value is null
                || key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                || key.Equals(SignatureHeader, StringComparison.OrdinalIgnoreCase)
                || key.Equals(TimestampHeader, StringComparison.OrdinalIgnoreCase)
                || key.Equals(NonceHeader, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            map[key] = value;
        }
        context[WorkflowInputMapping.HeadersKey] = map;
    }

    private static void EnsureSignature(FlowTrigger trigger, string timestamp, string nonce, byte[] rawBody,
        string signature)
    {
        var prefix = Encoding.UTF8.GetBytes($"{timestamp}\n{nonce}\n");
        var message = new byte[prefix.Length + rawBody.Length];
        prefix.CopyTo(message, 0);
        rawBody.CopyTo(message, prefix.Length);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(trigger.WebhookSecret!));
        var expected = hmac.ComputeHash(message);
        var providedText = signature.Trim();
        byte[] provided;
        try
        {
            provided = Convert.FromHexString(providedText);
        }
        catch (FormatException)
        {
            throw new DomainException("Webhook 签名校验失败");
        }
        if (provided.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(expected, provided))
        {
            throw new DomainException("Webhook 签名校验失败");
        }
    }

    private static string? Header(IReadOnlyDictionary<string, string?> headers, string name)
    {
        foreach (var (key, value) in headers)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }
        return null;
    }

    private static TimeSpan ComputeRetryDelay(int retryCount)
        => TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Clamp(retryCount - 1, 0, 10))));

    private static string? Truncate(string? text, int max)
        => text is null ? null : text.Length <= max ? text : text[..max];

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "事件观察：触发器 {TriggerId} 处理事件 #{OutboxId} 失败")]
        public static partial void LogWarning6(ILogger logger, Exception exception, long triggerId, long outboxId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "定时触发器 {Code} 执行失败")]
        public static partial void LogWarning3(ILogger logger, Exception exception, string code);

        [LoggerMessage(Level = LogLevel.Information, Message = "触发器 {Code} 发起成功（{Source}）：实例 {InstanceId}")]
        public static partial void LogInformation4(ILogger logger, string code, string source, long instanceId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "触发器 {TriggerId} 发起失败（幂等键 {DedupeKey}），已按退避排期重试")]
        public static partial void LogWarning5(ILogger logger, Exception exception, long triggerId, string dedupeKey);
    }
}

/// <summary>执行一条已抢占的触发记录；实例写入与 SUCCESS 状态在同一事务提交。</summary>
public sealed record ExecuteWorkflowTriggerRecordCommand(long RecordId, string LockOwner, string SourceLabel)
    : ICommand<bool>, ITransactionalCommand;

public sealed class ExecuteWorkflowTriggerRecordCommandHandler(WorkflowTriggerDispatcher dispatcher)
    : ICommandHandler<ExecuteWorkflowTriggerRecordCommand, bool>
{
    public ValueTask<bool> Handle(ExecuteWorkflowTriggerRecordCommand command, CancellationToken cancellationToken)
        => new(dispatcher.ExecuteRecordInTransactionAsync(command.RecordId, command.LockOwner,
            command.SourceLabel, cancellationToken));
}

/// <summary>推进一个定时触发器并写入本轮所有应触发记录；CAS 与插入由命令事务保证原子。</summary>
public sealed record FireWorkflowTimerCommand(long TriggerId, DateTime NowUtc) : ICommand<IReadOnlyList<long>>,
    ITransactionalCommand;

public sealed class FireWorkflowTimerCommandHandler(WorkflowTriggerDispatcher dispatcher)
    : ICommandHandler<FireWorkflowTimerCommand, IReadOnlyList<long>>
{
    public ValueTask<IReadOnlyList<long>> Handle(FireWorkflowTimerCommand command, CancellationToken cancellationToken)
        => new(dispatcher.FireTimerInTransactionAsync(command.TriggerId, command.NowUtc, cancellationToken));
}
