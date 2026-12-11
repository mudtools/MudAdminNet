using System.Text.Json;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 领域事件序列化：以运行时具体类型写入 JSON，并把类型名一并落库；
/// 反序列化按 AssemblyQualifiedName 解析（版本漂移时回退到已加载程序集按 FullName 匹配）。
/// </summary>
public static class DomainEventOutboxSerializer
{
    /// <summary>发件箱载荷序列化选项（camelCase + 保留 null，保证反序列化往返一致）</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

    /// <summary>序列化为（类型名、短类型名、JSON）</summary>
    public static (string EventType, string EventName, string Payload) Serialize(IDomainEvent domainEvent)
    {
        var type = domainEvent.GetType();
        var eventType = type.AssemblyQualifiedName
                        ?? throw new InvalidOperationException($"事件类型缺少程序集限定名：{type.FullName}");
        return (eventType, type.Name, JsonSerializer.Serialize(domainEvent, type, JsonOptions));
    }

    /// <summary>按类型名与 JSON 还原事件；类型缺失或反序列化失败抛出明确异常</summary>
    public static IDomainEvent Deserialize(string eventType, string payload)
    {
        var type = ResolveType(eventType)
                   ?? throw new InvalidOperationException($"无法解析领域事件类型：{eventType}");
        var domainEvent = JsonSerializer.Deserialize(payload, type, JsonOptions) as IDomainEvent
                          ?? throw new InvalidOperationException($"领域事件反序列化结果不是 IDomainEvent：{eventType}");
        return domainEvent;
    }

    /// <summary>按落库的类型名解析事件 CLR 类型；解析失败返回 null。
    /// 供派发器在抢占前判定本进程是否有消费者（类型都缺失时无从判定，交回原有死信语义）。</summary>
    public static Type? ResolveType(string eventType)
    {
        var type = Type.GetType(eventType, throwOnError: false);
        if (type is not null)
        {
            return type;
        }

        // 程序集版本升级后 AssemblyQualifiedName 可能失效：按 FullName 在已加载程序集中回退匹配
        var fullName = eventType.Split(',')[0];
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            type = assembly.GetType(fullName, throwOnError: false);
            if (type is not null)
            {
                return type;
            }
        }
        return null;
    }
}
