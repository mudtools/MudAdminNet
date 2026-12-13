using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Application.System;

/// <summary>站内消息落库与 SSE 发布成功后的原生推送旁路；失败不影响业务消息结果。</summary>
public sealed partial class NativePushMessageService(
    SysMessageService messages,
    IUserDeviceStore devices,
    INativePushSender sender,
    ILogger<NativePushMessageService> logger) : IMessageService
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public Task SendMessageAsync(long userId, string message, CancellationToken ct = default)
        => messages.SendMessageAsync(userId, message, ct);

    public Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default)
        => messages.SendMessageAsync(userId, payload, ct);

    public Task SendMessageAsync(PushPayload payload, CancellationToken ct = default)
        => messages.SendMessageAsync(payload, ct);

    public async Task PublishMessageAsync(IReadOnlyList<long> userIds, PushPayload payload,
        CancellationToken ct = default)
    {
        var stored = await messages.PublishMessageWithStoredPayloadAsync(userIds, payload, ct);
        if (stored is not null)
        {
            await NotifyAsync(userIds is { Count: > 0 } ? userIds : null, stored, ct);
        }
    }

    public async Task PublishAllAsync(PushPayload payload, CancellationToken ct = default)
    {
        var stored = await messages.PublishAllWithStoredPayloadAsync(payload, ct);
        if (stored is not null)
        {
            await NotifyAsync(null, stored, ct);
        }
    }

    private async Task NotifyAsync(IReadOnlyList<long>? userIds, PushPayload payload, CancellationToken ct)
    {
        if (!PushMessageRules.Supports(payload))
        {
            return;
        }
        try
        {
            var targets = await devices.ListTargetsAsync(userIds, ct);
            if (targets.Count == 0)
            {
                return;
            }
            var message = CreateMessage(payload);
            foreach (var target in targets)
            {
                try
                {
                    var invalid = await sender.SendAsync(target, message, ct);
                    foreach (var removed in invalid)
                    {
                        await devices.DeleteAsync(removed.UserId, removed.DeviceId, removed.PushToken, ct);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.SendFailed(logger, ex.GetType().Name, target.UserId, target.DeviceId);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.TargetsFailed(logger, ex.GetType().Name);
        }
    }

    private static NativePushMessage CreateMessage(PushPayload payload)
    {
        var data = new Dictionary<string, string>
        {
            ["messageId"] = payload.MessageId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["type"] = payload.Type,
            ["source"] = payload.Source,
            ["path"] = payload.Path ?? string.Empty,
            ["data"] = payload.Data is null
                ? string.Empty
                : JsonSerializer.Serialize(payload.Data, JsonOptions)
        };
        var content = payload.Message;
        if (string.IsNullOrWhiteSpace(content))
        {
            content = PushMessageRules.ResolveNoticeContent(payload);
        }
        return new NativePushMessage(
            string.IsNullOrWhiteSpace(payload.Message) ? PushMessageRules.ResolveTitle(payload) : "新消息",
            content ?? "您有一条新消息",
            data);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "原生推送发送失败（用户 {UserId}，设备 {DeviceId}，异常 {ExceptionType}）")]
        public static partial void SendFailed(ILogger logger, string exceptionType, long userId, string deviceId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "原生推送目标读取失败（异常 {ExceptionType}），已跳过旁路发送")]
        public static partial void TargetsFailed(ILogger logger, string exceptionType);
    }
}