using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 确认 AI 工具动作（提议 + 确认两阶段写工具）：
/// 校验归属、状态与有效期后按 <c>ToolKey</c> 路由到对应执行器，同一提案只会执行一次（CAS 保证）。
/// 执行失败回退为 Pending，允许用户在有效期内重试。
/// </summary>
public sealed record ConfirmAiToolActionCommand(long ActionId) : ICommand<AiToolActionResult>, INonTransactionalCommand;

/// <summary>取消 AI 工具动作（仅 Pending 可取消；已处理/已过期返回 false）。</summary>
public sealed record CancelAiToolActionCommand(long ActionId) : ICommand<bool>;

public sealed class ConfirmAiToolActionCommandHandler(
    IAiToolActionStore store,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IEnumerable<IAiToolActionExecutor>? executors = null)
    : ICommandHandler<ConfirmAiToolActionCommand, AiToolActionResult>
{
    public async ValueTask<AiToolActionResult> Handle(ConfirmAiToolActionCommand command,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId
                     ?? throw new NotPermissionException("提案不存在或已失效");
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var action = await store.FindAsync(command.ActionId, userId, cancellationToken)
                     ?? throw new ServiceException("提案不存在或已失效");

        if (!string.Equals(action.Status, AiToolActionStatus.Pending, StringComparison.Ordinal))
        {
            throw new ServiceException("提案已处理或已过期，请重新生成");
        }

        var executor = (executors ?? []).FirstOrDefault(item => item.ToolKey == action.ToolKey)
                       ?? throw new ServiceException("该提案类型的执行器未启用");
        // 条件确认：并发点击只会有一次成功，避免重复执行
        if (!await store.TryConfirmAsync(action.Id, userId, now, cancellationToken))
        {
            throw new ServiceException("提案已处理或已过期，请重新生成");
        }

        try
        {
            // 审批类执行器复用提案主键做幂等键，重试不重复写入；其余执行器走原签名
            var result = executor is IAiToolProposalActionExecutor proposalExecutor
                ? await proposalExecutor.ExecuteAsync(action.Id, action.PayloadJson, cancellationToken)
                : await executor.ExecuteAsync(action.PayloadJson, cancellationToken);
            if (!result.Success)
            {
                await store.RevertToPendingAsync(action.Id, now, CancellationToken.None);
                throw new ServiceException(result.Message);
            }
            return result;
        }
        catch
        {
            // 执行失败（分类缺失/OSS 异常等）：回退为 Pending，用户可在有效期内重试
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
