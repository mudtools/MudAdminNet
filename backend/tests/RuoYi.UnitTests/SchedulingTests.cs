using System.Reflection;
using Quartz;
using RuoYi.Infrastructure.Scheduling;
using RuoYi.Infrastructure.Scheduling.Jobs;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.UnitTests;

/// <summary>
/// 调度迁移（docs §5.7）单元测试：静态分片计算、指数退避重试、执行器注册表扫描、
/// 进程内 MapReduce（对齐 testMapJobAnnotation/testMapReduceAnnotation1）、进程内广播（对齐 testBroadcastJob）。
/// </summary>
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

    #endregion

    #region 执行器注册表（扫描 [JobExecutor]）

    [Fact]
    public void 注册表_扫描基础设施程序集得到全部9个执行器()
    {
        var registry = new JobExecutorRegistry([typeof(RuoYi.Infrastructure.Scheduling.Jobs.TestAnnoJobExecutor).Assembly]);
        var names = registry.All.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

        // 注册表保留 [JobExecutor] 原始大小写，仅查找时忽略大小写
        Assert.Equal(9, names.Count);
        Assert.Equal(
            ["alipayBillTask", "summaryBillTask", "testBroadcastJob", "testClassJobExecutor",
                "testJobExecutor", "testMapJobAnnotation", "testMapReduceAnnotation1",
                "testStaticShardingJob", "wechatBillTask"],
            names);
        Assert.Contains(registry.All.Keys, k => k.Equals("alipayBillTask", StringComparison.OrdinalIgnoreCase));
        Assert.True(registry.Resolve("testJobExecutor") is { JobType.Name: "TestAnnoJobExecutor" });
        Assert.Null(registry.Resolve("not-exists"));
    }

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
}