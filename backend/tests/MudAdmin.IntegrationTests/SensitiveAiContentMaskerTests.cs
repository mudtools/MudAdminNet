using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// AI 内容敏感词掩码测试（docs/ai-assistant-remediation-plan.md E-6，离线）：
/// 一次性掩码、流式滑窗跨帧词边界（不漏掩码、不重掩码）、最长词优先、超管豁免。
/// </summary>
public sealed class SensitiveAiContentMaskerTests
{
    private static readonly FixedTimeProvider Now = new(new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero));

    private static IAiContentMasker Masker(params SensitiveTermRuleSnapshot[] snapshots)
        => new SensitiveTermAiContentMasker(new StaticProvider(SensitiveTermRuleSet.FromSnapshots(snapshots)), Now);

    private static SensitiveTermRuleSnapshot Rule(string term, string alias, bool enabled = true)
        => new(1, term, alias, enabled, null, null, null, null);

    [Fact]
    public async Task E6_一次性掩码应替换术语为别名()
    {
        var masked = await Masker(Rule("机密资料", "#A#")).MaskAsync("这是一份机密资料，请查收");

        Assert.Equal("这是一份#A#，请查收", masked);
    }

    [Fact]
    public async Task E6_空规则应原样返回()
    {
        var masked = await Masker().MaskAsync("普通文本");

        Assert.Equal("普通文本", masked);
    }

    [Fact]
    public async Task E6_流式跨帧截断的词应完整掩码()
    {
        var mask = await Masker(Rule("机密资料", "#A#")).StartAsync();

        var first = mask.Push("这是机");
        var second = mask.Push("密资料内容");
        var last = mask.Flush();

        // "机密资料" 被拆在两帧里：第一帧仍在词边界窗口内不下发，别名只出现一次
        Assert.Equal(string.Empty, first);
        Assert.Equal("这是#A#", second);
        Assert.Equal("内容", last);
    }

    [Fact]
    public async Task E6_流式定稿区域不会被二次掩码()
    {
        var mask = await Masker(Rule("密", "#M#")).StartAsync();

        var first = mask.Push("秘密");
        var second = mask.Push("秘密");

        // "秘" 不在规则内原样下发；两个 "密" 各自替换一次，不因窗口重扫而重复替换
        Assert.Equal("秘#M#", first);
        Assert.Equal("秘#M#", second);
        Assert.Equal(string.Empty, mask.Flush());
    }

    [Fact]
    public async Task E6_长词应优先于其前缀短词()
    {
        var mask = await Masker(Rule("机密资料", "#LONG#"), Rule("机密", "#SHORT#")).StartAsync();

        var output = mask.Push("机密资料已归档") + mask.Flush();

        Assert.Equal("#LONG#已归档", output);
    }

    [Fact]
    public async Task E6_词尾恰好在帧尾时应完整掩码()
    {
        var mask = await Masker(Rule("机密资料", "#A#")).StartAsync();

        var first = mask.Push("这是机密资");
        var second = mask.Push("料");
        var last = mask.Flush();

        // 尾窗未凑齐完整词前不下发（避免 "机" 泄漏后无法掩码）
        Assert.Equal("这是", first);
        Assert.Equal(string.Empty, second);
        Assert.Equal("#A#", last);
        Assert.DoesNotContain("机密资料", first + second + last);
    }

    [Fact]
    public async Task E6_停用规则不应掩码()
    {
        var masked = await Masker(Rule("机密资料", "#A#", enabled: false)).MaskAsync("机密资料在此");

        Assert.Equal("机密资料在此", masked);
    }

    [Fact]
    public async Task E6_条件规则应按用户豁免()
    {
        var exempting = new SensitiveTermRuleSnapshot(1, "机密资料", "#A#", true, null, null, "admin", null);
        var masker = Masker(exempting);

        CurrentUserAmbient.Set(new LoginUser
        {
            UserId = 1,
            RolePermission = new HashSet<string> { "admin" }
        });
        try
        {
            var masked = await masker.MaskAsync("机密资料在此");
            Assert.Equal("机密资料在此", masked);
        }
        finally
        {
            CurrentUserAmbient.Clear();
        }

        // 未登录不豁免
        CurrentUserAmbient.Clear();
        var maskedAnonymous = await masker.MaskAsync("机密资料在此");
        Assert.Equal("#A#在此", maskedAnonymous);
    }

    private sealed class StaticProvider(SensitiveTermRuleSet ruleSet) : ISensitiveTermRuleSetProvider
    {
        public ValueTask<SensitiveTermRuleSet> GetAsync(CancellationToken ct = default)
            => ValueTask.FromResult(ruleSet);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
