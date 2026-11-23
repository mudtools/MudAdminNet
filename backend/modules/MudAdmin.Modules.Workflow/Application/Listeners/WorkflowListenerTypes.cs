namespace MudAdmin.Modules.Workflow.Application.Listeners;

/// <summary>
/// 监听器类型（对应源 warm-flow <c>Listener</c> 的 LISTENER_* 常量）：
/// 取值同时出现在 <c>flow_node.listener_type</c> / <c>flow_definition.listener_type</c>（逗号分隔）与
/// <c>listener_path</c>（<c>@@</c> 分隔，按下标与类型一一对应）。
/// </summary>
public static class WorkflowListenerTypes
{
    /// <summary>开始监听器：任务开始办理时执行</summary>
    public const string Start = "start";

    /// <summary>分派监听器：动态修改待办任务办理人</summary>
    public const string Assignment = "assignment";

    /// <summary>完成监听器：当前任务完成后执行</summary>
    public const string Finish = "finish";

    /// <summary>创建监听器：下一节点任务创建后执行</summary>
    public const string Create = "create";

    /// <summary>表单加载监听器（源端内置表单使用，引擎不调度）</summary>
    public const string FormLoad = "formLoad";
}
