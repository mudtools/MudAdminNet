namespace MudAdmin.SharedKernel.Options;

/// <summary>原生推送配置；私钥只能由部署环境或密钥存储注入，禁止写入仓库配置。</summary>
public sealed class NativePushOptions
{
    public const string SectionName = "NativePush";

    /// <summary>是否启用原生推送，默认关闭。</summary>
    public bool Enabled { get; set; }

    /// <summary>Android 使用的 Firebase Cloud Messaging 配置。</summary>
    public NativePushFcmOptions Fcm { get; set; } = new();

    /// <summary>iOS 使用的 Apple Push Notification service 配置。</summary>
    public NativePushApnsOptions Apns { get; set; } = new();
}

/// <summary>FCM 服务账号配置。</summary>
public sealed class NativePushFcmOptions
{
    public string? ProjectId { get; set; }

    public string? ClientEmail { get; set; }

    /// <summary>P-256 PKCS#8 PEM 私钥，仅允许部署注入。</summary>
    public string? PrivateKey { get; set; }

    public string TokenUri { get; set; } = "https://oauth2.googleapis.com/token";

    /// <summary>是否声明了任一 FCM 配置，用于区分完整未配置与不完整配置。</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ProjectId)
                                || !string.IsNullOrWhiteSpace(ClientEmail)
                                || !string.IsNullOrWhiteSpace(PrivateKey);

    public bool IsUsable => !string.IsNullOrWhiteSpace(ProjectId)
                            && !string.IsNullOrWhiteSpace(ClientEmail)
                            && !string.IsNullOrWhiteSpace(PrivateKey);
}

/// <summary>APNs Provider Token 配置。</summary>
public sealed class NativePushApnsOptions
{
    public const string ProductionHost = "api.push.apple.com";
    public const string SandboxHost = "api.sandbox.push.apple.com";

    public string? TeamId { get; set; }

    public string? KeyId { get; set; }

    /// <summary>P-256 PKCS#8 PEM 私钥，仅允许部署注入。</summary>
    public string? PrivateKey { get; set; }

    public string? BundleId { get; set; }

    public string Host { get; set; } = ProductionHost;

    public bool UseSandbox { get; set; }

    /// <summary>是否声明了任一 APNs 配置，用于区分完整未配置与不完整配置。</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(TeamId)
                                || !string.IsNullOrWhiteSpace(KeyId)
                                || !string.IsNullOrWhiteSpace(PrivateKey)
                                || !string.IsNullOrWhiteSpace(BundleId);

    public bool IsUsable => !string.IsNullOrWhiteSpace(TeamId)
                            && !string.IsNullOrWhiteSpace(KeyId)
                            && !string.IsNullOrWhiteSpace(PrivateKey)
                            && !string.IsNullOrWhiteSpace(BundleId);

    /// <summary>沙箱开关切换默认主机；显式自定义主机保持不变。</summary>
    public string ResolveHost()
    {
        if (UseSandbox
            && (string.IsNullOrWhiteSpace(Host)
                || string.Equals(Host, ProductionHost, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Host, SandboxHost, StringComparison.OrdinalIgnoreCase)))
        {
            return SandboxHost;
        }

        return string.IsNullOrWhiteSpace(Host) ? ProductionHost : Host;
    }
}