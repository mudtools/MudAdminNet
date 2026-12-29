using System.Globalization;
using FreeSql;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.UnitTests.Testing;
using MudAdmin.Domain.AI;
using MudAdmin.Application.AI.Ports;
namespace MudAdmin.UnitTests.Install;

public sealed class StartupDataSynchronizerTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mud-startup-seed-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly ServiceProvider _services;
    private readonly IClientPolicyCacheInvalidator _cacheInvalidator;
    private readonly IAiAgentKnowledgeStore _knowledgeStore;
    private readonly IOptionsMonitor<FreeSqlOptions> _freeSqlOptions;
    private readonly StartupDataSynchronizer _synchronizer;

    private static readonly string[] UniqueIndexTables =
    [
        "CREATE TABLE IF NOT EXISTS sys_user (user_name TEXT, del_flag TEXT)",
        "CREATE TABLE IF NOT EXISTS sys_role (role_key TEXT, del_flag TEXT)",
        "CREATE TABLE IF NOT EXISTS sys_post (post_code TEXT, del_flag TEXT)",
        "CREATE TABLE IF NOT EXISTS sys_dept (parent_id INTEGER, dept_name TEXT, del_flag TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_form (form_code TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_form_version (form_id INTEGER, version INTEGER)",
        "CREATE TABLE IF NOT EXISTS flow_form_data (instance_id TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_instance (active_business_key TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_token (instance_id INTEGER, join_group TEXT, branch_key TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_task_write_receipt (user_id INTEGER, idempotency_key TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_start_write_receipt (user_id INTEGER, idempotency_key TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_trigger (code TEXT, del_flag TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_connector (code TEXT, del_flag TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_trigger_record (trigger_id INTEGER, dedupe_key TEXT)",
        "CREATE TABLE IF NOT EXISTS flow_trigger_delivery (outbox_id INTEGER, trigger_id INTEGER)",
        "CREATE TABLE IF NOT EXISTS sys_bill_rule_sequence (rule_id INTEGER)",
        "CREATE TABLE IF NOT EXISTS sys_sensitive_term_rule (term TEXT, alias TEXT, del_flag TEXT)"
    ];

    /// <summary>
    /// 表结构 + 客户端种子模板（进程内只建一次）：每用例新建测试类实例，逐用例重建 5 张表、
    /// 16 张唯一索引占位表并插入同一条种子纯属浪费；复制独立文件保持用例间数据隔离。
    /// </summary>
    private static readonly Lazy<string> SchemaTemplatePath = new(() => SqliteSchemaTemplate.Get(
        "startup_data_synchronizer",
        fsql =>
        {
            fsql.ConfigureCoreEntityMappings();
            fsql.CodeFirst.SyncStructure<SysConfig>();
            fsql.CodeFirst.SyncStructure<SysClient>();
            fsql.CodeFirst.SyncStructure<SysAiPrompt>();
            fsql.CodeFirst.SyncStructure<SysAiAgent>();
            fsql.CodeFirst.SyncStructure<SysAiAgentVersion>();
            foreach (var table in UniqueIndexTables)
            {
                fsql.Ado.ExecuteNonQuery(table);
            }

            var seed = InstallSeedData.Clients.Single(client => client.ClientKey == "biz");
            fsql.Insert(new SysClient
            {
                Id = seed.Id,
                ClientId = seed.ClientId,
                ClientKey = seed.ClientKey,
                AccessPath = "/custom/**",
                Domain = seed.Domain,
                DelFlag = "0"
            }).ExecuteAffrows();
        }));

    public StartupDataSynchronizerTests()
    {
        File.Copy(SchemaTemplatePath.Value, _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        _fsql.ConfigureCoreEntityMappings();

        _cacheInvalidator = Substitute.For<IClientPolicyCacheInvalidator>();
        _knowledgeStore = Substitute.For<IAiAgentKnowledgeStore>();
        var freeSqlOptions = Substitute.For<IOptionsMonitor<FreeSqlOptions>>();
        freeSqlOptions.CurrentValue.Returns(new FreeSqlOptions { ConnectionString = $"Data Source={_dbPath}" });
        _freeSqlOptions = freeSqlOptions;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_fsql);
        services.AddSingleton(_cacheInvalidator);
        services.AddSingleton(_knowledgeStore);
        services.AddSingleton(Substitute.For<IAiAgentMcpStore>());
        services.AddSingleton(Substitute.For<IAiAgentSubAgentStore>());
        services.AddSingleton(Substitute.For<IAiAgentSkillStore>());
        services.AddSingleton(freeSqlOptions);
        services.AddSingleton(Options.Create(new SeedsOptions { AutoSync = false }));
        services.AddSingleton(Options.Create(new SeedOptions()));
        services.AddSingleton<ModuleSeedSynchronizer>();
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>());
        var idGenerator = Substitute.For<IIdGenerator>();
        var nextId = 1000L;
        idGenerator.NextId().Returns(_ => Interlocked.Increment(ref nextId));
        services.AddSingleton(idGenerator);
        services.AddSingleton(Substitute.For<ISysAiPromptRepository>());
        services.AddSingleton(Substitute.For<ISysAiAgentRepository>());
        services.AddSingleton(Substitute.For<ISysAiProviderModelPresetRepository>());
        services.AddSingleton(Substitute.For<IAiModelCatalog>());
        services.AddSingleton(AiAssetInstallSeeds.Assets);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<AiAssetSeedService>();
        _services = services.BuildServiceProvider();
        _synchronizer = new StartupDataSynchronizer(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _services.GetRequiredService<IOptions<SeedsOptions>>(),
            freeSqlOptions,
            AiAssetInstallSeeds.Assets,
            NullLogger<StartupDataSynchronizer>.Instance);
    }

    [Fact]
    public async Task 安装完成标记缺失时仍可同步客户端与AI资产()
    {
        var seed = InstallSeedData.Clients.Single(client => client.ClientKey == "biz");

        var result = await _synchronizer.SyncAsync("install", false, false, CancellationToken.None);

        Assert.True(result);
        var stored = await _fsql.Select<SysClient>().Where(client => client.Id == seed.Id).FirstAsync();
        Assert.NotNull(stored);
        var rules = SysClient.SplitRules(stored.AccessPath, SysClient.NormalizeAccessPath);
        Assert.All(SysClient.SplitRules(seed.AccessPath, SysClient.NormalizeAccessPath),
            rule => Assert.Contains(rule, rules));
        await _cacheInvalidator.Received(1).InvalidateAsync(seed.ClientId, Arg.Any<CancellationToken>());
        await _knowledgeStore.Received(1).EnsureSchemaAsync(Arg.Any<CancellationToken>());
        await _services.GetRequiredService<ISysAiPromptRepository>().Received().AddAsync(
            Arg.Any<SysAiPrompt>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 自动同步开启时先创建映射表再安装核心业务唯一索引()
    {
        var result = await _synchronizer.SyncAsync("install", false, false, CancellationToken.None);

        Assert.True(result);
        var tableCount = await _fsql.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = 'sys_bill_rule'");
        Assert.Equal(1, Convert.ToInt32(tableCount, CultureInfo.InvariantCulture));
        var indexCount = await _fsql.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'index' AND name = 'uk_sys_bill_rule_code_del_flag'");
        Assert.Equal(1, Convert.ToInt32(indexCount, CultureInfo.InvariantCulture));
        Assert.Equal(3, await _fsql.Select<SysBillRule>().CountAsync());
        Assert.Equal(3, await _fsql.Select<SysBillRuleSequence>().CountAsync());
    }

    [Fact]
    public async Task 自动同步关闭时不创建缺失表但安装既有索引()
    {
        _freeSqlOptions.CurrentValue.Returns(new FreeSqlOptions
        {
            AutoSyncStructure = false,
            ConnectionString = $"Data Source={_dbPath}"
        });

        var result = await _synchronizer.SyncAsync("install", false, false, CancellationToken.None);

        Assert.True(result);
        var tableCount = await _fsql.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = 'sys_bill_rule'");
        Assert.Equal(0, Convert.ToInt32(tableCount, CultureInfo.InvariantCulture));
        var indexCount = await _fsql.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'index' AND name = 'uk_sys_bill_rule_code_del_flag'");
        Assert.Equal(0, Convert.ToInt32(indexCount, CultureInfo.InvariantCulture));
        var existingIndexCount = await _fsql.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'index' AND name = 'uk_sys_user_user_name_del_flag'");
        Assert.Equal(1, Convert.ToInt32(existingIndexCount, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 发起范围已迁到 sys_resource_grant：遗留的 flow_start_scope 索引条目必须删除，
    /// 否则每次安装/启动都会因为该表不存在刷一条带堆栈的告警（生产日志已出现）。
    /// </summary>
    [Fact]
    public async Task 安装唯一索引不得再引用已下线的发起范围表()
    {
        var logger = new RecordingLogger<object>();

        await UniqueIndexInstaller.InstallAsync(_fsql, logger, CancellationToken.None);

        Assert.DoesNotContain(logger.Messages, message => message.Contains("flow_start_scope", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 宿主启动时无安装标记应跳过同步()
    {
        var seed = InstallSeedData.Clients.Single(client => client.ClientKey == "biz");

        var result = await _synchronizer.SyncAsync("host", CancellationToken.None);

        Assert.False(result);
        var stored = await _fsql.Select<SysClient>().Where(client => client.Id == seed.Id).FirstAsync();
        Assert.Equal("/custom/**", stored!.AccessPath);
        await _cacheInvalidator.DidNotReceive().InvalidateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _knowledgeStore.DidNotReceive().EnsureSchemaAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 客户端策略缓存失效失败时应返回同步失败()
    {
        var seed = InstallSeedData.Clients.Single(client => client.ClientKey == "biz");
        _cacheInvalidator.InvalidateAsync(seed.ClientId, Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("缓存失效失败")));

        var result = await _synchronizer.SyncAsync("install", false, false, CancellationToken.None);

        Assert.False(result);
        var stored = await _fsql.Select<SysClient>().Where(client => client.Id == seed.Id).FirstAsync();
        var rules = SysClient.SplitRules(stored!.AccessPath, SysClient.NormalizeAccessPath);
        Assert.All(SysClient.SplitRules(seed.AccessPath, SysClient.NormalizeAccessPath),
            rule => Assert.Contains(rule, rules));
    }

    [Fact]
    public async Task 数据库作用域解析失败时应返回同步失败()
    {
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(_ => throw new InvalidOperationException("数据库作用域解析失败"));
        var freeSqlOptions = Substitute.For<IOptionsMonitor<FreeSqlOptions>>();
        freeSqlOptions.CurrentValue.Returns(new FreeSqlOptions { ConnectionString = "Data Source=unused.db" });
        using var synchronizer = new StartupDataSynchronizer(scopeFactory,
            Options.Create(new SeedsOptions()),
            freeSqlOptions,
            AiAssetSeedBundle.Empty,
            NullLogger<StartupDataSynchronizer>.Instance);

        var result = await synchronizer.SyncAsync("install", false, false, CancellationToken.None);

        Assert.False(result);
    }

    [Fact]
    public async Task AI知识表初始化失败时应返回同步失败()
    {
        _knowledgeStore.EnsureSchemaAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("知识表初始化失败")));

        var result = await _synchronizer.SyncAsync("install", false, false, CancellationToken.None);

        Assert.False(result);
    }

    /// <summary>
    /// 幂等回执唯一索引安装失败必须抛错拒绝启动，不能退化为「返回 false 继续运行」：
    /// 否则同键并发失去数据库兜底，会重复发起实例或重复办理任务。
    /// </summary>
    [Fact]
    public async Task 发起回执唯一索引安装失败时中止同步而不是返回false()
    {
        _freeSqlOptions.CurrentValue.Returns(new FreeSqlOptions
        {
            AutoSyncStructure = false,
            ConnectionString = $"Data Source={_dbPath}"
        });
        await _fsql.Ado.ExecuteNonQueryAsync("DROP TABLE flow_start_write_receipt");
        await _fsql.Ado.ExecuteNonQueryAsync(
            "CREATE TABLE flow_start_write_receipt (bad_column TEXT)");

        await Assert.ThrowsAsync<UniqueIndexInstaller.CriticalUniqueIndexInstallException>(
            () => _synchronizer.SyncAsync("install", false, false, CancellationToken.None));
    }

    public void Dispose()
    {
        _synchronizer.Dispose();
        _services.Dispose();
        _fsql.Dispose();
        File.Delete(_dbPath);
    }
}
