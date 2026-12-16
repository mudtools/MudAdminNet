using MudAdmin.Domain.System;

namespace MudAdmin.UnitTests.Ai.Automation;

/// <summary>
/// 运行态状态机与幂等键：终态不可逆、只有 Pending/Running 可被人工取消、
/// 补跑后缀保证同秒多次触发互不覆盖。
/// </summary>
public sealed class SysAiAgentRunTests
{
    [Theory]
    [InlineData(SysAiAgentRun.StatusPending, SysAiAgentRun.StatusRunning, true)]
    [InlineData(SysAiAgentRun.StatusPending, SysAiAgentRun.StatusCancelled, true)]
    [InlineData(SysAiAgentRun.StatusPending, SysAiAgentRun.StatusSucceeded, false)]
    [InlineData(SysAiAgentRun.StatusPending, SysAiAgentRun.StatusInterrupted, false)]
    [InlineData(SysAiAgentRun.StatusRunning, SysAiAgentRun.StatusSucceeded, true)]
    [InlineData(SysAiAgentRun.StatusRunning, SysAiAgentRun.StatusFailed, true)]
    [InlineData(SysAiAgentRun.StatusRunning, SysAiAgentRun.StatusNeedsAttention, true)]
    [InlineData(SysAiAgentRun.StatusRunning, SysAiAgentRun.StatusCancelled, true)]
    [InlineData(SysAiAgentRun.StatusRunning, SysAiAgentRun.StatusInterrupted, true)]
    [InlineData(SysAiAgentRun.StatusInterrupted, SysAiAgentRun.StatusPending, true)]
    [InlineData(SysAiAgentRun.StatusInterrupted, SysAiAgentRun.StatusFailed, true)]
    [InlineData(SysAiAgentRun.StatusInterrupted, SysAiAgentRun.StatusRunning, false)]
    [InlineData(SysAiAgentRun.StatusSucceeded, SysAiAgentRun.StatusFailed, false)]
    [InlineData(SysAiAgentRun.StatusFailed, SysAiAgentRun.StatusPending, false)]
    [InlineData(SysAiAgentRun.StatusNeedsAttention, SysAiAgentRun.StatusSucceeded, false)]
    [InlineData(SysAiAgentRun.StatusCancelled, SysAiAgentRun.StatusRunning, false)]
    public void 状态迁移合法性按状态机判定(string from, string to, bool expected)
        => Assert.Equal(expected, SysAiAgentRun.IsValidTransition(from, to));

    [Fact]
    public void 相同状态视为合法空迁移()
    {
        foreach (var status in new[]
                 {
                     SysAiAgentRun.StatusPending, SysAiAgentRun.StatusRunning,
                     SysAiAgentRun.StatusSucceeded, SysAiAgentRun.StatusFailed
                 })
        {
            Assert.True(SysAiAgentRun.IsValidTransition(status, status));
        }
    }

    [Fact]
    public void 幂等键按任务与触发秒生成且同秒唯一()
    {
        var fireTime = new DateTimeOffset(2026, 12, 16, 1, 2, 3, TimeSpan.Zero);

        var first = SysAiAgentRun.BuildRunKey(42, fireTime);
        var second = SysAiAgentRun.BuildRunKey(42, fireTime.ToUniversalTime());

        Assert.Equal("42:20261216010203", first);
        Assert.Equal(first, second);
        Assert.NotEqual(first, SysAiAgentRun.BuildRunKey(42, fireTime.AddSeconds(1)));
        Assert.NotEqual(first, SysAiAgentRun.BuildRunKey(43, fireTime));
    }

    [Fact]
    public void 补跑键必须互不相同且不与基础键冲突()
    {
        const string baseKey = "42:20261216010203";

        var keys = Enumerable.Range(1, 9)
            .Select(sequence => SysAiAgentRun.BuildManualRunKey(baseKey, sequence))
            .ToArray();

        Assert.Equal(baseKey + "-m1", keys[0]);
        Assert.Equal(9, keys.Distinct().Count());
        Assert.DoesNotContain(baseKey, keys);
    }
}
