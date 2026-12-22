using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// 轮级装配计划：确定性排序（显式引用优先 → priority 降序 → version_no 降序）与两刀裁剪（数量 / 字符）。
/// </summary>
public sealed class AiSkillTurnPlannerTests
{
    private static readonly string[] ExpectedExplicitOrder = ["c", "a", "b"];
    private static readonly string[] ExpectedPriorityOrder =
        ["高优先级新版", "高优先级旧版", "低优先级新版", "零优先级"];
    private static readonly int[] FirstTwoIndexes = [0, 1];
    private static readonly int[] FirstIndex = [0];

    private static AiPublishedSkill Package(long id, string name, int version, int priority = 0) =>
        new(id, id, name, version, $"{name} 描述", $"{name} 正文", [],
            Metadata: new AiSkillMetadata { Priority = priority });

    [Fact]
    public void 显式引用优先且保持引用给出的顺序()
    {
        var packages = new[]
        {
            Package(1, "a", 1),
            Package(2, "b", 1),
            Package(3, "c", 1)
        };

        var ordered = AiSkillTurnPlanner.Order(packages, [3, 1]);

        Assert.Equal(ExpectedExplicitOrder, ordered.Select(item => item.Name));
    }

    [Fact]
    public void 未显式引用时按优先级降序再按版本号降序()
    {
        var packages = new[]
        {
            Package(1, "低优先级新版", 9, priority: 1),
            Package(2, "高优先级旧版", 2, priority: 5),
            Package(3, "高优先级新版", 3, priority: 5),
            Package(4, "零优先级", 7, priority: 0)
        };

        var ordered = AiSkillTurnPlanner.Order(packages, []);

        Assert.Equal(
            ExpectedPriorityOrder,
            ordered.Select(item => item.Name));
    }

    [Fact]
    public void 超数量上限时从装配顺序尾部裁剪并记录原因()
    {
        var ordered = new[] { Package(1, "甲", 1), Package(2, "乙", 1), Package(3, "丙", 1) };

        var (loaded, trimmed) = AiSkillTurnPlanner.Plan(ordered, [10, 10, 10], maxSkills: 2, maxTotalChars: 100);

        Assert.Equal(FirstTwoIndexes, loaded);
        var item = Assert.Single(trimmed);
        Assert.Equal("丙", item.Name);
        Assert.Equal(AiSkillTurnPlanner.TrimReasonCount, item.Reason);
    }

    [Fact]
    public void 超字符总预算时裁剪并记录原因()
    {
        var ordered = new[] { Package(1, "甲", 1), Package(2, "乙", 1), Package(3, "丙", 1) };

        var (loaded, trimmed) = AiSkillTurnPlanner.Plan(ordered, [30, 30, 30], maxSkills: 5, maxTotalChars: 70);

        Assert.Equal(FirstTwoIndexes, loaded);
        var item = Assert.Single(trimmed);
        Assert.Equal("丙", item.Name);
        Assert.Equal(AiSkillTurnPlanner.TrimReasonChars, item.Reason);
    }

    [Fact]
    public void 首个技能单条超预算仍装载避免整轮无技能上下文()
    {
        var ordered = new[] { Package(1, "长技能", 1), Package(2, "短技能", 1) };

        var (loaded, trimmed) = AiSkillTurnPlanner.Plan(ordered, [500, 10], maxSkills: 5, maxTotalChars: 100);

        Assert.Equal(FirstIndex, loaded);
        var item = Assert.Single(trimmed);
        Assert.Equal("短技能", item.Name);
        Assert.Equal(AiSkillTurnPlanner.TrimReasonChars, item.Reason);
    }

    [Fact]
    public void 预算充足时不裁剪()
    {
        var ordered = new[] { Package(1, "甲", 1), Package(2, "乙", 1) };

        var (loaded, trimmed) = AiSkillTurnPlanner.Plan(ordered, [10, 10], maxSkills: 5, maxTotalChars: 100);

        Assert.Equal(FirstTwoIndexes, loaded);
        Assert.Empty(trimmed);
    }
}
