using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Application.System;

/// <summary>
/// 跨模块消息服务实现（对应源 SysMessageServiceImpl implements MessageService，docs/需求说明-01-系统基础设施.md）：
/// Send* 直发当前节点在线会话（不落库）；Publish* 先落库 sys_message（消息盒子）再经主题广播。
/// 分类/标题/内容解析规则与源端一致（supportsMessageBox → resolveCategory/resolveTitle/resolveContent）。
/// 无状态，可单例注册；仓储与推送端口均为 Scoped/Singleton 安全依赖。
/// </summary>
public sealed class SysMessageService(
    ISysMessageRepository repository,
    IPushSessionManager push) : IMessageService
{
    /// <summary>全局广播用户标识（源 GLOBAL_USER_IDS；所有用户可见）</summary>
    private const string GlobalUserIds = "0";

    /// <summary>dataJson 序列化选项（camelCase + 忽略 null，与全局 JSON 管线一致）</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public Task SendMessageAsync(long userId, string message, CancellationToken ct = default)
        => SendMessageAsync(userId, PushPayload.Of(PushType.Message, PushSource.Backend, message), ct);

    public async Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default)
    {
        if (payload is null)
        {
            return;
        }
        await push.SendMessageAsync(userId, payload, ct);
    }

    public async Task SendMessageAsync(PushPayload payload, CancellationToken ct = default)
    {
        if (payload is null)
        {
            return;
        }
        await push.SendMessageAsync(payload, ct);
    }

    public Task PublishMessageAsync(IReadOnlyList<long> userIds, PushPayload payload,
        CancellationToken ct = default)
        => PublishMessageWithStoredPayloadAsync(userIds, payload, ct);

    public async Task<PushPayload?> PublishMessageWithStoredPayloadAsync(IReadOnlyList<long> userIds,
        PushPayload payload, CancellationToken ct = default)
    {
        if (payload is null)
        {
            return null;
        }
        var stored = await StoreAsync(userIds, payload, ct);
        await push.PublishMessageAsync(PushDto.Of(userIds, stored), ct);
        return stored;
    }

    public Task PublishAllAsync(PushPayload payload, CancellationToken ct = default)
        => PublishAllWithStoredPayloadAsync(payload, ct);

    public async Task<PushPayload?> PublishAllWithStoredPayloadAsync(PushPayload payload,
        CancellationToken ct = default)
    {
        if (payload is null)
        {
            return null;
        }
        var stored = await StoreAsync(null, payload, ct);
        await push.PublishAllAsync(stored, ct);
        return stored;
    }

    /// <summary>
    /// 存储消息到消息盒子（对应源 storeMessage）：仅消息/通知类型落库（排除 LLM），
    /// 落库后回填 MessageId，供前端收件箱与推送体关联。
    /// 事务边界：落库与发布分属两阶段（源端同样如此）；在事务命令内调用时消息与业务同事务。
    /// </summary>
    private async Task<PushPayload> StoreAsync(IReadOnlyList<long>? userIds, PushPayload payload,
        CancellationToken ct)
    {
        if (!PushMessageRules.Supports(payload))
        {
            return payload;
        }

        var entity = new SysMessage
        {
            Category = PushMessageRules.ResolveCategory(payload),
            Type = payload.Type,
            Source = payload.Source,
            Title = PushMessageRules.ResolveTitle(payload),
            Message = payload.Message,
            Content = PushMessageRules.ResolveNoticeContent(payload),
            DataJson = payload.Data is null ? null : JsonSerializer.Serialize(payload.Data, JsonOptions),
            Path = payload.Path,
            SendUserIds = userIds is null or { Count: 0 } ? GlobalUserIds : string.Join(",", userIds)
        };

        await repository.AddAsync(entity, ct);
        return payload with { MessageId = entity.MessageId };
    }

}