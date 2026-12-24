using MudAdmin.AI.Information;
using MudAdmin.Hosting.Configuration;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Configuration;

/// <summary>
/// S3a 新增能力的启动校验：<c>Ai:WebSearch</c> / <c>Ai:Sandbox</c> 区间与凭据形态，
/// 以及 <c>Outbound:AiWebSearch</c> 出站策略三态语义。口径与其他出站目标完全一致。
/// </summary>
public sealed class AiCapabilityOptionsTests
{
    private static readonly OutboundPolicyOptionsValidator Validator = new();

    [Fact]
    public void Web搜索默认值应通过校验()
        => Assert.Null(new AiWebSearchOptions().GetValidationError());

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void Web搜索结果条数越界应拒绝(int maxResults)
    {
        var error = new AiWebSearchOptions { MaxResults = maxResults }.GetValidationError();

        Assert.NotNull(error);
        Assert.Contains("MaxResults", error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(121)]
    public void Web搜索超时越界应拒绝(int timeoutSeconds)
    {
        var error = new AiWebSearchOptions { TimeoutSeconds = timeoutSeconds }.GetValidationError();

        Assert.NotNull(error);
        Assert.Contains("TimeoutSeconds", error);
    }

    [Theory]
    [InlineData("ftp://search.example.com")]
    [InlineData("not a uri")]
    [InlineData("https://user:pwd@search.example.com")]
    public void Web搜索端点非法形态应拒绝(string endpoint)
    {
        var error = new AiWebSearchOptions { Endpoint = endpoint }.GetValidationError();

        Assert.NotNull(error);
        Assert.Contains("Endpoint", error);
        Assert.Contains("不带凭据", error);
    }

    [Fact]
    public void 沙箱默认值应通过校验()
        => Assert.Null(new AiSandboxOptions().GetValidationError());

    [Theory]
    [InlineData("ssh")]
    [InlineData("LOCAL")]
    public void 沙箱未知提供者应拒绝(string provider)
    {
        var error = new AiSandboxOptions { Provider = provider }.GetValidationError();

        Assert.NotNull(error);
        Assert.Contains("Provider", error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void 沙箱并发越界应拒绝(int maxConcurrent)
    {
        var error = new AiSandboxOptions { MaxConcurrent = maxConcurrent }.GetValidationError();

        Assert.NotNull(error);
        Assert.Contains("MaxConcurrent", error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(301)]
    public void 沙箱超时越界应拒绝(int timeoutSeconds)
    {
        var error = new AiSandboxOptions { TimeoutSeconds = timeoutSeconds }.GetValidationError();

        Assert.NotNull(error);
        Assert.Contains("TimeoutSeconds", error);
    }

    [Fact]
    public void Web搜索出站白名单模式未登记主机应拒绝启动()
    {
        var options = new OutboundPolicyOptions
        {
            AiWebSearch = new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = [] }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Outbound:AiWebSearch", result.FailureMessage);
        Assert.Contains("AllowedHosts 为空", result.FailureMessage);
    }

    [Fact]
    public void Web搜索非白名单模式携带白名单应拒绝启动()
    {
        var options = new OutboundPolicyOptions
        {
            AiWebSearch = new OutboundTargetOptions
            {
                Mode = OutboundMode.PublicOnly,
                AllowedHosts = ["search.example.com"]
            }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Outbound:AiWebSearch", result.FailureMessage);
        Assert.Contains("必须为空", result.FailureMessage);
    }

    [Fact]
    public void Web搜索白名单含空白项应拒绝启动()
    {
        var options = new OutboundPolicyOptions
        {
            AiWebSearch = new OutboundTargetOptions { Mode = OutboundMode.AllowList, AllowedHosts = [" "] }
        };

        var result = Validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("空白项", result.FailureMessage);
    }

    [Fact]
    public void Web搜索默认出站策略为禁用且不误报()
    {
        var options = new OutboundPolicyOptions();

        Assert.Equal(OutboundMode.Disabled, options.AiWebSearch.Mode);
        Assert.True(Validator.Validate(null, options).Succeeded);
    }
}
