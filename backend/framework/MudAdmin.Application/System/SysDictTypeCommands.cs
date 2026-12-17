using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增字典类型（唯一校验 + 新增后回填空列表防缓存穿透 @CachePut）</summary>
public sealed record AddSysDictTypeCommand(SysDictTypeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改字典类型（子表 dict_type 级联 + 旧键失效 + 新键回填）</summary>
public sealed record UpdateSysDictTypeCommand(SysDictTypeBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除字典类型（已分配类型禁止删除）</summary>
public sealed record DeleteSysDictTypeCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>刷新字典缓存（仅清缓存不落库，非事务）</summary>
public sealed record ResetDictCacheCommand : ICommand<object?>;

/// <summary>
/// 新增字典类型 Handler：唯一校验 → 聚合工厂（不变量在领域内）→ 持久化 → 回填空列表缓存。
/// </summary>
public sealed class AddSysDictTypeCommandHandler(
    ISysDictTypeRepository repository,
    ICacheStore cache,
    IDictChangeNotifier dictChangeNotifier)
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

        // 新增 type 下暂无 data，回填空列表防止缓存穿透
        await cache.SetAsync(CacheConstants.SysDictKey + entity.DictType, new List<SysDictDataVo>(), null, cancellationToken);
        await dictChangeNotifier.NotifyChangedAsync([entity.DictType], cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改字典类型 Handler
/// 唯一校验 → 加载旧聚合 → 子表 dict_type 级联改名 → 保存 → 失效旧键（SYS_DICT/SYS_DICT_TYPE）→
/// 按新 type 回填字典数据列表。
/// </summary>
public sealed class UpdateSysDictTypeCommandHandler(
    ISysDictTypeRepository repository,
    ISysDictDataRepository dictDataRepository,
    ISysDictDataReader dictDataReader,
    ICacheStore cache,
    IDictChangeNotifier dictChangeNotifier)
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

        // 子表级联改名（set(新).eq(旧).update）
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

        // 改名会同时影响旧/新两个类型键，二者都要通知在线端失效
        await dictChangeNotifier.NotifyChangedAsync([oldType, entity.DictType!], cancellationToken);
        return null;
    }
}

/// <summary>
/// 删除字典类型 Handler
/// 逐项校验"已分配则不可删除"（任何一项被分配即中止，不做部分删除）→ 批量物理删除 → 逐项失效缓存。
/// </summary>
public sealed class DeleteSysDictTypeCommandHandler(
    ISysDictTypeRepository repository,
    ISysDictDataRepository dictDataRepository,
    ICacheStore cache,
    IDictChangeNotifier dictChangeNotifier)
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

        var changedTypes = list.Select(entity => entity.DictType).Where(t => t is not null).Distinct().ToArray();
        await dictChangeNotifier.NotifyChangedAsync(changedTypes, cancellationToken);
        return null;
    }
}

/// <summary>刷新字典缓存 Handler</summary>
public sealed class ResetDictCacheCommandHandler(ICacheStore cache, IDictChangeNotifier dictChangeNotifier)
    : ICommandHandler<ResetDictCacheCommand, object?>
{
    public async ValueTask<object?> Handle(ResetDictCacheCommand command, CancellationToken cancellationToken)
    {
        await cache.RemoveByPatternAsync(CacheConstants.SysDictKey + "*", cancellationToken);
        await cache.RemoveByPatternAsync(CacheConstants.SysDictTypeKey + "*", cancellationToken);

        // 空类型数组表示全量刷新：在线端收到后清空各自内存缓存
        await dictChangeNotifier.NotifyChangedAsync([], cancellationToken);
        return null;
    }
}