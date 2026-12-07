using NSubstitute;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;

namespace MudAdmin.UnitTests;

/// <summary>
/// 解析结果缓存（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.2.6 / F6）：
/// 同内容同上限只解析一次，上限不同分别缓存，失败结果短期缓存避免反复 OCR，无上限重载直通。
/// </summary>
public sealed class CachedDocumentTextExtractorTests
{
    private static readonly byte[] Content = "hello"u8.ToArray();

    [Fact]
    public async Task 同内容同上限只解析一次()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = new CachedDocumentTextExtractor(inner);

        var first = await extractor.ExtractAsync(Content, "a.docx", Limits(1000));
        var second = await extractor.ExtractAsync(Content, "a.docx", Limits(1000));

        await inner.Received(1).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
        Assert.Equal(first.Text, second.Text);
    }

    [Fact]
    public async Task 上限不同时分别缓存()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = new CachedDocumentTextExtractor(inner);

        await extractor.ExtractAsync(Content, "a.docx", Limits(1000));
        await extractor.ExtractAsync(Content, "a.docx", Limits(2000));

        await inner.Received(2).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 失败结果短期缓存避免重复解析()
    {
        var inner = Inner(DocumentTextResult.Fail("无法提取文本") with { UnreadablePages = [1] });
        var extractor = new CachedDocumentTextExtractor(inner);

        var first = await extractor.ExtractAsync(Content, "scan.pdf", Limits(1000));
        var second = await extractor.ExtractAsync(Content, "scan.pdf", Limits(1000));

        await inner.Received(1).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "scan.pdf",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
        Assert.False(first.Success);
        Assert.Equal(first.Error, second.Error);
    }

    [Fact]
    public async Task 不带上限的重载直通不缓存()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = new CachedDocumentTextExtractor(inner);

        await extractor.ExtractAsync(Content, "a.docx");
        await extractor.ExtractAsync(Content, "a.docx");

        await inner.Received(2).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<CancellationToken>());
    }

    private static IDocumentTextExtractor Inner(DocumentTextResult result)
    {
        var inner = Substitute.For<IDocumentTextExtractor>();
        inner.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(result));
        inner.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(result));
        return inner;
    }

    private static DocumentExtractionLimits Limits(int maxChars) => new(maxChars, 30);
}
