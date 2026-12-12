using Microsoft.Extensions.AI;

using MudAdmin.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Models;

/// <summary>
/// 推理档位映射（docs/需求说明-05-AI.md FR-3）：
/// 部署开关、显式 none、Full 输出放行与默认 Summary 的组合行为。
/// </summary>
public sealed class AiReasoningMappingTests
{
    private static AiModelDescriptor Model(string? effort, string? output) => new(
        1, "test", "测试模型", null, "https://example.com", "test-model", null, 60, 20, null, false, true,
        ReasoningEffort: effort, ReasoningOutput: output);

    [Fact]
    public void 部署关闭时应忽略模型配置()
    {
        var result = MafAiChatClient.BuildReasoningOptions(
            new AiReasoningOptions { Enabled = false }, Model("high", "summary"));

        Assert.Null(result);
    }

    [Fact]
    public void 模型未配置思考时应返回空()
    {
        var result = MafAiChatClient.BuildReasoningOptions(
            new AiReasoningOptions { Enabled = true }, Model(null, null));

        Assert.Null(result);
    }

    [Fact]
    public void 显式none应视为不启用思考()
    {
        var result = MafAiChatClient.BuildReasoningOptions(
            new AiReasoningOptions { Enabled = true }, Model("none", "summary"));

        Assert.Null(result);
    }

    [Theory]
    [InlineData("low", ReasoningEffort.Low)]
    [InlineData("medium", ReasoningEffort.Medium)]
    [InlineData("high", ReasoningEffort.High)]
    [InlineData("extra_high", ReasoningEffort.ExtraHigh)]
    public void 档位应映射到原生ReasoningEffort(string effort, ReasoningEffort expected)
    {
        var result = MafAiChatClient.BuildReasoningOptions(
            new AiReasoningOptions { Enabled = true }, Model(effort, null));

        Assert.NotNull(result);
        Assert.Equal(expected, result.Effort);
        Assert.Equal(ReasoningOutput.Summary, result.Output);
    }

    [Fact]
    public void Full输出未放行时应降级为Summary()
    {
        var result = MafAiChatClient.BuildReasoningOptions(
            new AiReasoningOptions { Enabled = true, AllowFullOutput = false }, Model("high", "full"));

        Assert.NotNull(result);
        Assert.Equal(ReasoningOutput.Summary, result.Output);
    }

    [Fact]
    public void Full输出放行时应保留Full()
    {
        var result = MafAiChatClient.BuildReasoningOptions(
            new AiReasoningOptions { Enabled = true, AllowFullOutput = true }, Model("high", "full"));

        Assert.NotNull(result);
        Assert.Equal(ReasoningOutput.Full, result.Output);
    }

    [Fact]
    public void 关闭输出粒度应映射为None()
    {
        var result = MafAiChatClient.BuildReasoningOptions(
            new AiReasoningOptions { Enabled = true }, Model("high", "none"));

        Assert.NotNull(result);
        Assert.Equal(ReasoningOutput.None, result.Output);
    }
}
