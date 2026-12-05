namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 请求本地化配置（对应源 MessageSource + LocaleResolver，docs/需求说明-01-系统基础设施.md 第 8 级）。
/// 由 UseRequestLocalization 消费：Accept-Language → CultureInfo.CurrentCulture。
/// </summary>
public sealed class LocalizationOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Localization";

    /// <summary>是否启用（关闭时仍注册本地化服务，仅不挂中间件）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>默认语言</summary>
    public string DefaultCulture { get; set; } = "zh-CN";

    /// <summary>支持的语言列表</summary>
    public string[] SupportedCultures { get; set; } = ["zh-CN", "en-US"];
}
