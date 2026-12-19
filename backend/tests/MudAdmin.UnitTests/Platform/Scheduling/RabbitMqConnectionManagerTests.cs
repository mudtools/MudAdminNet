using System.Net;
using System.Net.Sockets;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 广播连接管理器的离线冒烟（拆自 RabbitMqBroadcastRouter）：未就绪判据、不可达代理的建连失败、
/// 失败后停止/释放不抛错。真实 fanout 投递与断线重连由 RabbitMqBroadcastTests 的 Docker 用例覆盖。
/// </summary>
public sealed class RabbitMqConnectionManagerTests
{
    [Fact]
    public async Task 未连接时发布应被拒绝()
    {
        using var manager = CreateManager(FindClosedPort());

        Assert.False(manager.IsConnected);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => manager.PublishAsync(new ReadOnlyMemory<byte>(new byte[] { 1 }), CancellationToken.None));

        Assert.Contains("尚未就绪", exception.Message);
    }

    [Fact]
    public async Task 启动遇到不可达代理应立即抛错()
    {
        using var manager = CreateManager(FindClosedPort());

        await Assert.ThrowsAnyAsync<Exception>(() => manager.StartAsync(CancellationToken.None));

        Assert.False(manager.IsConnected);
    }

    [Fact]
    public async Task 启动失败后停止与释放应安全()
    {
        var manager = CreateManager(FindClosedPort());
        await Assert.ThrowsAnyAsync<Exception>(() => manager.StartAsync(CancellationToken.None));

        await manager.StopAsync(CancellationToken.None);
        manager.Dispose();

        Assert.False(manager.IsConnected);
    }

    /// <summary>取一个当前无人监听的本地端口：连接立即被拒绝，避免用例依赖 Docker 或等待超时。</summary>
    private static int FindClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static RabbitMqConnectionManager CreateManager(int port)
    {
        var scheduling = Options.Create(new SchedulingOptions
        {
            InstanceId = "smoke",
            Broadcast = new BroadcastRabbitMqOptions
            {
                Transport = "RabbitMQ",
                HostName = "127.0.0.1",
                Port = port,
                VirtualHost = "/",
                UserName = "guest",
                Password = "guest",
                ExchangeName = "mudadmin.job.broadcast.smoke",
                QueuePrefix = "it.smoke",
                ReconnectIntervalSeconds = 1
            }
        });

        return new RabbitMqConnectionManager(scheduling, NullLogger<RabbitMqConnectionManager>.Instance);
    }
}
