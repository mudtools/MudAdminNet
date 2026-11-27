using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>新增客户端（对应源 POST /system/client；客户端 key 唯一）</summary>
public sealed record AddSysClientCommand(SysClientBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改客户端（对应源 PUT /system/client；客户端 key 唯一）</summary>
public sealed record UpdateSysClientCommand(SysClientBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改客户端状态（对应源 PUT /system/client/changeStatus）</summary>
public sealed record ChangeSysClientStatusCommand(SysClientBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除客户端（对应源 DELETE /system/client/{ids}）</summary>
public sealed record DeleteSysClientCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增客户端 Handler（源控制器顺序：key 唯一 → 归一化落库）</summary>
public sealed class AddSysClientCommandHandler(
    ISysClientRepository repository)
    : ICommandHandler<AddSysClientCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysClientCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.ClientKey is not null && await repository.ExistsByClientKeyAsync(body.ClientKey, null, cancellationToken))
        {
            throw new ServiceException($"新增客户端'{body.ClientKey}'失败，客户端key已存在");
        }

        var entity = SysClient.Create(body.ClientId, body.ClientKey, body.ClientSecret, body.GrantType,
            body.GrantTypeList, body.DeviceType, body.AccessPath, body.AccessPathList, body.IpWhitelist,
            body.IpWhitelistList, body.ActiveTimeout, body.Timeout, body.Status, body.Domain, body.MinClientVersion);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }
}

/// <summary>修改客户端 Handler</summary>
public sealed class UpdateSysClientCommandHandler(
    ISysClientRepository repository)
    : ICommandHandler<UpdateSysClientCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysClientCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("客户端主键不能为空");
        }
        if (body.ClientKey is not null && await repository.ExistsByClientKeyAsync(body.ClientKey, id, cancellationToken))
        {
            throw new ServiceException($"修改客户端'{body.ClientKey}'失败，客户端key已存在");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("客户端不存在，无法修改");
        entity.UpdateDetails(body.ClientId, body.ClientKey, body.ClientSecret, body.GrantType,
            body.GrantTypeList, body.DeviceType, body.AccessPath, body.AccessPathList, body.IpWhitelist,
            body.IpWhitelistList, body.ActiveTimeout, body.Timeout, body.Status, body.Domain, body.MinClientVersion,
            body.HasMinClientVersion);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        return null;
    }
}

/// <summary>修改客户端状态 Handler</summary>
public sealed class ChangeSysClientStatusCommandHandler(
    ISysClientRepository repository)
    : ICommandHandler<ChangeSysClientStatusCommand, object?>
{
    public async ValueTask<object?> Handle(ChangeSysClientStatusCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("客户端主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("客户端不存在");
        entity.ChangeStatus(body.Status);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }
        return null;
    }
}

/// <summary>删除客户端 Handler</summary>
public sealed class DeleteSysClientCommandHandler(
    ISysClientRepository repository)
    : ICommandHandler<DeleteSysClientCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysClientCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteAsync(command.Ids.Distinct().ToArray(), cancellationToken);
        }
        return null;
    }
}
