using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;

using NSubstitute;
using NSubstitute.Core;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexAttachmentProcessorTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private static readonly DocumentExtractionLimits Limits = new(10_000, 100);

    private readonly IKnowledgeFileWriter _writer = Substitute.For<IKnowledgeFileWriter>();
    private readonly IDocumentTextExtractor _extractor = Substitute.For<IDocumentTextExtractor>();

    public IndexAttachmentProcessorTests()
    {
        _extractor.SupportedExtensions.Returns([".txt", ".md"]);
    }

    [Fact]
    public async Task 文本附件应上传登记并并入正文与分段()
    {
        var document = CreateDocument();
        var extracted = ExtractedWith(new DocumentAttachment("合同.txt", 5, "text/plain",
            "合同内容"u8.ToArray()));
        CallInfo? captured = null;
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                Arg.Any<CancellationToken>(), Arg.Any<string?>())
            .Returns(call =>
            {
                captured = call;
                return new AiStoredFileRef(900, "合同.txt", "text/plain", 5);
            });
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), "合同.txt", Arg.Any<DocumentExtractionLimits>(),
                Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("附件正文"));

        var result = await CreateProcessor().ProcessAsync(document, extracted, Limits, CancellationToken.None);

        Assert.Equal("原文\n附件正文", result.Extracted.Text);
        var section = Assert.Single(result.Extracted.Sections, section => section.Heading == "附件：合同.txt");
        Assert.Equal(2, section.HeadingLevel);
        var media = AiKnowledgeMediaMeta.FromJson(result.MediaMetaJson);
        var attachment = Assert.Single(media!.Attachments);
        Assert.Equal(900, attachment.OssId);
        Assert.True(attachment.Indexed);
        Assert.Equal("合同.txt", attachment.FileName);
        Assert.Equal("ai-knowledge-attachment/100/200", captured!.Args()[5]);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task 关闭附件索引时应只登记不解析()
    {
        var document = CreateDocument(attachIndexEnabled: false);
        var extracted = ExtractedWith(new DocumentAttachment("合同.txt", 5, "text/plain",
            "合同内容"u8.ToArray()));
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                Arg.Any<CancellationToken>(), Arg.Any<string?>())
            .Returns(new AiStoredFileRef(900, "合同.txt", "text/plain", 5));

        var result = await CreateProcessor().ProcessAsync(document, extracted, Limits, CancellationToken.None);

        Assert.Equal("原文", result.Extracted.Text);
        await _extractor.DidNotReceive().ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
        var attachment = Assert.Single(AiKnowledgeMediaMeta.FromJson(result.MediaMetaJson)!.Attachments);
        Assert.False(attachment.Indexed);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task 非文本附件只入库不抽取()
    {
        var document = CreateDocument();
        var extracted = ExtractedWith(new DocumentAttachment("架构图.png", 5, "image/png",
            new byte[] { 1, 2, 3 }));
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                Arg.Any<CancellationToken>(), Arg.Any<string?>())
            .Returns(new AiStoredFileRef(901, "架构图.png", "image/png", 3));

        var result = await CreateProcessor().ProcessAsync(document, extracted, Limits, CancellationToken.None);

        await _extractor.DidNotReceive().ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
        var attachment = Assert.Single(AiKnowledgeMediaMeta.FromJson(result.MediaMetaJson)!.Attachments);
        Assert.Equal(901, attachment.OssId);
        Assert.False(attachment.Indexed);
    }

    [Fact]
    public async Task 单个附件上传失败应跳过并注记()
    {
        var document = CreateDocument();
        var extracted = ExtractedWith(
            new DocumentAttachment("坏附件.txt", 5, "text/plain", "内容"u8.ToArray()),
            new DocumentAttachment("好附件.txt", 5, "text/plain", "内容"u8.ToArray()));
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                Arg.Any<CancellationToken>(), Arg.Any<string?>())
            .Returns(call => (string)call.Args()[0]! == "坏附件.txt"
                ? throw new InvalidOperationException("OSS 不可用")
                : new AiStoredFileRef(902, "好附件.txt", "text/plain", 5));
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<DocumentExtractionLimits>(),
                Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("好附件正文"));

        var result = await CreateProcessor().ProcessAsync(document, extracted, Limits, CancellationToken.None);

        var media = AiKnowledgeMediaMeta.FromJson(result.MediaMetaJson);
        var attachment = Assert.Single(media!.Attachments);
        Assert.Equal("好附件.txt", attachment.FileName);
        Assert.Contains("1 个附件上传失败已跳过", result.Note);
    }

    [Fact]
    public async Task 合并后超出字符预算应放弃并入但保留登记()
    {
        var document = CreateDocument();
        var extracted = ExtractedWith(new DocumentAttachment("长附件.txt", 5, "text/plain",
            "内容"u8.ToArray()));
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                Arg.Any<CancellationToken>(), Arg.Any<string?>())
            .Returns(new AiStoredFileRef(903, "长附件.txt", "text/plain", 5));
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<DocumentExtractionLimits>(),
                Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok(new string('字', 20)));

        var result = await CreateProcessor().ProcessAsync(document, extracted,
            Limits with { MaxChars = 10 }, CancellationToken.None);

        Assert.Equal("原文", result.Extracted.Text);
        Assert.NotNull(result.MediaMetaJson);
    }

    private IndexAttachmentProcessor CreateProcessor()
        => new(_writer, _extractor, NullLogger<IndexAttachmentProcessor>.Instance);

    private static AiKnowledgeDocument CreateDocument(bool attachIndexEnabled = true)
    {
        var document = AiKnowledgeDocument.Create(KnowledgeId, 300, "邮件.eml", "message/rfc822", 10, 1,
            $"T{Guid.NewGuid():N}", attachIndexEnabled: attachIndexEnabled);
        document.Id = DocumentId;
        return document;
    }

    private static DocumentTextResult ExtractedWith(params DocumentAttachment[] attachments)
        => new("原文", false, null)
        {
            Sections = [new DocumentSection("原文")],
            Attachments = attachments
        };
}
