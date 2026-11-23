using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增对象存储配置（对应源 POST /resource/oss/config）</summary>
public sealed record AddSysOssConfigCommand(SysOssConfigBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改对象存储配置（对应源 PUT /resource/oss/config）</summary>
public sealed record UpdateSysOssConfigCommand(SysOssConfigBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>切换默认配置（对应源 PUT /resource/oss/config/changeStatus）</summary>
public sealed record ChangeSysOssConfigStatusCommand(SysOssConfigBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除配置（对应源 DELETE /resource/oss/config/{ids}）</summary>
public sealed record DeleteSysOssConfigCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>配置分页（对应源 GET /resource/oss/config/list）</summary>
public sealed record GetSysOssConfigPageQuery(PageQuery Page, string? ConfigKey, string? BucketName, string? Status,
    string? Keyword)
    : IQuery<PageResult<SysOssConfigVo>>;

/// <summary>配置详情（对应源 GET /resource/oss/config/{ossConfigId}）</summary>
public sealed record GetSysOssConfigQuery(long OssConfigId) : IQuery<SysOssConfigVo?>;

/// <summary>新增配置 Handler（配置 key 唯一）</summary>
public sealed class AddSysOssConfigCommandHandler(ISysOssConfigRepository repository)
    : ICommandHandler<AddSysOssConfigCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysOssConfigCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.ConfigKey is not null && await repository.ExistsByKeyAsync(body.ConfigKey, null, cancellationToken))
        {
            throw new ServiceException($"操作配置'{body.ConfigKey}'失败, 配置key已存在");
        }

        var entity = SysOssConfig.Create(body.ConfigKey, body.AccessKey, body.SecretKey, body.BucketName,
            body.Prefix, body.Domain, body.Endpoint, body.IsHttps, body.Region, body.Status, body.Ext1, body.Ext2,
            body.Remark);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }
}

/// <summary>修改配置 Handler（配置 key 唯一）</summary>
public sealed class UpdateSysOssConfigCommandHandler(ISysOssConfigRepository repository)
    : ICommandHandler<UpdateSysOssConfigCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysOssConfigCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.OssConfigId is not { } id)
        {
            throw new ServiceException("配置主键不能为空");
        }
        if (body.ConfigKey is not null && await repository.ExistsByKeyAsync(body.ConfigKey, id, cancellationToken))
        {
            throw new ServiceException($"操作配置'{body.ConfigKey}'失败, 配置key已存在");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("配置不存在，无法修改");
        entity.UpdateDetails(body.ConfigKey, body.AccessKey, body.SecretKey, body.BucketName, body.Prefix,
            body.Domain, body.Endpoint, body.IsHttps, body.Region, body.Status, body.Ext1, body.Ext2, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }
        return null;
    }
}

/// <summary>
/// 切换默认配置 Handler（源 updateOssConfigStatus）：
/// 先把全部配置置为非默认（N），再把目标配置置为默认（Y），保证同一时刻只有一个默认。
/// </summary>
public sealed class ChangeSysOssConfigStatusCommandHandler(ISysOssConfigRepository repository)
    : ICommandHandler<ChangeSysOssConfigStatusCommand, object?>
{
    public async ValueTask<object?> Handle(ChangeSysOssConfigStatusCommand command, CancellationToken cancellationToken)
    {
        if (command.Body.OssConfigId is not { } id)
        {
            throw new ServiceException("配置主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("配置不存在");
        await repository.SetAllStatusAsync(SystemConstants.No, cancellationToken);
        entity.MarkDefault(true);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }
        return null;
    }
}

/// <summary>删除配置 Handler</summary>
public sealed class DeleteSysOssConfigCommandHandler(ISysOssConfigRepository repository)
    : ICommandHandler<DeleteSysOssConfigCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysOssConfigCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}
