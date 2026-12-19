using MudAdmin.Api.Contracts.Scheduling;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Options;
using Testcontainers.RabbitMq;
using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Messaging;

/// <summary>
/// RabbitMQ 广播路由（docs/需求说明-01-系统基础设施.md fanout）集成测试：
/// - fanout exchange + 每实例独占队列：两个实例各自收到一份广播消息（跨"节点"语义）
/// - 断线自动重连：容器重启后连接/队列/消费者自动重建，发布恢复
/// 依赖 Docker（Testcontainers.RabbitMq）；本机无 Docker 时以 Skip 显式跳过并计入报告（假绿治理）。
/// </summary>
[Trait("Category", "E2E")]
[Trait("Requires", "Docker")]
public sealed class RabbitMqBroadcastTests : IAsyncLifetime
{
    private readonly ITestOutputHelper _output;

    // 惰性创建：Testcontainers 在 Build 阶段即会探测 Docker 端点，必须放入 InitializeAsync 才能被捕获降级
    private RabbitMqContainer? _rabbit;

    private bool _rabbitStarted;

    private string? _skipReason;

    public RabbitMqBroadcastTests(ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        try
        {
            _rabbit = new RabbitMqBuilder("rabbitmq:4.1")
                .WithName($"mudadmin-broadcast-{Guid.NewGuid():N}")
                .Build();
            await _rabbit.StartAsync();
            _rabbitStarted = true;
        }
        catch (Exception ex)
        {
            // Docker 不可用：记录原因，用例以 Skip 显式跳过（不再用 return 冒充通过）
            _rabbitStarted = false;
            _skipReason = $"Docker/容器不可用：{ex.Message}";
            _output.WriteLine($"跳过 RabbitMQ 广播集成测试（{_skipReason}）");
        }
    }

    public async Task DisposeAsync()
    {
        if (_rabbitStarted && _rabbit is not null)
        {
            await _rabbit.DisposeAsync();
        }
    }

    /// <summary>两个实例（不同 InstanceId → 不同独占队列）各收一份：fanout 广播语义</summary>
    [SkippableFact]
    public async Task 广播_fanout每实例队列各收一份()
    {
        Skip.IfNot(_rabbitStarted, _skipReason ?? "RabbitMQ 容器未就绪");

        var testId = Guid.NewGuid().ToString("N");
        var prefix = $"it.broadcast.{testId}";
        var routerA = CreateRouter("instance-a", prefix);
        var routerB = CreateRouter("instance-b", prefix);
        try
        {
            await routerA.StartAsync(CancellationToken.None);
            await routerB.StartAsync(CancellationToken.None);

            var receivedA = new TaskCompletionSource<BroadcastMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            var receivedB = new TaskCompletionSource<BroadcastMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var subA = routerA.Subscribe((msg, _) =>
            {
                receivedA.TrySetResult(msg);
                return Task.CompletedTask;
            });
            using var subB = routerB.Subscribe((msg, _) =>
            {
                receivedB.TrySetResult(msg);
                return Task.CompletedTask;
            });

            await routerA.PublishAsync(new BroadcastMessage("testBroadcastJob", "p1", null), CancellationToken.None);

            var messages = await Task.WhenAll(
                WaitWithTimeoutAsync(receivedA.Task, TimeSpan.FromSeconds(15)),
                WaitWithTimeoutAsync(receivedB.Task, TimeSpan.FromSeconds(15)));
            var msgA = messages[0];
            var msgB = messages[1];

            Assert.Equal("testBroadcastJob", msgA.ExecutorName);
            Assert.Equal("p1", msgA.JobParams);
            Assert.Equal("testBroadcastJob", msgB.ExecutorName);
            Assert.Equal("p1", msgB.JobParams);

            // 退订后不再投递（本地订阅生命周期独立于队列消费）
            receivedA = new TaskCompletionSource<BroadcastMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            subA.Dispose();
            await routerB.PublishAsync(new BroadcastMessage("testBroadcastJob", "p2", null), CancellationToken.None);
            await Assert.ThrowsAsync<TimeoutException>(() => receivedA.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            await routerA.StopAsync(CancellationToken.None);
            await routerB.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>断线自动重连：容器重启后连接/队列/消费者重建，发布恢复正常</summary>
    [SkippableFact]
    public async Task 广播_断线重连后消费恢复()
    {
        Skip.IfNot(_rabbitStarted, _skipReason ?? "RabbitMQ 容器未就绪");

        var rabbit = _rabbit;
        Assert.NotNull(rabbit);
        var testId = Guid.NewGuid().ToString("N");
        var router = CreateRouter("instance-reconnect", $"it.broadcast.reconnect.{testId}");
        try
        {
            await router.StartAsync(CancellationToken.None);

            var received = new TaskCompletionSource<BroadcastMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var sub = router.Subscribe((msg, _) =>
            {
                received.TrySetResult(msg);
                return Task.CompletedTask;
            });

            // 断线前：消息可达
            await router.PublishAsync(new BroadcastMessage("testBroadcastJob", "before", null), CancellationToken.None);
            var first = await WaitWithTimeoutAsync(received.Task, TimeSpan.FromSeconds(15));
            Assert.Equal("before", first.JobParams);

            // 模拟断线：重启容器（连接被服务端关闭 → OnConnectionShutdownAsync → 信号唤醒重连循环）
            await rabbit.StopAsync();
            await rabbit.StartAsync();

            // broker 恢复后：重连循环应在 1s 间隔内重建连接/队列/消费者；轮询发布直至成功
            var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
            BroadcastMessage? after = null;
            while (DateTimeOffset.UtcNow < deadline && after is null)
            {
                try
                {
                    await router.PublishAsync(new BroadcastMessage("testBroadcastJob", "after", null), CancellationToken.None);
                    var probe = new TaskCompletionSource<BroadcastMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var probeSub = router.Subscribe((msg, _) =>
                    {
                        probe.TrySetResult(msg);
                        return Task.CompletedTask;
                    });
                    after = await probe.Task.WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch (InvalidOperationException)
                {
                    // 连接尚未就绪（重连中）：稍后重试
                }
                catch (TimeoutException)
                {
                    // 消息未到：等待下一次轮询
                }

                if (after is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }
            }

            Assert.NotNull(after);
            Assert.Equal("after", after.JobParams);
        }
        finally
        {
            await router.StopAsync(CancellationToken.None);
        }
    }

    private RabbitMqBroadcastRouter CreateRouter(string instanceId, string queuePrefix)
    {
        var rabbit = _rabbit;
        Assert.NotNull(rabbit);
        var hostPort = rabbit.GetMappedPublicPort(5672);
        var scheduling = Options.Create(new SchedulingOptions
        {
            InstanceId = instanceId,
            Broadcast = new BroadcastRabbitMqOptions
            {
                Transport = "RabbitMQ",
                HostName = "127.0.0.1",
                Port = hostPort,
                VirtualHost = "/",
                UserName = "guest",
                Password = "guest",
                // 每个测试独立的 exchange/队列前缀，避免并行测试相互串扰
                ExchangeName = $"mudadmin.job.broadcast.{instanceId}",
                QueuePrefix = queuePrefix,
                ReconnectIntervalSeconds = 1
            }
        });
        var connection = new RabbitMqConnectionManager(scheduling, NullLogger<RabbitMqConnectionManager>.Instance);
        return new RabbitMqBroadcastRouter(connection, NullLogger<RabbitMqBroadcastRouter>.Instance);
    }

    private static async Task<T> WaitWithTimeoutAsync<T>(Task<T> task, TimeSpan timeout)
        => await task.WaitAsync(timeout);
}