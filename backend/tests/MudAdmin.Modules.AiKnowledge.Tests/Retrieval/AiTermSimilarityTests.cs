using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class AiTermSimilarityTests
{
    private static AiKnowledgeCitationRow Row(string content, string? heading = null, string? keywords = null,
        string? questions = null, string? title = null, string? importantKeyword = null)
        => new(1, 10, 1, 1, content, "文件.txt", "T1", "测试知识库", 10, 0, 0, heading, null, null, "", keywords,
            questions, title, importantKeyword);

    [Fact]
    public void 正文命中按最低权重归一化()
    {
        var score = AiTermSimilarity.Score(Row("甲乙丙"), ["甲"]);

        Assert.Equal(AiTermSimilarity.ContentWeight / AiTermSimilarity.QuestionWeight, score, 6);
    }

    [Fact]
    public void 标题与重要关键词与问题字段按各自权重计分()
    {
        var byHeading = AiTermSimilarity.Score(Row("正文", heading: "甲"), ["甲"]);
        var byKeyword = AiTermSimilarity.Score(Row("正文", importantKeyword: "甲"), ["甲"]);
        var byQuestion = AiTermSimilarity.Score(Row("正文", questions: "甲"), ["甲"]);

        Assert.Equal(AiTermSimilarity.TitleWeight / AiTermSimilarity.QuestionWeight, byHeading, 6);
        Assert.Equal(AiTermSimilarity.ImportantKeywordWeight / AiTermSimilarity.QuestionWeight, byKeyword, 6);
        Assert.Equal(1d, byQuestion, 6);
    }

    [Fact]
    public void 同一词同时命中多个字段时取最高权重()
    {
        var score = AiTermSimilarity.Score(
            Row("甲", heading: "甲", keywords: "甲", questions: "甲", title: "甲", importantKeyword: "甲"), ["甲"]);

        Assert.Equal(1d, score, 6);
    }

    [Fact]
    public void 多词累加后按词数与最高权重归一化()
    {
        // “甲”命中问题字段（6），“乙”只命中正文（1），合计 7/(6×2)。
        var score = AiTermSimilarity.Score(Row("乙", questions: "甲"), ["甲", "乙"]);

        Assert.Equal((AiTermSimilarity.QuestionWeight + AiTermSimilarity.ContentWeight)
                     / (AiTermSimilarity.QuestionWeight * 2), score, 6);
    }

    [Fact]
    public void 标题与关键词位缺失时应回退到标题与坐标字段()
    {
        var score = AiTermSimilarity.Score(Row("正文", heading: "甲", keywords: "乙"), ["甲", "乙"]);

        Assert.Equal((AiTermSimilarity.TitleWeight + AiTermSimilarity.ImportantKeywordWeight)
                     / (AiTermSimilarity.QuestionWeight * 2), score, 6);
    }

    [Fact]
    public void 无查询词或无命中时应为零()
    {
        Assert.Equal(0d, AiTermSimilarity.Score(Row("正文"), []));
        Assert.Equal(0d, AiTermSimilarity.Score(Row("正文"), ["甲"]));
    }
}
