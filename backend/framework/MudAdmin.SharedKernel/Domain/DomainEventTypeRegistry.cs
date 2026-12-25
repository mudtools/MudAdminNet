using System.Reflection;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.SharedKernel.Domain;

/// <summary>
/// 领域事件稳定键注册表：扫描已加载程序集中标注 <see cref="EventTypeAttribute"/> 的
/// <see cref="IDomainEvent"/> 实现，建立「逻辑键 → 事件类型」的唯一映射。
/// 发件箱只按该键落库与反序列化；键重复或事件未标注均在首次访问时 fail-fast。
/// </summary>
public static class DomainEventTypeRegistry
{
    private static readonly Lazy<IReadOnlyDictionary<string, EventTypeRegistration>> Registry = new(
        Build, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>全部注册项（只读快照，供门禁与诊断使用）</summary>
    public static IReadOnlyDictionary<string, EventTypeRegistration> All => Registry.Value;

    /// <summary>取事件类型的稳定键；未标注 <see cref="EventTypeAttribute"/> 时抛出明确异常</summary>
    public static string GetKey(Type eventType) => GetRegistration(eventType).Key;

    /// <summary>取事件类型的模式版本；未标注 <see cref="EventTypeAttribute"/> 时抛出明确异常</summary>
    public static int GetSchemaVersion(Type eventType) => GetRegistration(eventType).SchemaVersion;

    /// <summary>按稳定键解析事件类型；键未注册返回 null（由调用方决定死信或跳过）</summary>
    public static Type? Resolve(string key)
        => Registry.Value.TryGetValue(key, out var registration) ? registration.EventType : null;

    private static EventTypeRegistration GetRegistration(Type eventType)
    {
        foreach (var registration in Registry.Value.Values)
        {
            if (registration.EventType == eventType)
            {
                return registration;
            }
        }

        throw new InvalidOperationException(
            $"领域事件 {eventType.FullName} 未标注 [EventType(\"{{Context}}.{{EventName}}.v{{SchemaVersion}}\")]，无法解析稳定键");
    }

    private static Dictionary<string, EventTypeRegistration> Build()
    {
        var byKey = new Dictionary<string, EventTypeRegistration>(StringComparer.Ordinal);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
            {
                continue;
            }

            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(static type => type is not null).Cast<Type>().ToArray();
            }
            catch
            {
                // 动态/反射受限程序集无法枚举时不阻塞其它来源
                continue;
            }

            foreach (var type in types)
            {
                if (type is not { IsClass: true, IsAbstract: false }
                    || !typeof(IDomainEvent).IsAssignableFrom(type))
                {
                    continue;
                }

                var attribute = type.GetCustomAttribute<EventTypeAttribute>(inherit: false);
                if (attribute is null)
                {
                    continue;
                }

                var registration = new EventTypeRegistration(attribute.Key, attribute.SchemaVersion, type);
                if (byKey.TryGetValue(attribute.Key, out var existing))
                {
                    throw new InvalidOperationException(
                        $"领域事件稳定键重复：{attribute.Key} 同时被 {existing.EventType.FullName} 与 {type.FullName} 声明");
                }

                byKey.Add(attribute.Key, registration);
            }
        }

        return byKey;
    }
}

/// <summary>一条领域事件稳定键注册项</summary>
/// <param name="Key">稳定逻辑键</param>
/// <param name="SchemaVersion">模式版本（由键末段解析）</param>
/// <param name="EventType">事件 CLR 类型</param>
public sealed record EventTypeRegistration(string Key, int SchemaVersion, Type EventType);
