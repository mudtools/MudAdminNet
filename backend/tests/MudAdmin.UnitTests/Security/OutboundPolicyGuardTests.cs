using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.UnitTests.Security;

/// <summary>
/// 出站策略唯一执行点（docs/需求说明-01-系统基础设施.md FR-2.5）：
/// 三态语义、白名单匹配（<c>*.example.com</c> 只匹配子域）、以及"Disallowed 不发起 DNS 解析"。
/// </summary>
public sealed class OutboundPolicyGuardTests
{
    private static OutboundTargetOptions Policy(OutboundMode mode, params string[] hosts)
        => new() { Mode = mode, AllowedHosts = hosts };

    [Fact]
    public void 禁用模式下任何主机都应拒绝()
    {
        var error = Assert.Throws<DomainException>(() =>
            OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://example.com/a"), Policy(OutboundMode.Disabled), "测试 "));

        Assert.Contains("已禁用", error.Message);
    }

    [Fact]
    public void 仅公网模式下任意主机都放行白名单判定()
    {
        OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://example.com/a"), Policy(OutboundMode.PublicOnly), "测试 ");
        OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://any.other.test/a"), Policy(OutboundMode.PublicOnly), "测试 ");
    }

    [Fact]
    public void 白名单模式未登记主机应拒绝()
    {
        var error = Assert.Throws<DomainException>(() =>
            OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://example.com/a"),
                Policy(OutboundMode.AllowList), "测试 "));

        Assert.Contains("白名单为空", error.Message);
    }

    [Fact]
    public void 白名单精确匹配应放行且不区分大小写()
    {
        OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://API.Example.com/a"),
            Policy(OutboundMode.AllowList, "api.example.com"), "测试 ");
    }

    [Fact]
    public void 白名单外主机应拒绝并回显主机名()
    {
        var error = Assert.Throws<DomainException>(() =>
            OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://evil.test/a"),
                Policy(OutboundMode.AllowList, "api.example.com"), "测试 "));

        Assert.Contains("evil.test", error.Message);
        Assert.Contains("白名单", error.Message);
    }

    [Fact]
    public void 通配规则只匹配子域不匹配裸域()
    {
        var policy = Policy(OutboundMode.AllowList, "*.example.com");

        OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://api.example.com/a"), policy, "测试 ");
        OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://deep.api.example.com/a"), policy, "测试 ");
        Assert.Throws<DomainException>(() =>
            OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://example.com/a"), policy, "测试 "));
        // 后缀伪装必须拒绝：evil-example.com 不以 ".example.com" 结尾
        Assert.Throws<DomainException>(() =>
            OutboundPolicyGuard.EnsureHostAllowed(new Uri("https://evil-example.com/a"), policy, "测试 "));
    }

    [Theory]
    [InlineData("api.example.com", "api.example.com", true)]
    [InlineData("API.example.com", "api.example.com", true)]
    [InlineData("api.example.com", "*.example.com", true)]
    [InlineData("example.com", "*.example.com", false)]
    [InlineData("example.com.evil.test", "*.example.com", false)]
    [InlineData("api.example.com", "  ", false)]
    public void 主机匹配规则应符合统一语义(string host, string pattern, bool expected)
        => Assert.Equal(expected, OutboundPolicyGuard.HostMatches(host, pattern));

    [Fact]
    public async Task 禁用模式在公网校验前就失败不发起解析()
    {
        await Assert.ThrowsAsync<DomainException>(() => OutboundPolicyGuard.EnsureAllowedAsync(
            new Uri("https://this-host-should-never-resolve.invalid/a"),
            Policy(OutboundMode.Disabled), "测试 "));
    }

    [Fact]
    public async Task 白名单通过但地址非公网应拒绝()
    {
        var error = await Assert.ThrowsAsync<DomainException>(() => OutboundPolicyGuard.EnsureAllowedAsync(
            new Uri("https://127.0.0.1/a"), Policy(OutboundMode.AllowList, "127.0.0.1"), "测试 "));

        Assert.Contains("本机", error.Message);
    }
}
