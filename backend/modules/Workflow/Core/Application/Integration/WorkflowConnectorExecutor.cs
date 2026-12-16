using System.Net;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 连接器执行器（纯门面）：受控出站 HTTP 调用的编排入口。
/// 仅 https、域名白名单、禁重定向与 Cookie；Header 在保存期和变量替换后均校验。
/// 仅网络错误、408、429、5xx 且请求幂等时重试；响应超过 64KB 直接失败，不静默截断。
/// 校验委托 <see cref="WorkflowConnectorConfigValidator"/>，构造委托 <see cref="WorkflowConnectorRequestFactory"/>，
/// 发送与重试委托 <see cref="WorkflowConnectorHttpSender"/>。
/// </summary>
public sealed class WorkflowConnectorExecutor(
    WorkflowConnectorConfigValidator configValidator,
    WorkflowConnectorRequestFactory requestFactory,
    WorkflowConnectorHttpSender httpSender)
{
    /// <summary>连接器使用的命名 HttpClient（禁用自动重定向与 Cookie）。</summary>
    public const string HttpClientName = "workflow-connector";

    /// <summary>Header 名称最大长度。</summary>
    public const int MaxHeaderNameLength = WorkflowOutboundHttpPolicy.MaxHeaderNameLength;

    /// <summary>响应体最大读取字节数。</summary>
    public const int MaxResponseBytes = 64 * 1024;

    /// <summary>连接器调用结果。</summary>
    public sealed record ConnectorCallResult(int StatusCode, string Body);

    /// <summary>校验连接器配置（保存与执行前共用），返回错误列表。</summary>
    public IReadOnlyList<string> Validate(FlowConnector connector) => configValidator.Validate(connector);

    /// <summary>执行连接器调用；先校验后发送，仅对可重试的瞬时错误按退避重试。</summary>
    public async Task<ConnectorCallResult> CallAsync(FlowConnector connector, string? path, string? body,
        IReadOnlyDictionary<string, object?> variables, IReadOnlyDictionary<string, string>? extraHeaders,
        CancellationToken ct)
    {
        var errors = Validate(connector);
        if (errors.Count > 0)
        {
            throw new DomainException($"连接器【{connector.Name}】配置不合法：{string.Join("；", errors)}");
        }

        var uri = requestFactory.ComposeUri(connector, path, variables);
        WorkflowOutboundHttpPolicy.EnsureNoUserInfo(uri);

        var method = new HttpMethod((connector.Method ?? "POST").Trim().ToUpperInvariant());
        // GET/PUT 才默认视为幂等；POST/PATCH 必须显式提供非空 Idempotency-Key 才允许重试。
        var retryAllowed = string.Equals(method.Method, "GET", StringComparison.OrdinalIgnoreCase)
                           || string.Equals(method.Method, "PUT", StringComparison.OrdinalIgnoreCase)
                           || WorkflowConnectorRequestFactory.HasIdempotencyKey(connector, variables, extraHeaders);
        return await httpSender.SendAsync(connector, uri,
            () => requestFactory.CreateRequest(connector, uri, method, body, variables, extraHeaders), retryAllowed, ct);
    }
}
