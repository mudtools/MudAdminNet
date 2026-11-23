namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// Web 宿主行为配置（配置节 <c>Web</c>）：管道级开关与可信代理链。
/// 与 <c>WebPipelineExtensions</c> 绑定的其余节互补——本类只承载宿主启动期决策所需的键。
/// </summary>
public sealed class WebOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Web";

    /// <summary>是否启用 HTTPS 跳转（生产由入口网关终止 TLS，默认关闭）</summary>
    public bool HttpsRedirection { get; set; }

    /// <summary>
    /// 可信代理地址/网段（如 "172.18.0.0/16" 或网关内网 IP）：非空时启用 ForwardedHeaders 还原真实客户端 IP；
    /// 为空时 XFF 头被完全忽略（不可伪造）。
    /// </summary>
    public string[] KnownProxies { get; set; } = [];
}
