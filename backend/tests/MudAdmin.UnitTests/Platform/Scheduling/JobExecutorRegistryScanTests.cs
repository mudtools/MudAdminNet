using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Jobs;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>执行器名扫描与注册表构造共用同一判据（P2-3）：结果集必须完全一致。</summary>
public sealed class JobExecutorRegistryScanTests
{
    [Fact]
    public void 扫描结果与注册表描述符键集合一致()
    {
        var assemblies = new[] { typeof(JobLogCleanJob).Assembly };

        var names = JobExecutorRegistry.ScanExecutorNames(assemblies);
        var registry = new JobExecutorRegistry(assemblies);

        Assert.NotEmpty(names);
        Assert.Contains("jobLogClean", names);
        Assert.Equal(
            registry.All.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase),
            names);
    }

    [Fact]
    public void 无执行器特性的程序集扫描为空()
    {
        var names = JobExecutorRegistry.ScanExecutorNames([typeof(IJobExecutorRegistry).Assembly]);

        Assert.Empty(names);
    }
}
