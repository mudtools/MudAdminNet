using NSubstitute;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Application.System;
using RuoYi.SharedKernel.Domain;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>
/// 字典类型应用层用例测试（对应源 SysDictTypeServiceImpl）：
/// Handler 只依赖仓储端口 + 缓存端口，可完全替身；缓存键对齐 CacheConstants.SYS_DICT_KEY/SYS_DICT_TYPE_KEY。
/// </summary>
public class SysDictTypeCommandHandlerTests
{
    // —— 新增 ——

    [Fact]
    public async Task 新增应通过聚合工厂创建并回填空列表缓存()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.ExistsByTypeAsync("sys_normal", null, Arg.Any<CancellationToken>()).Returns(false);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysDictTypeCommandHandler(repository, cache);
        await handler.Handle(new AddSysDictTypeCommand(new SysDictTypeBo
        {
            DictName = "系统正常",
            DictType = "sys_normal"
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysDictType>(e =>
            e.DictType == "sys_normal" && e.DictName == "系统正常"), Arg.Any<CancellationToken>());
        // 新增 type 下无 data → 回填空列表（防缓存穿透，对应源 @CachePut new ArrayList<>()）
        await cache.Received(1).SetAsync(CacheConstants.SYS_DICT_KEY + "sys_normal",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 0),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增类型已存在应报错且不触库()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.ExistsByTypeAsync("sys_normal", null, Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysDictTypeCommandHandler(repository, cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysDictTypeCommand(new SysDictTypeBo
            {
                DictName = "系统正常",
                DictType = "sys_normal"
            }), CancellationToken.None));

        Assert.Equal("新增字典'系统正常'失败，字典类型已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysDictType>(), Arg.Any<CancellationToken>());
    }

    // —— 修改 ——

    [Fact]
    public async Task 修改不存在应报操作失败()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysDictType?)null);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysDictTypeCommandHandler(repository, dictDataRepository,
            Substitute.For<ISysDictDataReader>(), cache);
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

        var handler = new UpdateSysDictTypeCommandHandler(repository, dictDataRepository, reader, cache);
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
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_DICT_KEY + "old_type", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_DICT_TYPE_KEY + "old_type", Arg.Any<CancellationToken>());
        // 按新 type 从读侧端口回填数据列表
        await reader.Received(1).GetByTypeAsync("new_type", Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(CacheConstants.SYS_DICT_KEY + "new_type",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 1 && list[0].DictLabel == "男"),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // —— 删除 ——

    [Fact]
    public async Task 删除已分配类型应报错且不删除()
    {
        var repository = Substitute.For<ISysDictTypeRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new SysDictType { DictId = 1, DictName = "性别", DictType = "sys_user_sex" }]);
        var dictDataRepository = Substitute.For<ISysDictDataRepository>();
        dictDataRepository.ExistsByTypeAsync("sys_user_sex", Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new DeleteSysDictTypeCommandHandler(repository, dictDataRepository, cache);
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

        var handler = new DeleteSysDictTypeCommandHandler(repository, dictDataRepository, cache);
        await handler.Handle(new DeleteSysDictTypeCommand([1, 2]), CancellationToken.None);

        await cache.Received(1).RemoveAsync(CacheConstants.SYS_DICT_KEY + "type_a", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_DICT_TYPE_KEY + "type_a", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_DICT_KEY + "type_b", Arg.Any<CancellationToken>());
        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 2),
            Arg.Any<CancellationToken>());
    }

    // —— 刷新缓存 ——

    [Fact]
    public async Task 刷新字典缓存应按两个前缀模式清空()
    {
        var cache = Substitute.For<ICacheStore>();
        var handler = new ResetDictCacheCommandHandler(cache);

        await handler.Handle(new ResetDictCacheCommand(), CancellationToken.None);

        await cache.Received(1).RemoveByPatternAsync(CacheConstants.SYS_DICT_KEY + "*", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveByPatternAsync(CacheConstants.SYS_DICT_TYPE_KEY + "*", Arg.Any<CancellationToken>());
    }
}

/// <summary>
/// 字典数据应用层用例测试（对应源 SysDictDataServiceImpl）。
/// </summary>
public class SysDictDataCommandHandlerTests
{
    // —— 新增 ——

    [Fact]
    public async Task 新增应通过聚合工厂创建并回填type列表缓存()
    {
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.ExistsByValueAsync("sys_user_sex", "0", null, Arg.Any<CancellationToken>()).Returns(false);
        var reader = Substitute.For<ISysDictDataReader>();
        reader.GetByTypeAsync("sys_user_sex", Arg.Any<CancellationToken>())
            .Returns([new SysDictDataVo { DictCode = 1, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "sys_user_sex" }]);
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysDictDataCommandHandler(repository, reader, cache);
        await handler.Handle(new AddSysDictDataCommand(new SysDictDataBo
        {
            DictSort = 1,
            DictLabel = "男",
            DictValue = "0",
            DictType = "sys_user_sex"
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysDictData>(e =>
            e.DictType == "sys_user_sex" && e.DictLabel == "男" && e.DictValue == "0" && e.IsDefault == SystemConstants.NO),
            Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(CacheConstants.SYS_DICT_KEY + "sys_user_sex",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 1 && list[0].DictLabel == "男"),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增键值已存在应报错且不触库()
    {
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.ExistsByValueAsync("sys_user_sex", "0", null, Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysDictDataCommandHandler(repository, Substitute.For<ISysDictDataReader>(), cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysDictDataCommand(new SysDictDataBo
            {
                DictLabel = "男",
                DictValue = "0",
                DictType = "sys_user_sex"
            }), CancellationToken.None));

        Assert.Equal("新增字典数据'0'失败，字典键值已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysDictData>(), Arg.Any<CancellationToken>());
    }

    // —— 修改 ——

    [Fact]
    public async Task 修改不存在应报操作失败()
    {
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysDictData?)null);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysDictDataCommandHandler(repository, Substitute.For<ISysDictDataReader>(), cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDictDataCommand(new SysDictDataBo
            {
                DictCode = 9,
                DictLabel = "男",
                DictValue = "0",
                DictType = "sys_user_sex"
            }), CancellationToken.None));

        Assert.Equal("操作失败", ex.Message);
    }

    [Fact]
    public async Task 修改应局部更新并回填缓存()
    {
        var entity = new SysDictData { DictCode = 9, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "sys_user_sex" };
        var repository = Substitute.For<ISysDictDataRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.ExistsByValueAsync("sys_user_sex", "1", 9L, Arg.Any<CancellationToken>()).Returns(false);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);
        var reader = Substitute.For<ISysDictDataReader>();
        reader.GetByTypeAsync("sys_user_sex", Arg.Any<CancellationToken>())
            .Returns([new SysDictDataVo { DictCode = 9, DictSort = 1, DictLabel = "男", DictValue = "1", DictType = "sys_user_sex" }]);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysDictDataCommandHandler(repository, reader, cache);
        await handler.Handle(new UpdateSysDictDataCommand(new SysDictDataBo
        {
            DictCode = 9,
            DictValue = "1",
            DictType = "sys_user_sex"
        }), CancellationToken.None);

        // 局部更新：null 字段不生效（对应源 MP NOT_NULL 策略）
        Assert.Equal("1", entity.DictValue);
        Assert.Equal("男", entity.DictLabel);
        await cache.Received(1).SetAsync(CacheConstants.SYS_DICT_KEY + "sys_user_sex",
            Arg.Is<List<SysDictDataVo>>(list => list.Count == 1 && list[0].DictValue == "1"),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // —— 删除 ——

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

        var handler = new DeleteSysDictDataCommandHandler(repository, cache);
        await handler.Handle(new DeleteSysDictDataCommand([1, 2, 3]), CancellationToken.None);

        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 3),
            Arg.Any<CancellationToken>());
        // type_a 出现两次只失效一次（去重），type_b 一次
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_DICT_KEY + "type_a", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_DICT_KEY + "type_b", Arg.Any<CancellationToken>());
    }
}

/// <summary>字典领域规则测试：格式/长度不变量、局部更新语义、默认值。</summary>
public class SysDictDomainTests
{
    [Fact]
    public void 字典类型格式非法应违例()
    {
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", "SysNormal", null));
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", "1sys", null));
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", "sys normal", null));
    }

    [Fact]
    public void 字典类型格式合法应通过()
    {
        var entity = SysDictType.Create("系统正常", "sys_normal", "备注");
        Assert.Equal("sys_normal", entity.DictType);
    }

    [Fact]
    public void 创建时名称超长应违例()
    {
        var tooLong = new string('名', SysDictType.MAX_DICT_NAME_LENGTH + 1);
        Assert.Throws<DomainException>(() => SysDictType.Create(tooLong, "sys_normal", null));
    }

    [Fact]
    public void 创建时类型超长应违例()
    {
        var tooLong = new string('t', SysDictType.MAX_DICT_TYPE_LENGTH + 1);
        Assert.Throws<DomainException>(() => SysDictType.Create("字典", tooLong, null));
    }

    [Fact]
    public void 字典类型局部更新不应覆盖未提交字段()
    {
        var entity = SysDictType.Create("系统正常", "sys_normal", "旧备注");
        entity.UpdateDetails(null, null, "新备注");
        Assert.Equal("新备注", entity.Remark);
        Assert.Equal("系统正常", entity.DictName);
        Assert.Equal("sys_normal", entity.DictType);
    }

    [Fact]
    public void 数据标签超长应违例()
    {
        var tooLong = new string('标', SysDictData.MAX_DICT_LABEL_LENGTH + 1);
        Assert.Throws<DomainException>(() =>
            SysDictData.Create(1, tooLong, "0", "sys_user_sex", null, null, null, null));
    }

    [Fact]
    public void 数据默认值应为N且支持局部更新()
    {
        var entity = SysDictData.Create(1, "男", "0", "sys_user_sex", null, null, null, null);
        Assert.Equal(SystemConstants.NO, entity.IsDefault);

        entity.UpdateDetails(null, null, "1", null, "color-primary", null, SystemConstants.YES, null);
        Assert.Equal("1", entity.DictValue);
        Assert.Equal("color-primary", entity.CssClass);
        Assert.Equal(SystemConstants.YES, entity.IsDefault);
        Assert.Equal("男", entity.DictLabel);
    }
}