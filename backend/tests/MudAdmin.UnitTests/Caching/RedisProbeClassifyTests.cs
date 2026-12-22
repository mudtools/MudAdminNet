using MudAdmin.Caching.Redis;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Caching;

/// <summary>
/// 安装探测异常分类：优先按 StackExchange.Redis 异常类型分流（文案随版本漂移），
/// 文本关键词只作兜底；关键词清单收敛后不得再把含 author 等无关文案误判为认证失败。
/// </summary>
public sealed class RedisProbeClassifyTests
{
    [Fact]
    public void 服务端应答异常应按认证失败分类()
    {
#pragma warning disable CS0618 // 单参构造已过时但仍是测试最简入口；分类只依赖异常类型
        var exception = new RedisServerException("WRONGPASS invalid username-password pair");
#pragma warning restore CS0618

        var result = RedisProbe.Classify(exception);

        Assert.False(result.Success);
        Assert.Equal("auth", result.Category);
        Assert.Contains("密码", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("connection refused")]
    [InlineData("no such host")]
    public void 网络类文案在类型不明时应按网络失败分类(string message)
    {
        var result = RedisProbe.Classify(new InvalidOperationException(message));

        Assert.Equal("network", result.Category);
    }

    [Theory]
    [InlineData("password incorrect")]
    [InlineData("NOAUTH Authentication required.")]
    public void 认证类文案在类型不明时应按认证失败分类(string message)
    {
        var result = RedisProbe.Classify(new InvalidOperationException(message));

        Assert.Equal("auth", result.Category);
    }

    [Fact]
    public void 无关文案不应被误判为认证失败()
    {
        // 回归："auth" 宽泛关键词曾把含 author 的文案误判为认证问题
        var result = RedisProbe.Classify(new InvalidOperationException("author mismatch in response"));

        Assert.Equal("internal", result.Category);
    }

    [Fact]
    public void 未知异常应按未分类失败处理()
    {
        var result = RedisProbe.Classify(new InvalidOperationException("boom"));

        Assert.False(result.Success);
        Assert.Equal("internal", result.Category);
    }
}
