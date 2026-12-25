namespace MudAdmin.SharedKernel.Attributes;

/// <summary>
/// 声明 Inbox 去重用的处理器稳定逻辑键：<c>{Scope}.{HandlerName}.v{SchemaVersion}</c>。
/// sys_event_inbox.handler_name 只以该键落库，类名、命名空间或程序集改名不再影响历史行归一；
/// 未标注本特性且未标注 <see cref="SkipInboxAttribute"/> 的消费者在启动自检与首次投递时直接失败。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class InboxHandlerAttribute : Attribute
{
    /// <param name="key">稳定逻辑键，必须形如 <c>{Scope}.{HandlerName}.v{SchemaVersion}</c>（版本为正整数）</param>
    public InboxHandlerAttribute(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Inbox 处理器稳定键不能为空", nameof(key));
        }

        var firstDot = key.IndexOf('.');
        var lastDot = key.LastIndexOf('.');
        // 作用域字段与处理器名字段都必须非空（".Handler.v1" / "Scope..v1" 一律拒绝）
        var hasScopeAndName = firstDot > 0 && lastDot > firstDot + 1;
        var version = 0;
        var hasVersion = lastDot >= 0
                         && lastDot + 2 < key.Length
                         && key[lastDot + 1] == 'v'
                         && int.TryParse(key[(lastDot + 2)..], out version)
                         && version >= 1;
        if (!hasScopeAndName || !hasVersion)
        {
            throw new ArgumentException(
                $"Inbox 处理器稳定键必须形如 {{Scope}}.{{HandlerName}}.v{{SchemaVersion}}：{key}", nameof(key));
        }

        Key = key;
        SchemaVersion = version;
    }

    /// <summary>稳定逻辑键（全局唯一，跨进程/跨版本不变）</summary>
    public string Key { get; }

    /// <summary>由键末段 <c>.v{n}</c> 解析出的模式版本</summary>
    public int SchemaVersion { get; }
}
