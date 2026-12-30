namespace MudAdmin.Infrastructure.Abstractions.Http;

/// <summary>
/// 出站客户端总登记册（全仓出站只经此清单）：每项对应一个真实出口，
/// 是"每个出口有登记分类策略"的强制数据来源；新增出口未登记即无法解析（fail-fast）。
/// </summary>
public static class OutboundClientCatalog
{
    private static readonly IReadOnlyList<OutboundClientRegistration> All =
    [
        new(OutboundClientKeys.AiWebSearch, OutboundClientCategory.PublicApi, "AI Web 搜索 ",
            TimeSpan.FromSeconds(100), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: true, PinVerifiedIp: true),
        new(OutboundClientKeys.McpClient, OutboundClientCategory.PublicApi, "MCP ",
            TimeSpan.FromSeconds(30), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.Rerank, OutboundClientCategory.TrustedInternal, "重排模型网关 ",
            TimeSpan.FromSeconds(100), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: false),
        new(OutboundClientKeys.ExternalParser, OutboundClientCategory.TrustedInternal, "外部文档解析 ",
            Timeout.InfiniteTimeSpan, Retryable: false, MaxResponseBytes: null, AutomaticDecompression: true, PinVerifiedIp: false),
        new(OutboundClientKeys.SocialAuth, OutboundClientCategory.PublicApi, "社交 OAuth ",
            TimeSpan.FromSeconds(15), Retryable: true, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.InstallProbe, OutboundClientCategory.TrustedInternal, "安装期 Qdrant 探测 ",
            TimeSpan.FromSeconds(30), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: false),
        new(OutboundClientKeys.Sms, OutboundClientCategory.PublicApi, "短信厂商接口 ",
            TimeSpan.FromSeconds(10), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.Fcm, OutboundClientCategory.PublicApi, "FCM 推送 ",
            TimeSpan.FromSeconds(10), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.Apns, OutboundClientCategory.PublicApi, "APNs 推送 ",
            TimeSpan.FromSeconds(10), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.FormOptions, OutboundClientCategory.PublicApi, "表单远程数据源 ",
            TimeSpan.FromSeconds(100), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.Qdrant, OutboundClientCategory.TrustedInternal, "Qdrant 向量库 ",
            TimeSpan.FromSeconds(30), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: false),
        new(OutboundClientKeys.WorkflowAutomation, OutboundClientCategory.PublicApi, "自动化 HTTP ",
            TimeSpan.FromSeconds(10), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.WorkflowConnector, OutboundClientCategory.PublicApi, "自动化 HTTP ",
            TimeSpan.FromSeconds(60), Retryable: false, MaxResponseBytes: null, AutomaticDecompression: false, PinVerifiedIp: true),
        new(OutboundClientKeys.AiRemoteFile, OutboundClientCategory.PublicApi, "远程文件 ",
            Timeout.InfiniteTimeSpan, Retryable: false, MaxResponseBytes: 100 * 1024 * 1024, AutomaticDecompression: true, PinVerifiedIp: true),
        new(OutboundClientKeys.AiModel, OutboundClientCategory.TrustedInternal, "AI 模型端点 ",
            Timeout.InfiniteTimeSpan, Retryable: false, MaxResponseBytes: 64 * 1024 * 1024, AutomaticDecompression: false, PinVerifiedIp: false),
        new(OutboundClientKeys.AiDecisionHead, OutboundClientCategory.PublicApi, "外置判定头 ",
            TimeSpan.FromSeconds(30), Retryable: false, MaxResponseBytes: 1024 * 1024, AutomaticDecompression: false, PinVerifiedIp: true),
    ];

    /// <summary>全部登记项（只读）。</summary>
    public static IReadOnlyList<OutboundClientRegistration> Registrations => All;

    /// <summary>按键取登记项；未登记即抛异常（新增出口必须先登记，禁止隐式默认行为）。</summary>
    public static OutboundClientRegistration Require(string clientKey)
    {
        foreach (var registration in All)
        {
            if (string.Equals(registration.Key, clientKey, StringComparison.Ordinal))
            {
                return registration;
            }
        }

        throw new InvalidOperationException(
            $"出站客户端[{clientKey}]未登记于 OutboundClientCatalog：请先登记分类/超时/体积策略");
    }
}
