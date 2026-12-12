using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// rerank 分数归一化（PRD-25 §4.5）：不同 rerank 服务分数量纲不一致（0~1 / 0~100 / 对数几率），
/// 必须先 min-max 到 [0,1] 再与融合分比较，否则换模型会静默改变排序口径。
/// </summary>
public sealed class AiRerankScoreNormalizerTests
{
    private static readonly double[] RoutineScores = [0.9d, 0.1d, 0.5d];
    private static readonly double[] WideRangeScores = [80d, 20d];

    [Fact]
    public void 常规分数应线性归一到零到一区间()
    {
        var normalized = AiRerankScoreNormalizer.Normalize(RoutineScores);

        Assert.Equal(1.0, normalized[0], 6);
        Assert.Equal(0.0, normalized[1], 6);
        Assert.Equal(0.5, normalized[2], 6);
    }

    [Fact]
    public void 超过一的原始量纲也应压到零到一()
    {
        var normalized = AiRerankScoreNormalizer.Normalize(WideRangeScores);

        Assert.Equal(1.0, normalized[0], 6);
        Assert.Equal(0.0, normalized[1], 6);
    }

    [Fact]
    public void 单条候选原样返回()
    {
        var normalized = AiRerankScoreNormalizer.Normalize([3.7]);

        Assert.Equal([3.7], normalized);
    }

    [Fact]
    public void 全同分无法区分时应原样返回而不是全部归零()
    {
        var normalized = AiRerankScoreNormalizer.Normalize([2d, 2d, 2d]);

        Assert.Equal([2d, 2d, 2d], normalized);
    }

    [Fact]
    public void 非有限值不得参与跨度计算且保持原值()
    {
        var normalized = AiRerankScoreNormalizer.Normalize([double.NaN, 0d, 10d]);

        Assert.True(double.IsNaN(normalized[0]));
        Assert.Equal(0.0, normalized[1], 6);
        Assert.Equal(1.0, normalized[2], 6);
    }

    [Fact]
    public void 字典归一化应保持键序()
    {
        var normalized = AiRerankScoreNormalizer.Normalize(
            new Dictionary<int, double> { [7] = 4d, [3] = 0d, [9] = 8d });

        Assert.Equal([7, 3, 9], normalized.Keys);
        Assert.Equal(0.5, normalized[7], 6);
        Assert.Equal(0.0, normalized[3], 6);
        Assert.Equal(1.0, normalized[9], 6);
    }
}
