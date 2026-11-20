using RuoYi.Api.Contracts.Caching;
using RuoYi.Application.Monitor;
using RuoYi.Infrastructure.ReadModels.Monitor;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>
/// 缓存运维端点测试（对应源 CacheController 的 getNames/getKeys/getValue/clear*）：
/// 名称→前缀映射、跨缓存读取拦截、越权键清理拦截、清库调用。
/// </summary>
public class CacheAdminTests
{
    private sealed class FakeCacheAdmin : ICacheAdmin
    {
        public List<string> ScannedPatterns { get; } = [];

        public Dictionary<string, string> Values { get; } = [];

        public string? RemovedKey { get; private set; }

        public string? RemovedPattern { get; private set; }

        public bool Flushed { get; private set; }

        public Task<IReadOnlyList<string>> ScanKeysAsync(string pattern, CancellationToken ct = default)
        {
            ScannedPatterns.Add(pattern);
            return Task.FromResult<IReadOnlyList<string>>(Values.Keys.ToList());
        }

        public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default) => Task.FromResult(0L);

        public Task<IReadOnlyDictionary<string, string>> GetServerInfoAsync(string? section = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task<IReadOnlyList<CacheCommandStat>> GetCommandStatsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CacheCommandStat>>([]);

        public Task<string?> GetValueAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Values.GetValueOrDefault(key));

        public Task<bool> RemoveKeyAsync(string key, CancellationToken ct = default)
        {
            RemovedKey = key;
            return Task.FromResult(true);
        }

        public Task<long> RemoveByPatternAsync(string pattern, CancellationToken ct = default)
        {
            RemovedPattern = pattern;
            return Task.FromResult(1L);
        }

        public Task<long> FlushDatabaseAsync(CancellationToken ct = default)
        {
            Flushed = true;
            return Task.FromResult(3L);
        }
    }

    [Fact]
    public async Task 缓存名称清单应覆盖源端七类()
    {
        var handler = new GetCacheNamesQueryHandler();
        var names = await handler.Handle(new GetCacheNamesQuery(), default);

        Assert.Equal(7, names.Count);
        Assert.Contains(names, item => item.CacheName == "login_tokens" && !string.IsNullOrWhiteSpace(item.Remark));
        Assert.Contains(names, item => item.CacheName == "sys_dict");
    }

    [Fact]
    public async Task 键列表应使用目录前缀()
    {
        var admin = new FakeCacheAdmin();
        admin.Values["sys_dict:sys_user_sex"] = "x";
        var handler = new GetCacheKeysQueryHandler(admin);

        var keys = await handler.Handle(new GetCacheKeysQuery("sys_dict"), default);

        Assert.Equal(["sys_dict:*"], admin.ScannedPatterns);
        Assert.Single(keys);
    }

    [Fact]
    public async Task 未知缓存名称应拒绝()
    {
        var handler = new GetCacheKeysQueryHandler(new FakeCacheAdmin());
        await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new GetCacheKeysQuery("nope"), default));
    }

    [Fact]
    public async Task 跨缓存的键读取应拒绝()
    {
        var admin = new FakeCacheAdmin();
        admin.Values["Authorization:login:token:abc"] = "secret";
        var handler = new GetCacheValueQueryHandler(admin);

        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new GetCacheValueQuery("sys_dict", "Authorization:login:token:abc"), default));
        Assert.Contains("不属于缓存", ex.Message);
    }

    [Fact]
    public async Task 键值详情应返回内容()
    {
        var admin = new FakeCacheAdmin();
        admin.Values["sys_config:sys.account.captchaEnabled"] = "false";
        var handler = new GetCacheValueQueryHandler(admin);

        var info = await handler.Handle(new GetCacheValueQuery("sys_config", "sys_config:sys.account.captchaEnabled"),
            default);

        Assert.Equal("sys_config", info.CacheName);
        Assert.Equal("false", info.CacheValue);
    }

    [Fact]
    public async Task 键不存在应报错()
    {
        var handler = new GetCacheValueQueryHandler(new FakeCacheAdmin());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetCacheValueQuery("sys_dict", "sys_dict:missing"), default));
        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task 按名称清理应使用目录前缀()
    {
        var admin = new FakeCacheAdmin();
        await new ClearCacheNameCommandHandler(admin).Handle(new ClearCacheNameCommand("sys_dict"), default);
        Assert.Equal("sys_dict:*", admin.RemovedPattern);
    }

    [Fact]
    public async Task 按名称清理未知缓存应拒绝()
    {
        var admin = new FakeCacheAdmin();
        await Assert.ThrowsAsync<DomainException>(async () =>
            await new ClearCacheNameCommandHandler(admin).Handle(new ClearCacheNameCommand("nope"), default));
        Assert.Null(admin.RemovedPattern);
    }

    [Fact]
    public async Task 按非管理键清理应拒绝()
    {
        var admin = new FakeCacheAdmin();
        await Assert.ThrowsAsync<DomainException>(async () =>
            await new ClearCacheKeyCommandHandler(admin).Handle(new ClearCacheKeyCommand("arbitrary:key"), default));
        Assert.Null(admin.RemovedKey);
    }

    [Fact]
    public async Task 清空库应调用flush()
    {
        var admin = new FakeCacheAdmin();
        Assert.True(await new ClearCacheAllCommandHandler(admin).Handle(new ClearCacheAllCommand(), default));
        Assert.True(admin.Flushed);
    }
}
