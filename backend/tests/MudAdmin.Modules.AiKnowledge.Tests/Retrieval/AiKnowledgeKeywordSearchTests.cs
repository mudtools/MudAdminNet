using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

public sealed class AiKnowledgeKeywordSearchTests
{
    [Fact]
    public void 中文查询应保留完整短语并按二元组切分()
    {
        var tokens = AiKnowledgeKeywordSearch.Tokenize("知识库权限");

        Assert.Equal("知识库权限", tokens[0]);
        Assert.Contains("知识", tokens);
        Assert.Contains("识库", tokens);
        Assert.Contains("库权", tokens);
        Assert.Contains("权限", tokens);
    }

    [Fact]
    public void 全文词项应保留三字中文窗口与英文单词()
    {
        var terms = AiKnowledgeKeywordSearch.FullTextTerms("知识库权限 MudAdmin AI");

        Assert.Contains("知识库", terms);
        Assert.Contains("识库权", terms);
        Assert.Contains("库权限", terms);
        Assert.Contains("mudadmin", terms);
        Assert.DoesNotContain("知识", terms);
        Assert.DoesNotContain("ai", terms);
    }

    [Fact]
    public void 过短查询的全文词项应为空以便回退LIKE()
    {
        Assert.Empty(AiKnowledgeKeywordSearch.FullTextTerms("权限"));
        Assert.Empty(AiKnowledgeKeywordSearch.FullTextTerms("ab"));
        Assert.Empty(AiKnowledgeKeywordSearch.FullTextTerms("  "));
    }

    [Fact]
    public void 英文与数字应按词切分且忽略单字符()
    {
        var tokens = AiKnowledgeKeywordSearch.Tokenize("MudAdmin 2026 a");

        Assert.Contains("mudadmin", tokens);
        Assert.Contains("2026", tokens);
        Assert.DoesNotContain("a", tokens);
    }

    [Fact]
    public void 打分上限不再被内部硬钳到一百()
    {
        var candidates = Enumerable.Range(1, 150)
            .Select(index => new AiKnowledgeKeywordChunk(index, 100, 200, "知识库"))
            .ToArray();

        var ranked = AiKnowledgeKeywordSearch.Rank(candidates, ["知识库"], 150);

        Assert.Equal(150, ranked.Count);
    }

    [Fact]
    public void 打分应优先完整短语并归一化到零到一()
    {
        var candidates = new[]
        {
            new AiKnowledgeKeywordChunk(1, 100, 200, "知识库权限说明"),
            new AiKnowledgeKeywordChunk(2, 100, 200, "知识库介绍"),
            new AiKnowledgeKeywordChunk(3, 100, 200, "无关内容"),
        };
        var tokens = AiKnowledgeKeywordSearch.Tokenize("知识库权限");

        var ranked = AiKnowledgeKeywordSearch.Rank(candidates, tokens, 10);

        Assert.Equal([1L, 2L], ranked.Select(a => a.ChunkId));
        Assert.Equal(1d, ranked[0].Score, 6);
        Assert.InRange(ranked[1].Score, 0d, 1d);
    }

    [Fact]
    public void 仅关键词字段命中时应参与打分并标记来源()
    {
        var candidates = new[]
        {
            new AiKnowledgeKeywordChunk(1, 100, 200, "无关正文", Keywords: "知识库权限"),
        };

        var ranked = AiKnowledgeKeywordSearch.Rank(candidates,
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10);

        Assert.Single(ranked);
        Assert.Equal(AiKnowledgeKeywordSearch.SourceKeyword, ranked[0].Source);
        Assert.InRange(ranked[0].Score, 0d, 1d);
    }

    [Fact]
    public void 仅问题字段命中时应标记问题来源()
    {
        var candidates = new[]
        {
            new AiKnowledgeKeywordChunk(1, 100, 200, "无关正文", Questions: "如何分配知识库权限？"),
        };

        var ranked = AiKnowledgeKeywordSearch.Rank(candidates,
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10);

        Assert.Single(ranked);
        Assert.Equal(AiKnowledgeKeywordSearch.SourceQuestion, ranked[0].Source);
    }

    [Fact]
    public void 正文命中应优先于关键词字段()
    {
        var candidates = new[]
        {
            new AiKnowledgeKeywordChunk(1, 100, 200, "知识库权限说明", Keywords: "知识库权限"),
        };

        var ranked = AiKnowledgeKeywordSearch.Rank(candidates,
            AiKnowledgeKeywordSearch.Tokenize("知识库权限"), 10);

        Assert.Single(ranked);
        Assert.Equal(AiKnowledgeKeywordSearch.SourceContent, ranked[0].Source);
    }

    [Fact]
    public void 空查询或无命中应返回空()
    {
        Assert.Empty(AiKnowledgeKeywordSearch.Tokenize("  "));
        Assert.Empty(AiKnowledgeKeywordSearch.Rank(
            [new AiKnowledgeKeywordChunk(1, 100, 200, "无关内容")],
            AiKnowledgeKeywordSearch.Tokenize("权限"), 10));
    }
}
