using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.UnitTests.SharedKernel.TreeImport;

/// <summary>规划器：自动补齐、前缀复用、冲突判定、歧义路径、排序与输出顺序。</summary>
public class TreeImportPlannerTests
{
    private const int MaxDepth = TreeImportLimits.MaxDepth;

    private static readonly int[] DepthSequence = [1, 2, 3];

    private static readonly int[] OrderSequence = [1, 1, 9];

    private static TreeImportInput Row(int rowNumber, params string[] segments)
        => new(rowNumber, segments, null);

    private static TreeImportNode Node(long id, long parentId, string name) => new(id, parentId, name);

    [Fact]
    public void 缺失中间层应自动补齐并标记为补()
    {
        var plan = TreeImportPlanner.Plan([Row(1, "A", "B", "C")], [], MaxDepth);

        Assert.Empty(plan.Errors);
        Assert.Equal(3, plan.Nodes.Count);
        Assert.All(plan.Nodes.Take(2), node => Assert.Equal(TreeImportNodeKind.Supplement, node.Kind));
        Assert.Equal(TreeImportNodeKind.New, plan.Nodes[2].Kind);
        Assert.Equal(DepthSequence, plan.Nodes.Select(node => node.Depth));
        Assert.Equal("A/B/C", plan.Nodes[2].Path);
    }

    [Fact]
    public void 命中库内前缀应复用并登记祖先映射()
    {
        var existing = new[] { Node(10, 0, "A"), Node(11, 10, "B") };

        var plan = TreeImportPlanner.Plan([Row(1, "A", "B", "D")], existing, MaxDepth);

        Assert.Single(plan.Nodes);
        var leaf = plan.Nodes[0];
        Assert.Equal("D", leaf.Name);
        Assert.Equal(3, leaf.Depth);
        Assert.Equal(10, plan.ExistingIdByPath["A"]);
        Assert.Equal(11, plan.ExistingIdByPath["A/B"]);
    }

    [Fact]
    public void 叶节点命中库内同名应报DUPLICATE_EXISTING()
    {
        var existing = new[] { Node(10, 0, "A") };

        var plan = TreeImportPlanner.Plan([Row(1, "A")], existing, MaxDepth);

        Assert.Empty(plan.Nodes);
        Assert.Equal(TreeImportErrorCodes.DuplicateExisting, Assert.Single(plan.Errors).Code);
    }

    [Fact]
    public void 同批次重复父与名应报DUPLICATE_IN_SHEET()
    {
        var plan = TreeImportPlanner.Plan([Row(1, "A", "B"), Row(2, "A", "B")], [], MaxDepth);

        Assert.Equal(TreeImportErrorCodes.DuplicateInSheet, Assert.Single(plan.Errors).Code);
        Assert.Equal(2, Assert.Single(plan.Errors).RowNumber);
    }

    [Fact]
    public void 同父多个同名库内节点应报AMBIGUOUS_PARENT()
    {
        var existing = new[] { Node(20, 0, "X"), Node(21, 0, "X") };

        var plan = TreeImportPlanner.Plan([Row(1, "X", "Y")], existing, MaxDepth);

        Assert.Empty(plan.Nodes);
        Assert.Equal(TreeImportErrorCodes.AmbiguousParent, Assert.Single(plan.Errors).Code);
    }

    [Fact]
    public void 判重要忽略大小写且不同父同名放行()
    {
        var existing = new[] { Node(10, 0, "A") };
        var inputs = new[] { Row(1, "a", "X"), Row(2, "B", "x") };

        var plan = TreeImportPlanner.Plan(inputs, existing, MaxDepth);

        Assert.Empty(plan.Errors);
        Assert.Equal(3, plan.Nodes.Count);
        Assert.Equal(2, plan.Nodes.Count(node => node.Kind == TreeImportNodeKind.New));
        Assert.Contains(plan.Nodes, node => node.Name == "X");
        Assert.Contains(plan.Nodes, node => node.Name == "x");
    }

    [Fact]
    public void 用户排序只作用于叶子且补齐层按同级自增()
    {
        var input = new TreeImportInput(1, ["A", "B", "C"], 9);

        var plan = TreeImportPlanner.Plan([input], [], MaxDepth);

        Assert.Equal(OrderSequence, plan.Nodes.Select(node => node.Order));
    }

    [Fact]
    public void 叶子缺省排序应按父级各自从一起增()
    {
        var plan = TreeImportPlanner.Plan(
            [Row(1, "A", "X"), Row(2, "A", "Y"), Row(3, "B", "Z")], [], MaxDepth);

        var orders = plan.Nodes.Where(node => node.Kind == TreeImportNodeKind.New)
            .ToDictionary(node => node.Name, node => node.Order);

        Assert.Equal(1, orders["X"]);
        Assert.Equal(2, orders["Y"]);
        Assert.Equal(1, orders["Z"]);
    }

    [Fact]
    public void 超深行应报错且不产出节点()
    {
        var deep = string.Join(TreeImportParser.Separator,
            Enumerable.Range(1, MaxDepth + 1).Select(i => $"L{i}").ToArray());
        var segments = deep.Split(TreeImportParser.Separator);

        var plan = TreeImportPlanner.Plan([new TreeImportInput(1, segments, null)], [], MaxDepth);

        Assert.Empty(plan.Nodes);
        Assert.Equal(TreeImportErrorCodes.DepthExceeded, Assert.Single(plan.Errors).Code);
    }
}
