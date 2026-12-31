using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
///：区域语义进入索引。
/// <para>
/// 核心不变量：机器描述<b>只</b>进关键词通道与向量文本回退，绝不写进 <see cref="TextChunk.Text"/>；
/// 纯图形/空表/印章区域即使没有正文也要产出一块可见占位分段，否则该区域在索引里等于不存在。
/// </para>
/// </summary>
public sealed class RegionSemanticsChunkingTests
{
    private const string FigureDescription = "系统架构示意图，包含接入层与存储层";

    private static KnowledgeChunker CreateChunker(int targetChars = 200, bool parentChild = false)
        => new(Options.Create(new AiRagOptions
        {
            ChunkTargetChars = targetChars,
            ChunkOverlapChars = 0,
            ParentChildEnabled = parentChild
        }));

    private static (List<DocumentSection> Sections, string FullText) Build(params DocumentSection[] sections)
    {
        var list = sections.ToList();
        return (list, string.Join("\n", list.Select(section => section.Text)));
    }

    [Fact]
    public void 空正文图形区域应产出可见占位块且描述只进关键词通道()
    {
        var (sections, text) = Build(
            new DocumentSection("第一段正文。", Page: 1),
            new DocumentSection(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1,
                RegionLabel: "image", SemanticDescription: FigureDescription));

        var chunks = CreateChunker().Chunk(new ChunkRequest(sections, text));

        var placeholder = Assert.Single(chunks, chunk => chunk.Text.Length == 0);
        Assert.True(placeholder.IsVisible);
        Assert.Equal(ChunkContentKind.Placeholder, placeholder.ContentKind);
        Assert.Equal("image", placeholder.RegionLabel);
        Assert.Equal(FigureDescription, placeholder.SemanticDescription);
        Assert.Equal(FigureDescription, placeholder.Keywords);
        // 描述绝不进入正文：坐标契约要求 Text 是原文精确子串（此处为空串）。
        Assert.Equal(string.Empty, placeholder.Text);
        Assert.True(placeholder.EndPosition <= text.Length);
    }

    [Fact]
    public void 有正文的区域描述应并入该块关键词且不污染正文与坐标()
    {
        var tableText = "| 职级 | 标准 |\n| --- | --- |\n| P6 | 100 |";
        var (sections, text) = Build(
            new DocumentSection(tableText, Kind: DocumentSectionKind.Table, Page: 2,
                RegionLabel: "table", SemanticDescription: "报销标准表"));

        var chunks = CreateChunker().Chunk(new ChunkRequest(sections, text));

        var chunk = Assert.Single(chunks);
        Assert.Equal(tableText, chunk.Text);
        Assert.Equal(0, chunk.StartPosition);
        Assert.Equal(tableText.Length, chunk.EndPosition);
        Assert.Equal("报销标准表", chunk.Keywords);
    }

    [Fact]
    public void 未产出描述的空区域不应凭空造块()
    {
        var (sections, text) = Build(
            new DocumentSection("第一段正文。", Page: 1),
            new DocumentSection(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1, RegionLabel: "image"));

        var chunks = CreateChunker().Chunk(new ChunkRequest(sections, text));

        Assert.DoesNotContain(chunks, chunk => chunk.Text.Length == 0);
    }

    [Fact]
    public void 文档末尾的连续空区域都应收尾为占位块()
    {
        var (sections, text) = Build(
            new DocumentSection("第一段正文。", Page: 1),
            new DocumentSection(string.Empty, Kind: DocumentSectionKind.Figure, Page: 2,
                RegionLabel: "image", SemanticDescription: "图一"),
            new DocumentSection(string.Empty, Kind: DocumentSectionKind.Seal, Page: 2,
                RegionLabel: "seal", SemanticDescription: "公章"));

        var chunks = CreateChunker().Chunk(new ChunkRequest(sections, text));

        var placeholders = chunks.Where(chunk => chunk.Text.Length == 0).ToArray();
        Assert.Equal(2, placeholders.Length);
        Assert.Contains(placeholders, chunk => chunk.RegionLabel == "image" && chunk.Keywords == "图一");
        Assert.Contains(placeholders, chunk => chunk.RegionLabel == "seal" && chunk.Keywords == "公章");
    }

    [Fact]
    public void 父子模式也应保留空区域的语义占位块()
    {
        var (sections, text) = Build(
            new DocumentSection(new string('文', 400), Page: 1),
            new DocumentSection(string.Empty, Kind: DocumentSectionKind.Figure, Page: 2,
                RegionLabel: "image", SemanticDescription: FigureDescription));

        var chunks = CreateChunker(targetChars: 100, parentChild: true)
            .Chunk(new ChunkRequest(sections, text, KnowledgeId: 1, DocumentId: 2));

        var placeholder = Assert.Single(chunks, chunk => chunk.Text.Length == 0);
        Assert.True(placeholder.IsVisible);
        Assert.Null(placeholder.ParentKey);
        Assert.Equal(FigureDescription, placeholder.Keywords);
        Assert.Contains(chunks, chunk => !chunk.IsVisible && chunk.ParentKey is not null);
    }

    [Fact]
    public void 含占位块的分块仍满足坐标契约与顺序()
    {
        var (sections, text) = Build(
            new DocumentSection("第一段正文。" + new string('甲', 20), Page: 1),
            new DocumentSection(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1,
                RegionLabel: "image", SemanticDescription: "示意图"),
            new DocumentSection("第二段正文。" + new string('乙', 20), Page: 2));

        // 坐标契约恒开，任何不变量破坏都会在此抛领域异常。
        var chunks = CreateChunker(targetChars: 20).Chunk(new ChunkRequest(sections, text));

        Assert.Contains(chunks, chunk => chunk.Text.Length == 0);
        foreach (var chunk in chunks)
        {
            Assert.True(chunk.StartPosition <= chunk.EndPosition);
            Assert.True(chunk.EndPosition <= text.Length);
            if (chunk.PrefixText.Length == 0)
            {
                Assert.Equal(text[chunk.StartPosition..chunk.EndPosition], chunk.Text);
            }
        }

        for (var index = 1; index < chunks.Count; index++)
        {
            Assert.True(chunks[index].StartPosition >= chunks[index - 1].StartPosition);
        }
    }

    [Theory]
    // 摘要进向量拼接：正文非空时也要前置摘要，而不是只对空正文生效。
    [InlineData("正文内容", "关键词", "摘要", "摘要\n正文内容")]
    [InlineData("", "关键词", null, "关键词")]
    [InlineData("", null, "摘要", "摘要")]
    [InlineData("", "  ", "摘要", "摘要")]
    public void 向量文本应正文优先并在空正文时回退到摘要或关键词(
        string content, string? keywords, string? summary, string expected)
        => Assert.Equal(expected, AiChunkVectorText.Resolve(content, keywords, summary));

    [Fact]
    public void 占位块即使带前缀正文也只能用摘要与关键词做向量输入()
    {
        var text = AiChunkVectorText.Resolve("区域描述前缀", "示意图", "摘要",
            ChunkContentKind.Placeholder);

        Assert.Equal("摘要\n示意图", text);
    }

    [Fact]
    public void 空正文分段缺少关键词应被领域拒绝()
    {
        var exception = Assert.Throws<DomainException>(() => AiKnowledgeChunk.Create(
            200, 100, 1, string.Empty, 0, new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 }));

        Assert.Contains("关键词", exception.Message);
    }

    [Fact]
    public void 空正文分段缺少语义来源应被领域拒绝()
    {
        var exception = Assert.Throws<DomainException>(() => AiKnowledgeChunk.Create(
            200, 100, 1, string.Empty, 0, new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 },
            keywords: "示意图"));

        Assert.Contains("semanticSource", exception.Message);
    }

    [Fact]
    public void 空正文分段带关键词与语义来源应落库诊断字段()
    {
        // 列宽必须容纳完整标记，否则落库静默截断、常量比较失配。
        Assert.True(AiKnowledgeChunk.MaxSemanticSourceLength
            >= AiKnowledgeChunk.SemanticSourceRegionDescription.Length);

        var chunk = AiKnowledgeChunk.Create(200, 100, 1, string.Empty, 0,
            new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 },
            keywords: "示意图", semanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription,
            semanticDescription: FigureDescription);

        Assert.Equal(string.Empty, chunk.Content);
        Assert.Equal(AiKnowledgeChunk.SemanticSourceRegionDescription, chunk.SemanticSource);
        Assert.Equal(FigureDescription, chunk.SemanticDescription);
    }

    [Fact]
    public void 空正文分段仅带摘要与语义来源应被接受()
    {
        var chunk = AiKnowledgeChunk.Create(200, 100, 1, string.Empty, 0,
            new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 },
            semanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription, summary: "图形块摘要");

        Assert.Equal("图形块摘要", chunk.Summary);
        Assert.True(string.IsNullOrWhiteSpace(chunk.Keywords));
    }

    [Fact]
    public void 块级摘要超长应截断到列宽()
    {
        var longSummary = new string('摘', AiKnowledgeChunk.MaxSummaryLength + 50);

        var chunk = AiKnowledgeChunk.Create(200, 100, 1, "正文", 1,
            new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 }, summary: longSummary);

        Assert.Equal(AiKnowledgeChunk.MaxSummaryLength, chunk.Summary!.Length);
    }
}
