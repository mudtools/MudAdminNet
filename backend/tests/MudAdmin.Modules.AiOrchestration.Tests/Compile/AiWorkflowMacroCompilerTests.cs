using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Tests;

/// <summary>
/// 子图宏与分支门编译拒绝矩阵（S3b）：覆盖 parentId 归属、宏嵌套/Begin 入域/跨作用域边、
/// 子图结构（空/入口/出口/不可达/fan_out·fan_in/terminal）、Loop 终止条件与 maxIterations 上限、
/// Switch/Categorize/Scored 短语法校验、分层静态环拒绝，以及合法宏图的正向通过用例。
/// </summary>
public sealed class AiWorkflowMacroCompilerTests
{
    private readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    private readonly AiWorkflowCompiler _smallMaxCompiler = AiWorkflowCompilerForTest.Create(maxLoopIterations: 2);

    [Fact]
    public void 合法_Loop_子图应编译通过()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":3}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"第一步"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"第二步"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2")));

        Assert.True(result.Success);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void 合法_Parallel_子图应编译通过()
    {
        var result = Compile(
            N(Begin("b"), Parallel("p", """{"itemsTemplate":"[\"a\",\"b\"]","maxConcurrency":2}"""),
                Child("c1", AiNodeTypes.Message, "p", """{"template":"处理 {{item}}"}"""),
                Child("c2", AiNodeTypes.Message, "p", """{"template":"完成"}"""),
                Message("m", """{"template":"结束","terminal":true}""")),
            E(Seq("b", "p"), Seq("p", "m"), Seq("c1", "c2")));

        Assert.True(result.Success);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void 合法分支门短语法应编译通过()
    {
        var switchGraph = Compile(
            N(Begin("b"), Switch("s", """{"source":"{{sys.query}}"}"""),
                Message("d1", """{"template":"命中"}"""), Message("d2", """{"template":"默认"}""")),
            E(Seq("b", "s"), Branch("s", "d1", "eq \"a\""), Branch("s", "d2", null)));
        Assert.True(switchGraph.Success);
        Assert.Empty(switchGraph.Issues);

        var categorizeGraph = Compile(
            N(Begin("b"), Categorize("g", """{"text":"hello world"}"""),
                Message("d1", """{"template":"命中"}"""), Message("d2", """{"template":"默认"}""")),
            E(Seq("b", "g"), Branch("g", "d1", "kw world"), Branch("g", "d2", null)));
        Assert.True(categorizeGraph.Success);
        Assert.Empty(categorizeGraph.Issues);

        var scoredGraph = _compiler.Compile(new AiWorkflowDsl(
            AiWorkflowDsl.SupportedSchemaVersion,
            [Begin("b"), Scored("r", """{"score":"{{score}}"}"""),
                Message("d1", """{"template":"高分"}"""), Message("d2", """{"template":"默认"}""")],
            [Seq("b", "r"), Branch("r", "d1", "band 90..100"), Branch("r", "d2", null)],
            new Dictionary<string, AiWorkflowVariable> { ["score"] = new("number", Params("95")) }));
        Assert.True(scoredGraph.Success);
        Assert.Empty(scoredGraph.Issues);
    }

    [Fact]
    public void parentId_未知或非宏应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c", AiNodeTypes.Message, "ghost", """{"template":"x"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroParentUnknown);
    }

    [Fact]
    public void 宏嵌套应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("lo", """{"iterations":1}"""),
                Child("li", AiNodeTypes.Loop, "lo", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "li", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "li", """{"template":"b"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "lo"), Seq("lo", "m"), Seq("c1", "c2")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
    }

    [Fact]
    public void Begin_作为子节点应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("bb", AiNodeTypes.Begin, "l"),
                Child("c", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("bb", "c")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
    }

    [Fact]
    public void 跨作用域边应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2"), Seq("c2", "m")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
    }

    [Fact]
    public void 空子图应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
    }

    [Fact]
    public void 子图入口不唯一应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
    }

    [Fact]
    public void 子图存在不可达节点应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b"}"""),
                Child("c3", AiNodeTypes.Message, "l", """{"template":"c"}"""),
                Child("c4", AiNodeTypes.Message, "l", """{"template":"d"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"),
                Seq("c1", "c2"), Seq("c3", "c4"), Seq("c4", "c3")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.GraphCycle);
    }

    [Fact]
    public void 子图出口为_0_的静态环应同时拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b"}"""),
                Child("c3", AiNodeTypes.Message, "l", """{"template":"c"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"),
                Seq("c1", "c2"), Seq("c2", "c3"), Seq("c3", "c2")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.GraphCycle);
    }

    [Fact]
    public void 宏内_fan_out_或_fan_in_应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b"}"""),
                Child("c3", AiNodeTypes.Message, "l", """{"template":"c"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"),
                FanOut("c1", "c2"), FanIn("c2", "c3")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
    }

    [Fact]
    public void 子节点声明_terminal_应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b","terminal":true}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroScopeInvalid);
    }

    [Fact]
    public void Loop_缺少终止条件应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Loop("l", "{}"),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.MacroTerminationMissing);
    }

    [Fact]
    public void Loop_maxIterations_超部署上限应拒绝()
    {
        var result = _smallMaxCompiler.Compile(CompileDsl(
            N(Begin("b"), Loop("l", """{"iterations":1,"maxIterations":3}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"b"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2"))));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamRange);
    }

    [Theory]
    [InlineData(AiNodeTypes.Switch, """{"source":"{{sys.query}}"}""", "score >= 1")]
    [InlineData(AiNodeTypes.Categorize, """{"text":"hello"}""", "eq 1")]
    [InlineData(AiNodeTypes.Scored, """{"score":"1"}""", "band 9..3")]
    public void 分支门条件短语法非法应映射_GateConditionSyntax(string gateType, string parameters, string condition)
    {
        var result = _compiler.Compile(new AiWorkflowDsl(
            AiWorkflowDsl.SupportedSchemaVersion,
            [Begin("b"), Child("g", gateType, null, parameters),
                Message("d1", """{"template":"一"}"""), Message("d2", """{"template":"二"}""")],
            [Seq("b", "g"), Branch("g", "d1", condition), Branch("g", "d2", null)]));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.GateConditionSyntax);
    }

    [Fact]
    public void Parallel_缺少_itemsTemplate_应拒绝()
    {
        var result = Compile(
            N(Begin("b"), Parallel("p", "{}"),
                Child("c1", AiNodeTypes.Message, "p", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "p", """{"template":"b"}"""),
                Message("m", """{"template":"done","terminal":true}""")),
            E(Seq("b", "p"), Seq("p", "m"), Seq("c1", "c2")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamRequired);
    }

    [Fact]
    public void 顶层静态环应仍被分层拒环拒绝()
    {
        var result = Compile(
            N(Begin("b"), Message("m1", """{"template":"a"}"""), Message("m2", """{"template":"b"}""")),
            E(Seq("b", "m1"), Seq("m1", "m2"), Seq("m2", "m1")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.GraphCycle);
    }

    private AiOrchestrationCompileResult Compile(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges)
        => _compiler.Compile(CompileDsl(nodes, edges));

    private static AiWorkflowDsl CompileDsl(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges)
        => new(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges);

    private static AiWorkflowNode[] N(params AiWorkflowNode[] nodes) => nodes;

    private static AiWorkflowEdge[] E(params AiWorkflowEdge[] edges) => edges;

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Loop(string id, string parameters) =>
        new(id, AiNodeTypes.Loop, $"{id}-循环", Params(parameters));

    private static AiWorkflowNode Parallel(string id, string parameters) =>
        new(id, AiNodeTypes.Parallel, $"{id}-并行", Params(parameters));

    private static AiWorkflowNode Switch(string id, string parameters) =>
        new(id, AiNodeTypes.Switch, $"{id}-等值分支", Params(parameters));

    private static AiWorkflowNode Categorize(string id, string parameters) =>
        new(id, AiNodeTypes.Categorize, $"{id}-关键字分类", Params(parameters));

    private static AiWorkflowNode Scored(string id, string parameters) =>
        new(id, AiNodeTypes.Scored, $"{id}-评分分档", Params(parameters));

    private static AiWorkflowNode Message(string id, string parameters) =>
        new(id, AiNodeTypes.Message, $"{id}-消息", Params(parameters));

    private static AiWorkflowNode Child(string id, string type, string? parentId, string? parameters = null)
        => parameters is null
            ? new AiWorkflowNode(id, type, $"{id}-{type}", ParentId: parentId)
            : new AiWorkflowNode(id, type, $"{id}-{type}", Params(parameters), ParentId: parentId);

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);

    private static AiWorkflowEdge Branch(string from, string to, string? condition) =>
        new(from, to, AiEdgeKinds.Branch, condition);

    private static AiWorkflowEdge FanOut(string from, string to) => new(from, to, AiEdgeKinds.FanOut);

    private static AiWorkflowEdge FanIn(string from, string to) => new(from, to, AiEdgeKinds.FanIn);

    private static JsonElement Params(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
