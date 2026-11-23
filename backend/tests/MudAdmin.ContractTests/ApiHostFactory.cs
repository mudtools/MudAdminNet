using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using MudAdmin.Api.Contracts.Caching;

namespace MudAdmin.ContractTests;

/// <summary>
/// 契约测试宿主：启动真实组合根（Program.cs），但关闭依赖外部中间件的后台服务，
/// 让契约门禁在无 MySQL/Redis/RabbitMQ 的环境下也能跑（CI/本地即可执行）。
/// </summary>
public sealed class ApiHostFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // 不连库：关闭 CodeFirst 自动同步与发件箱轮询
        builder.UseSetting("FreeSql:AutoSyncStructure", "false");
        // 契约宿主要能在本机 appsettings.Install.json（可能是 SQLite）下启动：Quartz 退回 RAMJobStore
        builder.UseSetting("Scheduling:UseAdoStore", "false");
        builder.UseSetting("Outbox:RelayEnabled", "false");
        builder.UseSetting("Mqtt:Enabled", "false");
        // 既不需要 SSE 订阅也不需要真实 Redis 连接（开关真实生效：不注册 HostedService，端口回落空实现）
        builder.UseSetting("Message:Enabled", "false");
        // MCP 端点契约测试免登录（生产默认要求 Bearer JWT）
        builder.UseSetting("Ai:McpAllowAnonymous", "true");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPubSubBus>();
            services.AddSingleton<IPubSubBus, NoopPubSubBus>();

            // 后台服务逐个摘除（不能 RemoveAll<IHostedService>：TestServer 本身也以 IHostedService 注册）
            var backgroundTypes = new HashSet<string>(StringComparer.Ordinal)
            {
                "DomainEventOutboxRelay",
                "MqttConnection",
                "InstallStateInitializer",
                "JobSchedulerBootstrap",
                "BroadcastSubscriptionService",
                "RabbitMqBroadcastRouter",
            };
            foreach (var descriptor in services
                         .Where(d => d.ServiceType == typeof(IHostedService))
                         .Where(d => d.ImplementationType is { } type && backgroundTypes.Contains(type.Name))
                         .ToList())
            {
                services.Remove(descriptor);
            }
        });
    }

    /// <summary>无副作用的发布/订阅总线替身（避免启动期连接 Redis）</summary>
    private sealed class NoopPubSubBus : IPubSubBus
    {
        public Task PublishAsync(string channel, string payload, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SubscribeAsync(string channel, Func<string, CancellationToken, Task> handler,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
