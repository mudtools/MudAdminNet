using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// MAF 响应归一化口径（B-2）：工具阶段事件、思考/正文分流、用量累加字段，
/// 以及引擎可消费的顺序稳定性（同一帧内先工具后文本）。
/// </summary>
public sealed class AiModelTurnRunnerTests
{
    [Fact]
    public void 单帧同时含工具调用与用量_按工具在前归一化()
    {
        var update = new AgentResponseUpdate(ChatRole.Assistant,
        [
            new FunctionCallContent("call-1", "search_docs"),
            new UsageContent(new UsageDetails
            {
                InputTokenCount = 11,
                OutputTokenCount = 22
            })
        ]);

        var events = AiModelTurnRunner.Normalize(update).ToList();

        Assert.Equal(
        [
            typeof(AiModelToolStarted),
            typeof(AiModelUsage)
        ], events.Select(item => item.GetType()).ToList());
        var started = Assert.IsType<AiModelToolStarted>(events[0]);
        Assert.Equal("call-1", started.CallId);
        Assert.Equal("search_docs", started.ToolName);
    }

    [Fact]
    public void 正文与思考同帧_分别产出delta且互不混合()
    {
        var update = new AgentResponseUpdate(ChatRole.Assistant,
        [
            new TextReasoningContent("推理"),
            new TextContent("回答")
        ]);

        var events = AiModelTurnRunner.Normalize(update).ToList();

        Assert.Equal(["推理"], events.OfType<AiModelReasoningDelta>().Select(item => item.Text));
        Assert.Equal(["回答"], events.OfType<AiModelTextDelta>().Select(item => item.Text));
    }

    [Fact]
    public void 空内容帧不产出任何事件()
    {
        var events = AiModelTurnRunner.Normalize(new AgentResponseUpdate(ChatRole.Assistant, [])).ToList();

        Assert.Empty(events);
    }
}
