using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 追加一轮对话（user + assistant 两行一次性写入）：
/// 由 AI 对话流水线在产出可见内容后发送，失败/零产出/未同意一律不发送。
/// 多表写（会话计数 + 两行）由事务管道保证原子。
/// </summary>
public sealed record AppendAiChatTurnCommand(AiChatTurnWrite Turn) : ICommand<AiChatTurnWriteResult>,
    ITransactionalCommand;

/// <summary>模型、智能体、发布版本、检索作用域或活跃窗口变化后，递增上下文代际以隔离旧轮次。</summary>
public sealed record ResetAiChatContextCommand(
    string SessionId,
    string ModelKey,
    long? AgentId,
    long? AgentVersionId,
    string ScopeKind,
    long ScopeId,
    DateTime NowUtc) : ICommand<bool>, ITransactionalCommand;

/// <summary>重置当前用户的上下文；会话不存在时幂等成功。</summary>
public sealed class ResetAiChatContextCommandHandler(
    IAiChatSessionStore sessionStore,
    ICurrentUser currentUser) : ICommandHandler<ResetAiChatContextCommand, bool>
{
    public async ValueTask<bool> Handle(ResetAiChatContextCommand command, CancellationToken cancellationToken)
    {
        var sessionId = RollbackAiSessionTurnCommandHandler.Normalize(command.SessionId);
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法重置会话");
        await sessionStore.ResetContextAsync(userId, sessionId, command.ModelKey, command.AgentId,
            command.AgentVersionId, command.ScopeKind, command.ScopeId, command.NowUtc, cancellationToken);
        return true;
    }
}

/// <summary>追加轮次：用户维度以当前登录人覆盖，禁止调用方伪造归属</summary>
public sealed class AppendAiChatTurnCommandHandler(IAiChatSessionStore sessionStore, ICurrentUser currentUser)
    : ICommandHandler<AppendAiChatTurnCommand, AiChatTurnWriteResult>
{
    public async ValueTask<AiChatTurnWriteResult> Handle(AppendAiChatTurnCommand command,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法写入会话");
        var turn = command.Turn;
        if (turn.UserId != userId)
        {
            throw new DomainException("会话归属不合法");
        }

        return await sessionStore.AppendTurnAsync(turn, cancellationToken);
    }
}

/// <summary>回滚最后一轮（POST /ai/session/{id}/rollback）；无轮次时幂等成功</summary>
public sealed record RollbackAiSessionTurnCommand(string SessionId) : ICommand<bool>, ITransactionalCommand;

/// <summary>回滚：先校验会话标识，再删除最后一条 user 及其后的所有行</summary>
public sealed class RollbackAiSessionTurnCommandHandler(
    IAiChatSessionStore sessionStore,
    ICurrentUser currentUser) : ICommandHandler<RollbackAiSessionTurnCommand, bool>
{
    public async ValueTask<bool> Handle(RollbackAiSessionTurnCommand command, CancellationToken cancellationToken)
    {
        var sessionId = Normalize(command.SessionId);
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法回滚会话");
        if (!await sessionStore.RollbackLastTurnAsync(userId, sessionId, cancellationToken))
        {
            throw new DomainException("会话不存在");
        }

        return true;
    }

    internal static string Normalize(string? sessionId)
    {
        var value = sessionId?.Trim();
        if (!AiSessionKeys.IsValid(value))
        {
            throw new DomainException("会话标识不合法");
        }

        return value!;
    }
}

/// <summary>删除当前用户的 AI 会话（DELETE /ai/session/{sessionId}）：逻辑删会话 + 物理删轮次</summary>
public sealed record DeleteAiSessionCommand(string SessionId) : ICommand<bool>, ITransactionalCommand;

/// <summary>会话拆除：合法性校验与回滚共用同一口径</summary>
public sealed class DeleteAiSessionCommandHandler(IAiChatSessionStore sessionStore, ICurrentUser currentUser)
    : ICommandHandler<DeleteAiSessionCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAiSessionCommand command, CancellationToken cancellationToken)
    {
        var sessionId = RollbackAiSessionTurnCommandHandler.Normalize(command.SessionId);
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法删除会话");
        return await sessionStore.DeleteAsync(userId, sessionId, cancellationToken);
    }
}
