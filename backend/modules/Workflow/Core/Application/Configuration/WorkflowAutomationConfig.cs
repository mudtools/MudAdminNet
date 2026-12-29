using System.Text.Json;

using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Configuration;

/// <summary>
/// 自动化节点配置解析（node.ext.AutomationEnum 为 JSON 数组字符串）。
/// 动作只允许 http / variable / message，解析期做必填校验，把配置错误前移到保存/发布。
/// </summary>
public static class WorkflowAutomationConfig
{
    /// <summary>自动化配置在 node.ext 中的编码</summary>
    public const string ExtCode = "AutomationEnum";

    private static readonly JsonSerializerOptions Options = JsonDefaults.Web;

    /// <summary>动作类型</summary>
    public static class ActionTypes
    {
        /// <summary>HTTP 调用</summary>
        public const string Http = "http";

        /// <summary>设置流程变量</summary>
        public const string Variable = "variable";

        /// <summary>发送站内消息</summary>
        public const string Message = "message";
    }

    /// <summary>解析节点自动化动作；未配置返回空列表</summary>
    public static IReadOnlyList<WorkflowAutomationAction> Parse(FlowNode node)
    {
        var raw = WorkflowNodeEventConfig.ReadExt(node.Ext).GetValueOrDefault(ExtCode);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        List<WorkflowAutomationAction>? actions;
        try
        {
            actions = JsonSerializer.Deserialize<List<WorkflowAutomationAction>>(raw, Options);
        }
        catch (JsonException)
        {
            throw new DomainException($"节点【{node.DisplayName}】自动化配置不是合法 JSON");
        }

        if (actions is null || actions.Count == 0)
        {
            return [];
        }

        foreach (var action in actions)
        {
            Validate(node, action);
        }
        return actions;
    }

    private static void Validate(FlowNode node, WorkflowAutomationAction action)
    {
        var label = node.DisplayName;
        switch (action.Type?.Trim().ToLowerInvariant())
        {
            case ActionTypes.Http:
                if (string.IsNullOrWhiteSpace(action.Url) && string.IsNullOrWhiteSpace(action.ConnectorCode))
                {
                    throw new DomainException($"节点【{label}】自动化 HTTP 动作缺少 url 或 connectorCode");
                }
                if (action.Headers is not null)
                {
                    foreach (var (name, value) in action.Headers)
                    {
                        WorkflowOutboundHttpPolicy.EnsureHeader(name, value);
                    }
                }
                if (!string.IsNullOrWhiteSpace(action.ConnectorCode) && !string.IsNullOrWhiteSpace(action.Url)
                    && Uri.TryCreate(action.Url.Trim(), UriKind.Absolute, out var absolute))
                {
                    WorkflowOutboundHttpPolicy.EnsureNoUserInfo(absolute);
                }
                break;
            case ActionTypes.Variable:
                if (string.IsNullOrWhiteSpace(action.Key))
                {
                    throw new DomainException($"节点【{label}】自动化变量动作缺少 key");
                }
                break;
            case ActionTypes.Message:
                if (string.IsNullOrWhiteSpace(action.Content))
                {
                    throw new DomainException($"节点【{label}】自动化消息动作缺少 content");
                }
                break;
            default:
                throw new DomainException($"节点【{label}】自动化动作类型[{action.Type}]不支持");
        }
    }

}
