using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Scheduling.Composition;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度装配契约：单切片（管理端）与多切片（执行端）共享同一份核心语义注册，
/// 而 AI 工具门面与计划解释端口属管理端专属——执行端不得注册（其 Mediator 未登记 Monitor 处理器，
/// 注册后也无法工作）。本测试只断言服务描述符集合，不构建容器，避免拉起 FreeSql/Redis 依赖。
/// </summary>
public sealed class SchedulingCompositionTests
{
    private static readonly System.Reflection.Assembly ExecutorAssembly = typeof(SchedulingExtensions).Assembly;

    [Fact]
    public void 单切片装配应含管理端专属端口()
    {
        var services = BuildSingleSlice(manageOnly: true);

        Assert.Contains(services, d => d.ServiceType == typeof(ISchedulePlanExplainer));
        Assert.Contains(services, d => d.ServiceType == typeof(ISchedulingAiToolFacade));
    }

    [Fact]
    public void 多切片装配不得含管理端专属端口()
    {
        var services = BuildMultiSlice();

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ISchedulePlanExplainer));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ISchedulingAiToolFacade));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 两套装配的核心语义端口应各只有一份注册(bool manageOnly)
    {
        var services = manageOnly ? BuildSingleSlice(manageOnly: true) : BuildMultiSlice();

        Type[] corePorts =
        [
            typeof(IJobRetryPolicy),
            typeof(IMapReduceExecutor),
            typeof(ICronScheduleValidator),
            typeof(IJobLogWriter),
            typeof(IBroadcastRouter)
        ];

        foreach (var port in corePorts)
        {
            Assert.Equal(1, services.Count(d => d.ServiceType == port));
        }
    }

    private static ServiceCollection BuildSingleSlice(bool manageOnly)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Scheduling:ManageOnly"] = manageOnly ? "true" : "false",
                ["Scheduling:UseAdoStore"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddMudAdminScheduling(configuration, ExecutorAssembly);
        return services;
    }

    private static ServiceCollection BuildMultiSlice()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SchedulingSlices:Job:Jobs:0:Type"] = "jobLogClean",
                ["SchedulingSlices:Job:Jobs:0:Name"] = "清理调度日志"
            })
            .Build();

        var runtime = new JobSchedulerRuntime("Scheduling", "SchedulingSlices:Job", [ExecutorAssembly]);
        var services = new ServiceCollection();
        services.AddMudAdminSchedulingMulti(configuration, runtime);
        return services;
    }
}
