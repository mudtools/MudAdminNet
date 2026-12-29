using System.Text;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Modules.Workflow.Application.Configuration;

/// <summary>
/// 自动化节点执行器：按 node.ext.AutomationEnum 依次执行 http / variable / message 三类动作。
/// 安全约束：仅 http/https、禁止回环/私网/链路本地地址、禁止自动重定向、单请求超时 10s；
/// 任一动作失败即抛错（fail-fast），由外层事务整体回滚。
/// </summary>
public sealed partial class WorkflowAutomationExecutor(
    IOutboundHttpClient outboundHttp,
    IMessageService messages,
    IWorkflowIntegrationRepository integrationRepository,
    WorkflowConnectorExecutor connectors,
    ILogger<WorkflowAutomationExecutor> logger)
{

    /// <summary>执行节点上的全部自动化动作</summary>
    public async Task ExecuteAsync(FlowNode node, Dictionary<string, object?> variables, CancellationToken ct)
    {
        var actions = WorkflowAutomationConfig.Parse(node);
        foreach (var action in actions)
        {
            switch (action.Type?.Trim().ToLowerInvariant())
            {
                case WorkflowAutomationConfig.ActionTypes.Http:
                    await ExecuteHttpAsync(node, action, variables, ct);
                    break;
                case WorkflowAutomationConfig.ActionTypes.Variable:
                    variables[action.Key!] = action.Value;
                    break;
                case WorkflowAutomationConfig.ActionTypes.Message:
                    await SendMessageAsync(node, action, ct);
                    break;
            }
        }
    }

    private async Task ExecuteHttpAsync(FlowNode node, WorkflowAutomationAction action,
        IReadOnlyDictionary<string, object?> variables, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(action.ConnectorCode))
        {
            await ExecuteConnectorAsync(node, action, variables, ct);
            return;
        }

        var url = ReplaceVariables(action.Url!, variables);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainException($"节点【{node.DisplayName}】自动化 HTTP 地址不合法：{action.Url}");
        }

        WorkflowOutboundHttpPolicy.EnsureNoUserInfo(uri);
        await EnsurePublicAddressAsync(uri);

        // 统一出站客户端已禁自动重定向，避免公开地址跳转到内网
        var client = outboundHttp.CreateClient(OutboundClientKeys.WorkflowAutomation);
        using var request = new HttpRequestMessage(ParseMethod(action.Method), uri);
        if (!string.IsNullOrWhiteSpace(action.Body))
        {
            request.Content = new StringContent(ReplaceVariables(action.Body, variables), Encoding.UTF8,
                "application/json");
        }
        if (action.Headers is { Count: > 0 })
        {
            foreach (var (key, template) in action.Headers)
            {
                WorkflowOutboundHttpPolicy.EnsureHeader(key, template);
                var value = ReplaceVariables(template, variables);
                WorkflowOutboundHttpPolicy.EnsureHeader(key, value);
                if (!WorkflowOutboundHttpPolicy.TryAddHeader(request, key.Trim(), value))
                {
                    throw new DomainException($"节点【{node.DisplayName}】请求头[{key}]不合法");
                }
            }
        }

        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new DomainException(
                $"节点【{node.DisplayName}】自动化 HTTP 调用失败：{(int)response.StatusCode}");
        }
    }

    /// <summary>连接器模式：地址/凭据/Header/重试全部取自连接器配置，节点只提供相对路径与请求体</summary>
    private async Task ExecuteConnectorAsync(FlowNode node, WorkflowAutomationAction action,
        IReadOnlyDictionary<string, object?> variables, CancellationToken ct)
    {
        var code = action.ConnectorCode!.Trim();
        var connector = await integrationRepository.GetConnectorByCodeAsync(code, ct)
                        ?? throw new DomainException($"节点【{node.DisplayName}】引用的连接器[{code}]不存在");
        if (connector.Enabled != 1)
        {
            throw new DomainException($"节点【{node.DisplayName}】引用的连接器[{code}]已停用");
        }

        var body = string.IsNullOrWhiteSpace(action.Body) ? null : ReplaceVariables(action.Body, variables);
        await connectors.CallAsync(connector, action.Url, body, variables, action.Headers, ct);
    }

    private async Task SendMessageAsync(FlowNode node, WorkflowAutomationAction action, CancellationToken ct)
    {
        var receivers = (action.UserIds ?? string.Empty)
            .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(text => long.TryParse(text, out var id) ? id : 0L)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        if (receivers.Length == 0)
        {
            // 接收人配置错误不应阻断流程（与抄送一致：消息是通知性能力）
            Log.LogWarning1(logger, node.DisplayName);
            return;
        }

        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow, action.Content!, null,
            WorkflowConstants.TaskWaitingPath);
        await messages.PublishMessageAsync(receivers, payload, ct);
    }

    private static HttpMethod ParseMethod(string? method)
        => method?.Trim().ToUpperInvariant() switch
        {
            "GET" => HttpMethod.Get,
            "PUT" => HttpMethod.Put,
            "DELETE" => HttpMethod.Delete,
            _ => HttpMethod.Post
        };

    private static string ReplaceVariables(string text, IReadOnlyDictionary<string, object?> variables)
    {
        var result = text;
        foreach (var (key, value) in variables)
        {
            result = result.Replace($"${{{key}}}", value?.ToString() ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
        return result;
    }

    /// <summary>拒绝回环/私网/链路本地地址（防 SSRF）</summary>
    internal static Task EnsurePublicAddressAsync(Uri uri)
        => PublicAddressGuard.EnsurePublicAsync(uri, "自动化 HTTP ");

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "自动化节点[{Node}]消息动作未解析到接收人，已跳过")]
        public static partial void LogWarning1(ILogger logger, string node);

    }
}
