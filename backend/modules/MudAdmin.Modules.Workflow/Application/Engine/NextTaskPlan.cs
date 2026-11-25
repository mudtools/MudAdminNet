using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 一次流转新建的待办与办理人计划（监听器改写的落库依据）。
/// 跨协作者共享的中间结果：由推进核心构造，办理人解析、落库与通知只读取，不做可变字段挂载。
/// </summary>
internal sealed class NextTaskPlan
{
    /// <summary>新建待办</summary>
    public List<FlowTask> Tasks { get; } = [];

    /// <summary>待办 id → 办理人 id</summary>
    public Dictionary<long, List<long>> Approvers { get; } = [];

    /// <summary>定时/消息捕获节点对应的待办（无办理人，由事件唤醒）</summary>
    public HashSet<long> CatchEventTasks { get; } = [];

    /// <summary>顺签节点的待办（同一时刻只有首位办理人持有 flow_task_user 权限）</summary>
    public HashSet<long> SequenceTasks { get; } = [];

    /// <summary>无人可审兜底（candidate/suspend）生成的待办：允许没有办理人，不走落库前校验</summary>
    public HashSet<long> UnassignedTasks { get; } = [];
}
