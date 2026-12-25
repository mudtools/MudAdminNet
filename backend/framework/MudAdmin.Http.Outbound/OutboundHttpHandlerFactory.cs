using System.Net;

using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Http.Outbound;

/// <summary>
/// 出站主 Handler 工厂（唯一）：按登记项把分类策略落成统一的传输护栏——
/// 禁代理 / 禁自动重定向 / 禁 Cookie、可选固定已验证公网 IP（防 DNS 重绑定）、可选响应体上限。
/// 调用方不再各自拼装 SocketsHttpHandler，出站策略因此只有一处实施点。
/// </summary>
public sealed class OutboundHttpHandlerFactory
{
    /// <summary>按登记项创建供命名客户端使用的主 Handler（生命周期由 HttpClientFactory 托管）。</summary>
    public static HttpMessageHandler CreateHandler(OutboundClientRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = registration.AutomaticDecompression
                ? DecompressionMethods.All
                : DecompressionMethods.None,
            ConnectCallback = registration.PinVerifiedIp
                ? PublicAddressGuard.CreateConnectCallback(registration.Purpose)
                : null
        };

        return registration.MaxResponseBytes is { } maxResponseBytes
            ? new ResponseSizeCapHandler(handler, registration.Key, maxResponseBytes)
            : handler;
    }
}
