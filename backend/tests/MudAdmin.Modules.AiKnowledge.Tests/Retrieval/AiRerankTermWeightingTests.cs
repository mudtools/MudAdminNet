using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class AiRerankTermWeightingTests
{
    private static AiKnowledgeCitationRow Row(string content, string? heading = null, string? keywords = null,
        string? questions = null)
        => new(1, 10, 1, 1, content, "文件.txt", "T1", "测试知识库", 10, 0, 0, heading, null, null, "", keywords,
            questions);

    [Fact]
    public void 无注记字段时送排文本保持正文原样()
    {
        Assert.Equal("正文", AiRerankTermWeighting.Build(Row("正文")));
    }

    [Fact]
    public void 标题关键词问题应按权重重复拼接()
    {
        var text = AiRerankTermWeighting.Build(Row("正文", "标题", "关键词", "问题"));

        Assert.StartsWith("正文", text, StringComparison.Ordinal);
        Assert.Equal(AiRerankTermWeighting.TitleRepeat, CountOccurrences(text, "标题"));
        Assert.Equal(AiRerankTermWeighting.KeywordRepeat, CountOccurrences(text, "关键词"));
        Assert.Equal(AiRerankTermWeighting.QuestionRepeat, CountOccurrences(text, "问题"));
        Assert.Equal(1, CountOccurrences(text, "正文"));
    }

    [Fact]
    public void 空白注记字段应跳过()
    {
        var text = AiRerankTermWeighting.Build(Row("正文", "  ", "", "\t"));

        Assert.Equal("正文", text);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }
        return count;
    }
}
