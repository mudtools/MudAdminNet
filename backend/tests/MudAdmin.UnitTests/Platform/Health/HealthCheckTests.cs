using MudAdmin.Caching.Redis;
using MudAdmin.Platform.Health;
using MudAdmin.Platform.Scheduling.Health;
using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Testing;
using MudAdmin.Persistence.FreeSql.Health;
using MudAdmin.Platform.Integration.Mqtt;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Options;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Platform.Health;

/// <summary>
/// 就绪健康检查（docs/需求说明-01-系统基础设施.md，离线）：
/// 数据库 SELECT 1 / Redis PING 探活的成功与失败判定，RabbitMQ/MQTT 复用既有连接 IsConnected，
/// 以及条件注册（MQTT 仅启用时、RabbitMQ 仅 RabbitMQ 传输时纳入 ready）。
/// </summary>
public sealed class HealthCheckTests
{
    private static readonly HealthCheckContext Context = new()
    {
        Registration = new HealthCheckRegistration("test", Substitute.For<IHealthCheck>(), null, null)
    };

    [Fact]
    public async Task 数据库可达应返回健康()
    {
        using var fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared")
            .UseAutoSyncStructure(false)
            .Build();

        var result = await new DatabaseHealthCheck(fsql).CheckHealthAsync(Context);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task 数据库探活失败应返回不健康()
    {
        var fsql = Substitute.For<IFreeSql>();
        fsql.Ado.ExecuteScalarAsync("SELECT 1", Arg.Any<object?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<object>(new InvalidOperationException("连接失败")));

        var result = await new DatabaseHealthCheck(fsql).CheckHealthAsync(Context);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public async Task 数据库连接未配置时就绪检查应返回不健康而非抛异常()
    {
        using var provider = new ServiceCollection()
            .AddSingleton<IFreeSql>(_ => throw new InvalidOperationException("尚未配置数据库连接（FreeSql:ConnectionString）"))
            .BuildServiceProvider();

        var result = await new LazyDatabaseHealthCheck(
            provider.GetRequiredService<IServiceScopeFactory>()).CheckHealthAsync(Context);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("数据库连接", result.Description);
    }

    [Fact]
    public async Task RedisPing成功应返回健康()
    {
        var database = Substitute.For<IDatabase>();
        database.PingAsync().Returns(TimeSpan.FromMilliseconds(1));
        var multiplexer = Substitute.For<IConnectionMultiplexer>();
        multiplexer.GetDatabase().Returns(database);

        var result = await new RedisHealthCheck(multiplexer).CheckHealthAsync(Context);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task RedisPing失败应返回不健康()
    {
        var database = Substitute.For<IDatabase>();
        database.PingAsync().Returns(Task.FromException<TimeSpan>(
            new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None,
                "不可达", null, CommandStatus.Unknown)));
        var multiplexer = Substitute.For<IConnectionMultiplexer>();
        multiplexer.GetDatabase().Returns(database);

        var result = await new RedisHealthCheck(multiplexer).CheckHealthAsync(Context);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public async Task RabbitMQ未连接应返回不健康()
    {
        var connection = new RabbitMqConnectionManager(
            Options.Create(new SchedulingOptions
            {
                Broadcast = new BroadcastRabbitMqOptions { Transport = "RabbitMQ" }
            }),
            NullLogger<RabbitMqConnectionManager>.Instance);
        var router = new RabbitMqBroadcastRouter(connection, NullLogger<RabbitMqBroadcastRouter>.Instance);

        var result = await new RabbitMqHealthCheck(router).CheckHealthAsync(Context);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Fact]
    public async Task MQTT未启用应返回不健康()
    {
        var connection = new MqttConnection(
            Options.Create(new MqttOptions { Enabled = false }),
            NullLogger<MqttConnection>.Instance);

        var result = await new MqttHealthCheck(connection).CheckHealthAsync(Context);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MQTT就绪注册应随启用开关(bool mqttEnabled)
    {
        using var provider = BuildInfrastructure(mqttEnabled);
        var registrations = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        Assert.Contains(registrations, r => r.Name == "database" && r.Tags.Contains("ready"));
        Assert.Contains(registrations, r => r.Name == "redis" && r.Tags.Contains("ready"));
        Assert.Equal(mqttEnabled, registrations.Any(r => r.Name == "mqtt"));
    }

    [Theory]
    [InlineData("RabbitMQ", true)]
    [InlineData("InProcess", false)]
    public void RabbitMQ就绪注册应随传输方式(string transport, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Scheduling:Broadcast:Transport"] = transport
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminScheduling(configuration);
        using var provider = services.BuildServiceProvider();

        var registrations = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        Assert.Equal(expected, registrations.Any(r => r.Name == "rabbitmq" && r.Tags.Contains("ready")));
    }

    private static ServiceProvider BuildInfrastructure(bool mqttEnabled)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FreeSql:Provider"] = "sqlite",
            ["FreeSql:ConnectionString"] = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared",
            ["FreeSql:AutoSyncStructure"] = "false",
            ["Encryption:Enabled"] = "false",
            ["Mqtt:Enabled"] = mqttEnabled ? "true" : "false"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminTestWeb(configuration);
        return services.BuildServiceProvider();
    }
}