using System.Collections.Concurrent;
using System.Reflection;

using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Persistence.FreeSql.Persistence.Inbox;

/// <summary>
/// Inbox 处理器稳定键解析：优先取 <see cref="InboxHandlerAttribute"/> 声明的稳定键，
/// <see cref="SkipInboxAttribute"/> 旁路者不解析；既未标注稳定键又未旁路的消费者立即抛错，
/// 杜绝以类型 FullName 作去重键导致的改名/搬程序集漂移。
/// </summary>
public static class InboxHandlerKeys
{
    private static readonly ConcurrentDictionary<Type, string> Cache = new();

    /// <summary>是否显式旁路 Inbox（纯日志/只读/自带幂等键的外部 I/O 处理器）</summary>
    public static bool IsSkipped(Type handlerType)
        => Attribute.IsDefined(handlerType, typeof(SkipInboxAttribute), inherit: false);

    /// <summary>取处理器稳定键；未标注 [InboxHandler] 时抛出明确异常（启动自检与首次投递共用）。</summary>
    public static string ResolveKey(Type handlerType)
        => Cache.GetOrAdd(handlerType, static type =>
        {
            var attribute = type.GetCustomAttribute<InboxHandlerAttribute>(inherit: false);
            if (attribute is null)
            {
                throw new InvalidOperationException(
                    $"通知处理器 {type.FullName} 未标注 [InboxHandler(\"{{Scope}}.{{HandlerName}}.v{{SchemaVersion}}\")]，" +
                    "无法解析 Inbox 稳定去重键（如属纯日志/只读旁路，请改用 [SkipInbox]）");
            }

            return attribute.Key;
        });
}
