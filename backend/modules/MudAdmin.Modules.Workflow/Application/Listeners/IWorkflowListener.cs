namespace MudAdmin.Modules.Workflow.Application.Listeners;

/// <summary>
/// 节点/定义监听器（对应源 warm-flow <c>Listener</c> 接口）。
/// 源端按 <c>listener_path</c>（Java 全限定类名）从 Spring 容器取 bean；本端以
/// <see cref="Path"/> 作为标识（推荐用命名空间 + 类型名，便于与设计器下拉、迁移配置对齐），
/// 由 DI 注册的所有实现集中索引。
/// </summary>
public interface IWorkflowListener
{
    /// <summary>监听器路径（设计器 <c>listener_path</c> 中配置的标识）</summary>
    string Path { get; }

    /// <summary>设计器下拉说明（<c>/workflow/designer/listener-list</c> 展示，可为空）</summary>
    string? Description => null;

    /// <summary>执行监听器（type 取 <see cref="WorkflowListenerTypes"/>）</summary>
    Task NotifyAsync(string type, WorkflowListenerContext context, CancellationToken ct);
}

/// <summary>
/// 全局监听器（对应源 warm-flow <c>GlobalListener</c>）：每类钩子对全部流转生效，不依赖节点配置。
/// 未注册任何实现时引擎行为不变。
/// </summary>
public interface IWorkflowGlobalListener
{
    /// <summary>任务开始办理时执行</summary>
    Task OnStartAsync(WorkflowListenerContext context, CancellationToken ct) => Task.CompletedTask;

    /// <summary>待办任务生成后执行（可改写办理人与变量）</summary>
    Task OnAssignmentAsync(WorkflowListenerContext context, CancellationToken ct) => Task.CompletedTask;

    /// <summary>当前任务完成后执行</summary>
    Task OnFinishAsync(WorkflowListenerContext context, CancellationToken ct) => Task.CompletedTask;

    /// <summary>下一节点任务创建后执行</summary>
    Task OnCreateAsync(WorkflowListenerContext context, CancellationToken ct) => Task.CompletedTask;
}
