using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Tests.Compile;

/// <summary>节点 retryPolicy 的组件描述符声明与编译期语义校验用例。</summary>
public class AiNodeRetryCompilerTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public void 组件描述符应为三类节点声明嵌套重试参数结构()
    {
        var registry = new AiNodeComponentRegistry();
        foreach (var type in new[] { AiNodeTypes.Llm, AiNodeTypes.Agent, AiNodeTypes.Retrieval })
        {
            var schema = registry.Find(type)!.ParamSchema;
            var retry = schema.GetProperty("properties").GetProperty("retryPolicy");
            Assert.False(retry.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal("maxAttempts", Assert.Single(retry.GetProperty("required").EnumerateArray()).GetString());
            var maxAttempts = retry.GetProperty("properties").GetProperty("maxAttempts");
            Assert.Equal(1, maxAttempts.GetProperty("minimum").GetInt32());
            Assert.Equal(5, maxAttempts.GetProperty("maximum").GetInt32());
            Assert.Equal(5000, retry.GetProperty("properties").GetProperty("initialDelayMs").GetProperty("maximum").GetInt32());
            Assert.Equal(4, retry.GetProperty("properties").GetProperty("backoffFactor").GetProperty("maximum").GetDouble());
        }

        Assert.True(RetryPolicy.IsNodeTypeAllowed(AiNodeTypes.Llm));
        Assert.True(RetryPolicy.IsNodeTypeAllowed(AiNodeTypes.Agent));
        Assert.True(RetryPolicy.IsNodeTypeAllowed(AiNodeTypes.Retrieval));
        Assert.False(RetryPolicy.IsNodeTypeAllowed(AiNodeTypes.Tool));
        Assert.False(RetryPolicy.IsNodeTypeAllowed(AiNodeTypes.Code));
    }

    [Theory]
    [InlineData(AiNodeTypes.Llm, "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",", "")]
    [InlineData(AiNodeTypes.Agent, "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"allowWriteTools\":false,", "")]
    [InlineData(AiNodeTypes.Retrieval, "{\"knowledgeIds\":[\"1\"],", "")]
    public void 白名单节点声明合法重试策略应编译通过(string type, string prefix, string _)
    {
        var nodeParams = $"{prefix}\"retryPolicy\":{{\"maxAttempts\":3,\"initialDelayMs\":0,\"backoffFactor\":1.5,\"retryOn\":[\"NODE_TIMEOUT\"]}}}}";
        var result = CompileNode(type, nodeParams);

        Assert.True(result.Success, string.Join(";", result.Issues.Select(static issue => issue.Code)));
        Assert.DoesNotContain(result.Issues, static issue => issue.Code == "NODE_RETRY_NOT_ALLOWED");
    }

    [Fact]
    public void 含写工具智能体声明重试策略应报专属错误码()
    {
        var result = CompileNode(AiNodeTypes.Agent,
            "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"allowWriteTools\":true,\"retryPolicy\":{\"maxAttempts\":2}}");

        Assert.False(result.Success);
        Assert.Contains(result.Issues, static issue =>
            issue.Code == "NODE_RETRY_NOT_ALLOWED" && issue.Field == "params.retryPolicy");
    }

    [Fact]
    public void 非白名单节点声明重试策略应报专属错误码()
    {
        var toolResult = CompileNode(AiNodeTypes.Tool,
            "{\"toolName\":\"search_doc\",\"retryPolicy\":{\"maxAttempts\":2}}");
        var messageResult = CompileNode(AiNodeTypes.Message,
            "{\"template\":\"x\",\"retryPolicy\":{\"maxAttempts\":2}}");

        Assert.Contains(toolResult.Issues, static issue => issue.Code == "NODE_RETRY_NOT_ALLOWED");
        Assert.Contains(messageResult.Issues, static issue => issue.Code == "NODE_RETRY_NOT_ALLOWED");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"NODE_TIMEOUT\",\"NODE_FAILED\",\"NODE_TIMEOUT\"]")]
    [InlineData("[\"NODE_TIMEOUT\",\"QUOTA_EXCEEDED\"]")]
    public void retryOn为空或超两项或越界码应拒绝(string retryOnJson)
    {
        var result = CompileNode(AiNodeTypes.Llm,
            "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":2,\"retryOn\":"
            + retryOnJson + "}}");

        Assert.False(result.Success);
        Assert.Contains(result.Issues, static issue =>
            issue.Field == "params.retryPolicy.retryOn" && issue.Code == AiWorkflowCompileCodes.NodeParamRange);
    }

    [Fact]
    public void retryPolicy超出字段范围或必填缺失应由参数结构校验拒绝()
    {
        Assert.False(CompileNode(AiNodeTypes.Llm,
            "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":0}}").Success);
        Assert.False(CompileNode(AiNodeTypes.Llm,
            "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":6}}").Success);
        Assert.False(CompileNode(AiNodeTypes.Llm,
            "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"retryPolicy\":{\"maxAttempts\":2,\"extra\":1}}").Success);
        Assert.False(CompileNode(AiNodeTypes.Llm,
            "{\"modelKey\":\"k\",\"systemInstruction\":\"s\",\"retryPolicy\":{}}").Success);
    }

    [Fact]
    public void 未声明重试策略应解析为单次尝试且退避按指数计算()
    {
        var plain = _compiler.BuildExecutable(new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion,
            [Begin("b"), Llm("m", "{\"modelKey\":\"k\",\"systemInstruction\":\"s\"}")], [new AiWorkflowEdge("b", "m", AiEdgeKinds.Sequential)]));

        var policy = RetryPolicy.FromNode(plain.NodesById["m"]);
        Assert.Equal(1, policy.MaxAttempts);

        var retry = new RetryPolicy(4, 100, 2.0, null);
        Assert.Equal(100, retry.BackoffDelayMs(1));
        Assert.Equal(200, retry.BackoffDelayMs(2));
        Assert.Equal(400, retry.BackoffDelayMs(3));
        Assert.Equal(RetryPolicy.DefaultRetryOn, retry.EffectiveRetryOn);
    }

    private static AiOrchestrationCompileResult CompileNode(string type, string nodeParams)
    {
        var workflow = new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion,
            [Begin("b"), new AiWorkflowNode("n", type, "n", JsonElement.Parse(nodeParams)),
                new AiWorkflowNode("end", AiNodeTypes.Message, "end",
                    JsonElement.Parse("{\"template\":\"ok\"}"))],
            [new AiWorkflowEdge("b", "n", AiEdgeKinds.Sequential),
                new AiWorkflowEdge("n", "end", AiEdgeKinds.Sequential)]);
        return _compiler.Compile(workflow);
    }

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, id);

    private static AiWorkflowNode Llm(string id, string json)
        => new(id, AiNodeTypes.Llm, id, JsonElement.Parse(json));
}
