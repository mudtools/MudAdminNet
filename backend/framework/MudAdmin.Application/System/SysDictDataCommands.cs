using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增字典数据（唯一校验 + 按 type 回填缓存 @CachePut）</summary>
public sealed record AddSysDictDataCommand(SysDictDataBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改字典数据（唯一校验 + 按 type 回填缓存 @CachePut）</summary>
public sealed record UpdateSysDictDataCommand(SysDictDataBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除字典数据（逐项失效 type 缓存）</summary>
public sealed record DeleteSysDictDataCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增字典数据 Handler
/// 唯一校验（dictType+dictValue）→ 聚合工厂 → 持久化 → 按 type 回填完整列表缓存。
/// </summary>
public sealed class AddSysDictDataCommandHandler(
    ISysDictDataRepository repository,
    ISysDictDataReader reader,
    ICacheStore cache,
    IDictChangeNotifier dictChangeNotifier)
    : ICommandHandler<AddSysDictDataCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysDictDataCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.DictType is not null && body.DictValue is not null &&
            await repository.ExistsByValueAsync(body.DictType, body.DictValue, null, cancellationToken))
        {
            throw new ServiceException($"新增字典数据'{body.DictValue}'失败，字典键值已存在");
        }

        var entity = SysDictData.Create(body.DictSort, body.DictLabel, body.DictValue,
            body.DictType, body.CssClass, body.ListClass, body.IsDefault, body.Remark);
        await repository.AddAsync(entity, cancellationToken);

        await RefillCacheAsync(reader, cache, entity.DictType!, cancellationToken);
        await dictChangeNotifier.NotifyChangedAsync([entity.DictType!], cancellationToken);
        return null;
    }

    /// <summary>
    /// 按 type 回填数据列表缓存。
    /// 读取走读侧端口（直出 VO），不经过写仓储，避免写端口承担查询职责。
    /// </summary>
    internal static async Task RefillCacheAsync(ISysDictDataReader reader, ICacheStore cache,
        string dictType, CancellationToken ct)
    {
        var list = await reader.GetByTypeAsync(dictType, ct);
        await cache.SetAsync(CacheConstants.SysDictKey + dictType, list.ToList(), null, ct);
    }
}

/// <summary>
/// 修改字典数据 Handler
/// 唯一校验 → 加载聚合 → 行为方法（局部更新语义）→ 保存 → 按 type 回填缓存。
/// 缓存键与该数据的 dictType 绑定，与源一致不主动失效旧键
/// （编辑表单中 dictType 为展示字段不可改）。
/// </summary>
public sealed class UpdateSysDictDataCommandHandler(
    ISysDictDataRepository repository,
    ISysDictDataReader reader,
    ICacheStore cache,
    IDictChangeNotifier dictChangeNotifier)
    : ICommandHandler<UpdateSysDictDataCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysDictDataCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.DictCode is not { } code)
        {
            throw new ServiceException("字典数据主键不能为空");
        }

        if (body.DictType is not null && body.DictValue is not null &&
            await repository.ExistsByValueAsync(body.DictType, body.DictValue, code, cancellationToken))
        {
            throw new ServiceException($"修改字典数据'{body.DictValue}'失败，字典键值已存在");
        }

        var entity = await repository.GetAsync(code, cancellationToken) ?? throw new ServiceException("操作失败");
        entity.UpdateDetails(body.DictSort, body.DictLabel, body.DictValue,
            body.DictType, body.CssClass, body.ListClass, body.IsDefault, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        await AddSysDictDataCommandHandler.RefillCacheAsync(reader, cache, entity.DictType!, cancellationToken);
        await dictChangeNotifier.NotifyChangedAsync([entity.DictType!], cancellationToken);
        return null;
    }
}

/// <summary>
/// 删除字典数据 Handler
/// 先查后删（物理删除），逐项按 data 的 dictType 失效缓存（同类型去重）。
/// </summary>
public sealed class DeleteSysDictDataCommandHandler(
    ISysDictDataRepository repository,
    ICacheStore cache,
    IDictChangeNotifier dictChangeNotifier)
    : ICommandHandler<DeleteSysDictDataCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysDictDataCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var list = await repository.GetByIdsAsync(command.Ids, cancellationToken);
        await repository.DeleteAsync(command.Ids, cancellationToken);

        var changedTypes = list.Select(a => a.DictType).Where(t => t is not null).Distinct().ToArray();
        foreach (var type in changedTypes)
        {
            await cache.RemoveAsync(CacheConstants.SysDictKey + type, cancellationToken);
        }

        await dictChangeNotifier.NotifyChangedAsync(changedTypes, cancellationToken);
        return null;
    }
}