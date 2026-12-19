using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 解析结果缓存（docs/需求说明-05-AI.md / F6）：
/// 同内容同上限只解析一次，上限不同分别缓存，失败结果短期缓存避免反复 OCR，无上限重载直通。
/// </summary>
public sealed class CachedDocumentTextExtractorTests
{
    private static readonly byte[] Content = "hello"u8.ToArray();

    [Fact]
    public async Task 同内容同上限只解析一次()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = Create(inner);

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
        var extractor = Create(inner);

        await extractor.ExtractAsync(Content, "a.docx", Limits(1000));
        await extractor.ExtractAsync(Content, "a.docx", Limits(2000));

        await inner.Received(2).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 失败结果短期缓存避免重复解析()
    {
        var inner = Inner(DocumentTextResult.Fail("无法提取文本") with { UnreadablePages = [1] });
        var extractor = Create(inner);

        var first = await extractor.ExtractAsync(Content, "scan.pdf", Limits(1000));
        var second = await extractor.ExtractAsync(Content, "scan.pdf", Limits(1000));

        await inner.Received(1).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "scan.pdf",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
        Assert.False(first.Success);
        Assert.Equal(first.Error, second.Error);
    }

    [Fact]
    public async Task OCR执行档位变化应使缓存失效()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = Create(inner);
        var limits = Limits(1000);

        await extractor.ExtractAsync(Content, "a.docx", limits);
        // 并发档位是抽取语义的一部分（摘要进缓存键）：同内容不同档位必须分别解析
        await extractor.ExtractAsync(Content, "a.docx",
            limits with { Ocr = limits.Ocr with { Concurrency = 4 } });

        await inner.Received(2).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 版面执行档位变化应使缓存失效()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = Create(inner);
        var limits = Limits(1000);

        await extractor.ExtractAsync(Content, "a.docx", limits);
        await extractor.ExtractAsync(Content, "a.docx",
            limits with { Layout = limits.Layout with { MaxTablesPerPage = 3 } });

        await inner.Received(2).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OCR模型规格变化应使缓存失效()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = Create(inner);
        var limits = Limits(1000);

        await extractor.ExtractAsync(Content, "a.docx", limits);
        // 升级模型后不能复用旧档位的抽取结果
        await extractor.ExtractAsync(Content, "a.docx",
            limits with { OcrModelSize = DocumentOcrModelSize.Medium });

        await inner.Received(2).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 不带上限的重载按默认上限归一后走缓存()
    {
        var inner = Inner(DocumentTextResult.Ok("正文"));
        var extractor = Create(inner);

        await extractor.ExtractAsync(Content, "a.docx");
        await extractor.ExtractAsync(Content, "a.docx");

        // FR-OCR-2：默认上限只有一个来源，两次调用命中同一缓存键，只解析一次
        await inner.Received(1).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "a.docx",
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void OCR页数应计入结果且OcrApplied由页清单推导()
    {
        var result = DocumentTextResult.Ok("正文") with { OcrPages = [2, 5] };

        Assert.True(result.OcrApplied);
        Assert.Equal([2, 5], result.OcrPages);
    }

    [Fact]
    public void 同键替换应按差值调整容量统计()
    {
        var extractor = Create(Inner(DocumentTextResult.Ok("x")));

        extractor.Store("k", DocumentTextResult.Ok("ab"));
        Assert.Equal(4, extractor.EstimatedSizeBytes);

        extractor.Store("k", DocumentTextResult.Ok("abcdefghij"));
        Assert.Equal(20, extractor.EstimatedSizeBytes);
    }

    [Fact]
    public async Task 并发同内容请求共享单次解析()
    {
        var calls = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = Substitute.For<IDocumentTextExtractor>();
        inner.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref calls);
                return WaitThenOk(gate.Task);
            });
        var extractor = Create(inner);

        var first = extractor.ExtractAsync(Content, "a.docx", Limits(1000));
        var second = extractor.ExtractAsync(Content, "a.docx", Limits(1000));
        await WaitUntilAsync(() => Volatile.Read(ref calls) == 1);
        Assert.Equal(1, Volatile.Read(ref calls));

        gate.SetResult();
        var results = await Task.WhenAll(first, second);

        Assert.Equal("正文", results[0].Text);
        Assert.Equal("正文", results[1].Text);
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task 在途失败会移除占位以便后续重试()
    {
        var calls = 0;
        var inner = Substitute.For<IDocumentTextExtractor>();
        inner.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(_ => Interlocked.Increment(ref calls) == 1
                ? Task.FromException<DocumentTextResult>(new InvalidDataException("boom"))
                : Task.FromResult(DocumentTextResult.Ok("正文")));
        var extractor = Create(inner);

        var failed = extractor.ExtractAsync(Content, "a.docx", Limits(1000));

        await Assert.ThrowsAsync<InvalidDataException>(() => failed);

        // 失败后占位必须已移除：重试重新派发内层解析，而不是复用已失败的共享任务
        var retry = await extractor.ExtractAsync(Content, "a.docx", Limits(1000));
        Assert.True(retry.Success);
        Assert.Equal(2, Volatile.Read(ref calls));
    }

    private static async Task<DocumentTextResult> WaitThenOk(Task gate)
    {
        await gate.ConfigureAwait(false);
        return DocumentTextResult.Ok("正文");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token).ConfigureAwait(false);
        }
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

    private static CachedDocumentTextExtractor Create(IDocumentTextExtractor inner)
        => new(inner, Options.Create(new AiOptions()));

    private static DocumentExtractionLimits Limits(int maxChars) => new(maxChars, 30);
}
