using MudAdmin.Ai.Tools;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// 自动运行轮次预算（工具调用次数口径）：未激活不得拦截交互链路，
/// 激活后越限必须给出可读原因并置位 Exceeded，供引擎转 NeedsAttention。
/// </summary>
public sealed class AiAutoRunBudgetTests
{
    [Fact]
    public void 未激活时调用直通且不计数()
    {
        var budget = new AiAutoRunBudget();

        Assert.True(budget.TryBeginCall(out var reason));
        Assert.Null(reason);
        Assert.False(budget.IsActive);
        Assert.Equal(0, budget.Calls);
        Assert.False(budget.Exceeded);
    }

    [Fact]
    public void 达到上限后再调用应拒绝并给出可读原因()
    {
        var budget = new AiAutoRunBudget();
        budget.Begin("run-1", maxCalls: 2);

        Assert.True(budget.TryBeginCall(out _));
        Assert.True(budget.TryBeginCall(out _));
        Assert.False(budget.TryBeginCall(out var reason));

        Assert.Equal(3, budget.Calls);
        Assert.True(budget.Exceeded);
        Assert.NotNull(reason);
        Assert.Contains("2", reason, StringComparison.Ordinal);
        Assert.Same("run-1", budget.RunKey);
    }

    [Fact]
    public void 并发调用计数不丢不乱()
    {
        var budget = new AiAutoRunBudget();
        budget.Begin("run-concurrent", maxCalls: 1000);

        var results = new bool[500];
        Parallel.For(0, results.Length, index => results[index] = budget.TryBeginCall(out _));

        Assert.Equal(500, budget.Calls);
        Assert.Equal(500, results.Count(static item => item));
        Assert.False(budget.Exceeded);
    }

    [Fact]
    public void 重新Begin应重置计数与越限标记()
    {
        var budget = new AiAutoRunBudget();
        budget.Begin("run-a", maxCalls: 1);
        Assert.True(budget.TryBeginCall(out _));
        Assert.False(budget.TryBeginCall(out _));
        Assert.True(budget.Exceeded);

        budget.Begin("run-b", maxCalls: 1);

        Assert.True(budget.TryBeginCall(out _));
        Assert.Equal(1, budget.Calls);
        Assert.False(budget.Exceeded);
        Assert.Same("run-b", budget.RunKey);
    }

    [Fact]
    public void 上限至少为1避免非法配置把运行直接判死()
    {
        var budget = new AiAutoRunBudget();
        budget.Begin("run-c", maxCalls: 0);

        Assert.Equal(1, budget.MaxCalls);
        Assert.True(budget.TryBeginCall(out _));
        Assert.False(budget.TryBeginCall(out _));
    }
}
