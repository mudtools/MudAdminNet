namespace RuoYi.SharedKernel.Options;

/// <summary>
/// 短信配置（对应源 sms4j blends 多配置，docs §5.9）：
/// 支持按 configKey 配置多套厂商账号，<see cref="DefaultConfigKey"/> 未指定时取第一套有效配置；
/// <see cref="Provider"/> 为 logging 时退化为日志实现（开发环境零依赖）。
/// </summary>
public sealed class SmsOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Sms";

    /// <summary>是否启用真实发送（关闭时按 logging 语义只记日志）</summary>
    public bool Enabled { get; set; }

    /// <summary>默认服务商：logging / aliyun</summary>
    public string Provider { get; set; } = "logging";

    /// <summary>默认厂商配置 key（对应 Configs 的键）</summary>
    public string? DefaultConfigKey { get; set; }

    /// <summary>厂商配置集合（key = configKey，如 aliyun / aliyun-backup）</summary>
    public Dictionary<string, SmsProviderConfig> Configs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>取默认配置：优先 DefaultConfigKey，否则第一套含 AccessKeyId 的配置</summary>
    public SmsProviderConfig? ResolveDefaultConfig()
    {
        if (!Enabled)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(DefaultConfigKey)
            && Configs.TryGetValue(DefaultConfigKey, out var preferred)
            && preferred.IsUsable)
        {
            return preferred;
        }

        return Configs.Values.FirstOrDefault(config => config.IsUsable);
    }
}

/// <summary>单个短信厂商配置（账号 + 签名 + 模板）</summary>
public sealed class SmsProviderConfig
{
    /// <summary>服务商标识：aliyun（默认）/ logging</summary>
    public string Provider { get; set; } = "aliyun";

    /// <summary>AccessKeyId</summary>
    public string? AccessKeyId { get; set; }

    /// <summary>AccessKeySecret</summary>
    public string? AccessKeySecret { get; set; }

    /// <summary>短信签名（控制台已审核通过的签名名称）</summary>
    public string? SignName { get; set; }

    /// <summary>默认模板编码（调用方未指定时使用）</summary>
    public string? TemplateCode { get; set; }

    /// <summary>地域（阿里云 RegionId）</summary>
    public string? RegionId { get; set; } = "cn-hangzhou";

    /// <summary>服务端点（默认阿里云短信 OpenAPI）</summary>
    public string? Endpoint { get; set; }

    /// <summary>配置是否可用于真实发送</summary>
    public bool IsUsable => !string.IsNullOrWhiteSpace(AccessKeyId)
                            && !string.IsNullOrWhiteSpace(AccessKeySecret)
                            && !string.IsNullOrWhiteSpace(SignName);
}
