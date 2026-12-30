using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>编译跳过收口：按 RunToken fencing 写入降级分类与原因。</summary>
public sealed record SkipAiKnowledgeCompileCommand(
    long KnowledgeId,
    long DocumentId,
    string RunToken,
    string ErrorCode,
    string? Reason)
    : ICommand<bool>;

public sealed class SkipAiKnowledgeCompileCommandHandler(IAiKnowledgeCompileStore compileStore)
    : ICommandHandler<SkipAiKnowledgeCompileCommand, bool>
{
    public async ValueTask<bool> Handle(SkipAiKnowledgeCompileCommand command,
        CancellationToken cancellationToken)
    {
        await compileStore.SkipAsync(command.KnowledgeId, command.DocumentId, command.RunToken, command.ErrorCode,
            command.Reason, cancellationToken);
        return true;
    }
}
