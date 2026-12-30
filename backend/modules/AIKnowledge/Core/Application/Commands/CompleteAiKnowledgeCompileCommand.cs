using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 编译完成收口：事务内先按 <c>RunToken</c> fencing 状态行，再原子替换本代产物。
/// </summary>
public sealed record CompleteAiKnowledgeCompileCommand(
    long KnowledgeId,
    long DocumentId,
    string RunToken,
    long StartedRunSeq,
    string? Digest,
    int ArtifactIndexGeneration,
    AiKnowledgeCompileArtifactCounts Counts,
    IReadOnlyList<AiKnowledgeStructureNode> Nodes,
    IReadOnlyList<AiKnowledgePageIndex> Pages,
    IReadOnlyList<AiKnowledgeWiki> Wiki,
    AiKnowledgeGraphArtifacts? Graph,
    DateTime FinishedAtUtc,
    IReadOnlyList<AiKnowledgeClaim>? Claims = null)
    : ICommand<bool>;

public sealed class CompleteAiKnowledgeCompileCommandHandler(IAiKnowledgeCompileStore compileStore)
    : ICommandHandler<CompleteAiKnowledgeCompileCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteAiKnowledgeCompileCommand command,
        CancellationToken cancellationToken)
    {
        await compileStore.CompleteArtifactsAsync(command.KnowledgeId, command.DocumentId, command.RunToken,
            command.StartedRunSeq, command.Digest, command.ArtifactIndexGeneration, command.Counts,
            command.Nodes, command.Pages, command.Wiki, command.Graph, command.FinishedAtUtc, command.Claims,
            cancellationToken);
        return true;
    }
}
