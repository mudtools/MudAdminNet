using System.Text.Json;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Usage;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.UnitTests.Ai.Usage;

public sealed class AiContextBreakdownCalculatorTests
{
    [Fact]
    public void 应按固定六类顺序输出并正确归类工具与消息分段()
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, "知识片段一"),
            new(ChatRole.User, "知识片段二"),
            new(ChatRole.System, "记忆"),
            new(ChatRole.User, "摘要"),
            new(ChatRole.Assistant, "历史"),
            new ChatMessage(ChatRole.User,
                [new TextContent("提问"), new DataContent(new byte[1024], "image/png")])
        };
        var tools = new AITool[]
        {
            AIFunctionFactory.Create(() => "ok", "mcp_tool"),
            AIFunctionFactory.Create(() => "ok", "skill_pdf"),
            AIFunctionFactory.Create(() => "ok", "skill_read"),
            AIFunctionFactory.Create(() => "ok", "agent_tool"),
            AIFunctionFactory.Create(() => "ok", "builtin_tool")
        };
        var toolKeys = new[]
        {
            AiToolKeys.Mcp("s1", "mcp_tool"),
            AiToolKeys.Skill("pdf"),
            AiToolKeys.SkillResourceRead,
            AiToolKeys.Agent(12),
            AiToolKeys.Builtin("time")
        };

        var json = AiContextBreakdownCalculator.BuildJson(new LengthCounter(), "指令", messages, 2, 1,
            tools, toolKeys);
        var items = JsonSerializer.Deserialize<List<AiContextUsageCategory>>(json, JsonDefaults.Web)!;

        Assert.Equal(
            [
                AiContextUsageCategoryKeys.SystemPrompt,
                AiContextUsageCategoryKeys.Knowledge,
                AiContextUsageCategoryKeys.Tools,
                AiContextUsageCategoryKeys.Mcp,
                AiContextUsageCategoryKeys.Skills,
                AiContextUsageCategoryKeys.Messages
            ],
            items.Select(item => item.Key).ToArray());
        Assert.Equal("指令".Length, items[0].Tokens);
        Assert.Equal("知识片段一知识片段二记忆".Length, items[1].Tokens);
        Assert.Equal(SchemaLength(tools[3]) + SchemaLength(tools[4]), items[2].Tokens);
        Assert.Equal(SchemaLength(tools[0]), items[3].Tokens);
        Assert.Equal(SchemaLength(tools[1]) + SchemaLength(tools[2]), items[4].Tokens);
        Assert.Equal("摘要历史提问".Length, items[5].Tokens);
    }

    [Fact]
    public void 空输入与无工具时各项为零且快照可往返解析()
    {
        var json = AiContextBreakdownCalculator.BuildJson(new LengthCounter(), null, [], 0, 0, [], []);

        var parsed = AiContextBreakdownCalculator.ParseJson(json);

        Assert.NotNull(parsed);
        Assert.Equal(6, parsed.Count);
        Assert.All(parsed, item => Assert.Equal(0, item.Tokens));
    }

    [Fact]
    public void ParseJson对脏数据返回空并归一重复未知负值()
    {
        Assert.Null(AiContextBreakdownCalculator.ParseJson(null));
        Assert.Null(AiContextBreakdownCalculator.ParseJson("{bad"));
        Assert.Null(AiContextBreakdownCalculator.ParseJson("[]"));
        Assert.Null(AiContextBreakdownCalculator.ParseJson(new string('a', 2001)));

        var messy = "[{\"key\":\"unknown\",\"tokens\":9},{\"key\":\"tools\",\"tokens\":-4},"
                    + "{\"key\":\"messages\",\"tokens\":6},{\"key\":\"systemPrompt\",\"tokens\":2}]";
        var parsed = AiContextBreakdownCalculator.ParseJson(messy);

        Assert.Equal(
            [
                new AiContextUsageCategory("systemPrompt", 2),
                new AiContextUsageCategory("tools", 0),
                new AiContextUsageCategory("messages", 6)
            ],
            parsed);
    }

    private static int SchemaLength(AITool tool)
    {
        var fn = (AIFunction)tool;
        return JsonSerializer.Serialize(new { name = fn.Name, description = fn.Description, parameters = fn.JsonSchema },
            JsonDefaults.Web).Length;
    }

    private sealed class LengthCounter : IAiTokenCounter
    {
        public int Count(string text) => text.Length;

        public int CharsToTokens(int charCount) => charCount;
    }
}
