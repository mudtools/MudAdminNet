using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.ContractTests;

/// <summary>
/// AI 对话新增契约字段（docs/需求说明-05-AI.md）：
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
    public void 流式引用补帧应使用citations事件相位并携带最终引用()
    {
        var citation = new AiChatCitation(1, "制度库", 2, "制度.pdf", 3, 1, "片段", 0.9);
        var chunk = new AiChatStreamChunk("s-1", string.Empty, false, Phase: "citations",
            Citations: [citation]);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(chunk, JsonOptions()));
        Assert.Equal("citations", json.RootElement.GetProperty("phase").GetString());
        Assert.Equal(string.Empty, json.RootElement.GetProperty("delta").GetString());
        Assert.False(json.RootElement.GetProperty("done").GetBoolean());
        // 超过 JS 安全整数的 long 对外一律字符串（chunkId 属雪花 ID）
        Assert.Equal("3", json.RootElement.GetProperty("citations")[0].GetProperty("chunkId").GetString());

        // 无引用的普通帧不得凭空出现 citations 属性，避免旧解析路径误判补帧
        var minimal = new AiChatStreamChunk("s-1", "x", true);
        using var minimalJson = JsonDocument.Parse(JsonSerializer.Serialize(minimal, JsonOptions()));
        Assert.False(minimalJson.RootElement.TryGetProperty("citations", out _));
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

    /// <summary>
    /// done 帧与 reply 的新字段名必须与前端契约类型（assistantSeq/completedAt/
    /// inputTokens/outputTokens/durationMs）逐字一致，且缺省省略，避免旧解析路径误判。
    /// </summary>
    [Fact]
    public void 结束帧元信息字段应与契约夹具同名且缺省省略()
    {
        var completedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var chunk = new AiChatStreamChunk("s-1", string.Empty, true, ModelKey: "gpt-test",
            AssistantSeq: 2, CompletedAt: completedAt, InputTokens: 5, OutputTokens: 6,
            DurationMs: 1500);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(chunk, JsonOptions()));
        Assert.True(json.RootElement.GetProperty("done").GetBoolean());
        Assert.Equal(2, json.RootElement.GetProperty("assistantSeq").GetInt32());
        Assert.Equal("gpt-test", json.RootElement.GetProperty("modelKey").GetString());
        Assert.Contains("2026-01-02", json.RootElement.GetProperty("completedAt").GetString());
        Assert.Equal(5, json.RootElement.GetProperty("inputTokens").GetInt32());
        Assert.Equal(6, json.RootElement.GetProperty("outputTokens").GetInt32());
        Assert.Equal(1500, json.RootElement.GetProperty("durationMs").GetInt32());

        // 落库失败/零产出轮次不得伪造这些字段（前端据此隐藏反馈入口）
        var failed = new AiChatStreamChunk("s-1", "回答", true);
        using var failedJson = JsonDocument.Parse(JsonSerializer.Serialize(failed, JsonOptions()));
        Assert.False(failedJson.RootElement.TryGetProperty("assistantSeq", out _));
        Assert.False(failedJson.RootElement.TryGetProperty("completedAt", out _));
        Assert.False(failedJson.RootElement.TryGetProperty("inputTokens", out _));
        Assert.False(failedJson.RootElement.TryGetProperty("outputTokens", out _));
        Assert.False(failedJson.RootElement.TryGetProperty("durationMs", out _));
    }

    [Fact]
    public void 非流式回复元信息字段应与契约夹具同名()
    {
        var reply = new AiChatReply("s-1", "回答", "gpt-test", InputTokens: 7, OutputTokens: 8,
            AssistantSeq: 4, CompletedAt: new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc),
            DurationMs: 900);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(reply, JsonOptions()));
        Assert.Equal(4, json.RootElement.GetProperty("assistantSeq").GetInt32());
        Assert.Equal(7, json.RootElement.GetProperty("inputTokens").GetInt32());
        Assert.Equal(8, json.RootElement.GetProperty("outputTokens").GetInt32());
        Assert.Equal(900, json.RootElement.GetProperty("durationMs").GetInt32());
        Assert.Contains("2026-02-03", json.RootElement.GetProperty("completedAt").GetString());
    }

    /// <summary>反馈请求/回显与管理端 DTO 的 JSON 名与前端 contracts 类型一致。</summary>
    [Fact]
    public void 反馈契约字段名应与前端类型一致()
    {
        var request = new SetAiTurnFeedbackRequest("bad", ["inaccurate"], "备注");
        using var requestJson = JsonDocument.Parse(JsonSerializer.Serialize(request, JsonOptions()));
        Assert.Equal("bad", requestJson.RootElement.GetProperty("rating").GetString());
        Assert.Equal("inaccurate", requestJson.RootElement.GetProperty("reasonTags")[0].GetString());
        Assert.Equal("备注", requestJson.RootElement.GetProperty("comment").GetString());

        var history = new AiSessionTurnItem(3, "assistant", "回答", "gpt-test", null,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Feedback: new AiTurnFeedback("good", [], null, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)));
        using var historyJson = JsonDocument.Parse(JsonSerializer.Serialize(history, JsonOptions()));
        var feedback = historyJson.RootElement.GetProperty("feedback");
        Assert.Equal("good", feedback.GetProperty("rating").GetString());
        Assert.Equal(0, feedback.GetProperty("reasonTags").GetArrayLength());
        Assert.Contains("2026-01-02", feedback.GetProperty("updateTime").GetString());

        var overview = new AiFeedbackOverview(7, 10, 0, 0, 0, null, null);
        using var overviewJson = JsonDocument.Parse(JsonSerializer.Serialize(overview, JsonOptions()));
        Assert.Equal(7, overviewJson.RootElement.GetProperty("days").GetInt32());
        Assert.Equal(10, overviewJson.RootElement.GetProperty("totalAssistantTurns").GetInt32());
        // 分母为 0 的比率缺省省略（前端展示「—」）
        Assert.False(overviewJson.RootElement.TryGetProperty("likeRate", out _));
        Assert.False(overviewJson.RootElement.TryGetProperty("feedbackRate", out _));

        var item = new AiFeedbackRecordItem
        {
            SessionId = "s-1",
            Seq = 2,
            UserId = 1234567890123,
            Rating = "bad",
            ReasonTags = ["inaccurate"],
            ContentSnippet = "摘要",
            CitationCount = 1,
            FeedbackTime = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)
        };
        using var itemJson = JsonDocument.Parse(JsonSerializer.Serialize(item, JsonOptions()));
        Assert.Equal("s-1", itemJson.RootElement.GetProperty("sessionId").GetString());
        Assert.Equal(2, itemJson.RootElement.GetProperty("seq").GetInt32());
        Assert.Equal("bad", itemJson.RootElement.GetProperty("rating").GetString());
        Assert.Equal("inaccurate", itemJson.RootElement.GetProperty("reasonTags")[0].GetString());
        Assert.Equal("摘要", itemJson.RootElement.GetProperty("contentSnippet").GetString());
        Assert.Equal(1, itemJson.RootElement.GetProperty("citationCount").GetInt32());
        Assert.Contains("2026-01-02", itemJson.RootElement.GetProperty("feedbackTime").GetString());
    }
}
