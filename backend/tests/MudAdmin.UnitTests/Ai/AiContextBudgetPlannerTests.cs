using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.UnitTests.Ai;

/// <summary>
/// 上下文预算/压缩算法单测（不触库）：
/// 验证保底轮次、附件证据链、悬空 assistant 三条不变量与触发水位口径。
/// </summary>
public sealed class AiContextBudgetPlannerTests
{
    private const string User = "user";
    private const string Assistant = "assistant";

    private readonly AiContextBudgetPlanner _planner = new();

    private static AiChatHistoryRow Row(long seq, string role, string content, string? attachments = null)
        => new(seq, role, content, attachments, null);

    /// <summary>构造 N 轮「user + assistant」等长历史（seq 从 1 开始）</summary>
    private static List<AiChatHistoryRow> Turns(int count, int contentLength)
    {
        var text = new string('内', contentLength);
        var rows = new List<AiChatHistoryRow>();
        for (var i = 0; i < count; i++)
        {
            rows.Add(Row(i * 2 + 1, User, text));
            rows.Add(Row(i * 2 + 2, Assistant, text));
        }
        return rows;
    }

    [Fact]
    public void 预算裁剪应保留最新后缀且首条为user()
    {
        var rows = new List<AiChatHistoryRow>
        {
            Row(1, User, "第一轮问题"),
            Row(2, Assistant, "第一轮回答"),
            Row(3, User, "第二轮问题"),
            Row(4, Assistant, "第二轮回答")
        };

        // 只够最新一轮：保留区必须以 user 开头
        var split = _planner.Split(rows, maxChars: 12, maxTokens: 0, policy: null);

        Assert.Equal([User, Assistant], split.Kept.Select(message => message.Role).ToArray());
        Assert.Equal(["第二轮问题", "第二轮回答"], split.Kept.Select(message => message.Content).ToArray());
        Assert.Equal(2, split.ThroughSeq);
        Assert.Equal(AiCompactionSources.Passive, split.Source);
    }

    [Fact]
    public void 预算不足且仅剩悬空assistant时应整体归入裁剪区()
    {
        var rows = new List<AiChatHistoryRow>
        {
            Row(1, User, "很长的问题" + new string('长', 20)),
            Row(2, Assistant, "短回答")
        };

        // 只放得下最后一条 assistant：它不能单独成为历史首条，必须前移进裁剪区
        var split = _planner.Split(rows, maxChars: 4, maxTokens: 0, policy: null);

        Assert.Empty(split.Kept);
        Assert.Equal([User, Assistant], split.Dropped.Select(message => message.Role).ToArray());
        Assert.Equal(2, split.ThroughSeq);
        Assert.Equal(AiCompactionSources.Passive, split.Source);
    }

    [Fact]
    public void 保底轮次之内的最近历史不应被裁掉()
    {
        var rows = Turns(2, 50);

        // 预算极小，但 MinKeptTurns=2（4 条消息）之内必须完整保留
        var split = _planner.Split(rows, maxChars: 1, maxTokens: 1,
            new AiCompactionPolicy(MinKeptTurns: 2, TriggerRatio: 0.7, TargetRatio: 0.5));

        Assert.Equal(4, split.Kept.Count);
        Assert.Empty(split.Dropped);
        Assert.Equal(0, split.ThroughSeq);
    }

    [Fact]
    public void 携带附件的消息不应因裁剪丢失()
    {
        var attachments = """[{"kind":"text","ossId":1,"name":"证据.txt"}]""";
        var rows = new List<AiChatHistoryRow>
        {
            Row(1, User, "带附件的问题", attachments),
            Row(2, Assistant, "回答一"),
            Row(3, User, "第二轮问题"),
            Row(4, Assistant, "第二轮回答")
        };

        // 预算只够最新一轮；附件轮次在正常裁剪边界之外，必须钉住保留
        var split = _planner.Split(rows, maxChars: 10, maxTokens: 400,
            new AiCompactionPolicy(MinKeptTurns: 1, TriggerRatio: 0.7, TargetRatio: 0.5));

        Assert.Equal(4, split.Kept.Count);
        Assert.Contains(split.Kept, message => message.Role == User && message.Content == "带附件的问题");
    }

    [Fact]
    public void 达到触发比应按目标水位压缩并标记trigger()
    {
        // 无 token 计数器时 token 口径退化为字符数
        var rows = Turns(2, 100);

        // 预算 400、触发比 0.5、目标比 0.5：总历史 400 >= 200 触发，保留区回落到 200
        var split = _planner.Split(rows, maxChars: 400, maxTokens: 400,
            new AiCompactionPolicy(MinKeptTurns: 0, TriggerRatio: 0.5, TargetRatio: 0.5));

        Assert.Equal(AiCompactionSources.Trigger, split.Source);
        Assert.True(split.Kept.Sum(message => message.Content.Length) <= 200);
        Assert.True(split.ThroughSeq > 0);
    }

    [Fact]
    public void 未发生裁剪时不应给出压缩来源()
    {
        var rows = Turns(1, 10);

        var split = _planner.Split(rows, maxChars: 4000, maxTokens: 0, policy: null);

        Assert.Equal(2, split.Kept.Count);
        Assert.Empty(split.Dropped);
        Assert.Equal(0, split.ThroughSeq);
        Assert.Null(split.Source);
    }

    [Fact]
    public void 注入token计数时应以token口径优先于字符口径()
    {
        // 每个字符按 4 token 计：字符预算充足但 token 预算先耗尽
        var planner = new AiContextBudgetPlanner(new FixedTokenCounter(4));
        var rows = new List<AiChatHistoryRow>
        {
            Row(1, User, "第一句"),
            Row(2, Assistant, "回复一"),
            Row(3, User, "第二句"),
            Row(4, Assistant, "回复二")
        };

        var split = planner.Split(rows, maxChars: 4000, maxTokens: 24, policy: null);

        Assert.Equal(2, split.Kept.Count);
        Assert.Equal("第二句", split.Kept[0].Content);
    }

    private sealed class FixedTokenCounter(int tokensPerChar) : IAiTokenCounter
    {
        public int Count(string text) => text.Length * tokensPerChar;

        public int CharsToTokens(int charCount) => charCount * tokensPerChar;
    }
}
