namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>工作流人工发起统一授权端口；自动启动不经过此端口。</summary>
public interface IWorkflowStartAuthorizer
{
    Task<IReadOnlyList<long>> GetVisibleDefinitionIdsAsync(IReadOnlyCollection<long> candidateIds,
        CancellationToken ct = default);

    Task EnsureCanStartAsync(long definitionId, CancellationToken ct = default);
}
