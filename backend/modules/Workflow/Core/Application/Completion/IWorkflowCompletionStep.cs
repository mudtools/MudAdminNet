namespace MudAdmin.Modules.Workflow.Application.Completion;

/// <summary>
/// 办理链步骤（docs/需求说明-01-系统基础设施.md：LiteFlow 16 组件 → 显式责任链的第一步落地）。
/// 约定：步骤只做「读 + 校验 + 填充上下文」，持久化仍由引擎统一在事务内完成，
/// 保证链路可重排/可裁剪而不破坏事务边界；<see cref="Order"/> 决定执行顺序。
/// </summary>
public interface IWorkflowCompletionStep
{
    /// <summary>执行顺序（小者在前；同值按注册顺序，模块装配期去重）</summary>
    int Order { get; }

    /// <summary>执行步骤</summary>
    Task ExecuteAsync(WorkflowCompletionContext context, CancellationToken ct);
}

/// <summary>办理链执行器：按 Order 顺序串行执行，任一异常即中断（整体事务回滚）</summary>
public sealed class WorkflowCompletionChain(IEnumerable<IWorkflowCompletionStep> steps)
{
    private readonly List<IWorkflowCompletionStep> _steps =
        steps.OrderBy(step => step.Order).ToList();

    /// <summary>链上步骤数（诊断/自检用）</summary>
    public int Count => _steps.Count;

    /// <summary>
    /// 按 Order 区间执行（默认全链路）：引擎在委派/会签短路判定前先跑到 200，
    /// 判定为推进后再执行 300 起的节点解析步骤，保持与源端 skip 的时序一致。
    /// </summary>
    public async Task ExecuteAsync(WorkflowCompletionContext context, CancellationToken ct,
        int fromOrder = int.MinValue, int toOrder = int.MaxValue)
    {
        foreach (var step in _steps.Where(step => step.Order >= fromOrder && step.Order <= toOrder))
        {
            await step.ExecuteAsync(context, ct);
        }
    }
}
