using Microsoft.Extensions.Options;

using MudAdmin.Ai;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

namespace MudAdmin.UnitTests;

/// <summary>
/// 附件装载（docs/需求说明-05-AI.md）：
/// 归属校验（越权与不存在同语义）、图片返回字节、文档返回抽取文本、数量/体积/字符上限。
/// </summary>
public class AiAttachmentContentLoaderTests
{
    private const long UserId = 7;

    private static readonly byte[] TextBytes = "附件正文"u8.ToArray();

    private static AiAttachmentContentLoader Create(IStoredFileReader reader, IDocumentTextExtractor? extractor = null,
        AiAttachmentOptions? limits = null, IDocumentPageRenderer? renderer = null,
        IPdfPageVisionTranscriber? transcriber = null)
        => new(reader,
            extractor ?? new PassthroughExtractor(),
            renderer ?? new NoopRenderer(),
            transcriber ?? new NoopTranscriber(),
            Options.Create(new AiOptions { Attachment = limits ?? new AiAttachmentOptions() }));

    /// <summary>视觉上下文：开关打开 + 模型声明支持视觉（可转录）。</summary>
    private static AiAttachmentVisionContext VisionContext(bool supportsVision = true)
        => new(true, new AiModelDescriptor(1, "vision-model", "视觉模型", null, "http://localhost", "gpt-4o",
            null, 30, 20, null, false, true, SupportsVision: supportsVision));

    private sealed class NoopRenderer : IDocumentPageRenderer
    {
        public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DocumentPageImage>>([]);
    }

    /// <summary>渲染桩：对请求的每一页返回一张固定图片（只验证装配链路，不关心图片内容）。</summary>
    private sealed class FixedRenderer : IDocumentPageRenderer
    {
        public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
            IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DocumentPageImage>>(
                pages.Select(page => new DocumentPageImage(page, "image/png", [1, 2, 3])).ToList());
    }

    private sealed class NoopTranscriber : IPdfPageVisionTranscriber
    {
        public Task<string?> TranscribeAsync(AiModelDescriptor model, string fileName,
            IReadOnlyList<DocumentPageImage> pages, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
    }

    private sealed class FixedTranscriber(string text) : IPdfPageVisionTranscriber
    {
        public Task<string?> TranscribeAsync(AiModelDescriptor model, string fileName,
            IReadOnlyList<DocumentPageImage> pages, CancellationToken ct = default)
            => Task.FromResult<string?>(text);
    }

    private sealed class PassthroughExtractor : IDocumentTextExtractor
    {
        public IReadOnlyCollection<string> SupportedExtensions => [".txt"];

        public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
            CancellationToken ct = default)
            => Task.FromResult(DocumentTextResult.Ok(System.Text.Encoding.UTF8.GetString(content.Span)));

        public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
            DocumentExtractionLimits limits, CancellationToken ct = default)
            => ExtractAsync(content, fileName, ct);
    }

    private static StubFileReader Reader(long? ownerId, byte[]? content = null, string? contentType = null,
        string? fileName = "a.txt")
        => new StubFileReader(new StoredFileContent(content ?? TextBytes, contentType, fileName, ownerId));

    private sealed class StubFileReader(StoredFileContent? content) : IStoredFileReader
    {
        public Task<StoredFileContent?> ReadAsync(long ossId, CancellationToken ct = default)
            => Task.FromResult(content);
    }

    [Fact]
    public async Task C3_他人附件应被拒绝()
    {
        var loader = Create(Reader(ownerId: UserId + 1));

        var ex = await Assert.ThrowsAsync<AiChatException>(async () =>
            await loader.LoadAsync(UserId, [new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")]));

        Assert.Contains("无权访问", ex.Message);
    }

    [Fact]
    public async Task C3_附件不存在应报错()
    {
        var loader = Create(new StubFileReader(null));

        var ex = await Assert.ThrowsAsync<AiChatException>(async () =>
            await loader.LoadAsync(UserId, [new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")]));

        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task C3_图片应返回字节()
    {
        var bytes = new byte[] { 1, 2, 3 };
        var loader = Create(Reader(UserId, bytes, "image/png", "a.png"));

        var resolved = await loader.LoadAsync(UserId,
            [new AiChatAttachment(AiAttachmentKind.Image, 1, "a.png", "image/png")]);

        var image = Assert.Single(resolved);
        Assert.Equal(AiAttachmentKind.Image, image.Kind);
        Assert.Equal(bytes, image.Bytes);
        Assert.Equal("image/png", image.MimeType);
    }

    [Fact]
    public async Task C3_文档应返回文本()
    {
        var loader = Create(Reader(UserId));

        var resolved = await loader.LoadAsync(UserId,
            [new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")]);

        var text = Assert.Single(resolved);
        Assert.Equal(AiAttachmentKind.Text, text.Kind);
        Assert.Equal("附件正文", text.Text);
        Assert.Null(text.Bytes);
    }

    [Fact]
    public async Task C3_超过单文件上限应拒绝()
    {
        var loader = Create(Reader(UserId), limits: new AiAttachmentOptions { MaxBytes = 2 });

        var ex = await Assert.ThrowsAsync<AiChatException>(async () =>
            await loader.LoadAsync(UserId, [new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")]));

        Assert.Contains("上限", ex.Message);
    }

    [Fact]
    public async Task C3_超过最大附件数应拒绝()
    {
        var loader = Create(Reader(UserId), limits: new AiAttachmentOptions { MaxFiles = 1 });

        var ex = await Assert.ThrowsAsync<AiChatException>(async () =>
            await loader.LoadAsync(UserId,
            [
                new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt"),
                new AiChatAttachment(AiAttachmentKind.Text, 2, "b.txt"),
            ]));

        Assert.Contains("最多上传 1 个附件", ex.Message);
    }

    [Fact]
    public async Task C3_转为可读文案的解析失败应抛出()
    {
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Fail("文件未包含可提取的文本"));

        var loader = Create(Reader(UserId), extractor);

        var ex = await Assert.ThrowsAsync<AiChatException>(async () =>
            await loader.LoadAsync(UserId, [new AiChatAttachment(AiAttachmentKind.Text, 1, "a.txt")]));

        Assert.Contains("解析失败", ex.Message);
    }

    [Fact]
    public async Task C3_部分不可读且视觉可用时应合并页面图像识别()
    {
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("本地正文", [new DocumentSection("本地正文", Page: 1)])
                with { UnreadablePages = [2] });

        var loader = Create(Reader(UserId, contentType: "application/pdf", fileName: "扫描.pdf"), extractor,
            renderer: new FixedRenderer(), transcriber: new FixedTranscriber("第 2 页 扫描正文"));

        var resolved = await loader.LoadAsync(UserId,
            [new AiChatAttachment(AiAttachmentKind.Text, 1, "扫描.pdf")], VisionContext());

        var text = Assert.Single(resolved);
        Assert.Contains("本地正文", text.Text);
        Assert.Contains("【页面图像识别】", text.Text);
        Assert.Contains("扫描正文", text.Text);
        Assert.Equal("部分页面内容由页面图像识别", text.Note);
    }

    [Fact]
    public async Task C3_整篇不可读且视觉可用时应按扫描件交付()
    {
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Fail("该 PDF 未包含可提取的文本（可能是扫描件）")
                with { UnreadablePages = [1] });

        var loader = Create(Reader(UserId, contentType: "application/pdf", fileName: "扫描.pdf"), extractor,
            renderer: new FixedRenderer(), transcriber: new FixedTranscriber("第 1 页 识别正文"));

        var resolved = await loader.LoadAsync(UserId,
            [new AiChatAttachment(AiAttachmentKind.Text, 1, "扫描.pdf")], VisionContext());

        var text = Assert.Single(resolved);
        Assert.Equal("第 1 页 识别正文", text.Text);
        Assert.Equal("该文件为扫描件，内容由页面图像识别", text.Note);
    }

    [Fact]
    public async Task C3_整篇不可读且视觉不可用时应抛解析失败()
    {
        var extractor = Substitute.For<IDocumentTextExtractor>();
        extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Fail("该 PDF 未包含可提取的文本（可能是扫描件）")
                with { UnreadablePages = [1] });

        var loader = Create(Reader(UserId, contentType: "application/pdf", fileName: "扫描.pdf"), extractor,
            renderer: new FixedRenderer(), transcriber: new FixedTranscriber("不应用到"));

        var ex = await Assert.ThrowsAsync<AiChatException>(async () =>
            await loader.LoadAsync(UserId, [new AiChatAttachment(AiAttachmentKind.Text, 1, "扫描.pdf")],
                VisionContext(supportsVision: false)));

        Assert.Contains("解析失败", ex.Message);
    }
}
