using Microsoft.Extensions.Configuration;

using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Hosting.Configuration.Consistency;

/// <summary>
/// 配置自检上下文：唯一允许直接接触 <see cref="IConfiguration"/> 原始字符串的启动自检入口。
/// 规则类只经本上下文读取键值/段落，配置裸读白名单门禁据此收口。
/// </summary>
internal sealed class ConfigCheckContext(IConfiguration configuration, string environmentName, string? hostRole)
{
    public string EnvironmentName { get; } = environmentName;

    public string? HostRole { get; } = hostRole;

    public bool IsDevelopmentLike => HostEnvironmentNames.IsDevelopmentLike(EnvironmentName);

    public string? Get(string key) => configuration[key];

    public T GetValue<T>(string key, T defaultValue) => configuration.GetValue(key, defaultValue) ?? defaultValue;

    /// <summary>读取可空值类型键；未配置返回 null（区别于 <see cref="GetValue{T}"/> 的默认值语义）。</summary>
    public T? GetValueOrNull<T>(string key) where T : struct => configuration.GetValue<T?>(key);

    public IConfigurationSection GetSection(string key) => configuration.GetSection(key);
}

/// <summary>单域配置一致性规则：无状态、无 DI，按声明顺序被执行。</summary>
internal interface IConfigConsistencyRule
{
    IReadOnlyList<ConfigIssue> Evaluate(ConfigCheckContext context);
}
