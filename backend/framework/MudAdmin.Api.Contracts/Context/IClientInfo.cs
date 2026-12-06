namespace MudAdmin.Api.Contracts.Context;

/// <summary>
/// 请求来源信息端口（登录日志/操作日志需要 IP、浏览器、操作系统）。
/// 实现位于表示层（Api，从 HttpContext 解析），基础设施层注入使用，避免基础设施依赖 HTTP。
/// </summary>
public interface IClientInfo
{
    /// <summary>客户端 IP（未在请求上下文时返回 null）</summary>
    string? Ip { get; }

    /// <summary>浏览器类型（源端 Browser 字段）</summary>
    string? Browser { get; }

    /// <summary>操作系统（源端 Os 字段）</summary>
    string? Os { get; }

    /// <summary>原始 User-Agent（访问日志直接落库，不再用 <see cref="Browser"/> 冒充）。</summary>
    string? UserAgent => null;

    /// <summary>当前请求路径；无 HTTP 上下文或测试替身未提供时返回 null。</summary>
    string? RequestPath => null;

    /// <summary>请求头 ClientID；无 HTTP 上下文或测试替身未提供时返回 null。</summary>
    string? ClientId => null;
}
