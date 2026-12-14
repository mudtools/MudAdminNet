using MudAdmin.Infrastructure.Configuration;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// 出站策略启动校验（docs/需求说明-01-系统基础设施.md FR-2.5）：
/// 白名单只在 <see cref="OutboundMode.AllowList"/> 下有意义，其余模式带白名单即配置错误。
/// </summary>
public sealed class OutboundPolicyOptionsValidatorTests
{
    private static readonly OutboundPolicyOptionsValidator Validator = new();

    [Fact]
    public void 默认值应通过校验()
        => Assert.True(Validator.Validate(null, new OutboundPolicyOptions()).Succeeded);

    [Fact]
    public void 白名单模式且登记了主机应通过()
    {
        var options = new OutboundPolicyOptions
        {
            Workflow = new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = ["api.example.com"] },
            AiRemoteFile = new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = ["*.example.com"] }
        };

        Assert.True(Validator.Validate(null, options).Succeeded);
    }

    [Fact]
    public void 白名单模式未登记主机应拒绝启动()
    {
        var options = new OutboundPolicyOptions
        {
            Workflow = new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = [] }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Outbound:Workflow", result.FailureMessage);
        Assert.Contains("AllowedHosts 为空", result.FailureMessage);
    }

    [Theory]
    [InlineData(OutboundMode.Disabled)]
    [InlineData(OutboundMode.PublicOnly)]
    public void 非白名单模式携带白名单应拒绝启动(OutboundMode mode)
    {
        var options = new OutboundPolicyOptions
        {
            FormOptions = new OutboundTargetOptions { Mode = mode, AllowedHosts = ["api.example.com"] }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Outbound:FormOptions", result.FailureMessage);
        Assert.Contains("必须为空", result.FailureMessage);
    }

    [Fact]
    public void 白名单含空白项应拒绝启动()
    {
        var options = new OutboundPolicyOptions
        {
            Workflow = new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = ["api.example.com", " "] }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("空白项", result.FailureMessage);
    }

    [Fact]
    public void 非法模式应拒绝启动()
    {
        var options = new OutboundPolicyOptions
        {
            Workflow = new OutboundTargetOptions { Mode = (OutboundMode)99 }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Outbound:Workflow", result.FailureMessage);
        Assert.Contains("非法", result.FailureMessage);
    }

    [Fact]
    public void 多个目标同时非法应一次性全部列出()
    {
        var options = new OutboundPolicyOptions
        {
            Workflow = new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = [] },
            AiRemoteFile = new OutboundTargetOptions { Mode = OutboundMode.Disabled, AllowedHosts = ["a.test"] }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Outbound:Workflow", result.FailureMessage);
        Assert.Contains("Outbound:AiRemoteFile", result.FailureMessage);
    }
}
