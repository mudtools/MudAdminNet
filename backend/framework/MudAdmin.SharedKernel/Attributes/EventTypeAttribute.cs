namespace MudAdmin.SharedKernel.Attributes;

/// <summary>
/// 声明领域事件的稳定逻辑键：<c>{Context}.{EventName}.v{SchemaVersion}</c>。
/// 发件箱只以该键落库与反序列化，类名、命名空间或程序集改名不再影响历史消息解析；
/// 未标注本特性的具体领域事件在序列化时直接失败，避免静默写入无法回放的类型名。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class EventTypeAttribute : Attribute
{
    /// <param name="key">稳定逻辑键，必须形如 <c>{Context}.{EventName}.v{SchemaVersion}</c>（版本为正整数）</param>
    public EventTypeAttribute(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("领域事件稳定键不能为空", nameof(key));
        }

        var firstDot = key.IndexOf('.');
        var lastDot = key.LastIndexOf('.');
        // 上下文字段与事件名字段都必须非空（".Event.v1" / "Context..v1" 一律拒绝）
        var hasContextAndName = firstDot > 0 && lastDot > firstDot + 1;
        var version = 0;
        var hasVersion = lastDot >= 0
                         && lastDot + 2 < key.Length
                         && key[lastDot + 1] == 'v'
                         && int.TryParse(key[(lastDot + 2)..], out version)
                         && version >= 1;
        if (!hasContextAndName || !hasVersion)
        {
            throw new ArgumentException(
                $"领域事件稳定键必须形如 {{Context}}.{{EventName}}.v{{SchemaVersion}}：{key}", nameof(key));
        }

        Key = key;
        SchemaVersion = version;
    }

    /// <summary>稳定逻辑键（唯一，跨进程/跨版本不变）</summary>
    public string Key { get; }

    /// <summary>由键末段 <c>.v{n}</c> 解析出的模式版本</summary>
    public int SchemaVersion { get; }
}
