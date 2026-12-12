using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Application.Monitor;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

namespace MudAdmin.UnitTests.SystemManagement.Monitor;

/// <summary>服务监控采集 Handler：字段映射与依赖探针降级（不阻断其余指标）。</summary>
public sealed class ServerInfoQueryHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 22, 10, 0, 0, TimeSpan.Zero);

    private static ServerInfoQueryHandler Handler(HealthCheckService health)
        => new(health, new FixedTimeProvider(Now), NullLogger<ServerInfoQueryHandler>.Instance);

    [Fact]
    public async Task 依赖健康结果应映射为依赖条目()
    {
        var health = Substitute.For<HealthCheckService>();
        health.CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>())
            .Returns(new HealthReport(
                new Dictionary<string, HealthReportEntry>
                {
                    ["redis"] = new(HealthStatus.Healthy, "缓存连接正常", TimeSpan.FromMilliseconds(12), null, null),
                    ["database"] = new(HealthStatus.Unhealthy, null, TimeSpan.FromMilliseconds(30),
                        new InvalidOperationException("connection refused"), null)
                },
                TimeSpan.FromMilliseconds(45)));

        var info = await Handler(health).Handle(new GetServerInfoQuery(), CancellationToken.None);

        Assert.Equal(Now, info.CollectedAt);
        Assert.False(string.IsNullOrWhiteSpace(info.Runtime.MachineName));
        Assert.True(info.Cpu.ProcessorCount > 0);
        Assert.NotNull(info.Disks);
        Assert.Collection(info.Dependencies,
            database =>
            {
                Assert.Equal("database", database.Name);
                Assert.Equal("Unhealthy", database.Status);
                Assert.Equal("检查失败，详见服务端日志", database.Description);
            },
            redis =>
            {
                Assert.Equal("redis", redis.Name);
                Assert.Equal("Healthy", redis.Status);
                Assert.Equal("缓存连接正常", redis.Description);
                Assert.Equal(12, redis.DurationMs);
            });
    }

    [Fact]
    public async Task 探针抛异常时应降级且不阻断其它指标()
    {
        var health = Substitute.For<HealthCheckService>();
        health.CheckHealthAsync(Arg.Any<Func<HealthCheckRegistration, bool>?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<HealthReport>(new InvalidOperationException("probe crashed")));

        var info = await Handler(health).Handle(new GetServerInfoQuery(), CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(info.Runtime.FrameworkDescription));
        Assert.True(info.Process.WorkingSetBytes > 0);
        var dependency = Assert.Single(info.Dependencies);
        Assert.Equal("health-check", dependency.Name);
        Assert.Equal("Unknown", dependency.Status);
        Assert.Equal("健康检查执行失败，详见服务端日志", dependency.Description);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
