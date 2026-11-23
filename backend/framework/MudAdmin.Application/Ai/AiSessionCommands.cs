using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>删除当前用户的 AI 会话（DELETE /ai/session/{sessionId}）；只清 Redis 快照，无事务语义</summary>
public sealed record DeleteAiSessionCommand(string SessionId) : ICommand<bool>;

/// <summary>会话拆除：标识合法性在此校验，用户维度由 <see cref="IAiSessionStore"/> 实现按当前登录人补全</summary>
public sealed class DeleteAiSessionCommandHandler(IAiSessionStore sessionStore)
    : ICommandHandler<DeleteAiSessionCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiSessionCommand command, CancellationToken cancellationToken)
    {
        var sessionId = command.SessionId?.Trim();
        if (string.IsNullOrEmpty(sessionId) || sessionId.Contains(':', StringComparison.Ordinal))
        {
            throw new DomainException("会话标识不合法");
        }

        return await sessionStore.DeleteAsync(sessionId, cancellationToken);
    }
}
