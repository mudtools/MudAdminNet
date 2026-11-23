using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增（对应源 POST /system/config，body=SysConfigBo；新增后回填 sys_config 缓存 @CachePut）</summary>
public sealed record AddSysConfigCommand(SysConfigBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改（对应源 PUT /system/config，body=SysConfigBo；@CachePut + 键变更时旧键失效）</summary>
public sealed record UpdateSysConfigCommand(SysConfigBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>按键名修改（对应源 PUT /system/config/updateByKey；无 @Validated，允许局部字段）</summary>
public sealed record UpdateConfigByKeyCommand(SysConfigBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除（对应源 DELETE /system/config/{configIds}；内置参数禁止删除，逐项失效缓存）</summary>
public sealed record DeleteSysConfigCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>刷新参数缓存（对应源 DELETE /system/config/refreshCache → resetConfigCache）</summary>
public sealed record RefreshConfigCacheCommand : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增 Handler：唯一键校验 → 聚合工厂（不变量在领域内）→ 仓储持久化 → 缓存回填。
/// </summary>
public sealed class AddSysConfigCommandHandler(ISysConfigRepository repository, ICacheStore cache)
    : ICommandHandler<AddSysConfigCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysConfigCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.ConfigKey is null || await repository.ExistsByKeyAsync(body.ConfigKey, null, cancellationToken))
        {
            throw new ServiceException($"新增参数'{body.ConfigName}'失败，参数键名已存在");
        }

        var entity = SysConfig.Create(body.ConfigName, body.ConfigKey, body.ConfigValue, body.ConfigType, body.Remark);
        await repository.AddAsync(entity, cancellationToken);
        await cache.SetAsync(CacheConstants.SysConfigKey + entity.ConfigKey, entity.ConfigValue, null, cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改 Handler：唯一键校验 → 加载聚合 → 行为方法（局部更新语义，与源 MP NOT_NULL 一致）→ 保存。
/// 键名变化时失效旧缓存并回填新键；目标不存在 → 源端 updateById 0 行 → "操作失败"。
/// </summary>
public sealed class UpdateSysConfigCommandHandler(ISysConfigRepository repository, ICacheStore cache)
    : ICommandHandler<UpdateSysConfigCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysConfigCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.ConfigId is not { } id)
        {
            throw new ServiceException("参数主键不能为空");
        }

        if (body.ConfigKey is not null && await repository.ExistsByKeyAsync(body.ConfigKey, id, cancellationToken))
        {
            throw new ServiceException($"修改参数'{body.ConfigName}'失败，参数键名已存在");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("操作失败");
        var oldKey = entity.ConfigKey;
        entity.UpdateDetails(body.ConfigName, body.ConfigKey, body.ConfigValue, body.ConfigType, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        // 缓存一致性（对应源：键变化 evict 旧键 + @CachePut 回填新键）
        if (!string.Equals(oldKey, entity.ConfigKey, StringComparison.Ordinal))
        {
            await cache.RemoveAsync(CacheConstants.SysConfigKey + oldKey, cancellationToken);
        }
        await cache.SetAsync(CacheConstants.SysConfigKey + entity.ConfigKey, entity.ConfigValue, null, cancellationToken);
        return null;
    }
}

/// <summary>
/// 按键名修改 Handler（对应源无 configId 分支）：先清旧缓存 → 按 key 更新（0 行 → "操作失败"）→ 回填缓存。
/// </summary>
public sealed class UpdateConfigByKeyCommandHandler(ISysConfigRepository repository, ICacheStore cache)
    : ICommandHandler<UpdateConfigByKeyCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateConfigByKeyCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (string.IsNullOrEmpty(body.ConfigKey))
        {
            throw new ServiceException("参数键名不能为空");
        }

        await cache.RemoveAsync(CacheConstants.SysConfigKey + body.ConfigKey, cancellationToken);
        var entity = await repository.GetByKeyAsync(body.ConfigKey, cancellationToken) ?? throw new ServiceException("操作失败");
        entity.UpdateDetails(body.ConfigName, body.ConfigKey, body.ConfigValue, body.ConfigType, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            await cache.RemoveAsync(CacheConstants.SysConfigKey + entity.ConfigKey, cancellationToken);
            throw new ServiceException("操作失败");
        }

        await cache.SetAsync(CacheConstants.SysConfigKey + entity.ConfigKey, entity.ConfigValue, null, cancellationToken);
        return null;
    }
}

/// <summary>
/// 删除 Handler：内置参数（Y）禁止删除；逐项失效缓存后批量物理删除。
/// </summary>
public sealed class DeleteSysConfigCommandHandler(ISysConfigRepository repository, ICacheStore cache)
    : ICommandHandler<DeleteSysConfigCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysConfigCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        foreach (var id in command.Ids)
        {
            var entity = await repository.GetAsync(id, cancellationToken);
            if (entity is null)
            {
                continue;
            }
            if (entity.IsBuiltIn)
            {
                throw new ServiceException($"内置参数【{entity.ConfigKey}】不能删除");
            }
            await cache.RemoveAsync(CacheConstants.SysConfigKey + entity.ConfigKey, cancellationToken);
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);
        return null;
    }
}

/// <summary>刷新参数缓存 Handler（对应源 resetConfigCache → CacheUtils.clear）</summary>
public sealed class RefreshConfigCacheCommandHandler(ICacheStore cache)
    : ICommandHandler<RefreshConfigCacheCommand, object?>
{
    public async ValueTask<object?> Handle(RefreshConfigCacheCommand command, CancellationToken cancellationToken)
    {
        await cache.RemoveByPatternAsync(CacheConstants.SysConfigKey + "*", cancellationToken);
        return null;
    }
}