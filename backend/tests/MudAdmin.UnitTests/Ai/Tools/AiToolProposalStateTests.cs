using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// 轮级提案槽位（FR-6.5「单轮最多 1 个提案」）：互斥占用、失败归还、跨轮清零与一次性下发。
/// </summary>
public sealed class AiToolProposalStateTests
{
    [Fact]
    public void 同一轮只允许一个提案()
    {
        var state = new AiToolProposalState();

        Assert.True(state.TryClaim(out var firstReason));
        Assert.Null(firstReason);
        Assert.False(state.TryClaim(out var secondReason));
        Assert.NotNull(secondReason);
    }

    [Fact]
    public void 创建失败归还槽位后可再次提案()
    {
        var state = new AiToolProposalState();
        Assert.True(state.TryClaim(out _));

        state.RollbackClaim();

        Assert.True(state.TryClaim(out _));
    }

    [Fact]
    public void 新尝试使用新槽位实例即可重新提案()
    {
        var state = new AiToolProposalState();
        Assert.True(state.TryClaim(out _));

        var nextAttempt = new AiToolProposalState();
        Assert.True(nextAttempt.TryClaim(out _));
    }

    [Fact]
    public void 待确认提案只下发一次()
    {
        var state = new AiToolProposalState();
        var action = new AiPendingAction(7, "标题", string.Empty, "摘要",
            MudAdmin.Api.Contracts.Ai.AiPendingActionKinds.WorkflowStart, "{}");

        state.SetPending(action);

        Assert.Equal(7, state.TakePending()?.Id);
        Assert.Null(state.TakePending());
    }

    [Fact]
    public void 新尝试不继承上一尝试的待确认提案()
    {
        var state = new AiToolProposalState();
        state.SetPending(new AiPendingAction(8, "标题", string.Empty, "摘要"));

        var nextAttempt = new AiToolProposalState();
        Assert.Null(nextAttempt.TakePending());
    }
}
