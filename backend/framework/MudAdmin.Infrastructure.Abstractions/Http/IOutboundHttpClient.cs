using System.Net.Http;

namespace MudAdmin.Infrastructure.Abstractions.Http;

/// <summary>
/// 统一出站 HTTP 端口（全仓唯一出站入口）：按 <see cref="OutboundClientCatalog"/> 登记的键获取客户端。
/// 策略（公网校验 / 可信端点）、禁代理 / 重定向 / Cookie、超时、重试、响应体上限等护栏
/// 全部由唯一适配器（<c>MudAdmin.Http.Outbound</c>）在管道层统一实施，调用方不再自行装配 Handler。
/// </summary>
public interface IOutboundHttpClient
{
    /// <summary>按已登记键创建客户端；未登记键 fail-fast。返回实例由工厂托管生命周期，调用方不得释放。</summary>
    HttpClient CreateClient(string clientKey);
}
