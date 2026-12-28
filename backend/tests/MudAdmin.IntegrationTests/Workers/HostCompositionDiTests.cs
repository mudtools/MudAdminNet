using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.Install;
using MudAdmin.Documents;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.IntegrationTests.Workers;

/// <summary>
/// 宿主组合根 DI 契约测试：对 <see cref="ApiCompositionExtensions.AddMudAdminApiComposition"/>
/// 的产物做构建期全图校验（ValidateOnBuild + ValidateScopes），并断言单一有效描述符。
/// 不连库（SQLite 临时库 + 关闭自动同步）、不连 Redis；工厂注册端口的解析冒烟单独一条用例。
/// </summary>
[Trait("Category", "Component")]
public class HostCompositionDiTests
{
    private static WebApplication BuildHost(out IServiceCollection services,
        Action<ConfigurationManager>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        // 组合根必须按宿主真实形态校验：单例捕获 Scoped、Transient 依赖缺失都会在这里暴露
        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateOnBuild = true;
            o.ValidateScopes = true;
        });

        var smokeDb = Path.Combine(Path.GetTempPath(), $"mudadmin_composition_{Guid.NewGuid():N}.db");
        builder.Configuration["FreeSql:Provider"] = "sqlite";
        builder.Configuration["FreeSql:ConnectionString"] = $"Data Source={smokeDb}";
        builder.Configuration["FreeSql:AutoSyncStructure"] = "false";
        builder.Configuration["Encryption:Enabled"] = "false";
        builder.Configuration["Message:Enabled"] = "false";

        configure?.Invoke(builder.Configuration);
        services = builder.Services;
        builder.Services.AddMudAdminApiComposition(builder.Configuration, builder.Environment);
        return builder.Build();
    }

    /// <summary>
    /// 部署画像必须真实绑定到 IOptions&lt;DeploymentOptions&gt;：否则 Cluster/ApiOnly/Demo 全部退化为默认 Single，
    /// DemoSiteGuardHostedService 会因读到 Single 而静默跳过红线检查、调度快照也报错形态。
    /// </summary>
    [Fact]
    public void 部署画像配置应绑定到DeploymentOptions()
    {
        var app = BuildHost(out _, configuration => configuration["Deployment:Profile"] = "Demo");

        var options = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MudAdmin.SharedKernel.Options.DeploymentOptions>>();
        Assert.Equal(MudAdmin.SharedKernel.Options.DeploymentOptions.DemoProfile, options.Value.Profile);
    }

    [Fact]
    public void Api组合应通过构建期全图校验()
    {
        // Build 内部即执行 ValidateOnBuild/ValidateScopes：任何生命周期错配直接抛异常
        var app = BuildHost(out _);
        Assert.NotNull(app.Services);
    }

    /// <summary>
    /// 单一有效描述符：同一服务类型只允许一份注册。重复注册在 TryAdd 语义下后者静默失效，
    /// 在 Add 语义下会按注册顺序取最后一个，两类都是难以排查的行为漂移，必须由契约测试钉住。
    /// </summary>
    [Fact]
    public void 关键端口应只有单一注册描述符()
    {
        BuildHost(out var services);

        Type[] singlePorts =
        [
            typeof(MudAdmin.Api.Contracts.Push.IMessageService),
            typeof(MudAdmin.Api.Contracts.Security.IPasswordVerifier),
            typeof(MudAdmin.Api.Contracts.Push.INativePushSender),
            typeof(MudAdmin.Application.System.Ports.IMcpServerProbe),
            typeof(MudAdmin.Api.Contracts.Workflow.IFormSchemaGenerator),
            typeof(MudAdmin.Application.Ai.Ports.IAiMemoryEmbeddingProvider),
            typeof(MudAdmin.Application.Ai.Ports.IAiContextUsageProvider),
            typeof(MudAdmin.Api.Contracts.Documents.Excel.IExcelExporter),
            typeof(MudAdmin.Api.Contracts.Documents.Excel.IExcelImporter),
            typeof(MudAdmin.Api.Contracts.Documents.Print.IDocumentRenderer),
            typeof(MudAdmin.Api.Contracts.Documents.IDocumentTextExtractor),
            typeof(MudAdmin.Api.Contracts.Documents.IDocumentDocxGenerator),
            typeof(MudAdmin.Api.Contracts.Documents.IDocumentKnowledgeImportReader),
            typeof(MudAdmin.Api.Contracts.Documents.IDocumentKnowledgeReferenceReader),
            typeof(MudAdmin.Application.System.Ports.IAiAgentSubAgentStore),
            typeof(MudAdmin.Application.System.Ports.IAiAgentSkillStore)
        ];

        foreach (var port in singlePorts)
        {
            var descriptors = services.Where(d => d.ServiceType == port).ToList();
            Assert.True(descriptors.Count == 1,
                $"{port.FullName} 应只有一份注册描述符，实际 {descriptors.Count} 份");
        }
    }

    [Fact]
    public void 发布器与重连处理器生命周期应符合硬约束()
    {
        BuildHost(out var services);

        Assert.All(services.Where(static d => d.ServiceType == typeof(INotificationPublisher)),
            d => Assert.Equal(ServiceLifetime.Scoped, d.Lifetime));
        Assert.All(services.Where(static d => d.ServiceType == typeof(MudAdmin.Api.Contracts.Caching.IConnectionSwappedHandler)),
            d => Assert.Equal(ServiceLifetime.Singleton, d.Lifetime));
    }

    /// <summary>
    /// 工厂注册的端口 ValidateOnBuild 看不见闭包内部：这里逐类真实解析一次，
    /// 覆盖导出/抽取/推送/渲染等按集合消费的工厂链路。
    /// </summary>
    [Fact]
    public void 工厂注册端口应可真实解析()
    {
        var app = BuildHost(out _);
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Push.IMessageService>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.Excel.IExcelExporter>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.Print.IDocumentRenderer>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.IDocumentTextExtractor>());
        Assert.NotEmpty(sp.GetServices<MudAdmin.Api.Contracts.Documents.Print.IDocumentRenderer>());
        Assert.NotNull(sp.GetRequiredService<IAiModelRegistry>());
        Assert.NotNull(sp.GetRequiredService<IAiQuotaResolver>());
        Assert.NotNull(sp.GetRequiredService<IMcpServerProbe>());
        Assert.NotNull(sp.GetRequiredService<IInstallService>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Application.System.Ports.IOssStorageProvider>());
        // 多模态引用抽取依赖 Scoped 的 IKnowledgeFileWriter：若被注册为 Singleton 工厂，
        // 闭包捕获根容器后解析作用域服务会在此暴露（执行端索引任务曾因该生命周期错配整批失败）
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.IMediaRefExtractor>());
        // 外部解析器的用量归因工厂读取 Scoped 的 IAiUsageRecorder：生命周期错配会让索引任务一直停在待处理
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.IExternalDocumentParser>());
        // 调度聚合与连接代理均为本地单例：不触发真实建连，只验证工厂闭包能产出实例
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Scheduling.IJobScheduler>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Caching.Redis.IRedisConnectionReloader>());
        // 热替换处理器集合必须可整体解析：持有者构造注入该集合，而处理器又回头消费连接代理，
        // 两条注册互相经对方工厂回溯会形成构造环（表现为解析挂起而不是报错），这里显式钉住。
        Assert.NotEmpty(sp.GetServices<MudAdmin.Api.Contracts.Caching.IConnectionSwappedHandler>());
        Assert.NotNull(sp.GetRequiredService<StackExchange.Redis.IConnectionMultiplexer>());
    }

    /// <summary>
    /// 跨程序集通知处理器必须全部进入容器：这些消息定义在 Api.Contracts / Domain / SharedKernel，
    /// 而处理器在 Platform / Workflow.Core / AiKnowledge.Core。Mediator 3 源生成器只为「消息类型本身在扫描闭包内」的
    /// 通知生成注册与发布代码，组合根漏登记消息程序集会让发布静默短路（登录日志不落库、工作流触发器不投递）。
    /// </summary>
    [Fact]
    public void 跨程序集通知处理器应全部注册()
    {
        var app = BuildHost(out _);
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotEmpty(sp.GetServices<INotificationHandler<LoginInfoEvent>>());
        Assert.NotEmpty(sp.GetServices<INotificationHandler<OperLogEvent>>());
        Assert.NotEmpty(sp.GetServices<INotificationHandler<SysClientPolicyChangedEvent>>());
        Assert.NotEmpty(sp.GetServices<INotificationHandler<DomainEventObserved>>());
        Assert.NotEmpty(sp.GetServices<INotificationHandler<DocumentImportToKnowledgeRequestedEvent>>());
    }
}
