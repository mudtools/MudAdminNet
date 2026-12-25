namespace MudAdmin.Infrastructure.Abstractions.Http;

/// <summary>
/// 单个出站出口的登记项（清单化 runbook 的唯一数据来源）：
/// 键、分类、用途、超时、是否可重试、响应体上限、是否自动解压、是否固定已验证 IP。
/// 全部现有出口必须在 <see cref="OutboundClientCatalog"/> 登记，未登记的键在解析时 fail-fast。
/// </summary>
public sealed record OutboundClientRegistration(
    string Key,
    OutboundClientCategory Category,
    string Purpose,
    TimeSpan Timeout,
    bool Retryable,
    int? MaxResponseBytes,
    bool AutomaticDecompression,
    bool PinVerifiedIp);
