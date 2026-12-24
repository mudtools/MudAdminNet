using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Tests;

/// <summary>DSL 归一化与语义哈希口径：稳定序、layout 排除、幂等。</summary>
public sealed class AiWorkflowDslCodecTests
{
    [Fact]
    public void 语义哈希与书写顺序无关()
    {
        var first = new AiWorkflowDsl(1, [Node("b", AiNodeTypes.Begin), Node("m", AiNodeTypes.Message)], [Seq("b", "m")]);
        var second = new AiWorkflowDsl(1, [Node("m", AiNodeTypes.Message), Node("b", AiNodeTypes.Begin)], [Seq("b", "m")]);

        Assert.Equal(AiWorkflowDslCodec.SemanticHash(first), AiWorkflowDslCodec.SemanticHash(second));
    }

    [Fact]
    public void layout_不参与语义哈希但随草稿保留()
    {
        var bare = new AiWorkflowDsl(1, [Node("b", AiNodeTypes.Begin)], []);
        var withLayout = bare with
        {
            Layout = new Dictionary<string, AiWorkflowLayoutItem> { ["b"] = new(120, 80) },
        };

        Assert.Equal(AiWorkflowDslCodec.SemanticHash(bare), AiWorkflowDslCodec.SemanticHash(withLayout));
        Assert.NotNull(withLayout.Layout);
    }

    [Fact]
    public void 语义变化必须改变哈希()
    {
        var baseDsl = new AiWorkflowDsl(1, [Node("b", AiNodeTypes.Begin)], []);
        var changed = baseDsl with { Nodes = [Node("b", AiNodeTypes.Message)] };

        Assert.NotEqual(AiWorkflowDslCodec.SemanticHash(baseDsl), AiWorkflowDslCodec.SemanticHash(changed));
    }

    [Fact]
    public void Normalize_应去空白并统一边语义与变量类型()
    {
        var normalized = AiWorkflowDslCodec.Normalize(new AiWorkflowDsl(
            1,
            [new AiWorkflowNode(" b ", AiNodeTypes.Begin, " 开始 ")],
            [new AiWorkflowEdge(" b ", " m ", "SEQUENTIAL")],
            new Dictionary<string, AiWorkflowVariable> { [" v "] = new("STRING") }));

        Assert.Equal("b", normalized.Nodes[0].NodeId);
        Assert.Equal("sequential", normalized.Edges[0].Kind);
        Assert.Equal("string", normalized.Variables!["v"].Type);
    }

    [Fact]
    public void Normalize_应幂等()
    {
        var once = AiWorkflowDslCodec.Normalize(new AiWorkflowDsl(
            1,
            [new AiWorkflowNode(" b ", AiNodeTypes.Begin, " 开始 ")],
            [new AiWorkflowEdge(" b ", " m ", "SEQUENTIAL")]));

        var twice = AiWorkflowDslCodec.Normalize(once);

        Assert.Equal(once.Nodes[0].NodeId, twice.Nodes[0].NodeId);
        Assert.Equal(once.Edges[0].Kind, twice.Edges[0].Kind);
    }

    private static AiWorkflowNode Node(string id, string type) => new(id, type, $"{id}-{type}");

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);
}
