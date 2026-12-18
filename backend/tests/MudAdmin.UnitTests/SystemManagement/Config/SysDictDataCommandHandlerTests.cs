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
/// 字典数据应用层用例测试。
/// </summary>
public class SysDictDataCommandHandlerTests
{
    private static readonly string[] ChangedTypes = ["sys_user_gender"];

    // 新增

    [Fact]
    public async Task 新增应通过聚合工厂创建并回填type列表缓存()
    {
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.ExistsByValueAsync("sys_user_gender", "0", null, Arg.Any<CancellationToken>()).Returns(false);
        var reader = Substitute.For<ISysDictDataReader>();
        reader.GetByTypeAsync("sys_user_gender", Arg.Any<CancellationToken>())
            .Returns([new SysDictDataVo { DictCode = 1, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "sys_user_gender" }]);
        var cache = Substitute.For<ICacheStore>();
        var notifier = Substitute.For<IDictChangeNotifier>();

        var handler = new AddSysDictDataCommandHandler(repository, reader, cache, notifier);
        await handler.Handle(new AddSysDictDataCommand(new SysDictDataBo
        {
            DictSort = 1,
            DictLabel = "男",
            DictValue = "0",
            DictType = "sys_user_gender"
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysDictData>(e =>
            e.DictType == "sys_user_gender" && e.DictLabel == "男" && e.DictValue == "0" && e.IsDefault == SystemConstants.No),
            Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(CacheConstants.SysDictKey + "sys_user_gender",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 1 && list[0].DictLabel == "男"),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
        await notifier.Received(1).NotifyChangedAsync(
            Arg.Is<IReadOnlyCollection<string>>(types => types.SequenceEqual(ChangedTypes)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增键值已存在应报错且不触库()
    {
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.ExistsByValueAsync("sys_user_gender", "0", null, Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysDictDataCommandHandler(repository, Substitute.For<ISysDictDataReader>(), cache,
            Substitute.For<IDictChangeNotifier>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysDictDataCommand(new SysDictDataBo
            {
                DictLabel = "男",
                DictValue = "0",
                DictType = "sys_user_gender"
            }), CancellationToken.None));

        Assert.Equal("新增字典数据'0'失败，字典键值已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysDictData>(), Arg.Any<CancellationToken>());
    }

    // 修改

    [Fact]
    public async Task 修改不存在应报操作失败()
    {
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysDictData?)null);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysDictDataCommandHandler(repository, Substitute.For<ISysDictDataReader>(), cache,
            Substitute.For<IDictChangeNotifier>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDictDataCommand(new SysDictDataBo
            {
                DictCode = 9,
                DictLabel = "男",
                DictValue = "0",
                DictType = "sys_user_gender"
            }), CancellationToken.None));

        Assert.Equal("操作失败", ex.Message);
    }

    [Fact]
    public async Task 修改应局部更新并回填缓存()
    {
        var entity = new SysDictData { DictCode = 9, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "sys_user_gender" };
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.ExistsByValueAsync("sys_user_gender", "1", 9L, Arg.Any<CancellationToken>()).Returns(false);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);
        var reader = Substitute.For<ISysDictDataReader>();
        reader.GetByTypeAsync("sys_user_gender", Arg.Any<CancellationToken>())
            .Returns([new SysDictDataVo { DictCode = 9, DictSort = 1, DictLabel = "男", DictValue = "1", DictType = "sys_user_gender" }]);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysDictDataCommandHandler(repository, reader, cache,
            Substitute.For<IDictChangeNotifier>());
        await handler.Handle(new UpdateSysDictDataCommand(new SysDictDataBo
        {
            DictCode = 9,
            DictValue = "1",
            DictType = "sys_user_gender"
        }), CancellationToken.None);

        // 局部更新：null 字段不生效
        Assert.Equal("1", entity.DictValue);
        Assert.Equal("男", entity.DictLabel);
        await cache.Received(1).SetAsync(CacheConstants.SysDictKey + "sys_user_gender",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 1 && list[0].DictValue == "1"),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // 删除

    [Fact]
    public async Task 删除应批量删除并按类型去重失效缓存()
    {
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([
                new SysDictData { DictCode = 1, DictType = "type_a" },
                new SysDictData { DictCode = 2, DictType = "type_a" },
                new SysDictData { DictCode = 3, DictType = "type_b" }
            ]);
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(3);
        var cache = Substitute.For<ICacheStore>();

        var handler = new DeleteSysDictDataCommandHandler(repository, cache,
            Substitute.For<IDictChangeNotifier>());
        await handler.Handle(new DeleteSysDictDataCommand([1, 2, 3]), CancellationToken.None);

        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 3),
            Arg.Any<CancellationToken>());
        // type_a 出现两次只失效一次（去重），type_b 一次
        await cache.Received(1).RemoveAsync(CacheConstants.SysDictKey + "type_a", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SysDictKey + "type_b", Arg.Any<CancellationToken>());
    }
}
