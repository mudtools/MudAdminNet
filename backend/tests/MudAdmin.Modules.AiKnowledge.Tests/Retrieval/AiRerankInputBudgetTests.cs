using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 送排体积收敛：单条截断、总量预算用尽停止追加、第一条无条件入选与下标对齐。
/// </summary>
public sealed class AiRerankInputBudgetTests
{
    private static readonly string[] FullContents = ["甲", "乙丙", "丁"];
    private static readonly string[] TotalContents = ["一二三四五", "六七八九十", "甲乙丙"];
    private static readonly string[] TotalExpected = ["一二三四五", "六七八九十"];
    private static readonly int[] FullIndexes = [0, 1, 2];
    private static readonly int[] PairIndexes = [0, 1];
    private static readonly int[] SingleIndex = [0];
    private static readonly string[] FallbackContents = ["文本"];

    [Fact]
    public void 预算充足时应全量入选且下标对齐()
    {
        var (inputs, indexes, trimmed) = AiRerankInputBudget.Build(FullContents, 1500, 20000);

        Assert.Equal(FullContents, inputs);
        Assert.Equal(FullIndexes, indexes);
        Assert.False(trimmed);
    }

    [Fact]
    public void 单条超长应先截断再送排()
    {
        var contents = new[] { new string('长', 100), "短" };

        var (inputs, indexes, trimmed) = AiRerankInputBudget.Build(contents, 10, 20000);

        Assert.Equal(10, inputs[0].Length);
        Assert.Equal("短", inputs[1]);
        Assert.Equal(PairIndexes, indexes);
        Assert.True(trimmed);
    }

    [Fact]
    public void 总量预算用尽时应停止追加但保留已入选()
    {
        var (inputs, indexes, trimmed) = AiRerankInputBudget.Build(TotalContents, 1500, 10);

        Assert.Equal(TotalExpected, inputs);
        Assert.Equal(PairIndexes, indexes);
        Assert.True(trimmed);
    }

    [Fact]
    public void 第一条无条件入选即使超出总预算()
    {
        var contents = new[] { "一二三四五六七八九十", "甲" };

        var (inputs, indexes, trimmed) = AiRerankInputBudget.Build(contents, 1500, 5);

        Assert.Single(inputs);
        Assert.Equal(SingleIndex, indexes);
        Assert.True(trimmed);
    }

    [Fact]
    public void 空输入或非法预算不应抛错()
    {
        var empty = AiRerankInputBudget.Build(Array.Empty<string>(), 1500, 20000);

        Assert.Empty(empty.Inputs);
        Assert.Empty(empty.Indexes);
        Assert.False(empty.Trimmed);

        // 预算为 0/负数时按最小口径（单条 1 字符）降级，而不是抛异常。
        var fallback = AiRerankInputBudget.Build(FallbackContents, 0, 0);
        Assert.Single(fallback.Inputs);
        Assert.Equal(1, fallback.Inputs[0].Length);
        Assert.True(fallback.Trimmed);
    }
}
