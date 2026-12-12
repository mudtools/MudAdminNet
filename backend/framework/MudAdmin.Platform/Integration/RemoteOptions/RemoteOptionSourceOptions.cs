namespace MudAdmin.Platform.Integration.RemoteOptions;

/// <summary>
/// 表单远程数据源配置（Workflow:Form）：只登记 sourceKey → 地址，
/// 设计器与运行时都只能引用 sourceKey，不接受任意 URL。
/// 出站白名单统一由 <c>Outbound:FormOptions</c> 表达，本类不再持有第二份白名单。
/// </summary>
public sealed class RemoteOptionSourceOptions
{
    public const string SectionName = "Workflow:Form";

    /// <summary>已登记数据源：键为 sourceKey</summary>
    public Dictionary<string, RemoteOptionSourceConfig> OptionSources { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>单个远程数据源登记项</summary>
public sealed class RemoteOptionSourceConfig
{
    /// <summary>数据源地址（必须为 https）</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>单次请求超时（毫秒，1000~10000）</summary>
    public int TimeoutMs { get; set; } = 5000;

    /// <summary>结果缓存秒数（0 表示不缓存，上限 3600）</summary>
    public int CacheSeconds { get; set; } = 60;
}
