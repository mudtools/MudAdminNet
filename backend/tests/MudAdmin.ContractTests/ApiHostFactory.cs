using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using System.Text.Json.Nodes;

using MudAdmin.Api.Contracts.Caching;

namespace MudAdmin.ContractTests;

/// <summary>
/// 契约测试宿主：启动真实组合根（Program.cs），但关闭依赖外部中间件的后台服务，
/// 让契约门禁在无 MySQL/Redis/RabbitMQ 的环境下也能跑（CI/本地即可执行）。
/// </summary>
public class ApiHostFactory : WebApplicationFactory<Program>
{
    /// <summary>
    /// OpenAPI 文档在同一 fixture 用例间只构建/解析一次：契约门禁几十个用例反复拉取同一份静态文档纯属浪费
    /// （宿主已启动，重复请求只剩模型生成与 JSON 序列化成本）。Lazy 保证并发下也只构建一次。
    /// </summary>
    private readonly Lazy<Task<JsonNode>> _openApiDocument;

    public ApiHostFactory()
    {
        _openApiDocument = new Lazy<Task<JsonNode>>(() => BuildOpenApiDocumentAsync());
    }

    public Task<JsonNode> GetOpenApiDocumentAsync() => _openApiDocument.Value;

    private async Task<JsonNode> BuildOpenApiDocumentAsync()
    {
        var client = CreateClient();
        var json = await client.GetStringAsync("/openapi/v1.json");
        return JsonNode.Parse(json) ?? throw new InvalidOperationException("OpenAPI 文档为空");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // 不连库：关闭 CodeFirst 自动同步与发件箱轮询
        builder.UseSetting("FreeSql:AutoSyncStructure", "false");
        // 契约宿主要能在本机 appsettings.Install.json（可能是 SQLite）下启动：Quartz 退回 RAMJobStore
        builder.UseSetting("Scheduling:UseAdoStore", "false");
        builder.UseSetting("Outbox:Relay:Mode", "Disabled");
        builder.UseSetting("Mqtt:Enabled", "false");
        // 既不需要 SSE 订阅也不需要真实 Redis 连接（开关真实生效：不注册 HostedService，端口回落空实现）
        builder.UseSetting("Message:Enabled", "false");
        // MCP 端点与普通接口一致要求 Bearer JWT；测试认证仅在 ConfigureTestServices 中注册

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
