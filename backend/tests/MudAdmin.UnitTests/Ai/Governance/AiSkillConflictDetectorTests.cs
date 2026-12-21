using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>技能冲突检测：共同意图 + 标签 Jaccard ≥ 0.5 才判定用途重叠，判定式可计算可测试。</summary>
public sealed class AiSkillConflictDetectorTests
{
    private static AiSkillMetadata Metadata(string[] intents, string[] tags) => new()
    {
        Intents = intents,
        Tags = tags
    };

    [Fact]
    public void 共同意图且标签高度相似时判定重叠()
    {
        var conflicts = AiSkillConflictDetector.FindConflicts(
            [Metadata(["报表"], ["报表", "数据"]), Metadata(["报表", "分析"], ["报表", "数据", "统计"])],
            ["技能A", "技能B"]);

        var conflict = Assert.Single(conflicts);
        Assert.Equal("技能A", conflict.LeftName);
        Assert.Equal("技能B", conflict.RightName);
        Assert.Contains("报表", conflict.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void 标签相似度达到零点五边界仍判定重叠()
    {
        var similarity = AiSkillConflictDetector.TagSimilarity(["a", "b"], ["a", "b", "c", "d"]);

        Assert.Equal(0.5, similarity);
        var conflicts = AiSkillConflictDetector.FindConflicts(
            [Metadata(["报表"], ["a", "b"]), Metadata(["报表"], ["a", "b", "c", "d"])],
            ["技能A", "技能B"]);
        Assert.Single(conflicts);
    }

    [Fact]
    public void 仅标签相似但无共同意图时不判定重叠()
    {
        var conflicts = AiSkillConflictDetector.FindConflicts(
            [Metadata(["报表"], ["报表", "数据"]), Metadata(["可视化"], ["报表", "数据"])],
            ["技能A", "技能B"]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void 仅有共同意图但标签相似度不足时不判定重叠()
    {
        var conflicts = AiSkillConflictDetector.FindConflicts(
            [Metadata(["报表"], ["a", "b"]), Metadata(["报表"], ["a", "c"])],
            ["技能A", "技能B"]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void 双侧标签为空时不推断为相似()
    {
        Assert.Equal(0, AiSkillConflictDetector.TagSimilarity([], []));
        var conflicts = AiSkillConflictDetector.FindConflicts(
            [Metadata(["报表"], []), Metadata(["报表"], [])],
            ["技能A", "技能B"]);

        Assert.Empty(conflicts);
    }

    [Fact]
    public void 名字与元数据数量不一致时拒绝检测()
    {
        Assert.Throws<ArgumentException>(() =>
            AiSkillConflictDetector.FindConflicts([Metadata([], [])], ["技能A", "技能B"]));
    }
}
