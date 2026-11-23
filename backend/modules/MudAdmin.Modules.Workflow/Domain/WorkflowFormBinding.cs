namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>表单绑定种类</summary>
public enum WorkflowFormBindingKind
{
    /// <summary>未绑定表单</summary>
    None,

    /// <summary>库内在线表单（FormPath 为 flow_form.id）</summary>
    Online,

    /// <summary>业务表单（FormPath 为前端组件路由）</summary>
    Business
}

/// <summary>
/// 表单绑定解析结果与唯一解析入口（I-01/I-19 收敛）：
/// 在线表单解析为 <c>flow_form.id</c>，业务表单解析为前端组件路由。
/// </summary>
public readonly record struct WorkflowFormBinding(WorkflowFormBindingKind Kind, long? FormId, string? Route)
{
    /// <summary>未绑定</summary>
    public static WorkflowFormBinding None => new(WorkflowFormBindingKind.None, null, null);

    /// <summary>是否在线表单</summary>
    public bool IsOnline => Kind == WorkflowFormBindingKind.Online;

    /// <summary>是否业务表单</summary>
    public bool IsBusiness => Kind == WorkflowFormBindingKind.Business;

    /// <summary>
    /// 唯一解析入口：<b>任务快照 → 节点 → 定义级</b>。
    /// 某一级显式设置了 form_custom 即决定结果（即使路径非法也不再向下回落，避免同一实例串到另一张表单）；
    /// 仅当该级 form_custom 为空/未识别时才继续下一级。
    /// </summary>
    public static WorkflowFormBinding Resolve(
        string? snapshotFormCustom, string? snapshotFormPath,
        string? nodeFormCustom, string? nodeFormPath,
        string? definitionFormCustom, string? definitionFormPath)
    {
        if (TryResolve(snapshotFormCustom, snapshotFormPath, out var binding)
            || TryResolve(nodeFormCustom, nodeFormPath, out binding)
            || TryResolve(definitionFormCustom, definitionFormPath, out binding))
        {
            return binding;
        }
        return None;
    }

    /// <summary>发起场景（无任务快照）：申请节点 → 定义级</summary>
    public static WorkflowFormBinding ResolveForStart(FlowNode? applyNode, FlowDefinition definition)
        => Resolve(null, null, applyNode?.FormCustom, applyNode?.FormPath,
            definition.FormCustom, definition.FormPath);

    private static bool TryResolve(string? custom, string? path, out WorkflowFormBinding binding)
    {
        binding = None;
        var value = custom?.Trim();
        if (string.Equals(value, WorkflowFormRules.FormCustomY, StringComparison.OrdinalIgnoreCase))
        {
            binding = long.TryParse(path?.Trim(), out var formId) && formId > 0
                ? new WorkflowFormBinding(WorkflowFormBindingKind.Online, formId, null)
                : None;
            return true;
        }
        if (string.Equals(value, WorkflowFormRules.FormCustomN, StringComparison.OrdinalIgnoreCase))
        {
            var route = path?.Trim();
            binding = string.IsNullOrEmpty(route)
                ? None
                : new WorkflowFormBinding(WorkflowFormBindingKind.Business, null, route);
            return true;
        }
        return false;
    }
}
