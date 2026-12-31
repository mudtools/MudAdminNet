using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 零长度语义占位块护栏：判定口径唯一复用显式 <c>ContentKind</c>（旧行无类别时空正文兼容），
/// 过滤只剔纯向量命中、占比收敛到两成以内，避免占位块稀释正文召回。
/// </summary>
public sealed class AiKnowledgePlaceholderPolicyTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;

    [Fact]
    public void 显式占位类别或空正文的块应判定为占位块()
    {
        Assert.True(AiKnowledgePlaceholderPolicy.IsPlaceholder(Row(1, content: "")));
        Assert.True(AiKnowledgePlaceholderPolicy.IsPlaceholder(
            Row(2, content: null, contentKind: ChunkContentKind.Placeholder)));
        Assert.False(AiKnowledgePlaceholderPolicy.IsPlaceholder(Row(3, content: "正文")));
        // 机器来源不再等于占位：带正文的区域增强块必须与正文同权。
        Assert.False(AiKnowledgePlaceholderPolicy.IsPlaceholder(
            Row(4, content: "正文", semanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription)));
    }

    [Fact]
    public void filter_empty关闭时应保留全部候选()
    {
        var candidates = new[] { Candidate(1, placeholder: true), Candidate(2) };
        var matches = new Dictionary<long, AiVectorMatch>
        {
            [1] = Match(1),
            [2] = Match(2)
        };

        var (kept, filtered) = AiKnowledgePlaceholderPolicy.FilterRecallCandidates(candidates, matches, false);

        Assert.Equal(2, kept.Length);
        Assert.Equal(0, filtered);
    }

    [Fact]
    public void filter_empty开启时仅保留关键词命中的占位块()
    {
        var candidates = new[]
        {
            Candidate(1, placeholder: true),
            Candidate(2, placeholder: true),
            Candidate(3)
        };
        var matches = new Dictionary<long, AiVectorMatch>
        {
            [1] = Match(1),
            [2] = Match(2, source: "keyword_keyword"),
            [3] = Match(3)
        };

        var (kept, filtered) = AiKnowledgePlaceholderPolicy.FilterRecallCandidates(candidates, matches, true);

        Assert.Equal(1, filtered);
        Assert.Equal([2L, 3L], kept.Select(a => a.Row.ChunkId));
    }

    [Fact]
    public void 占比护栏应按分数丢弃超额占位块且收敛到两成以内()
    {
        var candidates = new List<CitationCandidate>
        {
            Candidate(1, placeholder: true, score: 0.9),
            Candidate(2, score: 0.95),
            Candidate(3, placeholder: true, score: 0.8),
            Candidate(4, score: 0.85),
            Candidate(5, placeholder: true, score: 0.7),
            Candidate(6, score: 0.75),
            Candidate(7, placeholder: true, score: 0.6),
            Candidate(8, score: 0.65)
        };

        var (dropped, sources) = AiKnowledgePlaceholderPolicy.ApplyShareCap(
            candidates, AiKnowledgePlaceholderPolicy.MaxShare);

        Assert.Equal(3, dropped);
        Assert.Single(candidates, a => AiKnowledgePlaceholderPolicy.IsPlaceholder(a.Row));
        Assert.Contains("placeholder×1", sources);
        var remaining = candidates.Count;
        var placeholders = candidates.Count(a => AiKnowledgePlaceholderPolicy.IsPlaceholder(a.Row));
        Assert.True(placeholders * 1d / remaining <= AiKnowledgePlaceholderPolicy.MaxShare);
    }

    [Fact]
    public void 无占位块时占比护栏不应改动候选()
    {
        var candidates = new List<CitationCandidate> { Candidate(1), Candidate(2), Candidate(3) };

        var (dropped, _) = AiKnowledgePlaceholderPolicy.ApplyShareCap(
            candidates, AiKnowledgePlaceholderPolicy.MaxShare);

        Assert.Equal(0, dropped);
        Assert.Equal(3, candidates.Count);
    }

    private static CitationCandidate Candidate(long chunkId, bool placeholder = false, double score = 0.5)
        => new(placeholder
            ? Row(chunkId, content: null, contentKind: ChunkContentKind.Placeholder)
            : Row(chunkId), score);

    private static AiKnowledgeCitationRow Row(long chunkId, string? content = "正文", string? semanticSource = null,
        string contentKind = ChunkContentKind.Text)
        => new(chunkId, KnowledgeId, DocumentId, (int)chunkId, content!, "文件.txt", "DOC-1", "知识库",
            2, 0, 10, null, null, null, SemanticSource: semanticSource, ContentKind: contentKind);

    private static AiVectorMatch Match(long chunkId, string? source = null)
        => new($"id-{chunkId}", KnowledgeId, DocumentId, chunkId, 0.5, source);
}
