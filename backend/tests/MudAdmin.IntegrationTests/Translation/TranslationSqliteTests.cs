using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Api.Serialization.Translation;
using MudAdmin.Domain.System;
using MudAdmin.Api.Composition;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;

using StackExchange.Redis;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Translation;

/// <summary>
/// 翻译回填在线验证（免装数据库）：Sqlite 临时库承载 sys_dict_data/sys_user/sys_dept/sys_oss 真实映射，
/// 走真实 DI（AddMudAdminInfrastructure）+ 真实 provider，验证字典/账号/昵称/部门/OSS 五类翻译与批量、多值契约。
/// 字典链路经 IDictService → Redis 缓存；Redis 不可用时字典用例显式跳过（其余用例走 Sqlite 直查，不依赖 Redis）。
/// Redis 连接串默认取 Api 的 appsettings（127.0.0.1:6379,password=letmein），可用 MUDADMIN_TEST_REDIS 覆盖。
/// </summary>
[Trait("Category", "Component")]
public sealed class TranslationSqliteTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_tr_{Guid.NewGuid():N}.db");
    // 每次运行独立的字典类型：既隔离 Redis 缓存键，也让"缓存确实写入"的断言不会被他次运行的结果掩盖
    private readonly string _dictType = $"tr_test_{Guid.NewGuid():N}";
    private ServiceProvider? _provider;
    private IServiceScope? _scope;
    private bool _initialized;
    private readonly string _redisConfiguration = Environment.GetEnvironmentVariable("MUDADMIN_TEST_REDIS")
        ?? "127.0.0.1:6379,password=letmein,defaultDatabase=0";

    public TranslationSqliteTests(ITestOutputHelper output) => _output = output;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false",
                // 关闭 ID 型翻译缓存：用例只验证翻译正确性，避免本机 Redis 残留状态影响断言
                ["Translation:Cache:Enabled"] = "false",
                ["Redis:Configuration"] = _redisConfiguration,
                ["Redis:Database"] = "0"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration);

        _provider = services.BuildServiceProvider();

        // 独立测试库内建表（DbFirst 语义：表在用例前已存在；实体映射复用生产声明）
        var raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        raw.CodeFirst.SyncStructure<SysDictData>();
        raw.CodeFirst.SyncStructure<SysUser>();
        raw.CodeFirst.SyncStructure<SysDept>();
        raw.CodeFirst.SyncStructure<SysOss>();

        Seed(raw);
        _scope = _provider.CreateScope();
        _initialized = true;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_initialized && _scope is not null)
        {
            // 清理本次运行写入 Redis 的字典缓存键（不污染本机测试库）
            try
            {
                await _scope.ServiceProvider.GetRequiredService<ICacheStore>()
                    .RemoveAsync(CacheConstants.SysDictKey + _dictType);
            }
            catch (Exception ex)
            {
                _output.WriteLine($"字典缓存键清理失败：{ex.Message}");
            }
        }

        _scope?.Dispose();
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException ex)
        {
            _output.WriteLine($"临时库文件未能删除：{ex.Message}");
        }
    }

    private void Seed(IFreeSql raw)
    {
        raw.Insert(new SysDictData
        {
            DictCode = 1, DictSort = 1, DictLabel = "正常", DictValue = "0", DictType = _dictType
        }).ExecuteAffrows();
        raw.Insert(new SysDictData
        {
            DictCode = 2, DictSort = 2, DictLabel = "停用", DictValue = "1", DictType = _dictType
        }).ExecuteAffrows();
        raw.Insert(new SysDictData
        {
            DictCode = 3, DictSort = 1, DictLabel = "男", DictValue = "0", DictType = "sys_user_gender"
        }).ExecuteAffrows();

        raw.Insert(new SysUser
        {
            UserId = 1, UserName = "admin", NickName = "MudAdmin", DeptId = 10
        }).ExecuteAffrows();
        raw.Insert(new SysUser
        {
            UserId = 2, UserName = "ry", NickName = "管理员", DeptId = 11
        }).ExecuteAffrows();

        raw.Insert(new SysDept { DeptId = 10, ParentId = 0, DeptName = "研发部", OrderNum = 1 })
            .ExecuteAffrows();
        raw.Insert(new SysDept { DeptId = 11, ParentId = 10, Ancestors = "0,10", DeptName = "测试部", OrderNum = 2 })
            .ExecuteAffrows();

        raw.Insert(new SysOss
        {
            OssId = 100, FileName = "avatar.png", Url = "https://oss.local/avatar.png"
        }).ExecuteAffrows();
        raw.Insert(new SysOss
        {
            OssId = 101, FileName = "logo.png", Url = "https://oss.local/logo.png"
        }).ExecuteAffrows();
    }

    private ITranslationService Translations()
        => _scope!.ServiceProvider.GetRequiredService<ITranslationService>();

    /// <summary>字典缓存链路断言需要真实 Redis；探测独立于被测容器，避免连接失败与业务断言混淆。</summary>
    private async Task<bool> RedisReachableAsync()
    {
        try
        {
            var muxer = await ConnectionMultiplexer.ConnectAsync(_redisConfiguration);
            await muxer.DisposeAsync();
            return true;
        }
        catch (RedisConnectionException)
        {
            return false;
        }
    }

    [SkippableFact]
    public async Task 字典标签应在Sqlite上批量翻译并保留多值顺序()
    {
        Skip.If(!await RedisReachableAsync(),
            "字典缓存链路用例需要真实 Redis（可用 MUDADMIN_TEST_REDIS 指定实例）；当前实例不可达");
        var service = Translations();
        var batch = await service.TranslateBatchAsync(TranslationType.DictLabel.ToKey(), ["0", "1", "9"], _dictType);

        Assert.Equal("正常", batch["0"]);
        Assert.Equal("停用", batch["1"]);
        Assert.False(batch.ContainsKey("9")); // 未命中不回退码值
        Assert.Equal("正常,停用", await service.TranslateAsync(TranslationType.DictLabel.ToKey(), "0,1", _dictType));
        Assert.Null(await service.TranslateAsync(TranslationType.DictLabel.ToKey(), "0", "unknown_dict"));

        // 字典缓存必须真正落到 Redis（回归：无 TTL 的 SET 曾因 Expiration.Persist 抛 NotSupportedException）
        var cache = _scope!.ServiceProvider.GetRequiredService<ICacheStore>();
        Assert.True(await cache.ExistsAsync(CacheConstants.SysDictKey + _dictType));
        // 缓存命中路径：二次查询结果一致
        Assert.Equal("正常", (await service.TranslateBatchAsync(TranslationType.DictLabel.ToKey(), ["0"], _dictType))["0"]);
    }

    [Fact]
    public async Task 账号昵称部门与OSS地址应各自按键翻译()
    {
        var service = Translations();

        Assert.Equal("admin", await service.TranslateAsync(TranslationType.UserIdToName.ToKey(), "1"));
        Assert.Equal("MudAdmin", await service.TranslateAsync(TranslationType.UserIdToNickname.ToKey(), "1"));
        Assert.Equal("研发部", await service.TranslateAsync(TranslationType.DeptIdToName.ToKey(), "10"));
        Assert.Equal("https://oss.local/logo.png", await service.TranslateAsync(TranslationType.OssIdToUrl.ToKey(), "101"));

        // 逗号分隔多值：按原顺序拼接，未命中的 ID 不占位
        Assert.Equal("MudAdmin,管理员", await service.TranslateAsync(TranslationType.UserIdToNickname.ToKey(), "1,2"));
        Assert.Equal("管理员,MudAdmin", await service.TranslateAsync(TranslationType.UserIdToNickname.ToKey(), "2,1,99"));
    }

    [Fact]
    public async Task 多值ID应一次取数并按原顺序拼接()
    {
        var service = Translations();

        var batch = await service.TranslateBatchAsync(TranslationType.DeptIdToName.ToKey(), ["10", "11,10"]);

        Assert.Equal("研发部", batch["10"]);
        Assert.Equal("测试部,研发部", batch["11,10"]);
    }

    [Fact]
    public async Task 未注册的类型键应保持空而不抛异常()
    {
        var service = Translations();

        Assert.Null(await service.TranslateAsync("not_registered", "1"));
        Assert.Empty(await service.TranslateBatchAsync("not_registered", ["1"]));
    }

    [Fact]
    public async Task 回填器应通过真实provider回填用户与OSS视图()
    {
        var service = Translations();

        var user = new SysUserVo { UserId = 1, DeptId = 10, Avatar = 100 };
        await TranslationWalker.ApplyAsync(user, service, null, CancellationToken.None);
        Assert.Equal("研发部", user.DeptName);
        Assert.Equal("https://oss.local/avatar.png", user.AvatarUrl);

        var oss = new SysOssVo { OssId = 100, CreateBy = 1 };
        await TranslationWalker.ApplyAsync(oss, service, null, CancellationToken.None);
        Assert.Equal("admin", oss.CreateByName);
    }
}
