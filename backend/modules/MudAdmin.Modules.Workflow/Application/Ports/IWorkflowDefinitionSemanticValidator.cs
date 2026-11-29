using MudAdmin.Api.Contracts.Workflow;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>流程定义条件与字段权限的语义校验端口。</summary>
public interface IWorkflowDefinitionSemanticValidator
{
    Task<IReadOnlyList<WorkflowValidationIssue>> ValidateAsync(IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, CancellationToken ct = default);

    Task EnsureValidAsync(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        CancellationToken ct = default);
}
