using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.UnitTests.Ai.Chat;

public sealed class AiTurnMessageComposerTests
{
    [Fact]
    public void 拼装多轮消息时应剥离历史助手消息的展示引用角标()
    {
        var history = new List<AiChatHistoryMessage>
        {
            new("user", "用户追问 [1] 保留原文"),
            new("assistant", "依据历史[1]与对照[3][2]得出[1]。")
        };

        var messages = AiTurnMessageComposer.BuildTurnMessages(
            history, [], [], "本轮问题", [], null);

        Assert.Equal("用户追问 [1] 保留原文", messages[0].Text);
        Assert.Equal("依据历史与对照得出。", messages[1].Text);
        Assert.Equal("本轮问题", messages[2].Text);
    }
}
