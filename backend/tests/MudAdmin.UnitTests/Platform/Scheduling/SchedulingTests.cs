using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Api.Contracts.Scheduling;
using System.Reflection;
using FreeSql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Quartz;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度迁移（docs/需求说明-01-系统基础设施.md）单元测试：静态分片计算、指数退避重试、执行器注册表扫描、
/// 进程内 MapReduce（对齐 testMapJobAnnotation/testMapReduceAnnotation1）、进程内广播（对齐 testBroadcastJob）。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public class SchedulingTests
{
    #region 静态分片（对齐 testStaticShardingJob / StaticSharding）

    [Fact]
    public void 静态分片_单实例返回全区间()
    {
        var (from, to) = StaticSharding.ShardRange(1, 100, 0, 1);
        Assert.Equal(1, from);
        Assert.Equal(100, to);
    }

    [Fact]
    public void 静态分片_各区覆盖原区间且互不重叠()
    {
        const long fromId = 1;
        const long toId = 100;
        const int instanceCount = 3;

        var shards = Enumerable.Range(0, instanceCount)
            .Select(i => StaticSharding.ShardRange(fromId, toId, i, instanceCount))
            .ToList();

        // 首片起点与末片终点对齐全区间
        Assert.Equal(fromId, shards[0].From);
        Assert.Equal(toId, shards[^1].To);
        // 相邻区间首尾相接（无间隙/无重叠）
        for (var i = 1; i < shards.Count; i++)
        {
            Assert.Equal(shards[i - 1].To + 1, shards[i].From);
        }
        // 区间长度合计 = 全长
        var total = shards.Sum(s => s.To - s.From + 1);
        Assert.Equal(toId - fromId + 1, total);
    }

    [Fact]
    public void 静态分片_余数分配到前几个实例()
    {
        // 100 / 3：前 1 个实例多分 1 个
        var (f0, t0) = StaticSharding.ShardRange(1, 100, 0, 3);
        var (f1, t1) = StaticSharding.ShardRange(1, 100, 1, 3);
        var (f2, t2) = StaticSharding.ShardRange(1, 100, 2, 3);
        Assert.Equal((1, 34), (f0, t0));
        Assert.Equal((35, 67), (f1, t1));
        Assert.Equal((68, 100), (f2, t2));
    }

    [Fact]
    public void 静态分片_实例数非法抛出异常()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StaticSharding.ShardRange(1, 10, 0, 0));
    }

    #endregion

    #region 重试策略（对齐 IJobRetryPolicy / maxRetryTimes + retryInterval）

    [Fact]
    public async Task 重试_首次成功不再重试()
    {
        var policy = new ExponentialBackoffJobRetryPolicy();
        var calls = 0;

        var result = await policy.ExecuteAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(JobExecutionResult.Success());
            },
            maxRetries: 5,
            interval: TimeSpan.FromMilliseconds(10),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task 重试_失败后按退避重试直至成功()
    {
        var policy = new ExponentialBackoffJobRetryPolicy();
        var calls = 0;

        var result = await policy.ExecuteAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(calls < 3
                    ? JobExecutionResult.Failure("第" + calls + "次失败")
                    : JobExecutionResult.Success("成功"));
            },
            maxRetries: 3,
            interval: TimeSpan.FromMilliseconds(5),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task 重试_始终失败返回最后一次结果()
    {
        var policy = new ExponentialBackoffJobRetryPolicy();
        var calls = 0;

        var result = await policy.ExecuteAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(JobExecutionResult.Failure("永远失败"));
            },
            maxRetries: 2,
            interval: TimeSpan.FromMilliseconds(5),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("永远失败", result.Message);
        Assert.Equal(3, calls); // 1 次初始 + 2 次重试
    }

    [Fact]
    public async Task 重试_取消时抛出取消异常()
    {
        var policy = new ExponentialBackoffJobRetryPolicy();
        using var cts = new CancellationTokenSource();
        cts.Cancel(); // 预置取消：首个失败将进入退避 Delay 并立即抛 OCE

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => policy.ExecuteAsync(
            _ => Task.FromResult(JobExecutionResult.Failure("失败")),
            maxRetries: 3,
            interval: TimeSpan.FromHours(1), // 使后续退避路径必然走 Task.Delay
            cts.Token));
    }

    [Fact]
    public async Task 重试_动作抛异常与返回失败同等重试()
    {
        var policy = new ExponentialBackoffJobRetryPolicy();
        var calls = 0;

        var result = await policy.ExecuteAsync(
            _ =>
            {
                calls++;
                if (calls < 2)
                {
                    throw new InvalidOperationException("瞬时故障");
                }
                return Task.FromResult(JobExecutionResult.Success());
            },
            maxRetries: 2,
            interval: TimeSpan.FromMilliseconds(5),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task 重试_动作始终抛异常应返回失败结果()
    {
        var policy = new ExponentialBackoffJobRetryPolicy();
        var calls = 0;

        var result = await policy.ExecuteAsync(
            _ =>
            {
                calls++;
                throw new InvalidOperationException("持续故障");
            },
            maxRetries: 1,
            interval: TimeSpan.FromMilliseconds(5),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("持续故障", result.Message);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task 重试_动作抛取消异常不应重试()
    {
        var policy = new ExponentialBackoffJobRetryPolicy();
        var calls = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => policy.ExecuteAsync(
            _ =>
            {
                calls++;
                throw new OperationCanceledException();
            },
            maxRetries: 3,
            interval: TimeSpan.FromMilliseconds(5),
            CancellationToken.None));

        Assert.Equal(1, calls);
    }

    #endregion

    #region 执行器注册表（扫描 [JobExecutor]）

    [Fact]
    public void 注册表_名称冲突抛出异常()
    {
        var conflictAssembly = typeof(DupJobA).Assembly; // 本测试程序集含两个同名 [JobExecutor("dup")]
        Assert.Throws<InvalidOperationException>(() => new JobExecutorRegistry([conflictAssembly]));
    }

    [JobExecutor("dup", Description = "冲突 A")]
    private sealed class DupJobA : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
    }

    [JobExecutor("dup", Description = "冲突 B")]
    private sealed class DupJobB : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
    }

    #endregion

    #region MapReduce（对齐 testMapJobAnnotation / testMapReduceAnnotation1）

    [Fact]
    public async Task MapReduce_并行Map后Reduce汇总()
    {
        var executor = new InProcessMapReduceExecutor();
        var source = Enumerable.Range(1, 8).ToList();

        var result = await executor.ExecuteAsync(
            source,
            (item, _) => Task.FromResult(item * 2),
            (results, _) => Task.FromResult<object>(results.Sum()),
            mapParallelism: 4,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("结果=72", result.Message); // 2*(1+..+8)
    }

    [Fact]
    public async Task MapReduce_空数据集直接成功()
    {
        var executor = new InProcessMapReduceExecutor();
        var result = await executor.ExecuteAsync<int, int>(
            [],
            (item, _) => Task.FromResult(item),
            (results, _) => Task.FromResult<object>(results.Count),
            mapParallelism: 2,
            CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Contains("空数据集", result.Message);
    }

    [Fact]
    public async Task MapReduce_求和与源端结果一致()
    {
        // 源端 testMapReduceAnnotation1：1..200 每 50 一片（4 片），各片求和后 reduce 再求和
        var executor = new InProcessMapReduceExecutor();
        var partitions = Enumerable.Range(1, 200).Chunk(50).ToList();

        var result = await executor.ExecuteAsync(
            partitions,
            (partition, _) => Task.FromResult(partition.Sum()),
            (results, _) => Task.FromResult<object>(results.Sum()),
            mapParallelism: 4,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("结果=20100", result.Message); // 1275+3775+6275+8775
    }

    #endregion

    #region 广播路由（对齐 testBroadcastJob / IBroadcastRouter fanout）

    [Fact]
    public async Task 广播_全部订阅者收到且退订后不再投递()
    {
        var router = new InProcessBroadcastRouter();
        var received = new List<string>();

        IDisposable sub1 = router.Subscribe((msg, _) =>
        {
            received.Add($"s1:{msg.ExecutorName}");
            return Task.CompletedTask;
        });
        IDisposable sub2 = router.Subscribe((msg, _) =>
        {
            received.Add($"s2:{msg.ExecutorName}");
            return Task.CompletedTask;
        });

        await router.PublishAsync(new BroadcastMessage("testBroadcastJob", "p", null));
        Assert.Equal(["s1:testBroadcastJob", "s2:testBroadcastJob"], received);

        received.Clear();
        sub1.Dispose();
        await router.PublishAsync(new BroadcastMessage("testBroadcastJob", "p", null));
        Assert.Equal(["s2:testBroadcastJob"], received);

        sub2.Dispose();
    }

    #endregion

    #region misfire 策略与落痕（docs/需求说明-01-系统基础设施.md）

    [Fact]
    public void Cron触发器misfire策略应为FireAndProceed()
    {
        var trigger = JobTopology.BuildTrigger(
            new JobKey("test", "mudadmin"), "test-trigger", "mudadmin",
            "0 0 2 * * ?", null, TimeZoneInfo.Utc);

        var cron = Assert.IsAssignableFrom<ICronTrigger>(trigger);
        Assert.Equal(CronTriggerMisfireInstruction.FireAndProceed, cron.MisfireInstruction);
    }

    [Fact]
    public void Simple触发器misfire策略应为NowWithExistingCount()
    {
        var trigger = JobTopology.BuildTrigger(
            new JobKey("test", "mudadmin"), "test-trigger", "mudadmin",
            null, 30, TimeZoneInfo.Utc);

        var simple = Assert.IsAssignableFrom<ISimpleTrigger>(trigger);
        Assert.Equal(SimpleTriggerMisfireInstruction.NowWithExistingCount, simple.MisfireInstruction);
    }

    [Fact]
    public void 无Cron无间隔应不建触发器()
    {
        var trigger = JobTopology.BuildTrigger(
            new JobKey("test", "mudadmin"), "test-trigger", "mudadmin",
            null, null, TimeZoneInfo.Utc);

        Assert.Null(trigger);
    }

    [Fact]
    public async Task misfire监听应落补偿痕迹()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_misfire_{Guid.NewGuid():N}.db");
        using var fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        fsql.ConfigureCoreEntityMappings();
        fsql.CodeFirst.SyncStructure<SysJobLog>();
        SnowflakeId.Initialize();
        AuditAop.Register(fsql, TimeProvider.System);

        // 落痕链路已收敛到 IJobLogWriter（SysJobLogWriter -> MonitorLogStore），此处按真实实现装配验证端到端落库
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFreeSql>(fsql);
        services.AddSingleton<IMonitorLogStore>(new MonitorLogStore(fsql));
        services.AddSingleton<IJobLogWriter, SysJobLogWriter>();
        services.AddSingleton(TimeProvider.System);
        using var provider = services.BuildServiceProvider();
        var listener = new JobAuditTriggerListener(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<JobAuditTriggerListener>.Instance);

        var trigger = Substitute.For<ITrigger>();
        trigger.Key.Returns(new TriggerKey("test-trigger", "mudadmin"));
        trigger.JobKey.Returns(new JobKey("test", "mudadmin"));
        trigger.JobDataMap.Returns(new JobDataMap { { MudAdminJob.ExecutorNameKey, "demoExecutor" } });

        // 调度器 standby：客观可判定为未运行，无需再查询执行中实例
        var scheduler = Substitute.For<IScheduler>();
        scheduler.Status.Returns(SchedulerStatus.Standby);
        await listener.TriggerMisfired(trigger, scheduler);

        var log = Assert.Single(await fsql.Select<SysJobLog>().ToListAsync());
        Assert.Equal("test", log.JobName);
        Assert.Equal("mudadmin", log.JobGroup);
        Assert.Equal("demoExecutor", log.ExecutorName);
        Assert.Equal("1", log.Status);
        Assert.Contains("misfire 补偿", log.JobMessage);
        Assert.Equal(JobMisfireReasons.SchedulerNotRunning, log.MisfireReasonCode);
        Assert.Equal(1, log.MisfireCount);
        Assert.NotNull(log.LastMisfireTime);

        fsql.Dispose();
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task misfire落痕失败不应抛出()
    {
        // 指向未建表的库：Insert 必失败，监听器应吞掉异常仅记错误
        var dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_misfire_broken_{Guid.NewGuid():N}.db");
        using var fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        fsql.ConfigureCoreEntityMappings();

        var services = new ServiceCollection();
        services.AddSingleton<IFreeSql>(fsql);
        using var provider = services.BuildServiceProvider();
        var listener = new JobAuditTriggerListener(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<JobAuditTriggerListener>.Instance);

        var trigger = Substitute.For<ITrigger>();
        trigger.Key.Returns(new TriggerKey("test-trigger", "mudadmin"));
        trigger.JobKey.Returns(new JobKey("test", "mudadmin"));
        trigger.JobDataMap.Returns([]);

        var scheduler = Substitute.For<IScheduler>();
        scheduler.Status.Returns(SchedulerStatus.Standby);
        var ex = await Record.ExceptionAsync(async () => await listener.TriggerMisfired(trigger, scheduler));
        Assert.Null(ex);

        fsql.Dispose();
        if (File.Exists(dbPath))
        {
            File.Delete(dbPath);
        }
    }

    [Fact]
    public void 监听器TriggerMisfired应返回ValueTask以匹配Quartz4接口()
    {
        // Quartz 4.x ITriggerListener.TriggerMisfired 返回 ValueTask；若误写为 Task，
        // 默认接口实现会静默替代，且 AddTriggerListener 形状校验抛 SchedulerConfigException
        // （真实注册链路由 Modules.Demo 调度冒烟覆盖）。此处以反射精确锁定签名防回归。
        var method = typeof(JobAuditTriggerListener).GetMethod(nameof(ITriggerListener.TriggerMisfired))!;
        Assert.Equal(typeof(ValueTask), method.ReturnType);

        var listener = new JobAuditTriggerListener(
            Substitute.For<IServiceScopeFactory>(),
            NullLogger<JobAuditTriggerListener>.Instance);
        Assert.IsAssignableFrom<ITriggerListener>(listener);
    }

    #endregion
}