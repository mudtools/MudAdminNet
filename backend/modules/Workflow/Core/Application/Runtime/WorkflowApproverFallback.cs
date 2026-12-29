using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>节点无人可审时的兜底方式（ext.ApproverFallback）</summary>
public enum WorkflowFallbackMode
{
    /// <summary>未配置兜底：解析为空仍按「未配置办理人」拒绝流转</summary>
    None,

    /// <summary>静态兜底：按 <c>user:/role:/dept:/post:</c> 标识再解析一次</summary>
    Static,

    /// <summary>候选池：生成无办理人待办，任一有权限的用户可认领</summary>
    Candidate,

    /// <summary>挂起：生成无办理人待办，等待有权限的用户改派</summary>
    Suspend
}

/// <summary>
/// 解析节点 ext.ApproverFallback：<c>candidate</c> / <c>suspend</c> 为关键字，
/// 其余值按办理人标识（<c>user:/role:/dept:/post:</c>，可逗号分隔）静态兜底。
/// </summary>
public sealed record WorkflowApproverFallback(WorkflowFallbackMode Mode, string? Flag)
{
    public static WorkflowApproverFallback Parse(FlowNode node)
    {
        var raw = WorkflowNodeEventConfig.ReadExt(node.Ext).GetValueOrDefault("ApproverFallback")?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new(WorkflowFallbackMode.None, null);
        }
        if (string.Equals(raw, "candidate", StringComparison.OrdinalIgnoreCase))
        {
            return new(WorkflowFallbackMode.Candidate, null);
        }
        if (string.Equals(raw, "suspend", StringComparison.OrdinalIgnoreCase))
        {
            return new(WorkflowFallbackMode.Suspend, null);
        }

        // 用户标识在存储层是裸 id（WorkflowAssigneeStorage 只认 role:/dept:/post: 前缀），
        // ext 里写 user:106 时去掉前缀，避免落成无法解析的用户名
        return new(WorkflowFallbackMode.Static, NormalizeUserPrefix(raw));
    }

    private static string NormalizeUserPrefix(string flag)
    {
        if (flag.Contains('{'))
        {
            return flag;
        }
        return string.Join(',', flag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => token.StartsWith("user:", StringComparison.OrdinalIgnoreCase)
                ? token["user:".Length..]
                : token));
    }
}
