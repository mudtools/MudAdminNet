using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Platform.Integration.Mqtt;

namespace MudAdmin.UnitTests.Platform.Integration;

/// <summary>
/// IP 归属地解析测试（对应源 AddressUtils/RegionUtils 的分类与降级语义）：
/// 内网不查库、非法 IP 返回 "XX XX"、地址库 "0" 占位替换为 "未知"、查询异常/缺库降级不抛出。
/// </summary>
public class IpLocationServiceTests
{
    private static IpLocationService Create(IIpRegionSearcher searcher, IpLocationOptions? options = null)
        => new(searcher, Options.Create(options ?? new IpLocationOptions()), NullLogger<IpLocationService>.Instance);

    private sealed class StubSearcher(Func<string, string?> search) : IIpRegionSearcher
    {
        public string? Search(string ip) => search(ip);
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.5.4")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.1.10")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    public void 内网地址不查库并返回内网IP(string ip)
    {
        var called = false;
        var service = Create(new StubSearcher(_ =>
        {
            called = true;
            return "中国|0|广东省|深圳市|电信";
        }));

        Assert.Equal("内网IP", service.Resolve(ip));
        Assert.False(called);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-ip")]
    [InlineData("999.1.1.1")]
    public void 非法IP返回XX_XX(string? ip)
    {
        var service = Create(new StubSearcher(_ => "不应被调用"));
        Assert.Equal("XX XX", service.Resolve(ip));
    }

    [Fact]
    public void 公网地址查库并把0占位替换为未知()
    {
        var service = Create(new StubSearcher(ip =>
            ip == "114.114.114.114" ? "中国|0|江苏省|南京市|0" : null));

        Assert.Equal("中国|未知|江苏省|南京市|未知", service.Resolve("114.114.114.114"));
    }

    [Fact]
    public void 地址库未命中返回未知()
    {
        var service = Create(new StubSearcher(_ => null));
        Assert.Equal("未知", service.Resolve("114.114.114.114"));
    }

    [Fact]
    public void 地址库查询异常降级为未知()
    {
        var service = Create(new StubSearcher(_ => throw new InvalidOperationException("boom")));
        Assert.Equal("未知", service.Resolve("114.114.114.114"));
    }

    [Fact]
    public void 关闭地址库查询时公网地址直接返回未知()
    {
        var called = false;
        var service = Create(new StubSearcher(_ =>
        {
            called = true;
            return "中国|0|江苏省|南京市|0";
        }), new IpLocationOptions { Enabled = false });

        Assert.Equal("未知", service.Resolve("114.114.114.114"));
        Assert.False(called);
    }

    [Theory]
    [InlineData("<b>10.0.0.1</b>")]
    [InlineData(" <span>192.168.0.1</span> ")]
    public void 清洗HTML标签后再判定内网(string ip)
        => Assert.Equal("内网IP", Create(new StubSearcher(_ => null)).Resolve(ip));

    [Fact]
    public void 地址库文件缺失时查询降级不抛出()
    {
        using var searcher = new Ip2RegionFileSearcher(Options.Create(new IpLocationOptions
        {
            XdbPath = "missing-ip2region.xdb"
        }));

        Assert.Null(searcher.Search("114.114.114.114"));
    }
}
