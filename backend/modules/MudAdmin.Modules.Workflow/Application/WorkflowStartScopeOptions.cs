namespace MudAdmin.Modules.Workflow.Application;

/// <summary>发起范围全局默认策略。</summary>
public sealed class WorkflowStartScopeOptions
{
    public const string SectionName = "Workflow:StartScope";
    public const string AdminOnly = "AdminOnly";
    public const string Everyone = "Everyone";

    public string UnconfiguredPolicy { get; set; } = AdminOnly;

    public bool AllowsEveryoneByDefault
        => string.Equals(UnconfiguredPolicy, Everyone, StringComparison.OrdinalIgnoreCase);
}
