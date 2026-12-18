using System.Net;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>出站地址门禁：IPv4-mapped IPv6、保留地址与公网地址边界。</summary>
public sealed class PublicAddressGuardTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("2001:db8::1")]
    [InlineData("64:ff9b::7f00:1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:192.168.1.1")]
    public void 私网保留及映射地址应拒绝(string address)
    {
        var parsed = IPAddress.Parse(address);
        Assert.True(PublicAddressGuard.IsPrivate(parsed));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("93.184.215.14")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void 公网及映射公网地址应放行(string address)
        => Assert.False(PublicAddressGuard.IsPrivate(IPAddress.Parse(address)));

    [Fact]
    public async Task 字面量公网地址应通过预校验()
        => await PublicAddressGuard.EnsurePublicAsync(new Uri("https://8.8.8.8/hook"), "测试 ", default);

    [Fact]
    public async Task localhost及映射回环地址应拒绝()
    {
        await Assert.ThrowsAsync<DomainException>(() =>
            PublicAddressGuard.EnsurePublicAsync(new Uri("https://localhost/hook"), "测试 ", default));
        await Assert.ThrowsAsync<DomainException>(() =>
            PublicAddressGuard.EnsurePublicAsync(new Uri("https://[::ffff:127.0.0.1]/hook"), "测试 ", default));
    }
}
