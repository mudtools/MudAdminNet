using System.Net.Http;

using MudAdmin.Infrastructure.Abstractions.Http;

namespace MudAdmin.Http.Outbound;

/// <summary>
/// 统一出站端口的唯一实现：按键从工厂取客户端；未登记键 fail-fast（防止绕过登记册私自出站）。
/// 客户端实例由 <c>IHttpClientFactory</c> 托管生命周期，调用方不得释放。
/// </summary>
public sealed class OutboundHttpClient(IHttpClientFactory httpClientFactory) : IOutboundHttpClient
{
    public HttpClient CreateClient(string clientKey)
    {
        ArgumentNullException.ThrowIfNull(clientKey);
        OutboundClientCatalog.Require(clientKey);
        return httpClientFactory.CreateClient(clientKey);
    }
}
