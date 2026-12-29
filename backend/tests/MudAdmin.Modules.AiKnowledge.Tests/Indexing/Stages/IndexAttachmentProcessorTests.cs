using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using NSubstitute.Core;
using NSubstitute;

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
               Arg.Any<string?>(), Arg.Any<CancellationToken>())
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
        // WriteAsync(originalName, contentType, length, content, objectKeyPrefix, ct)：前缀在第 5 个实参（索引 4）
        Assert.Equal("ai-knowledge-attachment/100/200", captured!.Args()[4]);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task 关闭附件索引时应只登记不解析()
    {
        var document = CreateDocument(attachIndexEnabled: false);
        var extracted = ExtractedWith(new DocumentAttachment("合同.txt", 5, "text/plain",
            "合同内容"u8.ToArray()));
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
               Arg.Any<string?>(), Arg.Any<CancellationToken>())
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
                 Arg.Any<string?>(), Arg.Any<CancellationToken>())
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
               Arg.Any<string?>(), Arg.Any<CancellationToken>())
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
               Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new AiStoredFileRef(903, "长附件.txt", "text/plain", 5));
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<DocumentExtractionLimits>(),
                Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok(new string('字', 20)));

        var result = await CreateProcessor().ProcessAsync(document, extracted,
            Limits with { MaxChars = 10 }, CancellationToken.None);

        Assert.Equal("原文", result.Extracted.Text);
        Assert.NotNull(result.MediaMetaJson);
    }

    [Fact]
    public async Task 开启多模态引用时应抽取并登记缩略图主键与注记()
    {
        var document = CreateDocument();
        var extracted = new DocumentTextResult("图形说明", false, null)
        {
            Sections = [new DocumentSection("图形说明", Page: 1, Kind: DocumentSectionKind.Figure)],
        };
        var mediaRefExtractor = Substitute.For<IMediaRefExtractor>();
        DocumentMediaRefRequest? captured = null;
        mediaRefExtractor.ExtractAsync(Arg.Any<DocumentMediaRefRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Args()[0] as DocumentMediaRefRequest;
                return new DocumentMediaRefResult(
                    [new DocumentMediaRef(300, 1, 0, 4, "图形说明", 900)], "1 个图形区域没有可锚定文字");
            });

        var result = await CreateProcessor(mediaRefExtractor).ProcessAsync(document, extracted,
            Limits with { MediaRefsEnabled = true }, CancellationToken.None);

        var reference = Assert.Single(result.MediaRefs);
        Assert.Equal(900, reference.ThumbnailOssId);
        Assert.Equal("1 个图形区域没有可锚定文字", result.Note);
        Assert.NotNull(captured);
        Assert.Equal(IndexAttachmentProcessor.MaxMediaRefs, captured!.MaxRefs);
        Assert.Equal(IndexAttachmentProcessor.ThumbnailMaxEdge, captured.ThumbnailMaxEdge);
        Assert.Equal(DocumentId, captured.DocumentId);
        var thumbnails = AiKnowledgeMediaMeta.FromJson(result.MediaMetaJson)!.Thumbnails;
        Assert.Contains(900L, thumbnails!);
    }

    [Fact]
    public async Task 图片型附件应在多模态开启时并入图形片段并指向附件对象()
    {
        var document = CreateDocument();
        var extracted = ExtractedWith(new DocumentAttachment("架构图.png", 3, "image/png", new byte[] { 1, 2, 3 }));
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
               Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new AiStoredFileRef(901, "架构图.png", "image/png", 3));
        var mediaRefExtractor = Substitute.For<IMediaRefExtractor>();
        DocumentMediaRefRequest? captured = null;
        mediaRefExtractor.ExtractAsync(Arg.Any<DocumentMediaRefRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Args()[0] as DocumentMediaRefRequest;
                return new DocumentMediaRefResult([], null);
            });

        var result = await CreateProcessor(mediaRefExtractor).ProcessAsync(document, extracted,
            Limits with { MediaRefsEnabled = true }, CancellationToken.None);

        var section = Assert.Single(result.Extracted.Sections, item => item.Text == "附件：架构图.png");
        Assert.Equal(DocumentSectionKind.Figure, section.Kind);
        Assert.Equal(901, section.MediaSourceOssId);
        Assert.NotNull(section.Media);
        // 附件自身即原图：抽取请求里的片段必须带上附件对象主键，避免引用回主文档
        Assert.NotNull(captured);
        Assert.Contains(captured!.Extracted.Sections, item => item.MediaSourceOssId == 901);
        await _extractor.DidNotReceive().ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 关闭多模态引用时不应调用端口且结果为空()
    {
        var document = CreateDocument();
        var extracted = new DocumentTextResult("原文", false, null);
        var mediaRefExtractor = Substitute.For<IMediaRefExtractor>();

        var result = await CreateProcessor(mediaRefExtractor).ProcessAsync(document, extracted, Limits,
            CancellationToken.None);

        await mediaRefExtractor.DidNotReceive().ExtractAsync(Arg.Any<DocumentMediaRefRequest>(),
            Arg.Any<CancellationToken>());
        Assert.Empty(result.MediaRefs);
        Assert.Null(result.MediaMetaJson);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task 文本附件超出单篇并入上限应登记并注记()
    {
        var attachments = Enumerable.Range(1, IndexAttachmentProcessor.MaxIndexedAttachments + 1)
            .Select(index => new DocumentAttachment($"附件{index}.txt", 5, "text/plain", "内容"u8.ToArray()))
            .ToArray();
        var document = CreateDocument();
        var extracted = ExtractedWith(attachments);
        var ossId = 900;
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                 Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => new AiStoredFileRef(++ossId, (string)call.Args()[0]!, "text/plain", 5));
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<DocumentExtractionLimits>(),
                Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("附件正文"));

        var result = await CreateProcessor().ProcessAsync(document, extracted, Limits, CancellationToken.None);

        Assert.Contains("1 个文本附件超出单篇并入上限", result.Note);
        var media = AiKnowledgeMediaMeta.FromJson(result.MediaMetaJson);
        Assert.Equal(IndexAttachmentProcessor.MaxIndexedAttachments + 1, media!.Attachments.Count);
        Assert.Equal(1, media.Attachments.Count(entry => !entry.Indexed));
    }

    private IndexAttachmentProcessor CreateProcessor(IMediaRefExtractor? mediaRefExtractor = null)
        => new(_writer, _extractor, mediaRefExtractor ?? new NullMediaRefExtractor(),
            NullLogger<IndexAttachmentProcessor>.Instance);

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
