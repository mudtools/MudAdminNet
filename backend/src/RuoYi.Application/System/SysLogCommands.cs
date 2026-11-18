using RuoYi.Api.Contracts.Commands;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Application.Behaviors;
using RuoYi.Application.System.Ports;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Application.System;

/// <summary>批量删除操作日志（对应源 DELETE /monitor/operlog/{operIds}）</summary>
public sealed record DeleteSysOperLogCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>清空操作日志（对应源 DELETE /monitor/operlog/clean；源端 @Lock4j）</summary>
public sealed record CleanSysOperLogCommand : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除登录日志（对应源 DELETE /monitor/loginInfo/{infoIds}）</summary>
public sealed record DeleteSysLoginInfoCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>清空登录日志（对应源 DELETE /monitor/loginInfo/clean）</summary>
public sealed record CleanSysLoginInfoCommand : ICommand<object?>, ITransactionalCommand;

/// <summary>清除指定账号的登录失败锁定（对应源 GET /monitor/loginInfo/unlock/{userName}）</summary>
public sealed record UnlockLoginAccountCommand(string UserName) : ICommand<object?>;

/// <summary>操作日志删除 Handler</summary>
public sealed class DeleteSysOperLogCommandHandler(ISysLogRepository repository)
    : ICommandHandler<DeleteSysOperLogCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysOperLogCommand command, CancellationToken ct)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteOperLogsAsync(command.Ids, ct);
        }
        return null;
    }
}

/// <summary>操作日志清空 Handler</summary>
public sealed class CleanSysOperLogCommandHandler(ISysLogRepository repository)
    : ICommandHandler<CleanSysOperLogCommand, object?>
{
    public async ValueTask<object?> Handle(CleanSysOperLogCommand command, CancellationToken ct)
    {
        await repository.CleanOperLogsAsync(ct);
        return null;
    }
}

/// <summary>登录日志删除 Handler</summary>
public sealed class DeleteSysLoginInfoCommandHandler(ISysLogRepository repository)
    : ICommandHandler<DeleteSysLoginInfoCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysLoginInfoCommand command, CancellationToken ct)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteLoginInfosAsync(command.Ids, ct);
        }
        return null;
    }
}

/// <summary>登录日志清空 Handler</summary>
public sealed class CleanSysLoginInfoCommandHandler(ISysLogRepository repository)
    : ICommandHandler<CleanSysLoginInfoCommand, object?>
{
    public async ValueTask<object?> Handle(CleanSysLoginInfoCommand command, CancellationToken ct)
    {
        await repository.CleanLoginInfosAsync(ct);
        return null;
    }
}

/// <summary>账号解锁 Handler（清空 pwd_err_cnt:{userName}）</summary>
public sealed class UnlockLoginAccountCommandHandler(ICacheStore cache)
    : ICommandHandler<UnlockLoginAccountCommand, object?>
{
    public async ValueTask<object?> Handle(UnlockLoginAccountCommand command, CancellationToken ct)
    {
        await cache.RemoveAsync(CacheConstants.PWD_ERR_CNT_KEY + command.UserName, ct);
        return null;
    }
}
