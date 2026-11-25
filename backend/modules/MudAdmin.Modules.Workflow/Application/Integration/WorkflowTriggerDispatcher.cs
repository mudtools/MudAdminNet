using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 触发器调度中心：Webhook 入站、领域事件观察、定时扫描与失败重试共用同一条「幂等记录 → 过滤 → 映射 → 发起」链路。
/// 安全约束：Webhook 走 HMAC-SHA256 + 时间戳窗口 + nonce 幂等 + 限流；事件按发件箱 id/业务键幂等；
/// 定时按 cron 计算下次触发并 CAS 抢占，多实例不会重复发起。
/// </summary>
public sealed partial class WorkflowTriggerDispatcher(
    IWorkflowIntegrationRepository repository,
    IFlowDefinitionRepository definitions,
    WarmFlowEngine engine,
    IWorkflowSpelBeanResolver beans,
    IConfiguration configuration,
    ILogger<WorkflowTriggerDispatcher> logger,
    IRateLimiter? rateLimiter = null)
{
    /// <summary>签名头（十六进制小写 HMAC-SHA256）</summary>
    public const string SignatureHeader = "X-Workflow-Signature";

    /// <summary>时间戳头（Unix 秒）</summary>
    public const string TimestampHeader = "X-Workflow-Timestamp";

    /// <summary>随机数头（同触发器内参与幂等）</summary>
    public const string NonceHeader = "X-Workflow-Nonce";

    private const int DefaultSkewSeconds = 300;
    private const int DefaultRateLimitPerMinute = 60;
    private const int DefaultMaxRetry = 5;
    private const int MaxPayloadChars = 64 * 1024;

    /// <summary>Webhook 入站处理结果</summary>
    public sealed record WebhookResult(FlowTriggerRecord Record, bool Reused);

    /// <summary>
    /// 处理 Webhook 请求：签名/时间窗/nonce 校验通过后按幂等键收敛并尝试发起。
    /// 重复请求（同一 nonce 或业务幂等键）返回既有记录，不重复发起。
    /// </summary>
    public async Task<WebhookResult> HandleWebhookAsync(string code, string body,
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

        var skewSeconds = configuration.GetValue("Workflow:Integration:WebhookMaxSkewSeconds", DefaultSkewSeconds);
        var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (Math.Abs(nowSeconds - timestamp) > Math.Max(1, skewSeconds))
        {
            throw new DomainException("Webhook 时间戳超出允许窗口");
        }

        EnsureSignature(trigger, timestampText, nonce, body, signature);

        var limit = configuration.GetValue("Workflow:Integration:WebhookRateLimitPerMinute", DefaultRateLimitPerMinute);
        if (rateLimiter is not null && limit > 0
            && !await rateLimiter.TryAcquireAsync($"workflow:hook:{trigger.Code}", TimeSpan.FromMinutes(1), limit, ct))
        {
            throw new DomainException("Webhook 请求过于频繁，请稍后重试");
        }

        var context = BuildContext(body, trigger, nonce, null, null);
        AttachHeaders(headers, context);
        var dedupeKey = WorkflowInputMapping.RenderDedupeKey(trigger.DedupeKey, context, $"nonce:{nonce}");
        return await IngestAsync(trigger, context, body, dedupeKey, "Webhook", ct);
    }

    /// <summary>领域事件观察：按事件名匹配启用触发器，逐条幂等发起（单条失败不影响其余触发器）</summary>
    public async Task<int> DispatchEventAsync(DomainEventObserved observed, CancellationToken ct)
    {
        var triggers = await repository.ListEnabledEventTriggersAsync(observed.EventName, ct);
        if (triggers.Count == 0)
        {
            return 0;
        }

        var fallbackKey = $"evt:{observed.OutboxId}";
        var fired = 0;
        foreach (var trigger in triggers)
        {
            try
            {
                var context = BuildContext(observed.Payload, trigger, null, observed.EventName, observed.OutboxId);
                context["occurredAt"] = observed.OccurredAt;
                var dedupeKey = WorkflowInputMapping.RenderDedupeKey(trigger.DedupeKey, context, fallbackKey);
                var result = await IngestAsync(trigger, context, observed.Payload, dedupeKey, "事件", ct);
                if (result.Record.Status == FlowTriggerRecord.StatusSuccess && !result.Reused)
                {
                    fired++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 单个触发器配置/执行异常不得影响同事件的其他订阅者
                Log.LogWarning2(logger, ex, trigger.Code, observed.EventName);
            }
        }
        return fired;
    }

    /// <summary>扫描到期定时触发器：CAS 抢占下次触发时间后幂等发起</summary>
    public async Task<int> RunDueTimersAsync(DateTime nowUtc, CancellationToken ct)
    {
        var triggers = await repository.ListDueTimerTriggersAsync(nowUtc, 100, ct);
        var fired = 0;
        foreach (var trigger in triggers)
        {
            try
            {
                var next = ComputeNextCronFire(trigger, nowUtc);
                if (!await repository.AdvanceTimerAsync(trigger.Id, trigger.NextFireAt, next, ct))
                {
                    // 其他实例已抢占本轮触发
                    continue;
                }

                var fireAt = trigger.NextFireAt ?? nowUtc;
                var payload = $"{{\"fireAt\":\"{fireAt:O}\",\"triggerCode\":\"{trigger.Code}\"}}";
                var context = BuildContext(payload, trigger, null, null, null);
                context["fireAt"] = fireAt;
                var dedupeKey = WorkflowInputMapping.RenderDedupeKey(trigger.DedupeKey, context,
                    $"timer:{fireAt:yyyyMMddHHmmss}");
                var result = await IngestAsync(trigger, context, payload, dedupeKey, "定时", ct);
                if (!result.Reused)
                {
                    fired++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning3(logger, ex, trigger.Code);
            }
        }
        return fired;
    }

    /// <summary>重试失败的触发记录（退避由记录上的 next_retry_at 控制，超限后不再重试）</summary>
    public async Task<int> RetryFailedRecordsAsync(DateTime nowUtc, CancellationToken ct)
    {
        var records = await repository.ListDueRetryRecordsAsync(nowUtc, 100, ct);
        var retried = 0;
        foreach (var record in records)
        {
            var trigger = await repository.GetTriggerAsync(record.TriggerId, ct);
            if (trigger is null || trigger.Enabled != 1)
            {
                record.Status = FlowTriggerRecord.StatusIgnored;
                record.Error = trigger is null ? "触发器已删除，停止重试" : "触发器已停用，停止重试";
                record.NextRetryAt = null;
                await repository.UpdateRecordAsync(record, ct);
                continue;
            }

            var context = BuildContext(record.Payload, trigger, null, null, null);
            await ExecuteAsync(record, trigger, context, "重试", ct);
            retried++;
        }
        return retried;
    }

    /// <summary>幂等落记录 + 过滤 + 发起；重复幂等键直接返回既有记录</summary>
    private async Task<WebhookResult> IngestAsync(FlowTrigger trigger, IReadOnlyDictionary<string, object?> context,
        string? payload, string dedupeKey, string sourceLabel, CancellationToken ct)
    {
        var record = new FlowTriggerRecord
        {
            TriggerId = trigger.Id,
            SourceType = trigger.SourceType,
            DedupeKey = dedupeKey,
            Status = FlowTriggerRecord.StatusPending,
            Payload = Truncate(payload, MaxPayloadChars)
        };
        var (inserted, existing) = await repository.TryAddRecordAsync(record, ct);
        if (!inserted)
        {
            return new WebhookResult(existing!, true);
        }

        await ExecuteAsync(record, trigger, context, sourceLabel, ct);
        return new WebhookResult(record, false);
    }

    /// <summary>执行一次记录：过滤器 → 定义解析 → 入参映射 → 发起实例；结果（含失败重试排期）写回记录</summary>
    private async Task ExecuteAsync(FlowTriggerRecord record, FlowTrigger trigger,
        IReadOnlyDictionary<string, object?> context, string sourceLabel, CancellationToken ct)
    {
        try
        {
            if (trigger.Enabled != 1)
            {
                record.Status = FlowTriggerRecord.StatusIgnored;
                record.Error = "触发器已停用";
                record.NextRetryAt = null;
                await repository.UpdateRecordAsync(record, ct);
                return;
            }

            if (!WorkflowCondition.Evaluate(trigger.Filter, WorkflowInputMapping.BuildFilterVariables(context), beans))
            {
                record.Status = FlowTriggerRecord.StatusIgnored;
                record.Error = "未通过过滤条件";
                record.NextRetryAt = null;
                await repository.UpdateRecordAsync(record, ct);
                return;
            }

            var definition = await ResolveDefinitionAsync(trigger, ct);
            var initiatorId = trigger.CreateBy ?? definition.CreateBy ?? 0;
            if (initiatorId <= 0)
            {
                throw new DomainException("触发器缺少发起人：请为触发器或流程定义保留创建人");
            }

            var variables = WorkflowInputMapping.Build(trigger.InputMapping, context);
            var businessId = ExtractBusinessId(variables) ?? $"TRG{record.Id}";
            var instanceId = await engine.StartFromTriggerAsync(definition, businessId, variables, initiatorId,
                $"触发器[{trigger.Name}]", ct);

            record.Status = FlowTriggerRecord.StatusSuccess;
            record.InstanceId = instanceId;
            record.Error = null;
            record.NextRetryAt = null;
            await repository.UpdateRecordAsync(record, ct);
            WorkflowTelemetry.RecordTriggerFired(trigger.SourceType, true);
            Log.LogInformation4(logger, trigger.Code, sourceLabel, instanceId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            record.RetryCount += 1;
            record.Status = FlowTriggerRecord.StatusFailed;
            record.Error = Truncate(ex.Message, 2000);
            record.NextRetryAt = record.RetryCount >= DefaultMaxRetry
                ? null
                : DateTime.UtcNow + ComputeRetryDelay(record.RetryCount);
            await repository.UpdateRecordAsync(record, ct);
            WorkflowTelemetry.RecordTriggerFired(trigger.SourceType, false);
            Log.LogWarning5(logger, ex, trigger.Code, record.DedupeKey);
        }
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
        string? eventName, long? outboxId)
    {
        var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["triggerCode"] = trigger.Code,
            ["receivedAt"] = DateTime.UtcNow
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

        // 非 JSON 请求体：只提供原始文本，过滤器/映射需显式使用 {{body}}
        context["body"] = payload ?? string.Empty;
        return context;
    }

    /// <summary>额外注入请求头与业务幂等键（Webhook 端点调用前使用）</summary>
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

    private static DateTime ComputeNextCronFire(FlowTrigger trigger, DateTime nowUtc)
        => WorkflowTriggerSchedule.ComputeNextFire(trigger.TimerCron, trigger.TimerTimezone, nowUtc);

    private static void EnsureSignature(FlowTrigger trigger, string timestamp, string nonce, string body,
        string signature)
    {
        var message = $"{timestamp}\n{nonce}\n{body}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(trigger.WebhookSecret!));
        var expected = Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(message)));
        var provided = signature.Trim().ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided)))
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

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "事件观察：触发器 {Code} 处理事件 {EventName} 失败")]
        public static partial void LogWarning2(ILogger logger, Exception exception, string code, string eventName);

        [LoggerMessage(Level = LogLevel.Warning, Message = "定时触发器 {Code} 执行失败")]
        public static partial void LogWarning3(ILogger logger, Exception exception, string code);

        [LoggerMessage(Level = LogLevel.Information, Message = "触发器 {Code} 发起成功（{Source}）：实例 {InstanceId}")]
        public static partial void LogInformation4(ILogger logger, string code, string source, long instanceId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "触发器 {Code} 发起失败（幂等键 {DedupeKey}），已按退避排期重试")]
        public static partial void LogWarning5(ILogger logger, Exception exception, string code, string dedupeKey);
    }
}
