using MudAdmin.Ai.Tools;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>技能引导归因：登记依赖工具、按「版本 + 工具键」去重回写事件。</summary>
public sealed class AiSkillGuidanceTrackerTests
{
    private static AiSkillEventEntry[] Recorded(IAiSkillEventRecorder recorder)
        => recorder.ReceivedCalls()
            .Select(call => call.GetArguments()[0] as AiSkillEventEntry)
            .OfType<AiSkillEventEntry>()
            .ToArray();

    [Fact]
    public async Task 命中登记的工具键时按版本各写一条引导事件()
    {
        var recorder = Substitute.For<IAiSkillEventRecorder>();
        var tracker = new AiSkillGuidanceTracker(recorder, "session-a", 7);
        tracker.RegisterBoundTools(11, 101, ["doc:search", "doc:read"]);
        tracker.RegisterBoundTools(22, 202, ["doc:search"]);

        await tracker.MarkSuccessAsync("doc:search");

        var entries = Recorded(recorder);
        Assert.Equal(2, entries.Length);
        Assert.All(entries, entry =>
        {
            Assert.Equal(SysAiSkillEvent.TypeGuidedTool, entry.EventType);
            Assert.Equal("doc:search", entry.ToolName);
            Assert.Equal("session-a", entry.SessionId);
            Assert.Equal(7, entry.UserId);
        });
        Assert.Contains(entries, entry => entry.SkillVersionId == 101 && entry.SkillId == 11);
        Assert.Contains(entries, entry => entry.SkillVersionId == 202 && entry.SkillId == 22);
    }

    [Fact]
    public async Task 同一轮重复调用只计一次引导()
    {
        var recorder = Substitute.For<IAiSkillEventRecorder>();
        var tracker = new AiSkillGuidanceTracker(recorder, "session-a", 7);
        tracker.RegisterBoundTools(11, 101, ["doc:search"]);

        await tracker.MarkSuccessAsync("doc:search");
        await tracker.MarkSuccessAsync("doc:search");
        await tracker.MarkSuccessAsync("doc:search");

        var entry = Assert.Single(Recorded(recorder));
        Assert.Equal(101, entry.SkillVersionId);
    }

    [Fact]
    public async Task 未登记的工具键与空登记不产生事件()
    {
        var recorder = Substitute.For<IAiSkillEventRecorder>();
        var tracker = new AiSkillGuidanceTracker(recorder, "session-a", 7);
        tracker.RegisterBoundTools(11, 101, ["", "   "]);

        await tracker.MarkSuccessAsync("doc:search");
        await tracker.MarkSuccessAsync("doc:read");

        Assert.Empty(Recorded(recorder));
        await recorder.DidNotReceiveWithAnyArgs().RecordAsync(default!, default);
    }

    [Fact]
    public void 装载与裁剪按版本跨尝试去重()
    {
        var tracker = new AiSkillGuidanceTracker(null, "session-a", 7);

        Assert.True(tracker.TryMarkLoad(101));
        Assert.False(tracker.TryMarkLoad(101));
        Assert.True(tracker.TryMarkLoad(202));

        Assert.True(tracker.TryMarkTrim(101));
        Assert.False(tracker.TryMarkTrim(101));
        // 装载与裁剪互不干扰：同版本可同时出现在两类事件中
        Assert.True(tracker.TryMarkTrim(202));
        Assert.True(tracker.TryMarkLoad(101) is false);
    }

    [Fact]
    public async Task 未装配事件写入端口时静默跳过()
    {
        var tracker = new AiSkillGuidanceTracker(null, "session-a", 7);
        tracker.RegisterBoundTools(11, 101, ["doc:search"]);

        var exception = await Record.ExceptionAsync(() => tracker.MarkSuccessAsync("doc:search"));

        Assert.Null(exception);
    }
}
