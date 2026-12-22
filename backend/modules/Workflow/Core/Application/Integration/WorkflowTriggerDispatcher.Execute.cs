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
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Integration;

// 触发器分块：记录入库后的执行、事务内推进、定时补偿与失败重试。
public sealed partial class WorkflowTriggerDispatcher
{
    /// <summary>触发载荷落库口径：camelCase + 保留 null。</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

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

        using var triggerActivity = WorkflowTelemetry.StartActivity("workflow.trigger.execute");
        triggerActivity?.SetTag("workflow.trigger.source", record.SourceType);
        triggerActivity?.SetTag("workflow.trigger.record_id", recordId);
        try
        {
            await mediator.Send(new ExecuteWorkflowTriggerRecordCommand(recordId, owner, sourceLabel), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            triggerActivity?.SetTag("workflow.trigger.result", "failed");
            WorkflowTelemetry.MarkFailed(triggerActivity, ex, ct);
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
        triggerActivity?.SetTag("workflow.trigger.result",
            completed.Status == FlowTriggerRecord.StatusSuccess ? "success" : "ignored");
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
            await MarkIgnoredAsync(record,
                trigger is null ? "触发器已删除，停止重试" : "触发器已停用，停止重试", lockOwner, ct);
            return true;
        }

        var context = WorkflowInputMapping.ParseJsonObject(record.Context)
                      ?? throw new DomainException("触发器执行记录缺少完整上下文");
        if (!WorkflowCondition.Evaluate(trigger.Filter, WorkflowInputMapping.BuildFilterVariables(context), beans))
        {
            await MarkIgnoredAsync(record, "未通过过滤条件", lockOwner, ct);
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

    /// <summary>
    /// 把执行记录置为已忽略并清理抢占字段与重试计划（触发器停用/删除、过滤未命中都是终态，不再重试）。
    /// </summary>
    private async Task MarkIgnoredAsync(FlowTriggerRecord record, string reason, string lockOwner,
        CancellationToken ct)
    {
        record.Status = FlowTriggerRecord.StatusIgnored;
        record.Error = reason;
        record.NextRetryAt = null;
        record.LockOwner = null;
        record.LockUntil = null;
        record.UpdateTime = timeProvider.GetUtcNow().UtcDateTime;
        await repository.UpdateClaimedRecordAsync(record, lockOwner, ct);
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
