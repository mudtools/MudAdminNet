using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>单条消息已读；当前用户身份只从 ICurrentUser 获取。</summary>
public sealed record MarkSysMessageReadCommand(long MessageId) : ICommand<bool>;

/// <summary>批量消息已读；请求体仅允许消息 ID，不接受用户身份。</summary>
public sealed record BatchMarkSysMessageReadCommand(SysMessageReadBatchBo Body) : ICommand<int>;

/// <summary>消息已读命令处理器；单条与批量共用同一幂等写入路径。</summary>
public sealed class MarkSysMessageReadCommandHandler(
    ISysMessageRepository messageRepository,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
    : ICommandHandler<MarkSysMessageReadCommand, bool>,
      ICommandHandler<BatchMarkSysMessageReadCommand, int>
{
    private const int MaxBatchSize = 100;

    public async ValueTask<bool> Handle(MarkSysMessageReadCommand command, CancellationToken cancellationToken)
    {
        var affected = await MarkAsync([command.MessageId], cancellationToken);
        return affected > 0;
    }

    public async ValueTask<int> Handle(BatchMarkSysMessageReadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command.Body);
        var messageIds = command.Body.MessageIds;
        if (messageIds is null || messageIds.Count == 0)
        {
            throw new ServiceException("消息ID列表不能为空");
        }
        if (messageIds.Count > MaxBatchSize)
        {
            throw new ServiceException($"单次最多标记 {MaxBatchSize} 条消息");
        }

        var distinctIds = messageIds.Distinct().ToArray();
        if (distinctIds.Any(id => id <= 0))
        {
            throw new ServiceException("消息ID必须大于 0");
        }

        return await MarkAsync(distinctIds, cancellationToken);
    }

    private async Task<int> MarkAsync(IReadOnlyCollection<long> messageIds, CancellationToken cancellationToken)
    {
        var userId = RequireUserId();
        if (messageIds.Count == 1 && messageIds.First() <= 0)
        {
            throw new ServiceException("消息ID必须大于 0");
        }

        return await messageRepository.MarkReadAsync(
            userId,
            messageIds,
            timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);
    }

    private long RequireUserId()
    {
        return currentUser.UserId ?? throw new NotLoginException();
    }
}
