using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

/// <summary>
/// 编译失败收口：按可重试性与尝试上限回到 pending 退避或落 failed；以 RunToken 为写权依据。
/// </summary>
public sealed record FailAiKnowledgeCompileCommand(
    long KnowledgeId,
    long DocumentId,
    string RunToken,
    string ErrorCode,
    string? Message,
    bool Retryable,
    int MaxAttempts,
    TimeSpan RetryDelay,
    DateTime FinishedAtUtc)
    : ICommand<bool>;

public sealed class FailAiKnowledgeCompileCommandHandler(IAiKnowledgeCompileStore compileStore)
    : ICommandHandler<FailAiKnowledgeCompileCommand, bool>
{
    public async ValueTask<bool> Handle(FailAiKnowledgeCompileCommand command,
        CancellationToken cancellationToken)
    {
        await compileStore.FailAsync(command.KnowledgeId, command.DocumentId, command.RunToken, command.ErrorCode,
            command.Message, command.Retryable, command.MaxAttempts, command.RetryDelay, command.FinishedAtUtc,
            cancellationToken);
        return true;
    }
}
