using MudAdmin.Modules.AiOrchestration;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 编排部署级配置校验：租约必须长于单节点墙钟超时（执行期只在检查点边界续租），
/// 否则仍在执行的长节点会被宿主按失联回收。
/// </summary>
public class AiOrchestrationOptionsTests
{
    [Fact]
    public void 默认配置通过校验且租约大于节点超时()
    {
        var options = new AiOrchestrationOptions();

        Assert.Null(options.GetValidationError());
        Assert.True(options.LeaseSeconds > options.NodeTimeoutSeconds);
    }

    [Theory]
    [InlineData(120, 300)]
    [InlineData(60, 60)]
    public void 租约不大于节点超时应拒绝(int leaseSeconds, int nodeTimeoutSeconds)
    {
        var options = new AiOrchestrationOptions
        {
            LeaseSeconds = leaseSeconds,
            NodeTimeoutSeconds = nodeTimeoutSeconds,
        };

        Assert.Contains("LeaseSeconds", options.GetValidationError());
    }

    [Fact]
    public void 非负预算项为负应拒绝()
    {
        Assert.NotNull(new AiOrchestrationOptions { MaxTokensPerRun = -1 }.GetValidationError());
        Assert.NotNull(new AiOrchestrationOptions { MaxWallClockSeconds = -1 }.GetValidationError());
    }
}
