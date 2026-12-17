using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Demo;
using MudAdmin.Modules.Demo.Jobs;

namespace MudAdmin.Modules.Demo.Tests;

/// <summary>
/// 调度迁移（docs/需求说明-01-系统基础设施.md）集成冒烟：RAMJobStore 下 Quartz 宿主可启动、
/// 执行器经 JobSchedulerBootstrap 注册、管理端口可枚举/触发（真实 Quartz 线程池执行）。
/// 不依赖 MySQL/Redis —— 调度层无需外部中间件。
/// </summary>
public class SchedulingSmokeTests
{
    private static IHost BuildHost()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddInMemoryScheduling();
        return builder.Build();
    }

    [Fact]
    public async Task 调度_启动后注册全部执行器且支持枚举触发()
    {
        using var host = BuildHost();
        await host.StartAsync();

        var jobScheduler = host.Services.GetRequiredService<IJobScheduler>();
        var registry = host.Services.GetRequiredService<IJobExecutorRegistry>();

        // Demo 模块 10 个 [JobExecutor] + 核心清理 Job（JobLogClean / OperLogClean /
        // AiChatSessionClean / AiAgentMemoryClean / AiAgentRunClean / LoginInfoClean / SkillRecycle）
        // 共 17 个执行器入册（含 DAG 账单任务与第二个 MapReduce）
        Assert.Equal(17, registry.All.Count);
        Assert.NotNull(registry.Resolve("alipayBillTask"));
        Assert.NotNull(registry.Resolve("summaryBillTask"));
        Assert.NotNull(registry.Resolve("testMapReduceAnnotation1"));

        // 引导服务把未配置的执行器注册为 durable job，管理端口可枚举
        var jobs = await jobScheduler.GetJobsAsync();
        Assert.Contains(jobs, j => j.Name == "testJobExecutor");
        Assert.Contains(jobs, j => j.Name == "testBroadcastJob");

        // 手动触发执行器（Quartz 线程池异步执行，仅验证触发链路无异常）
        await jobScheduler.TriggerAsync("testJobExecutor", "smoke-params");

        await host.StopAsync();
    }

    [Fact]
    public async Task 调度_管理端模式不注册触发器()
    {
        var builder = Host.CreateApplicationBuilder();
        // ManageOnly 由配置承载（AddMudAdminScheduling 内部读取 Scheduling:ManageOnly）；须先加载配置再装配
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Scheduling:ManageOnly"] = "true",
            ["Scheduling:InstanceId"] = "test-manager",
            ["Scheduling:UseAdoStore"] = "false"
        });
        builder.Services.AddMudAdminScheduling(builder.Configuration,
            typeof(DemoJobsModule).Assembly, typeof(SchedulingExtensions).Assembly);
        builder.Logging.ClearProviders();

        using var host = builder.Build();
        await host.StartAsync();

        var jobScheduler = host.Services.GetRequiredService<IJobScheduler>();
        var jobs = await jobScheduler.GetJobsAsync();

        // 管理端模式仍注册 durable 执行器（供 TriggerJob/Pause/Resume 操作），只是不建触发器
        Assert.Equal(17, jobs.Count);

        await host.StopAsync();
    }
}

internal static class SchedulingSmokeTestExtensions
{
    public static IServiceCollection AddInMemoryScheduling(this IServiceCollection services)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Scheduling:InstanceId"] = "test-instance",
                ["Scheduling:UseAdoStore"] = "false",
                ["Scheduling:EnableClustering"] = "false",
                ["Scheduling:ManageOnly"] = "false"
            })
            .Build();
        services.AddLogging(b => b.ClearProviders());
        return services.AddMudAdminScheduling(configuration,
            typeof(DemoJobsModule).Assembly, typeof(SchedulingExtensions).Assembly);
    }
}