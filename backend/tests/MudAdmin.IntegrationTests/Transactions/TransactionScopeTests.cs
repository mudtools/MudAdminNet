using FreeSql;

using Mediator;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Application;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;

using Testcontainers.MySql;

using Xunit.Abstractions;

using IUnitOfWork = MudAdmin.Api.Contracts.Persistence.IUnitOfWork;

namespace MudAdmin.IntegrationTests.Transactions;

/// <summary>
/// 事务机制在线集成测试（docs/需求说明-01-系统基础设施.md，真实 MySQL）：
/// - 事务逃逸回归：事务内仓储写入对同事务读侧可见、keyed 原始实例不可见、回滚后无痕迹；
/// - 嵌套 ITransactionalCommand 端到端：子命令异常 → 整体回滚；子命令成功 → 随根提交。
/// 依赖 Docker（Testcontainers.MySql）；设置 MUDADMIN_TEST_MYSQL 环境变量可改用本地 MySQL
/// （测试库独立建库，不触碰业务库）；两者皆不可用时以 Skip 显式跳过并计入报告（假绿治理）。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "MySQL")]
public sealed class TransactionScopeTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;
    private readonly string _runId = Guid.NewGuid().ToString("N");

    private MySqlContainer? _mysql;
    private ServiceProvider? _provider;
    private IFreeSql? _raw;
    private string? _skipReason;

    public TransactionScopeTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUDADMIN_TEST_MYSQL");
        try
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                _mysql = new MySqlBuilder("mysql:8.0")
                    .WithName($"mudadmin-tx-{Guid.NewGuid():N}")
                    .WithDatabase("mudadmin_tx_test")
                    .Build();
                await _mysql.StartAsync();
                connectionString = _mysql.GetConnectionString();
            }
            else
            {
                await EnsureDatabaseAsync(connectionString);
            }

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["FreeSql:Provider"] = "mysql",
                    ["FreeSql:ConnectionString"] = connectionString
                })
                .Build();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(configuration);
            services.AddMudAdminApplication();
            services.AddMediator(o =>
            {
                o.ServiceLifetime = ServiceLifetime.Scoped;
                o.GenerateTypesAsInternal = false;
            });
            services.AddMudAdminInfrastructure(configuration);
            services.AddSingleton<IPublisher, RecordingPublisher>();
            // 测试专用嵌套命令处理器（宿主源生成器不扫描测试程序集，手工注册等价接入管道）
            services.AddScoped<ICommandHandler<InsertProbeConfigCommand, long>, InsertProbeConfigHandler>();
            services.AddScoped<ICommandHandler<NestedProbeCommand, long>, NestedProbeHandler>();

            _provider = services.BuildServiceProvider();
            _raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
            // 独立测试库内建表（DbFirst 语义：事务开始前表已存在）
            _raw.CodeFirst.SyncStructure<SysConfig>();
            _raw.CodeFirst.SyncStructure<DomainEventOutboxEntry>();
            _raw.CodeFirst.SyncStructure<EventInboxEntry>();
        }
        catch (Exception ex)
        {
            _provider = null;
            _skipReason = $"Docker/MySQL 不可用：{ex.Message}";
            _output.WriteLine($"跳过事务在线集成测试（{_skipReason}）");
        }
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
        if (_mysql is not null)
        {
            await _mysql.DisposeAsync();
        }
    }

    [SkippableFact]
    public async Task 事务内仓储写入应同事务可见且回滚后无痕迹()
    {
        Skip.If(_provider is null || _raw is null, _skipReason ?? "事务在线集成测试初始化失败");

        using var scope = _provider.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var repository = scope.ServiceProvider.GetRequiredService<ISysConfigRepository>();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        await uow.BeginAsync();
        var entity = NewProbeConfig("escape");
        await repository.AddAsync(entity);

        // 同事务读侧可见未提交写入（环境化传播：读侧无需任何事务注入）
        Assert.NotNull(await fsql.Select<SysConfig>().Where(a => a.ConfigId == entity.ConfigId).FirstAsync());
        // keyed 原始实例（独立连接）不可见
        Assert.Null(await _raw.Select<SysConfig>().Where(a => a.ConfigId == entity.ConfigId).FirstAsync());

        await uow.RollbackAsync();
        Assert.Null(await _raw.Select<SysConfig>().Where(a => a.ConfigId == entity.ConfigId).FirstAsync());
    }

    [SkippableFact]
    public async Task 嵌套命令子命令异常应整体回滚()
    {
        Skip.If(_provider is null || _raw is null, _skipReason ?? "事务在线集成测试初始化失败");

        using var scope = _provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => sender.Send(new NestedProbeCommand(_runId, ChildFails: true)).AsTask());

        Assert.Equal(0, await _raw.Select<SysConfig>().Where(a => a.ConfigKey!.StartsWith(_runId)).CountAsync());
    }

    [SkippableFact]
    public async Task 嵌套命令子命令成功应随根提交()
    {
        Skip.If(_provider is null || _raw is null, _skipReason ?? "事务在线集成测试初始化失败");

        using var scope = _provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var parentId = await sender.Send(new NestedProbeCommand(_runId, ChildFails: false));

        Assert.True(parentId > 0);
        // 子命令写入 + 父命令写入一次性落地
        Assert.Equal(2, await _raw.Select<SysConfig>().Where(a => a.ConfigKey!.StartsWith(_runId)).CountAsync());
    }

    private SysConfig NewProbeConfig(string tag)
        => new()
        {
            ConfigName = $"事务探针-{tag}",
            ConfigKey = $"{_runId}:{tag}:{Guid.NewGuid():N}",
            ConfigValue = "probe",
            ConfigType = "Y"
        };

    /// <summary>环境变量路径：在目标实例上创建独立测试库（不触碰业务库）</summary>
    private static async Task EnsureDatabaseAsync(string connectionString)
    {
        var builder = new MySqlConnector.MySqlConnectionStringBuilder(connectionString);
        var database = builder.Database.Replace("`", "``");
        builder.Database = "mysql";
        await using var connection = new MySqlConnector.MySqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE IF NOT EXISTS `{database}`";
        await command.ExecuteNonQueryAsync();
    }

    private sealed record InsertProbeConfigCommand(string RunId, bool Fail) : ICommand<long>, ITransactionalCommand;

    private sealed record NestedProbeCommand(string RunId, bool ChildFails) : ICommand<long>, ITransactionalCommand;

    private sealed class InsertProbeConfigHandler(ISysConfigRepository repository)
        : ICommandHandler<InsertProbeConfigCommand, long>
    {
        public async ValueTask<long> Handle(InsertProbeConfigCommand command, CancellationToken ct)
        {
            var entity = new SysConfig
            {
                ConfigName = "事务探针-子命令",
                ConfigKey = $"{command.RunId}:child:{Guid.NewGuid():N}",
                ConfigValue = "probe",
                ConfigType = "Y"
            };
            await repository.AddAsync(entity, ct);
            return command.Fail ? throw new InvalidOperationException("子命令失败") : entity.ConfigId;
        }
    }

    private sealed class NestedProbeHandler(ISender sender, ISysConfigRepository repository)
        : ICommandHandler<NestedProbeCommand, long>
    {
        public async ValueTask<long> Handle(NestedProbeCommand command, CancellationToken ct)
        {
            await sender.Send(new InsertProbeConfigCommand(command.RunId, command.ChildFails), ct);
            var entity = new SysConfig
            {
                ConfigName = "事务探针-父命令",
                ConfigKey = $"{command.RunId}:parent:{Guid.NewGuid():N}",
                ConfigValue = "probe",
                ConfigType = "Y"
            };
            await repository.AddAsync(entity, ct);
            return entity.ConfigId;
        }
    }

    private sealed class RecordingPublisher : IPublisher
    {
        public List<object> Published { get; } = [];

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            Published.Add(notification!);
            return ValueTask.CompletedTask;
        }

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
        {
            Published.Add(notification);
            return ValueTask.CompletedTask;
        }
    }
}