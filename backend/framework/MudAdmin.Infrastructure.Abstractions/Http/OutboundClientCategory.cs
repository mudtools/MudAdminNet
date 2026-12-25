namespace MudAdmin.Infrastructure.Abstractions.Http;

/// <summary>
/// 出站客户端分类（统一收口后的唯一策略口径）：
/// <list type="bullet">
/// <item><see cref="PublicApi"/>：公网 API，连接层固定已校验的公网地址（防 SSRF / DNS 重绑定）；</item>
/// <item><see cref="TrustedInternal"/>：受控登记的可信端点（部署注入的内网服务 / 本地推理等），只做传输硬化，不做公网校验。</item>
/// </list>
/// </summary>
public enum OutboundClientCategory
{
    /// <summary>公网 API（强制公网地址校验）</summary>
    PublicApi,

    /// <summary>受控登记的可信端点</summary>
    TrustedInternal
}
