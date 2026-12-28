using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Monitor;

/// <summary>批量删除操作日志</summary>
public sealed record DeleteSysOperLogCommand(long[] Ids) : ICommand<object?>;

/// <summary>清空操作日志（源端 @Lock4j）</summary>
public sealed record CleanSysOperLogCommand : ICommand<object?>;

/// <summary>批量删除登录日志</summary>
public sealed record DeleteSysLoginInfoCommand(long[] Ids) : ICommand<object?>;

/// <summary>清空登录日志</summary>
public sealed record CleanSysLoginInfoCommand : ICommand<object?>;

/// <summary>清除指定账号的登录失败锁定</summary>
public sealed record UnlockLoginAccountCommand(string UserName) : ICommand<object?>, INonTransactionalCommand;

/// <summary>操作日志删除 Handler</summary>
public sealed class DeleteSysOperLogCommandHandler(ISysLogRepository repository)
    : ICommandHandler<DeleteSysOperLogCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysOperLogCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteOperLogsAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}

/// <summary>操作日志清空 Handler</summary>
public sealed class CleanSysOperLogCommandHandler(ISysLogRepository repository)
    : ICommandHandler<CleanSysOperLogCommand, object?>
{
    public async ValueTask<object?> Handle(CleanSysOperLogCommand command, CancellationToken cancellationToken)
    {
        await repository.CleanOperLogsAsync(cancellationToken);
        return null;
    }
}

/// <summary>登录日志删除 Handler</summary>
public sealed class DeleteSysLoginInfoCommandHandler(ISysLogRepository repository)
    : ICommandHandler<DeleteSysLoginInfoCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysLoginInfoCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteLoginInfosAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}

/// <summary>登录日志清空 Handler</summary>
public sealed class CleanSysLoginInfoCommandHandler(ISysLogRepository repository)
    : ICommandHandler<CleanSysLoginInfoCommand, object?>
{
    public async ValueTask<object?> Handle(CleanSysLoginInfoCommand command, CancellationToken cancellationToken)
    {
        await repository.CleanLoginInfosAsync(cancellationToken);
        return null;
    }
}

/// <summary>账号解锁 Handler（同时清理锁定键与失败计数键）</summary>
public sealed class UnlockLoginAccountCommandHandler(ICacheStore cache)
    : ICommandHandler<UnlockLoginAccountCommand, object?>
{
    public async ValueTask<object?> Handle(UnlockLoginAccountCommand command, CancellationToken cancellationToken)
    {
        var userName = command.UserName?.Trim();
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new ServiceException("账号不能为空");
        }

        // 登录拦截以锁定键为准，先清锁定键再清计数键，保证解锁后立即可登录
        await cache.RemoveAsync(CacheConstants.PwdErrLockKey + userName, cancellationToken);
        await cache.RemoveAsync(CacheConstants.PwdErrCntKey + userName, cancellationToken);
        return null;
    }
}
