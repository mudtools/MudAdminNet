using FluentValidation;
using NSubstitute;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Application.Behaviors;
using RuoYi.Application.System;
using RuoYi.SharedKernel.Domain;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>
/// 参数配置应用层用例测试：Handler 只依赖仓储端口 + 缓存端口，可完全替身。
/// 领域不变量见 <see cref="SysConfigDomainTests"/>。
/// </summary>
public class SysConfigCommandHandlerTests
{
    // —— 新增 ——

    [Fact]
    public async Task 新增应通过聚合工厂创建并回填缓存()
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.ExistsByKeyAsync("k", null, Arg.Any<CancellationToken>()).Returns(false);
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysConfigCommandHandler(repository, cache);
        await handler.Handle(new AddSysConfigCommand(new SysConfigBo
        {
            ConfigName = "参数K",
            ConfigKey = "k",
            ConfigValue = "v"
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysConfig>(e =>
            e.ConfigKey == "k" && e.ConfigValue == "v" && e.ConfigName == "参数K" && e.ConfigType == SystemConstants.NO),
            Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(Arg.Is<string>(key => key == CacheConstants.SYS_CONFIG_KEY + "k"),
            "v", Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增键名已存在应报错且不触库()
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.ExistsByKeyAsync("k", null, Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new AddSysConfigCommandHandler(repository, cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysConfigCommand(new SysConfigBo
            {
                ConfigName = "参数K",
                ConfigKey = "k",
                ConfigValue = "v"
            }), CancellationToken.None));

        Assert.Equal("新增参数'参数K'失败，参数键名已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysConfig>(), Arg.Any<CancellationToken>());
    }

    // —— 修改 ——

    [Fact]
    public async Task 修改不存在应报操作失败()
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysConfig?)null);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysConfigCommandHandler(repository, cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysConfigCommand(new SysConfigBo { ConfigId = 9, ConfigKey = "k", ConfigValue = "v" }),
                CancellationToken.None));

        Assert.Equal("操作失败", ex.Message);
    }

    [Fact]
    public async Task 修改键名变化应失效旧键并回填新键()
    {
        var entity = new SysConfig { ConfigId = 9, ConfigKey = "old", ConfigValue = "v1" };
        var repository = Substitute.For<ISysConfigRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.ExistsByKeyAsync("new", 9L, Arg.Any<CancellationToken>()).Returns(false);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateSysConfigCommandHandler(repository, cache);
        await handler.Handle(new UpdateSysConfigCommand(new SysConfigBo
        {
            ConfigId = 9,
            ConfigName = "新参数",
            ConfigKey = "new",
            ConfigValue = "v2"
        }), CancellationToken.None);

        Assert.Equal("new", entity.ConfigKey);
        Assert.Equal("v2", entity.ConfigValue);
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_CONFIG_KEY + "old", Arg.Any<CancellationToken>());
        await cache.Received(1).SetAsync(CacheConstants.SYS_CONFIG_KEY + "new", "v2",
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // —— 按键名修改（updateByKey） ——

    [Fact]
    public async Task 按键名修改键名为空应报错()
    {
        var repository = Substitute.For<ISysConfigRepository>();
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateConfigByKeyCommandHandler(repository, cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateConfigByKeyCommand(new SysConfigBo()), CancellationToken.None));

        Assert.Equal("参数键名不能为空", ex.Message);
    }

    [Fact]
    public async Task 按键名修改不存在应报操作失败并不回填缓存()
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.GetByKeyAsync("k", Arg.Any<CancellationToken>()).Returns((SysConfig?)null);
        var cache = Substitute.For<ICacheStore>();

        var handler = new UpdateConfigByKeyCommandHandler(repository, cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateConfigByKeyCommand(new SysConfigBo { ConfigKey = "k", ConfigValue = "v" }),
                CancellationToken.None));

        Assert.Equal("操作失败", ex.Message);
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_CONFIG_KEY + "k", Arg.Any<CancellationToken>());
        await cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<object?>(), Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    // —— 删除 ——

    [Fact]
    public async Task 删除内置参数应报错且不删除()
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.GetAsync(1L, Arg.Any<CancellationToken>()).Returns(new SysConfig
        {
            ConfigId = 1,
            ConfigKey = "sys.register",
            ConfigValue = "false",
            ConfigType = SystemConstants.YES
        });
        var cache = Substitute.For<ICacheStore>();

        var handler = new DeleteSysConfigCommandHandler(repository, cache);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysConfigCommand([1]), CancellationToken.None));

        Assert.Equal("内置参数【sys.register】不能删除", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除普通参数应逐项失效缓存并批量删除()
    {
        var repository = Substitute.For<ISysConfigRepository>();
        repository.GetAsync(1L, Arg.Any<CancellationToken>()).Returns(new SysConfig { ConfigId = 1, ConfigKey = "k1" });
        repository.GetAsync(2L, Arg.Any<CancellationToken>()).Returns(new SysConfig { ConfigId = 2, ConfigKey = "k2" });
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(2);
        var cache = Substitute.For<ICacheStore>();

        var handler = new DeleteSysConfigCommandHandler(repository, cache);
        await handler.Handle(new DeleteSysConfigCommand([1, 2]), CancellationToken.None);

        await cache.Received(1).RemoveAsync(CacheConstants.SYS_CONFIG_KEY + "k1", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.SYS_CONFIG_KEY + "k2", Arg.Any<CancellationToken>());
        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 2),
            Arg.Any<CancellationToken>());
    }

    // —— 刷新缓存 ——

    [Fact]
    public async Task 刷新缓存应按前缀模式清空()
    {
        var cache = Substitute.For<ICacheStore>();
        var handler = new RefreshConfigCacheCommandHandler(cache);

        await handler.Handle(new RefreshConfigCacheCommand(), CancellationToken.None);

        await cache.Received(1).RemoveByPatternAsync(CacheConstants.SYS_CONFIG_KEY + "*", Arg.Any<CancellationToken>());
    }
}

/// <summary>参数配置领域规则测试：不变量、局部更新语义、内置判定。</summary>
public class SysConfigDomainTests
{
    [Fact]
    public void 创建时键名超长应违例()
    {
        var tooLong = new string('k', SysConfig.MAX_CONFIG_KEY_LENGTH + 1);

        Assert.Throws<DomainException>(() => SysConfig.Create("n", tooLong, "v", null, null));
    }

    [Fact]
    public void 更新时键值超长应违例()
    {
        var entity = SysConfig.Create("n", "k", "v", null, null);
        var tooLong = new string('v', SysConfig.MAX_CONFIG_VALUE_LENGTH + 1);

        Assert.Throws<DomainException>(() => entity.UpdateDetails("n", "k", tooLong, null, null));
    }

    [Fact]
    public void 创建默认非内置且可局部更新()
    {
        var entity = SysConfig.Create("参数", "k", "1", null, "备注");

        Assert.False(entity.IsBuiltIn);
        Assert.Equal(SystemConstants.NO, entity.ConfigType);

        // 局部更新：null 字段不生效（对应源 MP NOT_NULL 策略）
        entity.UpdateDetails(null, null, "2", null, null);

        Assert.Equal("2", entity.ConfigValue);
        Assert.Equal("参数", entity.ConfigName);
        Assert.Equal("k", entity.ConfigKey);
        Assert.Equal("备注", entity.Remark);
    }

    [Fact]
    public void 内置判定仅当配置类型为Y()
    {
        Assert.True(SysConfig.Create("n", "k", "v", SystemConstants.YES, null).IsBuiltIn);
        Assert.False(SysConfig.Create("n", "k", "v", SystemConstants.NO, null).IsBuiltIn);
        Assert.False(SysConfig.Create("n", "k", "v", "0", null).IsBuiltIn);
    }
}

/// <summary>
/// 校验管道测试：ValidationBehavior 只对挂载了 Validator 的 Command 生效，
/// 失败抛 ServiceException（首条错误消息，与源 R.fail 语义一致）。
/// </summary>
public class SysConfigValidationBehaviorTests
{
    [Fact]
    public async Task 校验失败应抛业务异常且不进入Handler()
    {
        var validators = new IValidator<AddSysConfigCommand>[] { new AddSysConfigCommandValidator() };
        var behavior = new ValidationBehavior<AddSysConfigCommand, object?>(validators);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await behavior.Handle(new AddSysConfigCommand(new SysConfigBo()), (_, _) => ValueTask.FromResult<object?>(null),
                CancellationToken.None));

        Assert.Equal("参数名称不能为空", ex.Message);
    }

    [Fact]
    public async Task 无匹配校验器应直通()
    {
        var behavior = new ValidationBehavior<GetSysConfigQueryHandlerStub, object?>([]);

        var result = await behavior.Handle(new GetSysConfigQueryHandlerStub(), (_, _) => ValueTask.FromResult<object?>("ok"),
            CancellationToken.None);

        Assert.Equal("ok", result);
    }

    /// <summary>仅用于验证管道直通语义的占位消息</summary>
    private sealed record GetSysConfigQueryHandlerStub : Mediator.IMessage;
}