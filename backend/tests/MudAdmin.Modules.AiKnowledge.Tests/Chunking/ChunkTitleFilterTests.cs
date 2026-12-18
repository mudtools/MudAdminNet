using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 标题不成块（docs/需求说明-06-AI知识库.md / R12）：
/// 区域级 section 让每个 <c>Title</c> 自成一节，分块入口必须只把它送进标题栈（面包屑/前缀），
/// 不产出"只有标题"的碎片块；同时标题文字不能丢，图注/表注也不能被误过滤。
/// </summary>
public sealed class ChunkTitleFilterTests
{
    private static readonly IOptions<AiRagOptions> Rag =
        Options.Create(new AiRagOptions { ChunkTargetChars = 60, ChunkOverlapChars = 0 });

    [Fact]
    public void 标题不应产生只有标题的独立块()
    {
        var sections = Build(out var text);
        var chunker = new KnowledgeChunker(Rag, null);

        var chunks = chunker.Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Paper });

        Assert.NotEmpty(chunks);
        Assert.DoesNotContain(chunks, chunk => chunk.Text.Trim() is "第一章" or "1.1 小节" or "第二章");
        // 标题文字仍出现在面包屑前缀里
        Assert.Contains(chunks, chunk => chunk.PrefixText.Contains("第一章"));
        Assert.Contains(chunks, chunk => chunk.PrefixText.Contains("1.1 小节"));
        // 正文一字不少
        Assert.Contains(chunks, chunk => chunk.Text.Contains("第一章的正文内容"));
        Assert.Contains(chunks, chunk => chunk.Text.Contains("小节里的正文内容"));
    }

    [Fact]
    public void 父子分块应把标题作为前缀而不是独立父块()
    {
        var sections = Build(out var text);
        var chunker = new KnowledgeChunker(Rag, null);

        var chunks = chunker.Chunk(new ChunkRequest(sections, text), new ChunkPolicy { ParentChild = true });

        var visible = chunks.Where(chunk => chunk.IsVisible).ToList();
        Assert.NotEmpty(visible);
        Assert.DoesNotContain(visible, chunk => chunk.Text.Trim() is "第一章" or "1.1 小节");
        Assert.Contains(visible, chunk => chunk.PrefixText.Contains("第一章"));
        Assert.Contains(visible, chunk => chunk.Text.Contains("第一章的正文内容"));
    }

    [Fact]
    public void 全篇只有标题时不应判定无可索引文本()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章", "第一章", 1, 1, Kind: DocumentSectionKind.Title),
            new("第二章", "第二章", 1, 2, Kind: DocumentSectionKind.Title),
        };
        var text = string.Join("\n", sections.Select(section => section.Text));
        var chunker = new KnowledgeChunker(Rag, null);

        var chunks = chunker.Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Paper });

        Assert.NotEmpty(chunks);
        Assert.Equal(text, string.Concat(chunks.Select(chunk => chunk.Text)));
    }

    [Fact]
    public void 图注表注不应被当作标题过滤()
    {
        // 图注/表注的正文就是注文本身；过滤掉即等于丢内容（相邻时已由图注/表注吸附并入图表片段）
        var sections = new List<DocumentSection>
        {
            new("图 1 系统架构", Page: 1, Kind: DocumentSectionKind.FigureCaption),
            new(string.Concat(Enumerable.Repeat("图内说明文字很长的正文内容。", 6)), Page: 1,
                Kind: DocumentSectionKind.Body),
        };
        var text = string.Join("\n", sections.Select(section => section.Text));
        var chunker = new KnowledgeChunker(Rag, null);

        var chunks = chunker.Chunk(new ChunkRequest(sections, text),
            new ChunkPolicy { Preset = AiKnowledgeChunkingPresets.Paper });

        Assert.Contains(chunks, chunk => chunk.Text.Contains("图 1 系统架构"));
    }

    /// <summary>两章两小节的区域级片段（Title 与 Body 分开，与抽取器输出同形）。</summary>
    private static List<DocumentSection> Build(out string text)
    {
        var bodyA = string.Concat(Enumerable.Repeat("第一章的正文内容。", 5));
        var bodyB = string.Concat(Enumerable.Repeat("小节里的正文内容。", 5));
        var sections = new List<DocumentSection>
        {
            new("第一章", "第一章", 1, 1, Kind: DocumentSectionKind.Title),
            new(bodyA, Page: 1, Kind: DocumentSectionKind.Body),
            new("1.1 小节", "1.1 小节", 2, 1, Kind: DocumentSectionKind.Title),
            new(bodyB, Page: 1, Kind: DocumentSectionKind.Body),
            new("第二章", "第二章", 1, 2, Kind: DocumentSectionKind.Title),
        };
        text = string.Join("\n", sections.Select(section => section.Text));
        return sections;
    }
}
