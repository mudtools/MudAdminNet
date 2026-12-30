using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 编译复用收口：digest 命中且本代产物仍有效时，只以带 fencing 的条件更新确认完成，不重写产物表。
/// </summary>
public sealed record CompleteReuseAiKnowledgeCompileCommand(
    long KnowledgeId,
    long DocumentId,
    string RunToken,
    long StartedRunSeq,
    string? Digest,
    int ArtifactIndexGeneration,
    AiKnowledgeCompileArtifactCounts Counts,
    DateTime FinishedAtUtc)
    : ICommand<bool>;

public sealed class CompleteReuseAiKnowledgeCompileCommandHandler(IAiKnowledgeCompileStore compileStore)
    : ICommandHandler<CompleteReuseAiKnowledgeCompileCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteReuseAiKnowledgeCompileCommand command,
        CancellationToken cancellationToken)
    {
        await compileStore.CompleteReuseAsync(command.KnowledgeId, command.DocumentId, command.RunToken,
            command.StartedRunSeq, command.Digest, command.ArtifactIndexGeneration, command.Counts,
            command.FinishedAtUtc, cancellationToken);
        return true;
    }
}
