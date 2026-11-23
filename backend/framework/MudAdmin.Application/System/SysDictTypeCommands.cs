using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增字典类型（对应源 POST /system/dict/type；唯一校验 + 新增后回填空列表防缓存穿透 @CachePut）</summary>
public sealed record AddSysDictTypeCommand(SysDictTypeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改字典类型（对应源 PUT /system/dict/type；子表 dict_type 级联 + 旧键失效 + 新键回填）</summary>
public sealed record UpdateSysDictTypeCommand(SysDictTypeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除字典类型（对应源 DELETE /system/dict/type/{dictIds}；已分配类型禁止删除）</summary>
public sealed record DeleteSysDictTypeCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>刷新字典缓存（对应源 DELETE /system/dict/type/refreshCache → resetDictCache；仅清缓存不落库，非事务）</summary>
public sealed record ResetDictCacheCommand : ICommand<object?>;

/// <summary>
/// 新增字典类型 Handler：唯一校验 → 聚合工厂（不变量在领域内）→ 持久化 → 回填空列表缓存。
/// </summary>
public sealed class AddSysDictTypeCommandHandler(ISysDictTypeRepository repository, ICacheStore cache)
    : ICommandHandler<AddSysDictTypeCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysDictTypeCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.DictType is null || await repository.ExistsByTypeAsync(body.DictType, null, cancellationToken))
        {
            throw new ServiceException($"新增字典'{body.DictName}'失败，字典类型已存在");
        }

        var entity = SysDictType.Create(body.DictName, body.DictType, body.Remark);
        await repository.AddAsync(entity, cancellationToken);

        // 新增 type 下暂无 data，回填空列表防止缓存穿透（对应源 @CachePut SYS_DICT → new ArrayList<>()）
        await cache.SetAsync(CacheConstants.SysDictKey + entity.DictType, new List<SysDictDataVo>(), null, cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改字典类型 Handler（对应源 updateDictType）：
/// 唯一校验 → 加载旧聚合 → 子表 dict_type 级联改名 → 保存 → 失效旧键（SYS_DICT/SYS_DICT_TYPE）→
/// 按新 type 回填字典数据列表（对应源 @CachePut key=bo.dictType）。
/// </summary>
public sealed class UpdateSysDictTypeCommandHandler(
    ISysDictTypeRepository repository,
    ISysDictDataRepository dictDataRepository,
    ISysDictDataReader dictDataReader,
    ICacheStore cache)
    : ICommandHandler<UpdateSysDictTypeCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysDictTypeCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.DictId is not { } id)
        {
            throw new ServiceException("字典类型主键不能为空");
        }

        if (body.DictType is not null && await repository.ExistsByTypeAsync(body.DictType, id, cancellationToken))
        {
            throw new ServiceException($"修改字典'{body.DictName}'失败，字典类型已存在");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("操作失败");
        var oldType = entity.DictType ?? string.Empty;
        entity.UpdateDetails(body.DictName, body.DictType, body.Remark);

        // 子表级联改名（对应源 updateDictType 的 set(新).eq(旧).update()）：
        // 逐个加载子聚合 → 领域行为变更 → 保存，事务由 ITransactionalCommand 管道保证原子性；
        // 不再由仓储提供批量 UPDATE（那是把用例编排藏进持久化层）。
        if (!string.Equals(oldType, entity.DictType, StringComparison.Ordinal))
        {
            var children = await dictDataRepository.LoadByTypeAsync(oldType, cancellationToken);
            foreach (var child in children)
            {
                child.ChangeType(entity.DictType!);
                if (!await dictDataRepository.UpdateAsync(child, cancellationToken))
                {
                    throw new ServiceException("操作失败");
                }
            }
        }

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        // 缓存一致性：失效旧键（含类型缓存），按新 type 从读侧端口回填数据列表
        await cache.RemoveAsync(CacheConstants.SysDictKey + oldType, cancellationToken);
        await cache.RemoveAsync(CacheConstants.SysDictTypeKey + oldType, cancellationToken);
        var list = await dictDataReader.GetByTypeAsync(entity.DictType!, cancellationToken);
        await cache.SetAsync(CacheConstants.SysDictKey + entity.DictType!, list.ToList(), null, cancellationToken);
        return null;
    }
}

/// <summary>
/// 删除字典类型 Handler（对应源 deleteDictTypeByIds）：
/// 逐项校验"已分配则不可删除"（任何一项被分配即中止，不做部分删除）→ 批量物理删除 → 逐项失效缓存。
/// </summary>
public sealed class DeleteSysDictTypeCommandHandler(ISysDictTypeRepository repository, ISysDictDataRepository dictDataRepository, ICacheStore cache)
    : ICommandHandler<DeleteSysDictTypeCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysDictTypeCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var list = await repository.GetByIdsAsync(command.Ids, cancellationToken);
        foreach (var entity in list)
        {
            if (await dictDataRepository.ExistsByTypeAsync(entity.DictType!, cancellationToken))
            {
                throw new ServiceException($"{entity.DictName}已分配,不能删除");
            }
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);
        foreach (var entity in list)
        {
            await cache.RemoveAsync(CacheConstants.SysDictKey + entity.DictType, cancellationToken);
            await cache.RemoveAsync(CacheConstants.SysDictTypeKey + entity.DictType, cancellationToken);
        }
        return null;
    }
}

/// <summary>刷新字典缓存 Handler（对应源 resetDictCache → CacheUtils.clear(SYS_DICT/SYS_DICT_TYPE)）</summary>
public sealed class ResetDictCacheCommandHandler(ICacheStore cache)
    : ICommandHandler<ResetDictCacheCommand, object?>
{
    public async ValueTask<object?> Handle(ResetDictCacheCommand command, CancellationToken cancellationToken)
    {
        await cache.RemoveByPatternAsync(CacheConstants.SysDictKey + "*", cancellationToken);
        await cache.RemoveByPatternAsync(CacheConstants.SysDictTypeKey + "*", cancellationToken);
        return null;
    }
}