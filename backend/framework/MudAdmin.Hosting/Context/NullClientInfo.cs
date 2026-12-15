using MudAdmin.Api.Contracts.Context;

namespace MudAdmin.Infrastructure.Context;

/// <summary>
/// 请求来源端口的空实现：供无 HTTP 上下文的宿主（Worker/测试）使用。
/// Api 宿主会用 <c>HttpClientInfoAccessor</c> 覆盖（Replace），不要在多处重复注册。
/// </summary>
public sealed class NullClientInfo : IClientInfo
{
    public string? Ip => null;

    public string? Browser => null;

    public string? Os => null;
}
