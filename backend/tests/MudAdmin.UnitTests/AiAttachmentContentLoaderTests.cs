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
/// 附件装载（docs/ai-assistant-remediation-plan.md ADR-04 / C-3）：
/// 归属校验（越权与不存在同语义）、图片返回字节、文档返回抽取文本、数量/体积/字符上限。
/// </summary>
public class AiAttachmentContentLoaderTests
{
    private const long UserId = 7;

    private static readonly byte[] TextBytes = "附件正文"u8.ToArray();

    private static AiAttachmentContentLoader Create(IStoredFileReader reader, IDocumentTextExtractor? extractor = null,
        AiAttachmentOptions? limits = null)
        => new(reader,
            extractor ?? new PassthroughExtractor(),
            Options.Create(new AiOptions { Attachment = limits ?? new AiAttachmentOptions() }));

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
}
