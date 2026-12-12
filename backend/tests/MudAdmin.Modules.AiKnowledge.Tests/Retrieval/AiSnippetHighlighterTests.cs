using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 命中高亮区间（PRD-25 §4.6.1）：后端按检索词在 snippet 上定位并合并，前端只渲染。
/// </summary>
public sealed class AiSnippetHighlighterTests
{
    [Fact]
    public void 应标出全部命中词出现位置()
    {
        var ranges = AiSnippetHighlighter.Compute("Alpha beta alpha gamma", ["alpha"]);

        Assert.Equal(2, ranges.Count);
        Assert.Equal(new AiHighlightRange(0, 5), ranges[0]);
        Assert.Equal(new AiHighlightRange(11, 16), ranges[1]);
    }

    [Fact]
    public void 重叠与相邻区间应合并()
    {
        var ranges = AiSnippetHighlighter.Compute("abcdef", ["abcd", "cdef", "ef"]);

        var merged = Assert.Single(ranges);
        Assert.Equal(new AiHighlightRange(0, 6), merged);
    }

    [Fact]
    public void 大小写不同也应命中()
    {
        var ranges = AiSnippetHighlighter.Compute("RAG 检索 ragflow", ["rag"]);

        Assert.Equal(2, ranges.Count);
    }

    [Fact]
    public void 无命中或空输入应返回空区间()
    {
        Assert.Empty(AiSnippetHighlighter.Compute("正文", ["不存在"]));
        Assert.Empty(AiSnippetHighlighter.Compute("正文", []));
        Assert.Empty(AiSnippetHighlighter.Compute("", ["词"]));
    }

    [Fact]
    public void 超出片段长度的词不应越界()
    {
        var ranges = AiSnippetHighlighter.Compute("短", ["超过片段长度的检索词"]);

        Assert.Empty(ranges);
    }
}
