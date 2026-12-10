using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.ContractTests;

/// <summary>
/// AI 对话新增契约字段（docs/PRD/AI能力完善方案.md §9.2）：
/// 流式 <c>reasoningDelta</c>/<c>recommendations</c>、非流式思考与推荐、运行时能力位必须按约定命名且可空。
/// </summary>
public sealed class AiChatContractFieldTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    private JsonSerializerOptions JsonOptions()
        => factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;

    [Fact]
    public void 流式帧应下发思考增量与推荐问题()
    {
        var chunk = new AiChatStreamChunk("s-1", string.Empty, false, Phase: "reasoning",
            ReasoningDelta: "先分析");
        using var reasoning = JsonDocument.Parse(JsonSerializer.Serialize(chunk, JsonOptions()));
        Assert.Equal("reasoning", reasoning.RootElement.GetProperty("phase").GetString());
        Assert.Equal("先分析", reasoning.RootElement.GetProperty("reasoningDelta").GetString());

        var recommend = new AiChatStreamChunk("s-1", string.Empty, false, Phase: "recommendations",
            Recommendations: ["下一步做什么？"]);
        using var recommendations = JsonDocument.Parse(JsonSerializer.Serialize(recommend, JsonOptions()));
        Assert.Equal("下一步做什么？",
            recommendations.RootElement.GetProperty("recommendations")[0].GetString());
    }

    [Fact]
    public void 流式帧应可下发子智能体调用信息且缺省省略()
    {
        var info = new AiSubAgentCallInfo("报价助手", 1234.5, 800, 300);
        var chunk = new AiChatStreamChunk("s-1", string.Empty, false, Phase: "tool_result",
            PhaseText: "已调用子智能体「报价助手」（1235ms · 800/300 token）", SubAgent: info);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(chunk, JsonOptions()));
        Assert.Equal("tool_result", json.RootElement.GetProperty("phase").GetString());
        var subAgent = json.RootElement.GetProperty("subAgent");
        Assert.Equal("报价助手", subAgent.GetProperty("name").GetString());
        Assert.Equal(800, subAgent.GetProperty("inputTokens").GetInt32());
        Assert.Equal(300, subAgent.GetProperty("outputTokens").GetInt32());

        var minimal = new AiChatStreamChunk("s-1", "x", true);
        using var minimalJson = JsonDocument.Parse(JsonSerializer.Serialize(minimal, JsonOptions()));
        Assert.False(minimalJson.RootElement.TryGetProperty("subAgent", out _));
    }

    [Fact]
    public void 非流式回复与运行时信息应包含新字段且缺省省略()
    {
        var reply = new AiChatReply("s-1", "回答", "gpt-test", ReasoningContent: "思考",
            RecommendedQuestions: ["继续追问"]);
        using var replyJson = JsonDocument.Parse(JsonSerializer.Serialize(reply, JsonOptions()));
        Assert.Equal("思考", replyJson.RootElement.GetProperty("reasoningContent").GetString());
        Assert.Equal("继续追问",
            replyJson.RootElement.GetProperty("recommendedQuestions")[0].GetString());

        var runtime = new AiRuntimeInfo(true, "gpt-test", 20, 120, [], [],
            MemoryEnabled: true, ReasoningEnabled: true, RecommendationEnabled: true, RemoteFileEnabled: true);
        using var runtimeJson = JsonDocument.Parse(JsonSerializer.Serialize(runtime, JsonOptions()));
        Assert.True(runtimeJson.RootElement.GetProperty("memoryEnabled").GetBoolean());
        Assert.True(runtimeJson.RootElement.GetProperty("reasoningEnabled").GetBoolean());
        Assert.True(runtimeJson.RootElement.GetProperty("recommendationEnabled").GetBoolean());
        Assert.True(runtimeJson.RootElement.GetProperty("remoteFileEnabled").GetBoolean());

        var minimal = new AiChatStreamChunk("s-1", "x", true);
        using var minimalJson = JsonDocument.Parse(JsonSerializer.Serialize(minimal, JsonOptions()));
        Assert.False(minimalJson.RootElement.TryGetProperty("reasoningDelta", out _));
        Assert.False(minimalJson.RootElement.TryGetProperty("recommendations", out _));
    }
}
