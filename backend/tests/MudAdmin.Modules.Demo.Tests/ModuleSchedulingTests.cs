using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Modules.Demo.Jobs;

namespace MudAdmin.Modules.Demo.Tests;

/// <summary>
/// 执行器注册表扫描（模块侧）：Demo 模块 10 个 [JobExecutor] 全部入册
/// （对应源端 10 个 SnailJob 执行器；加上工作流事件扫描共 11 个，见 docs/需求说明-01-系统基础设施.md）。
/// 名称冲突等注册表通用行为见核心 UnitTests/SchedulingTests。
/// </summary>
public class ModuleSchedulingTests
{
    [Fact]
    public void 注册表_扫描Demo模块程序集得到全部10个执行器()
    {
        var registry = new JobExecutorRegistry([DemoJobsModule.Assembly]);
        var names = registry.All.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

        // 注册表保留 [JobExecutor] 原始大小写，仅查找时忽略大小写
        Assert.Equal(10, names.Count);
        Assert.Equal(
            ["alipayBillTask", "summaryBillTask", "testBroadcastJob", "testClassJobExecutor",
                "testJobExecutor", "testMapJobAnnotation", "testMapReduceAnnotation1",
                "testMapReduceAnnotation2", "testStaticShardingJob", "wechatBillTask"],
            names);
        Assert.Contains(registry.All.Keys, k => k.Equals("alipayBillTask", StringComparison.OrdinalIgnoreCase));
        Assert.True(registry.Resolve("testJobExecutor") is { JobType.Name: "TestAnnoJobExecutor" });
        Assert.Null(registry.Resolve("not-exists"));
    }
}