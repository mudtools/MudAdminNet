using System.Collections.Concurrent;

using MudAdmin.Persistence.FreeSql.Persistence;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Primitives;

/// <summary>
/// 雪花 ID 生成回归（docs/需求说明-01-系统基础设施.md）：
/// 并发唯一、单调递增、workerId 分段、环境变量优先与非法值报错、幂等初始化。
/// 位结构冻结为 45 时间戳 + 6 workerId + 12 序列，解码断言依赖该布局。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SnowflakeIdTests : IDisposable
{
    public SnowflakeIdTests()
    {
        SnowflakeId.ResetForTests();
        // 隔离真实环境变量，保证用例确定性
        SnowflakeId.WorkerIdEnvReader = () => null;
    }

    public void Dispose() => SnowflakeId.ResetForTests();

    [Fact]
    public void 并发生成应全局唯一()
    {
        SnowflakeId.Initialize(21);
        var ids = new ConcurrentBag<long>();
        Parallel.For(0, 8, _ =>
        {
            for (var i = 0; i < 5000; i++)
            {
                ids.Add(SnowflakeId.NextId());
            }
        });

        Assert.Equal(40000, ids.Count);
        Assert.Equal(40000, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(id > 0));
    }

    [Fact]
    public void 单实例生成应单调递增()
    {
        SnowflakeId.Initialize(22);
        var previous = 0L;
        for (var i = 0; i < 10000; i++)
        {
            var id = SnowflakeId.NextId();
            Assert.True(id > previous, $"第 {i} 个 ID {id} 未大于前值 {previous}");
            previous = id;
        }
    }

    [Fact]
    public void workerId分段应体现在ID位段且互不冲突()
    {
        SnowflakeId.Initialize(33);
        var first = SnowflakeId.NextId();
        Assert.Equal(33, (first >> 12) & 63);

        SnowflakeId.Initialize(34);
        var second = SnowflakeId.NextId();
        Assert.Equal(34, (second >> 12) & 63);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void 环境变量应优先于初始化入参()
    {
        SnowflakeId.WorkerIdEnvReader = () => "41";
        SnowflakeId.Initialize(1);

        var id = SnowflakeId.NextId();
        Assert.Equal(41, (id >> 12) & 63);
    }

    [Fact]
    public void 环境变量非法应立即抛异常()
    {
        SnowflakeId.WorkerIdEnvReader = () => "abc";
        Assert.Throws<InvalidOperationException>(() => SnowflakeId.Initialize(2));
    }

    [Fact]
    public void 环境变量越界应立即抛异常()
    {
        SnowflakeId.WorkerIdEnvReader = () => "64";
        Assert.Throws<ArgumentOutOfRangeException>(() => SnowflakeId.Initialize(2));
    }

    [Fact]
    public void workerId入参越界应立即抛异常()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SnowflakeId.Initialize(64));
    }

    [Fact]
    public void 相同workerId重复初始化应复用生成器实例()
    {
        SnowflakeId.Initialize(24);
        var first = SnowflakeId.GeneratorForTests;
        Assert.NotNull(first);

        SnowflakeId.Initialize(24);
        Assert.Same(first, SnowflakeId.GeneratorForTests);

        SnowflakeId.Initialize(25);
        Assert.NotSame(first, SnowflakeId.GeneratorForTests);
    }

    [Fact]
    public void 未初始化时NextId应懒初始化可用()
    {
        var id = SnowflakeId.NextId();
        Assert.True(id > 0);
        Assert.Equal(1, (id >> 12) & 63);
    }
}