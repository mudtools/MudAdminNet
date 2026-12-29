using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Dsl;

namespace MudAdmin.Modules.AiOrchestration.Tests;

/// <summary>
/// 编译拒绝矩阵用例：覆盖方案评审要求的必测清单（未知类型/参数、环、缺 Begin、终态、扇出配对、
/// 未知变量与函数、条件引用、同类型多实例缺 nodeId、schemaVersion），并补齐输入规则与模板引用。
/// </summary>
public sealed class AiWorkflowCompilerTests
{
    private readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public void 合法最小图应编译通过()
    {
        var result = Compile(
            N(Begin("b"), Message("m", """{"template":"你好"}""")),
            E(Seq("b", "m")));

        Assert.True(result.Success);
        Assert.Empty(result.Issues);
        Assert.Equal(AiWorkflowDsl.SupportedSchemaVersion, result.SchemaVersion);
        Assert.Equal(AiWorkflowDslCodec.CompilerVersion, result.CompilerVersion);
        Assert.NotNull(result.SemanticHash);
    }

    [Fact]
    public void 同类型多实例只需唯一_nodeId_即可通过()
    {
        var result = Compile(
            N(Begin("b"), Message("m1", """{"template":"a"}"""), Message("m2", """{"template":"b"}""")),
            E(Seq("b", "m1"), Seq("m1", "m2")));

        Assert.True(result.Success);
    }

    [Fact]
    public void 空DSL与空节点集应被拒绝()
    {
        Assert.Contains(_compiler.Compile((AiWorkflowDsl?)null)!.Issues,
            issue => issue.Code == AiWorkflowCompileCodes.DslInvalid);

        var empty = _compiler.Compile(new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion, [], []));
        Assert.False(empty.Success);
        Assert.Contains(empty.Issues, issue => issue.Code == AiWorkflowCompileCodes.DslInvalid);
    }

    [Fact]
    public void 不支持的_schemaVersion_应被拒绝()
    {
        var result = _compiler.Compile(new AiWorkflowDsl(
            AiWorkflowDsl.SupportedSchemaVersion + 1,
            [Begin("b"), Message("m", """{"template":"x"}""")],
            [Seq("b", "m")]));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.SchemaVersionUnsupported);
    }

    [Fact]
    public void 未知节点类型应被拒绝()
    {
        var result = Compile(N(Begin("b"), Node("x", "Mystery")), E(Seq("b", "x")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeTypeUnknown);
    }

    [Fact]
    public void 节点身份问题应按缺失_重复_非法分别拒绝()
    {
        var missing = Compile(N(Node(string.Empty, AiNodeTypes.Begin), Node("m", AiNodeTypes.Message)), E([]));
        Assert.Contains(missing.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeIdMissing);

        var duplicate = Compile(
            N(Begin("b"), Begin("b"), Message("m", """{"template":"x"}""")),
            E(Seq("b", "m")));
        Assert.Contains(duplicate.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeIdDuplicate);

        var malformed = Compile(N(Node("1bad", AiNodeTypes.Begin), Message("m", """{"template":"x"}""")), E([]));
        Assert.Contains(malformed.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeIdMalformed);
    }

    [Fact]
    public void 节点名称为空应被拒绝()
    {
        var result = Compile(
            N(new AiWorkflowNode("b", AiNodeTypes.Begin, " "), Message("m", """{"template":"x"}""")),
            E(Seq("b", "m")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeNameMissing);
    }

    [Fact]
    public void params_非对象与未知参数应被拒绝()
    {
        var notObject = Compile(
            N(Begin("b"), new AiWorkflowNode("m", AiNodeTypes.Message, "m", Params("""["x"]"""))),
            E(Seq("b", "m")));
        Assert.Contains(notObject.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamsNotObject);

        var unknown = Compile(
            N(Begin("b"), Message("m", """{"template":"x","whatever":1}""")),
            E(Seq("b", "m")));
        Assert.Contains(unknown.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamUnknown);
    }

    [Fact]
    public void 必填缺失_类型不匹配_越界应分别映射问题码()
    {
        var required = Compile(
            N(Begin("b"), Llm("l", """{"systemInstruction":"s"}""")),
            E(Seq("b", "l")));
        Assert.Contains(required.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamRequired);

        var type = Compile(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s","temperature":"hot"}""")),
            E(Seq("b", "l")));
        Assert.Contains(type.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamType);

        var range = Compile(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s","temperature":5}""")),
            E(Seq("b", "l")));
        Assert.Contains(range.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamRange);
    }

    [Fact]
    public void 边语义未知_端点缺失_自环_重复应分别拒绝()
    {
        var kind = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(new AiWorkflowEdge("b", "m", "side")));
        Assert.Contains(kind.Issues, issue => issue.Code == AiWorkflowCompileCodes.EdgeKindUnknown);

        var endpoint = Compile(N(Begin("b")), E(Seq("b", "ghost")));
        Assert.Contains(endpoint.Issues, issue => issue.Code == AiWorkflowCompileCodes.EdgeNodeMissing);

        var selfLoop = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(Seq("b", "b")));
        Assert.Contains(selfLoop.Issues, issue => issue.Code == AiWorkflowCompileCodes.EdgeSelfLoop);

        var duplicate = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(Seq("b", "m"), Seq("b", "m")));
        Assert.Contains(duplicate.Issues, issue => issue.Code == AiWorkflowCompileCodes.EdgeDuplicate);
    }

    [Fact]
    public void 分支门约束应被拒绝()
    {
        var noOutgoing = Compile(N(Begin("b"), Condition("c")), E(Seq("b", "c")));
        Assert.Contains(noOutgoing.Issues, issue => issue.Code == AiWorkflowCompileCodes.BranchGateInvalid);

        var illegalBranch = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(Branch("b", "m", "1 == 1")));
        Assert.Contains(illegalBranch.Issues, issue => issue.Code == AiWorkflowCompileCodes.BranchGateInvalid);

        var twoDefaults = Compile(
            N(Begin("b"), Condition("c"), Message("d1", """{"template":"1"}"""), Message("d2", """{"template":"2"}""")),
            E(Branch("b", "c", null), Branch("c", "d1", null), Branch("c", "d2", null)));
        Assert.Contains(twoDefaults.Issues, issue => issue.Code == AiWorkflowCompileCodes.BranchGateInvalid);
    }

    [Fact]
    public void 条件语法_未知函数_未知变量应分别拒绝()
    {
        var syntax = ConditionGraph("1 +");
        Assert.Contains(syntax.Issues, issue => issue.Code == AiWorkflowCompileCodes.ConditionSyntax);

        var unknownFunction = ConditionGraph("nope(1) > 0");
        Assert.Contains(unknownFunction.Issues, issue => issue.Code == AiWorkflowCompileCodes.ConditionReferenceUnknown);

        var unknownVariable = ConditionGraph("mystery > 0");
        Assert.Contains(unknownVariable.Issues, issue => issue.Code == AiWorkflowCompileCodes.ConditionReferenceUnknown);
    }

    [Fact]
    public void 合法条件表达式应通过且可引用已声明变量与节点输出()
    {
        var result = _compiler.Compile(new AiWorkflowDsl(
            AiWorkflowDsl.SupportedSchemaVersion,
            [Begin("b"), Condition("c"), Message("d1", """{"template":"1"}"""), Message("d2", """{"template":"2"}""")],
            [
                Seq("b", "c"),
                Branch("c", "d1", "score >= 90 && upper(channel) == 'WEB'"),
                Branch("c", "d2", null),
            ],
            new Dictionary<string, AiWorkflowVariable>
            {
                ["score"] = new("number", Params("91")),
                ["channel"] = new("string", Params("\"web\"")),
            }));

        Assert.True(result.Success);
    }

    [Fact]
    public void 环_缺_Begin_多_Begin_应被拒绝()
    {
        var cycle = Compile(
            N(Begin("b"), Message("m1", """{"template":"1"}"""), Message("m2", """{"template":"2"}""")),
            E(Seq("b", "m1"), Seq("m1", "m2"), Seq("m2", "m1")));
        Assert.Contains(cycle.Issues, issue => issue.Code == AiWorkflowCompileCodes.GraphCycle);

        var noBegin = Compile(N(Message("m", """{"template":"x"}""")), E([]));
        Assert.Contains(noBegin.Issues, issue => issue.Code == AiWorkflowCompileCodes.BeginMissing);

        var twoBegins = Compile(
            N(Begin("b1"), Begin("b2"), Message("m", """{"template":"x"}""")),
            E(Seq("b1", "m")));
        Assert.Contains(twoBegins.Issues, issue => issue.Code == AiWorkflowCompileCodes.BeginMissing);
    }

    [Fact]
    public void Begin_不得有入边()
    {
        var result = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(Seq("m", "b")));
        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.BeginHasIncoming);
    }

    [Fact]
    public void 不可达节点应被拒绝()
    {
        var result = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}"""), Message("orphan", """{"template":"y"}""")),
            E(Seq("b", "m")));
        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeUnreachable);
    }

    [Fact]
    public void 无终态_终态声明却有出边_应被拒绝()
    {
        var noTerminal = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(Seq("b", "m"), Seq("m", "b")));
        Assert.Contains(noTerminal.Issues, issue => issue.Code == AiWorkflowCompileCodes.TerminalMissing);

        var terminalWithOutgoing = Compile(
            N(Begin("b"), Message("m", """{"template":"x","terminal":true}"""), Message("tail", """{"template":"y"}""")),
            E(Seq("b", "m"), Seq("m", "tail")));
        Assert.Contains(terminalWithOutgoing.Issues,
            issue => issue.Code == AiWorkflowCompileCodes.TerminalHasOutgoing);
    }

    [Fact]
    public void 扇出扇入必须成对且源出边至少两条()
    {
        var fanOut = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(new AiWorkflowEdge("b", "m", AiEdgeKinds.FanOut)));
        Assert.Contains(fanOut.Issues, issue => issue.Code == AiWorkflowCompileCodes.FanOutUnpaired);

        var fanIn = Compile(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(new AiWorkflowEdge("b", "m", AiEdgeKinds.FanIn)));
        Assert.Contains(fanIn.Issues, issue => issue.Code == AiWorkflowCompileCodes.FanInUnpaired);

        var validPair = Compile(
            N(Begin("b"), Llm("split", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m1", """{"template":"1"}"""), Message("m2", """{"template":"2"}"""),
                Message("join", """{"template":"j"}""")),
            E(Seq("b", "split"),
                new AiWorkflowEdge("split", "m1", AiEdgeKinds.FanOut),
                new AiWorkflowEdge("split", "m2", AiEdgeKinds.FanOut),
                new AiWorkflowEdge("m1", "join", AiEdgeKinds.FanIn) { DataFrom = "m1" },
                new AiWorkflowEdge("m2", "join", AiEdgeKinds.FanIn)));
        Assert.DoesNotContain(validPair.Issues,
            issue => issue.Code is AiWorkflowCompileCodes.FanOutUnpaired or AiWorkflowCompileCodes.FanInUnpaired);
    }

    [Fact]
    public void 数据消费型多入边必须声明数据来源()
    {
        var missing = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""), Message("c", """{"template":"c"}"""),
                Llm("l", """{"modelKey":"k","systemInstruction":"s"}""")),
            E(Seq("b", "a"), Seq("b", "c"), Seq("a", "l"), Seq("c", "l")));
        Assert.Contains(missing.Issues, issue => issue.Code == AiWorkflowCompileCodes.InputRuleMissing);
    }

    [Fact]
    public void dataFrom_冲突与指向非入边上游应被拒绝()
    {
        var conflict = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""), Message("c", """{"template":"c"}"""),
                Llm("l", """{"modelKey":"k","systemInstruction":"s"}""")),
            E(Seq("b", "a"), Seq("b", "c"), DataFrom("a", "l", "a"), DataFrom("c", "l", "c")));
        Assert.Contains(conflict.Issues, issue => issue.Code == AiWorkflowCompileCodes.DataFromConflict);

        var unknownSource = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""), Message("c", """{"template":"c"}"""),
                Llm("l", """{"modelKey":"k","systemInstruction":"s"}""")),
            E(Seq("b", "a"), Seq("b", "c"), DataFrom("a", "l", "ghost"), Seq("c", "l")));
        Assert.Contains(unknownSource.Issues, issue => issue.Code == AiWorkflowCompileCodes.DataFromUnknown);
    }

    [Fact]
    public void 显式声明单一_dataFrom_后应通过()
    {
        var result = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""), Message("c", """{"template":"c"}"""),
                Llm("l", """{"modelKey":"k","systemInstruction":"s"}""")),
            E(Seq("b", "a"), Seq("b", "c"), DataFrom("a", "l", "a"), Seq("c", "l")));

        Assert.DoesNotContain(result.Issues,
            issue => issue.Code is AiWorkflowCompileCodes.InputRuleMissing
                or AiWorkflowCompileCodes.DataFromConflict
                or AiWorkflowCompileCodes.DataFromUnknown);
    }

    [Fact]
    public void inputMap_与_dataFrom_同时声明应被拒绝()
    {
        var result = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""), Message("c", """{"template":"c"}"""),
                Llm("l",
                    """{"modelKey":"k","systemInstruction":"s","inputMap":{"left":"a","right":"c"}}""")),
            E(Seq("b", "a"), Seq("b", "c"), DataFrom("a", "l", "a"), Seq("c", "l")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.DataFromConflict);
    }

    [Fact]
    public void inputMap_指向非入边上游应被拒绝()
    {
        var result = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""), Message("c", """{"template":"c"}"""),
                Llm("l",
                    """{"modelKey":"k","systemInstruction":"s","inputMap":{"left":"ghost","right":"c"}}""")),
            E(Seq("b", "a"), Seq("b", "c"), Seq("a", "l"), Seq("c", "l")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.DataFromUnknown);
    }

    [Theory]
    [InlineData("sys")]
    [InlineData("item")]
    [InlineData("index")]
    [InlineData("now")]
    public void inputMap_别名占用保留根应被拒绝(string reserved)
    {
        var result = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""), Message("c", """{"template":"c"}"""),
                Llm("l",
                    $"{{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"inputMap\":{{\"{reserved}\":\"a\",\"right\":\"c\"}}}}")),
            E(Seq("b", "a"), Seq("b", "c"), Seq("a", "l"), Seq("c", "l")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.DataFromConflict);
    }

    [Fact]
    public void env_不再是保留根_模板引用应报未知根()
    {
        var result = Compile(
            N(Begin("b"), Message("m", """{"template":"{{env.secret}}"}""")),
            E(Seq("b", "m")));

        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.TemplateReferenceUnknown);
    }

    [Fact]
    public void 合法_inputMap_应编译通过()
    {
        var result = Compile(
            N(Begin("b"), Message("a", """{"template":"左"}"""), Message("c", """{"template":"右"}"""),
                Llm("l",
                    """{"modelKey":"k","systemInstruction":"s","inputMap":{"left":"a","right":"c"}}""")),
            E(Seq("b", "a"), Seq("b", "c"), Seq("a", "l"), Seq("c", "l")));

        Assert.DoesNotContain(result.Issues,
            issue => issue.Code is AiWorkflowCompileCodes.InputRuleMissing
                or AiWorkflowCompileCodes.DataFromConflict
                or AiWorkflowCompileCodes.DataFromUnknown);
    }

    [Fact]
    public void 模板未知引用与未知变量声明应被拒绝()
    {
        var template = Compile(
            N(Begin("b"), Message("m", """{"template":"{{unknown.path}}"}""")),
            E(Seq("b", "m")));
        Assert.Contains(template.Issues, issue => issue.Code == AiWorkflowCompileCodes.TemplateReferenceUnknown);

        var variable = _compiler.Compile(new AiWorkflowDsl(
            AiWorkflowDsl.SupportedSchemaVersion,
            [Begin("b"), Message("m", """{"template":"{{v}}"}""")],
            [Seq("b", "m")],
            new Dictionary<string, AiWorkflowVariable> { ["v"] = new("weird") }));
        Assert.Contains(variable.Issues, issue => issue.Code == AiWorkflowCompileCodes.VariableTypeUnknown);
    }

    [Fact]
    public void 编译失败时不应返回语义哈希()
    {
        var result = Compile(N(Begin("b"), Node("x", "Mystery")), E(Seq("b", "x")));

        Assert.False(result.Success);
        Assert.Null(result.SemanticHash);
        Assert.NotEmpty(result.Issues);
    }

    [Fact]
    public void TryNormalizeHash_只对合法图返回哈希()
    {
        Assert.NotNull(_compiler.TryNormalizeHash(CompileDsl(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(Seq("b", "m")))));

        Assert.Null(_compiler.TryNormalizeHash(CompileDsl(
            N(Begin("b"), Node("x", "Mystery")),
            E(Seq("b", "x")))));
    }

    [Fact]
    public void 代码节点在沙箱启用时应编译通过()
    {
        var result = Compile(
            N(Begin("b"), Code("c", """{"lang":"python","script":"print(1)"}""")),
            E(Seq("b", "c")));

        Assert.True(result.Success);
    }

    [Fact]
    public void 代码节点在沙箱关闭时应拒绝发布()
    {
        var compiler = AiWorkflowCompilerForTest.Create(sandboxEnabled: false);

        var result = compiler.Compile(CompileDsl(
            N(Begin("b"), Code("c", """{"lang":"javascript","script":"console.log(1)"}""")),
            E(Seq("b", "c"))));

        Assert.False(result.Success);
        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.SandboxDisabled);
    }

    [Fact]
    public void 编排总闸关闭时应拒绝编译图()
    {
        var compiler = AiWorkflowCompilerForTest.Create(orchestrationEnabled: false);

        var result = compiler.Compile(CompileDsl(
            N(Begin("b"), Message("m", """{"template":"hi"}""")),
            E(Seq("b", "m"))));

        Assert.False(result.Success);
        Assert.Contains(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.OrchestrationDisabled);
    }

    [Theory]
    [InlineData("""{"script":"print(1)"}""", AiWorkflowCompileCodes.NodeParamRequired)]
    [InlineData("""{"lang":"python"}""", AiWorkflowCompileCodes.NodeParamRequired)]
    [InlineData("""{"lang":"python","script":"print(1)","whatever":1}""", AiWorkflowCompileCodes.NodeParamUnknown)]
    [InlineData("""{"lang":"python","script":"print(1)","timeoutSeconds":0}""", AiWorkflowCompileCodes.NodeParamRange)]
    public void 代码节点参数违反描述符应映射问题码(string parameters, string expectedCode)
    {
        var result = Compile(N(Begin("b"), Code("c", parameters)), E(Seq("b", "c")));

        Assert.Contains(result.Issues, issue => issue.Code == expectedCode);
    }

    private AiOrchestrationCompileResult ConditionGraph(string condition)
        => Compile(
            N(Begin("b"), Condition("c"), Message("d1", """{"template":"1"}"""), Message("d2", """{"template":"2"}""")),
            E(Seq("b", "c"), Branch("c", "d1", condition), Branch("c", "d2", null)));

    [Fact]
    public void 参数结构问题field应统一带params前缀且数组下标保留()
    {
        var result = Compile(
            N(Begin("b"), Llm("l", """{"systemInstruction":"s","knowledgeIds":1}""")),
            E(Seq("b", "l")));

        Assert.False(result.Success);
        Assert.Contains(result.Issues, issue => issue.Field == "params.modelKey" && issue.Code == AiWorkflowCompileCodes.NodeParamRequired);
        Assert.Contains(result.Issues, issue => issue.Field == "params.knowledgeIds" && issue.Code == AiWorkflowCompileCodes.NodeParamUnknown);

        var range = Compile(
            N(Begin("b"), RetrievalNode("r", """{"knowledgeIds":["abc",7]}""")),
            E(Seq("b", "r")));
        Assert.Contains(range.Issues, issue => issue.Field == "params.knowledgeIds[0]" && issue.Code == AiWorkflowCompileCodes.NodeParamRange);
        Assert.Contains(range.Issues, issue => issue.Field == "params.knowledgeIds[1]" && issue.Code == AiWorkflowCompileCodes.NodeParamType);
    }

    [Fact]
    public void inputMap校验应覆盖单入边与非字符串上游且不重复报错()
    {
        var result = Compile(
            N(Begin("b"), Message("a", """{"template":"a"}"""),
                Message("m", """{"template":"{{left.content}}","inputMap":{"left":"b"}}""")),
            E(Seq("b", "a"), Seq("a", "m")));

        var unknown = Assert.Single(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.DataFromUnknown);
        Assert.Equal("params.inputMap", unknown.Field);
        Assert.DoesNotContain(result.Issues, issue => issue.Code == AiWorkflowCompileCodes.InputRuleMissing);

        var badType = Compile(
            N(Begin("b"), Message("m", """{"template":"x","inputMap":{"left":123}}""")),
            E(Seq("b", "m")));
        Assert.Contains(badType.Issues, issue => issue.Code == AiWorkflowCompileCodes.NodeParamType && issue.Field == "params.inputMap.left");
    }

    private static AiWorkflowNode RetrievalNode(string id, string parameters) =>
        new(id, AiNodeTypes.Retrieval, $"{id}-检索", Params(parameters));

    private AiOrchestrationCompileResult Compile(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges)
        => _compiler.Compile(CompileDsl(nodes, edges));

    private static AiWorkflowDsl CompileDsl(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges)
        => new(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges);

    private static AiWorkflowNode[] N(params AiWorkflowNode[] nodes) => nodes;

    private static AiWorkflowEdge[] E(params AiWorkflowEdge[] edges) => edges;

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Condition(string id) => new(id, AiNodeTypes.Condition, $"{id}-条件");

    private static AiWorkflowNode Message(string id, string parameters) =>
        new(id, AiNodeTypes.Message, $"{id}-消息", Params(parameters));

    private static AiWorkflowNode Llm(string id, string parameters) =>
        new(id, AiNodeTypes.Llm, $"{id}-大模型", Params(parameters));

    private static AiWorkflowNode Node(string id, string type) => new(id, type, $"{id}-{type}");

    private static AiWorkflowNode Code(string id, string parameters) =>
        new(id, AiNodeTypes.Code, $"{id}-代码", Params(parameters));

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);

    private static AiWorkflowEdge Branch(string from, string to, string? condition) =>
        new(from, to, AiEdgeKinds.Branch, condition);

    private static AiWorkflowEdge DataFrom(string from, string to, string source) =>
        new(from, to, AiEdgeKinds.Sequential, null, source);

    private static JsonElement Params(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
