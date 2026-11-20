using System.Text.Json;

using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 自动化节点配置解析（node.ext.AutomationEnum 为 JSON 数组字符串）。
/// 动作只允许 http / variable / message，解析期做必填校验，把配置错误前移到保存/发布。
/// </summary>
public static class WorkflowAutomationConfig
{
    /// <summary>自动化配置在 node.ext 中的编码</summary>
    public const string EXT_CODE = "AutomationEnum";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>动作类型</summary>
    public static class ActionTypes
    {
        /// <summary>HTTP 调用</summary>
        public const string HTTP = "http";

        /// <summary>设置流程变量</summary>
        public const string VARIABLE = "variable";

        /// <summary>发送站内消息</summary>
        public const string MESSAGE = "message";
    }

    /// <summary>解析节点自动化动作；未配置返回空列表</summary>
    public static IReadOnlyList<WorkflowAutomationAction> Parse(FlowNode node)
    {
        var raw = WorkflowNodeEventConfig.ReadExt(node.Ext).GetValueOrDefault(EXT_CODE);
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
            throw new DomainException($"节点【{NodeLabel(node)}】自动化配置不是合法 JSON");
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
        var label = NodeLabel(node);
        switch (action.Type?.Trim().ToLowerInvariant())
        {
            case ActionTypes.HTTP:
                if (string.IsNullOrWhiteSpace(action.Url))
                {
                    throw new DomainException($"节点【{label}】自动化 HTTP 动作缺少 url");
                }
                break;
            case ActionTypes.VARIABLE:
                if (string.IsNullOrWhiteSpace(action.Key))
                {
                    throw new DomainException($"节点【{label}】自动化变量动作缺少 key");
                }
                break;
            case ActionTypes.MESSAGE:
                if (string.IsNullOrWhiteSpace(action.Content))
                {
                    throw new DomainException($"节点【{label}】自动化消息动作缺少 content");
                }
                break;
            default:
                throw new DomainException($"节点【{label}】自动化动作类型[{action.Type}]不支持");
        }
    }

    private static string NodeLabel(FlowNode node)
        => string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName!;
}
