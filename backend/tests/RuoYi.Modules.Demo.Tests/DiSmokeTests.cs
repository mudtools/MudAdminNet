using RuoYi.Platform.Scheduling;
using FreeSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RuoYi.Application;
using RuoYi.Infrastructure;
using RuoYi.Persistence.FreeSql.Persistence.UnitOfWork;
using RuoYi.Infrastructure.Abstractions.Scheduling;
using RuoYi.Modules.Demo.Application;
using RuoYi.Modules.Demo.Application.Ports;
using RuoYi.Modules.Demo.Domain;
using RuoYi.Modules.Demo.Dtos;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Modules.Demo.Tests;

/// <summary>
/// 模块 DI 冒烟（自包含组合，不依赖 Api 宿主）：核心装配 + 模块装配 + 自装 Mediator 源生成器，
/// 验证模块仓储/Command/Query/Notification Handler 全部可解析，
/// 且实体映射贡献者经模块程序集清单生效（不连库）。
/// </summary>
public class DiSmokeTests
{
    private static WebApplication BuildHost()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();

        // 容器门禁与宿主对齐（transaction-refactor-plan §4.1-5）：构建期全量校验 + 作用域校验，
        // Singleton 误注入 Scoped IFreeSql 等生命周期错配在此即失败
        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateOnBuild = true;
            o.ValidateScopes = true;
        });

        // 自包含组合不依赖宿主 appsettings：给 FreeSql 一个占位连接串（Build/映射自检均不连库）
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FreeSql:Provider"] = "mysql",
            ["FreeSql:ConnectionString"] = "Server=localhost;Database=ruoyi_demo_smoke;Uid=root;Pwd=placeholder;",
            // 与生产宿主一致：调度端口（IJobScheduler/IInstanceRegistry）由 AddRuoYiScheduling 提供，
            // 调度中心读模型依赖它们；缺装配会在容器校验期即失败。
            ["Scheduling:InstanceId"] = "demo-di",
            ["Scheduling:UseAdoStore"] = "false",
            ["Scheduling:ManageOnly"] = "false",
            ["Scheduling:InstanceRegistry"] = "Single"
        });

        builder.Services.AddRuoYiApplication();
        builder.Services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
        });
        builder.Services.AddRuoYiInfrastructure(builder.Configuration, [DemoModule.Assembly]);
        builder.Services.AddRuoYiScheduling(builder.Configuration, DemoModule.Assembly);
        builder.Services.AddRuoYiDemoModule();
        builder.Services.AddControllers().AddApplicationPart(DemoModule.Assembly);

        return builder.Build();
    }

    [Fact]
    public void 模块服务与处理器应在容器中可解析()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<ITestDemoRepository>());
        Assert.NotNull(sp.GetRequiredService<Mediator.ICommandHandler<AddTestDemoCommand, long>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetTestDemoPageQuery, PageResult<TestDemoVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<GetTestDemoQuery, TestDemoVo?>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.INotificationHandler<TestDemoValueChangedEvent>>());
    }

    [Fact]
    public void 聚合事件注册表应为作用域内单例()
    {
        var app = BuildHost();
        using var first = app.Services.CreateScope();
        using var second = app.Services.CreateScope();

        var registry = first.ServiceProvider.GetRequiredService<AggregateEventRegistry>();
        Assert.NotNull(registry);
        Assert.Same(registry, first.ServiceProvider.GetRequiredService<AggregateEventRegistry>());
        Assert.NotSame(registry, second.ServiceProvider.GetRequiredService<AggregateEventRegistry>());
    }

    [Fact]
    public void 模块实体映射应经贡献点生效()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

        var table = fsql.CodeFirst.GetTableByEntity(typeof(TestDemo));
        Assert.NotNull(table);
        Assert.Equal("test_demo", table!.DbName);
        Assert.NotEmpty(table.Primarys);

        var tree = fsql.CodeFirst.GetTableByEntity(typeof(TestTree));
        Assert.NotNull(tree);
        Assert.Equal("test_tree", tree!.DbName);
    }
}