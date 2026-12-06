using Mediator;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 确认 AI 工具动作（M4：提议 + 确认两阶段写工具）：
/// 校验归属、状态与有效期后，把提案载荷交给 <see cref="IDocumentDraftWriter"/> 执行，
/// 返回生成的文档 ID。同一提案只会执行一次（条件更新 CAS 保证）。
/// </summary>
public sealed record ConfirmAiToolActionCommand(long ActionId) : ICommand<long>;

/// <summary>取消 AI 工具动作（仅 Pending 可取消；已处理/已过期返回 false）。</summary>
public sealed record CancelAiToolActionCommand(long ActionId) : ICommand<bool>;

public sealed class ConfirmAiToolActionCommandHandler(
    IAiToolActionStore store,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IDocumentDraftWriter? writer = null) : ICommandHandler<ConfirmAiToolActionCommand, long>
{
    public async ValueTask<long> Handle(ConfirmAiToolActionCommand command, CancellationToken cancellationToken)
    {
        if (writer is null)
        {
            throw new ServiceException("文档模块未启用，无法生成文档");
        }

        var userId = currentUser.UserId
                     ?? throw new NotPermissionException("提案不存在或已失效");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var action = await store.FindAsync(command.ActionId, userId, cancellationToken)
                     ?? throw new ServiceException("提案不存在或已失效");

        if (!string.Equals(action.Status, AiToolActionStatus.Pending, StringComparison.Ordinal))
        {
            throw new ServiceException("提案已处理或已过期，请重新生成");
        }

        var payload = DocumentDraftPayload.Deserialize(action.PayloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");
        // 条件确认：并发点击只会有一次成功，避免重复生成两份文档
        if (!await store.TryConfirmAsync(action.Id, userId, now, cancellationToken))
        {
            throw new ServiceException("提案已处理或已过期，请重新生成");
        }

        try
        {
            return await writer.WriteAsync(payload, cancellationToken);
        }
        catch
        {
            // 生成失败（分类缺失/OSS 异常等）：回退为 Pending，用户可在有效期内重试
            await store.RevertToPendingAsync(action.Id, now, CancellationToken.None);
            throw;
        }
    }
}

public sealed class CancelAiToolActionCommandHandler(
    IAiToolActionStore store,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<CancelAiToolActionCommand, bool>
{
    public async ValueTask<bool> Handle(CancelAiToolActionCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null)
        {
            return false;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (await store.TryCancelAsync(command.ActionId, userId.Value, now, cancellationToken))
        {
            return true;
        }

        // 已取消视为成功（幂等）；不存在/越权/已确认/已过期一律 false
        var action = await store.FindAsync(command.ActionId, userId.Value, cancellationToken);
        return action is not null && string.Equals(action.Status, AiToolActionStatus.Cancelled,
            StringComparison.Ordinal);
    }
}
