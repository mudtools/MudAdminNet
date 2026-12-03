namespace MudAdmin.Api.Contracts.Context;

/// <summary>
/// 当前请求所属客户端域（admin / biz / app）。
/// <para>
/// 真相源只有一条链路：已验签 token 的 <c>clientid</c> → sys_client 策略 → <c>domain</c>
/// （与 <c>GetRoutersQueryHandler</c> 的菜单域判定完全同源）。
/// 未登录、无 clientid 或客户端未登记时返回 <c>null</c>，调用方必须按"仅管理端可见"的保守口径处理，
/// <b>不得</b>把 null 解释为"全部可见"。
/// </para>
/// </summary>
public interface ICurrentClientDomain
{
    /// <summary>解析当前请求的客户端域；同一请求作用域内只查一次。</summary>
    ValueTask<string?> GetDomainAsync(CancellationToken ct = default);
}
