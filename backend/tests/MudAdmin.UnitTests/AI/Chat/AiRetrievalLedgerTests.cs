using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI.Chat.Turns;
using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// Agentic 检索账本：命中去重取最高分正文、精读补全、重复调用第 N 次拦截、
/// 墙钟判定与「无新增命中」停滞检测。
/// </summary>
public sealed class AiRetrievalLedgerTests
{
    private static AiChatCitation Citation(long chunkId, double score, string content = "正文")
        => new(1, "库A", 2, "甲.md", chunkId, 3, content, score, "CODE-A");

    [Fact]
    public void 重复登记同一分段_编号不变且保留最高分正文()
    {
        var ledger = new AiRetrievalLedger();

        var first = ledger.Register(Citation(10, 0.5, "短"), "摘要", "短");
        var second = ledger.Register(Citation(10, 0.9, "更完整的正文"), "摘要", "更完整的正文");
        var third = ledger.Register(Citation(10, 0.7, "中等正文"), "摘要", "中等正文");

        Assert.Equal(first.Entry.IdNumber, second.Entry.IdNumber);
        Assert.Equal(first.Entry.IdNumber, third.Entry.IdNumber);
        // 只保留首次编号 + 最高分对应正文；后续低分不得回退
        Assert.Equal(0.9, third.Entry.Score);
        Assert.Equal("更完整的正文", third.Entry.Content);
        Assert.Single(ledger.Snapshot());
        Assert.Equal("更完整的正文".Length, ledger.TotalChars);
    }

    [Fact]
    public void 精读已登记分段_仅在正文更长时补全()
    {
        var ledger = new AiRetrievalLedger();

        ledger.RegisterRead(10, 2, 1, "库A", 3, "甲.md", "CODE-A", "第5节", "正文", maxContentChars: 8_000);
        var upgraded = ledger.RegisterRead(10, 2, 1, "库A", 3, "甲.md", "CODE-A", "第5节",
            "更完整的精读正文", maxContentChars: 8_000);

        Assert.Equal("更完整的精读正文", upgraded.Entry.Content);
        var entry = ledger.Snapshot().Single();
        Assert.Equal(1, entry.IdNumber);
        Assert.Equal("更完整的精读正文".Length, ledger.TotalChars);
    }

    [Fact]
    public void 精读补全正文时_空片段一并填补()
    {
        var ledger = new AiRetrievalLedger();

        ledger.RegisterRead(10, 2, 1, "库A", 3, "甲.md", "CODE-A", "第5节", string.Empty);
        var upgraded = ledger.RegisterRead(10, 2, 1, "库A", 3, "甲.md", "CODE-A", "第5节", "精读正文");

        Assert.Equal("精读正文", upgraded.Entry.Snippet);
        // 已有非空片段不被覆盖
        ledger.RegisterRead(11, 2, 1, "库A", 4, "甲.md", "CODE-A", "第6节", "原片段");
        var kept = ledger.RegisterRead(11, 2, 1, "库A", 4, "甲.md", "CODE-A", "第6节", "更长的精读正文");
        Assert.Equal("原片段", kept.Entry.Snippet);
    }

    [Fact]
    public void 重复调用护栏_第N次被拦截且计数不超限()
    {
        var ledger = new AiRetrievalLedger();

        Assert.True(ledger.TryBeginSameCall("search_knowledge|报销", 2));
        Assert.True(ledger.TryBeginSameCall("search_knowledge|报销", 2));
        Assert.False(ledger.TryBeginSameCall("search_knowledge|报销", 2));
        Assert.False(ledger.TryBeginSameCall("search_knowledge|报销", 2));
        // 不同参数互不影响
        Assert.True(ledger.TryBeginSameCall("search_knowledge|差旅", 2));
    }

    [Fact]
    public void 墙钟未开始或未超限_不判定耗尽()
    {
        var clock = new FakeTimeProvider();
        var ledger = new AiRetrievalLedger(clock);

        Assert.False(ledger.IsWallClockExceeded(TimeSpan.FromSeconds(30)));
        ledger.MarkSearchStarted();
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(ledger.IsWallClockExceeded(TimeSpan.FromSeconds(30)));
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.True(ledger.IsWallClockExceeded(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void 无时间源时墙钟恒不超限()
    {
        var ledger = new AiRetrievalLedger();
        ledger.MarkSearchStarted();

        Assert.False(ledger.IsWallClockExceeded(TimeSpan.Zero));
    }

    [Fact]
    public void 连续无新增命中_达阈值后提示一次且有新增即复位()
    {
        var ledger = new AiRetrievalLedger();

        ledger.CompleteSearchCall(hasNewHits: true);
        ledger.CompleteSearchCall(hasNewHits: false);
        Assert.False(ledger.TryConsumeStallHint());

        ledger.CompleteSearchCall(hasNewHits: false);
        Assert.True(ledger.TryConsumeStallHint());
        Assert.False(ledger.TryConsumeStallHint());

        // 提示每次尝试只服务一次：后续恢复命中再停滞也不再重复刷屏
        ledger.CompleteSearchCall(hasNewHits: true);
        ledger.CompleteSearchCall(hasNewHits: false);
        ledger.CompleteSearchCall(hasNewHits: false);
        Assert.False(ledger.TryConsumeStallHint());
    }

    [Fact]
    public void 未读提示只消费一次且随精读撤销不再出现()
    {
        var ledger = new AiRetrievalLedger();
        ledger.RegisterRead(10, 2, 1, "库A", 3, "甲.md", "CODE-A", "第5节", "正文");
        ledger.RegisterRead(11, 2, 1, "库A", 4, "乙.md", "CODE-B", "第6节", "正文2");

        Assert.False(ledger.TryConsumeUnreadHint());
        ledger.RegisterRead(12, 2, 1, "库A", 5, "丙.md", "CODE-C", "第7节", "正文3");
        Assert.True(ledger.TryConsumeUnreadHint());
        Assert.False(ledger.TryConsumeUnreadHint());
        Assert.Equal(3, ledger.UnreadFileNames().Count);
    }

    [Fact]
    public void 相同分段相同正文哈希视为已下发_新文本编号不变且计新增()
    {
        var ledger = new AiRetrievalLedger();

        var first = ledger.Register(Citation(10, 0.8, "同样正文"), "摘要", "同样正文");
        var repeat = ledger.Register(Citation(10, 0.8, "同样正文"), "摘要", "同样正文");
        var changed = ledger.Register(Citation(10, 0.8, "更新后的正文"), "摘要", "更新后的正文");

        Assert.True(first.IsNewContent);
        Assert.False(repeat.IsNewContent);
        Assert.True(changed.IsNewContent);
        Assert.Equal(1, repeat.Entry.IdNumber);
        Assert.Equal(1, changed.Entry.IdNumber);
        Assert.Equal(2, ledger.ServedCount);
        Assert.Single(ledger.Snapshot());
    }
}
