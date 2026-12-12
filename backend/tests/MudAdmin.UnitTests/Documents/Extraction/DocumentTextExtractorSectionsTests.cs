using System.Text;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class DocumentTextExtractorSectionsTests
{
    private static DocumentTextExtractor CreateExtractor()
        => new(Options.Create(new AiOptions()), new NoopDocumentPageRenderer(), new NoopPageNormalizer(),
            new NoopDocumentLayoutAnalyzer(), new FakeOcrEngine(),
            NullLogger<DocumentTextExtractor>.Instance);

    [Fact]
    public async Task Markdown应按标题切出结构化片段并保留标题行()
    {
        const string markdown = "# 概述\n这是概述。\n## 细节\n这是细节。";
        var content = Encoding.UTF8.GetBytes(markdown).AsMemory();

        var result = await CreateExtractor().ExtractAsync(content, "doc.md",
            new Api.Contracts.Documents.DocumentExtractionLimits(10_000, 100));

        Assert.True(result.Success);
        Assert.Equal(2, result.Sections.Count);
        Assert.Equal("概述", result.Sections[0].Heading);
        Assert.Equal(1, result.Sections[0].HeadingLevel);
        Assert.Contains("# 概述", result.Sections[0].Text);
        Assert.Equal("细节", result.Sections[1].Heading);
        Assert.Equal(2, result.Sections[1].HeadingLevel);
        // 全文仍是各片段以换行拼接，与 Text 一致，保证可回链定位。
        Assert.Equal(string.Join("\n", result.Sections.Select(section => section.Text)), result.Text);
    }

    [Fact]
    public async Task Markdown超长无空格标题应降级为正文()
    {
        var markdown = "# " + new string('长', 40) + "\n正文内容。";
        var content = Encoding.UTF8.GetBytes(markdown).AsMemory();

        var result = await CreateExtractor().ExtractAsync(content, "doc.md",
            new Api.Contracts.Documents.DocumentExtractionLimits(10_000, 100));

        Assert.True(result.Success);
        var section = Assert.Single(result.Sections);
        Assert.Null(section.Heading);
        Assert.Null(section.HeadingLevel);
        Assert.StartsWith("# ", section.Text);
    }

    [Fact]
    public async Task 纯文本应产出单个整体片段()
    {
        var content = Encoding.UTF8.GetBytes("一段没有标题的正文。").AsMemory();

        var result = await CreateExtractor().ExtractAsync(content, "note.txt",
            new Api.Contracts.Documents.DocumentExtractionLimits(10_000, 100));

        Assert.True(result.Success);
        Assert.Single(result.Sections);
        Assert.Null(result.Sections[0].Heading);
    }

    [Fact]
    public void 支持的扩展名应包含结构化与文档格式()
    {
        var extensions = CreateExtractor().SupportedExtensions;

        Assert.Contains(".md", extensions);
        Assert.Contains(".pdf", extensions);
        Assert.Contains(".docx", extensions);
        Assert.Contains(".xlsx", extensions);
    }
}
