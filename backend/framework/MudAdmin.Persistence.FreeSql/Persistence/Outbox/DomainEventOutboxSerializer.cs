using System.Text.Json;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 领域事件序列化：以运行时具体类型写入 JSON，并把事件的稳定逻辑键与模式版本一并落库；
/// 反序列化只按稳定键查 <see cref="DomainEventTypeRegistry"/>，不再依赖程序集限定名或别名回退。
/// </summary>
public static class DomainEventOutboxSerializer
{
    /// <summary>发件箱载荷序列化选项（camelCase + 保留 null，保证反序列化往返一致）</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

    /// <summary>序列化为（稳定键、模式版本、JSON）</summary>
    public static (string EventType, int SchemaVersion, string Payload) Serialize(IDomainEvent domainEvent)
    {
        var type = domainEvent.GetType();
        return (DomainEventTypeRegistry.GetKey(type), DomainEventTypeRegistry.GetSchemaVersion(type),
            JsonSerializer.Serialize(domainEvent, type, JsonOptions));
    }

    /// <summary>按稳定键与 JSON 还原事件；键未注册或反序列化失败抛出明确异常（由派发器转死信）</summary>
    public static IDomainEvent Deserialize(string eventType, string payload)
    {
        var type = DomainEventTypeRegistry.Resolve(eventType)
                   ?? throw new InvalidOperationException($"无法解析领域事件稳定键：{eventType}");
        var domainEvent = JsonSerializer.Deserialize(payload, type, JsonOptions) as IDomainEvent
                          ?? throw new InvalidOperationException($"领域事件反序列化结果不是 IDomainEvent：{eventType}");
        return domainEvent;
    }

    /// <summary>按落库的稳定键解析事件 CLR 类型；未注册返回 null。
    /// 供派发器在抢占前判定本进程是否有消费者（键未注册时无从判定，交回原有死信语义）。</summary>
    public static Type? ResolveType(string eventType) => DomainEventTypeRegistry.Resolve(eventType);
}
