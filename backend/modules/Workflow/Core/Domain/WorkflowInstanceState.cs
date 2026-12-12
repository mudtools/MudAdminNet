using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>流程实例状态机：所有运行态变更必须经显式迁移，终态仅允许管理员复活。</summary>
public static class WorkflowInstanceState
{
    private static readonly Dictionary<string, string[]> Transitions = new(StringComparer.Ordinal)
    {
        [WorkflowStatus.Draft] = [WorkflowStatus.Waiting],
        [WorkflowStatus.Waiting] =
        [
            WorkflowStatus.Waiting, WorkflowStatus.Back, WorkflowStatus.Finish,
            WorkflowStatus.Invalid, WorkflowStatus.Termination, WorkflowStatus.Cancel
        ],
        [WorkflowStatus.Back] =
        [
            WorkflowStatus.Waiting, WorkflowStatus.Back, WorkflowStatus.Finish,
            WorkflowStatus.Invalid, WorkflowStatus.Termination, WorkflowStatus.Cancel
        ],
        [WorkflowStatus.Finish] = [WorkflowStatus.Waiting],
        [WorkflowStatus.Invalid] = [WorkflowStatus.Waiting],
        [WorkflowStatus.Termination] = [WorkflowStatus.Waiting]
    };

    public static bool IsTerminal(string? status) => status is WorkflowStatus.Finish or WorkflowStatus.Invalid
        or WorkflowStatus.Termination or WorkflowStatus.Cancel;

    public static bool CanRun(string? status) => status is WorkflowStatus.Draft or WorkflowStatus.Waiting
        or WorkflowStatus.Back;

    public static void EnsureTransition(string from, string to)
    {
        if (!Transitions.TryGetValue(from, out var allowed) || !allowed.Contains(to))
        {
            throw new DomainException($"流程实例不能从状态[{from}]变更为[{to}]");
        }
    }
}
