using NSubstitute;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Config;

/// <summary>
/// 字典类型应用层用例测试
/// Handler 只依赖仓储端口 + 缓存端口，可完全替身；缓存键对齐 CacheConstants.SYS_DICT_KEY/SYS_DICT_TYPE_KEY。
/// </summary>
public class SysDictTypeCommandHandlerTests
{
    private static readonly string[] ChangedTypes = ["sys_normal"];

    // 新增

    [Fact]
    public async Task 新增应通过聚合工厂创建并回填空列表缓存()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.ExistsByTypeAsync("sys_normal", null, Arg.Any<CancellationToken>()).Returns(false);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        var cache = Substitute.For<ICacheStore>();
        var notifier = Substitute.For<IDictChangeNotifier>();

        var handler = new AddSysDictTypeCommandHandler(repository, cache, notifier);
        await handler.Handle(new AddSysDictTypeCommand(new SysDictTypeBo
        {
            DictName = "系统正常",
            DictType = "sys_normal"
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysDictType>(e =>
            e.DictType == "sys_normal" && e.DictName == "系统正常"), Arg.Any<CancellationToken>());
        // 新增 type 下无 data → 回填空列表（防缓存穿透）
        await cache.Received(1).SetAsync(CacheConstants.SysDictKey + "sys_normal",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 0),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        await notifier.Received(1).NotifyChangedAsync(
            Arg.Is<IReadOnlyCollection<string>>(types => types.SequenceEqual(ChangedTypes)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增类型已存在应报错且不触库()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.ExistsByTypeAsync("sys_normal", null, Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysDictTypeCommandHandler(repository, cache,
            Substitute.For<IDictChangeNotifier>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysDictTypeCommand(new SysDictTypeBo
            {
                DictName = "系统正常",
                DictType = "sys_normal"
            }), CancellationToken.None));

        Assert.Equal("新增字典'系统正常'失败，字典类型已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysDictType>(), Arg.Any<CancellationToken>());
    }

    // 修改

    [Fact]
    public async Task 修改不存在应报操作失败()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysDictType?)null);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysDictTypeCommandHandler(repository, dictDataRepository,
            Substitute.For<ISysDictDataReader>(), cache, Substitute.For<IDictChangeNotifier>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDictTypeCommand(new SysDictTypeBo
            {
                DictId = 9,
                DictName = "系统正常",
                DictType = "sys_normal"
            }), CancellationToken.None));

        Assert.Equal("操作失败", ex.Message);
    }

    [Fact]
    public async Task 修改类型变化应级联子表并失效旧键回填新键()
    {
        var entity = new SysDictType { DictId = 9, DictName = "旧字典", DictType = "old_type" };
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.ExistsByTypeAsync("new_type", 9L, Arg.Any<CancellationToken>()).Returns(false);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        var children = new List<SysDictData>
        {
            new() { DictCode = 1, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "old_type" },
            new() { DictCode = 2, DictSort = 2, DictLabel = "女", DictValue = "1", DictType = "old_type" }
        };
        dictDataRepository.LoadByTypeAsync("old_type", Arg.Any<CancellationToken>()).Returns(children);
        dictDataRepository.UpdateAsync(Arg.Any<SysDictData>(), Arg.Any<CancellationToken>()).Returns(true);

        var reader = Substitute.For<ISysDictDataReader>();
        reader.GetByTypeAsync("new_type", Arg.Any<CancellationToken>())
            .Returns([new SysDictDataVo { DictCode = 1, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "new_type" }]);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysDictTypeCommandHandler(repository, dictDataRepository, reader, cache,
            Substitute.For<IDictChangeNotifier>());
        await handler.Handle(new UpdateSysDictTypeCommand(new SysDictTypeBo
        {
            DictId = 9,
            DictName = "新字典",
            DictType = "new_type"
        }), CancellationToken.None);

        Assert.Equal("new_type", entity.DictType);
        // 级联改名上移到用例：逐个加载子聚合 → 领域行为 ChangeType → 保存（不再有仓储批量 UPDATE）
        Assert.All(children, child => Assert.Equal("new_type", child.DictType));
        await dictDataRepository.Received(2).UpdateAsync(Arg.Any<SysDictData>(), Arg.Any<CancellationToken>());
        // 失效旧键（数据 + 类型两个缓存名）
        await cache.Received(1).RemoveAsync(CacheConstants.SysDictKey + "old_type", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SysDictTypeKey + "old_type", Arg.Any<CancellationToken>());
        // 按新 type 从读侧端口回填数据列表
        await reader.Received(1).GetByTypeAsync("new_type", Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(CacheConstants.SysDictKey + "new_type",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 1 && list[0].DictLabel == "男"),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // 删除

    [Fact]
    public async Task 删除已分配类型应报错且不删除()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new SysDictType { DictId = 1, DictName = "性别", DictType = "sys_user_gender" }]);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        dictDataRepository.ExistsByTypeAsync("sys_user_gender", Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new DeleteSysDictTypeCommandHandler(repository, dictDataRepository, cache,
            Substitute.For<IDictChangeNotifier>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysDictTypeCommand([1]), CancellationToken.None));

        Assert.Equal("性别已分配,不能删除", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除未分配类型应批量删除并逐项失效缓存()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([
                new SysDictType { DictId = 1, DictName = "类型A", DictType = "type_a" },
                new SysDictType { DictId = 2, DictName = "类型B", DictType = "type_b" }
            ]);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        dictDataRepository.ExistsByTypeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(2);
        var cache = Substitute.For<ICacheStore>();

        var notifier = Substitute.For<IDictChangeNotifier>();
        var handler = new DeleteSysDictTypeCommandHandler(repository, dictDataRepository, cache, notifier);
        await handler.Handle(new DeleteSysDictTypeCommand([1, 2]), CancellationToken.None);

        await cache.Received(1).RemoveAsync(CacheConstants.SysDictKey + "type_a", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SysDictTypeKey + "type_a", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SysDictKey + "type_b", Arg.Any<CancellationToken>());
        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 2),
            Arg.Any<CancellationToken>());
        await notifier.Received(1).NotifyChangedAsync(
            Arg.Is<IReadOnlyCollection<string>>(types => types.Contains("type_a") && types.Contains("type_b")),
            Arg.Any<CancellationToken>());
    }

    // 刷新缓存

    [Fact]
    public async Task 刷新字典缓存应按两个前缀模式清空()
    {
        var cache = Substitute.For<ICacheStore>();
        var notifier = Substitute.For<IDictChangeNotifier>();
        var handler = new ResetDictCacheCommandHandler(cache, notifier);

        await handler.Handle(new ResetDictCacheCommand(), CancellationToken.None);

        await cache.Received(1).RemoveByPatternAsync(CacheConstants.SysDictKey + "*", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveByPatternAsync(CacheConstants.SysDictTypeKey + "*", Arg.Any<CancellationToken>());
        // 全量刷新以空类型数组表达
        await notifier.Received(1).NotifyChangedAsync(
            Arg.Is<IReadOnlyCollection<string>>(types => types.Count == 0), Arg.Any<CancellationToken>());
    }
}
