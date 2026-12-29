using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Indexing.Stages;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class IndexDocumentPreparerTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const string ModelKey = "embedding";
    private static readonly DateTime Now = new(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);

    private readonly IAiKnowledgeDocumentStore _documentStore = Substitute.For<IAiKnowledgeDocumentStore>();
    private readonly IStoredFileReader _fileReader = Substitute.For<IStoredFileReader>();
    private readonly IDocumentTextExtractor _extractor = Substitute.For<IDocumentTextExtractor>();
    private readonly IAiKnowledgeOcrSnapshotStore _snapshotStore = Substitute.For<IAiKnowledgeOcrSnapshotStore>();
    private readonly IAiKnowledgeOcrCorrectionStore _correctionStore = Substitute.For<IAiKnowledgeOcrCorrectionStore>();

    [Fact]
    public async Task 文件缺失或空文件或超过大小上限应拒绝()
    {
        _fileReader.ReadAsync(300, Arg.Any<CancellationToken>()).Returns((StoredFileContent?)null);
        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            CreatePreparer().PrepareAsync(CreateContext(), CancellationToken.None));

        _fileReader.ReadAsync(300, Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent([], "text/plain", "文件.txt", 1));
        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            CreatePreparer().PrepareAsync(CreateContext(), CancellationToken.None));

        _fileReader.ReadAsync(300, Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent(new byte[101], "text/plain", "文件.txt", 1));
        await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            CreatePreparer(new AiRagOptions { MaxDocumentBytes = 100 })
                .PrepareAsync(CreateContext(), CancellationToken.None));
    }

    [Fact]
    public async Task 抽取失败应记录OCR分类并附带增强档指引()
    {
        SetupReadableFile();
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(new DocumentTextResult("", false, "没有识别到文字")
            {
                OcrFailureKind = DocumentOcrFailureKind.NoTextFound
            });
        var context = CreateContext();

        var exception = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            CreatePreparer().PrepareAsync(context, CancellationToken.None));

        Assert.Contains("增强", exception.Message);
        Assert.Equal(DocumentOcrFailureKind.NoTextFound, context.OcrFailureKind);
    }

    [Fact]
    public async Task 抽取截断应明确失败()
    {
        SetupReadableFile();
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("文本", truncated: true));

        var exception = await Assert.ThrowsAsync<MudAdmin.SharedKernel.Exceptions.ServiceException>(() =>
            CreatePreparer().PrepareAsync(CreateContext(), CancellationToken.None));

        Assert.Contains("字符上限", exception.Message);
    }

    [Fact]
    public async Task 摘要一致且存在上一代可复用分段时应跳过抽取()
    {
        SetupReadableFile();
        var context = CreateContext();
        context.Document.IndexDigest = IndexDigest.ComputeIndexDigest(new byte[10],
            context.Knowledge, context.Document.OcrMode, new AiRagOptions(),
            new IndexDigest.DocumentParseInputs(context.Document.ParseProfile,
                context.Document.AttachIndexEnabled));
        context.Document.IndexGeneration = 2;
        _documentStore.ListReusableChunksAsync(DocumentId, 1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeReusableChunk>>(
            [
                new AiKnowledgeReusableChunk(1, "旧正文", 2, 1, 2, null, 1, null, null, null, null, true, "", null, null,
                    null, null, null)
            ]));

        var prepared = await CreatePreparer().PrepareAsync(context, CancellationToken.None);

        Assert.NotNull(prepared.ReusableChunks);
        Assert.Single(prepared.ReusableChunks!);
        Assert.Null(prepared.Extracted);
        await _extractor.DidNotReceive().ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PDF缺少基线快照时不得复用上一代分段()
    {
        SetupReadableFile();
        var context = CreateContext(fileName: "文件.pdf");
        context.Document.IndexDigest = IndexDigest.ComputeIndexDigest(new byte[10], context.Knowledge,
            context.Document.OcrMode, new AiRagOptions(),
            new IndexDigest.DocumentParseInputs(context.Document.ParseProfile,
                context.Document.AttachIndexEnabled));
        context.Document.IndexGeneration = 2;
        _documentStore.ListReusableChunksAsync(DocumentId, 1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeReusableChunk>>(
            [
                new AiKnowledgeReusableChunk(1, "旧正文", 2, 1, 2, null, null, 1, null, null, null, true, "",
                    null, null, null, null, null)
            ]));
        _snapshotStore.GetSnapshotAsync(DocumentId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiKnowledgeOcrSnapshot?>(null));

        var prepared = await CreatePreparer().PrepareAsync(context, CancellationToken.None);

        Assert.Null(prepared.ReusableChunks);
        Assert.NotNull(prepared.Extracted);
        await _extractor.Received(1).ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PDF已有基线快照时摘要一致可复用()
    {
        SetupReadableFile();
        var context = CreateContext(fileName: "文件.pdf");
        context.Document.IndexDigest = IndexDigest.ComputeIndexDigest(new byte[10], context.Knowledge,
            context.Document.OcrMode, new AiRagOptions(),
            new IndexDigest.DocumentParseInputs(context.Document.ParseProfile,
                context.Document.AttachIndexEnabled));
        context.Document.IndexGeneration = 2;
        _documentStore.ListReusableChunksAsync(DocumentId, 1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiKnowledgeReusableChunk>>(
            [
                new AiKnowledgeReusableChunk(1, "旧正文", 2, 1, 2, null, null, 1, null, null, null, true, "",
                    null, null, null, null, null)
            ]));
        _snapshotStore.GetSnapshotAsync(DocumentId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiKnowledgeOcrSnapshot?>(
                AiKnowledgeOcrSnapshot.Create(DocumentId, KnowledgeId, 300, new string('a', 64),
                    AiKnowledgeParseProfile.Local, "basic", DocumentExtractionPipeline.Version,
                    "[]", "[]", new string('b', 64), pageCount: 1, lineCount: 1)));

        var prepared = await CreatePreparer().PrepareAsync(context, CancellationToken.None);

        Assert.NotNull(prepared.ReusableChunks);
        Assert.Null(prepared.Extracted);
        await _extractor.DidNotReceive().ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 视觉转录关闭时应保留不可读页并写注记()
    {
        SetupReadableFile();
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("正文") with { UnreadablePages = [2] });
        var context = CreateContext(ocrMode: AiKnowledgeOcrMode.Vision);
        var transcriber = Substitute.For<IAiKnowledgeVisionTranscriber>();
        var renderer = Substitute.For<IDocumentPageRenderer>();

        var prepared = await CreatePreparer(new AiRagOptions
        {
            VisionTranscriptionEnabled = false
        }, transcriber: transcriber, renderer: renderer).PrepareAsync(context, CancellationToken.None);

        Assert.Equal([2], prepared.Extracted!.UnreadablePages);
        Assert.Contains("总开关已关闭", prepared.Extracted.Note);
        await transcriber.DidNotReceive().TranscribeAsync(Arg.Any<long>(), Arg.Any<string?>(),
            Arg.Any<string>(), Arg.Any<IReadOnlyList<DocumentPageImage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 视觉转录成功应拼接正文并移除已覆盖不可读页()
    {
        SetupReadableFile();
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("本地正文") with { UnreadablePages = [2] });
        var context = CreateContext(ocrMode: AiKnowledgeOcrMode.Vision, fileName: "文件.pdf");
        var transcriber = Substitute.For<IAiKnowledgeVisionTranscriber>();
        transcriber.TranscribeAsync(Arg.Any<long>(), Arg.Any<string?>(), Arg.Any<string>(),
                Arg.Any<IReadOnlyList<DocumentPageImage>>(), Arg.Any<CancellationToken>())
            .Returns(new AiVisionTranscriptionResult("视觉页文本", null));
        var renderer = Substitute.For<IDocumentPageRenderer>();
        renderer.RenderAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<IReadOnlyList<int>>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<DocumentPageImage>>(
            [
                new DocumentPageImage(2, "image/png", [1, 2, 3])
            ]));

        var prepared = await CreatePreparer(new AiRagOptions
        {
            VisionTranscriptionEnabled = true,
            VisionBudgetSeconds = 0
        }, transcriber, renderer).PrepareAsync(context, CancellationToken.None);

        Assert.Contains("本地正文\n视觉页文本", prepared.Extracted!.Text);
        Assert.Empty(prepared.Extracted.UnreadablePages);
        Assert.Contains(prepared.Extracted.Sections, section => section.Heading == "视觉转录");
        Assert.Contains("第 2 页由视觉模型转录", prepared.Extracted.Note);
    }

    [Fact]
    public async Task 请求外部档且解析成功应使用外部结果并保留生效档位()
    {
        SetupReadableFile();
        var context = CreateContext(profile: AiKnowledgeParseProfile.MinerU);
        var parser = Substitute.For<IExternalDocumentParser>();
        parser.IsConfigured(AiKnowledgeParseProfile.MinerU).Returns(true);
        parser.ParseAsync(Arg.Any<ExternalDocumentParseRequest>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("外部正文"));

        var prepared = await CreatePreparer(externalParser: parser).PrepareAsync(context, CancellationToken.None);

        Assert.Equal("外部正文", prepared.Extracted!.Text);
        Assert.Equal(AiKnowledgeParseProfile.MinerU, context.Document.ParseProfile);
        Assert.Equal(AiKnowledgeParseProfile.MinerU, context.Document.RequestedParseProfile);
        Assert.Null(context.Document.DegradedReasons);
        Assert.Contains("MinerU外部档解析成功", prepared.Extracted.Note);
        Assert.Equal(IndexDigest.ComputeIndexDigest(new byte[10], context.Knowledge, context.Document.OcrMode,
                new AiRagOptions(), new IndexDigest.DocumentParseInputs(AiKnowledgeParseProfile.MinerU,
                    context.Document.AttachIndexEnabled)),
            prepared.Digest);
        await _extractor.DidNotReceive().ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 外部档调用失败应回落本地并把生效档位改写为本地()
    {
        SetupReadableFile();
        var context = CreateContext(profile: AiKnowledgeParseProfile.MinerU);
        var parser = Substitute.For<IExternalDocumentParser>();
        parser.IsConfigured(AiKnowledgeParseProfile.MinerU).Returns(true);
        parser.ParseAsync(Arg.Any<ExternalDocumentParseRequest>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Fail("外部解析器返回 HTTP 500"));

        var prepared = await CreatePreparer(externalParser: parser).PrepareAsync(context, CancellationToken.None);

        Assert.Equal("正文", prepared.Extracted!.Text);
        Assert.Equal(AiKnowledgeParseProfile.Local, context.Document.ParseProfile);
        // 请求档不得被生效值覆盖，否则治理端无法发现「配了外部档却跑了本地」。
        Assert.Equal(AiKnowledgeParseProfile.MinerU, context.Document.RequestedParseProfile);
        Assert.Contains("解析档位降级：请求 MinerU，实际 本地", context.Document.DegradedReasons);
        Assert.Contains("调用失败", context.Document.DegradedReasons);
        Assert.Contains("已回落本地引擎", prepared.Extracted.Note);
        Assert.Contains("HTTP 500", prepared.Extracted.Note);
        Assert.Equal(IndexDigest.ComputeIndexDigest(new byte[10], context.Knowledge, context.Document.OcrMode,
                new AiRagOptions(), new IndexDigest.DocumentParseInputs(AiKnowledgeParseProfile.Local,
                    context.Document.AttachIndexEnabled)),
            prepared.Digest);
    }

    [Fact]
    public async Task 未装配或未配置外部解析器应按本地档降级()
    {
        SetupReadableFile();
        var context = CreateContext(profile: AiKnowledgeParseProfile.Docling);

        var prepared = await CreatePreparer().PrepareAsync(context, CancellationToken.None);
        Assert.Equal(AiKnowledgeParseProfile.Local, context.Document.ParseProfile);
        // 未装配与调用失败是两类原因，诊断文案必须可区分。
        Assert.Equal(AiKnowledgeParseProfile.Docling, context.Document.RequestedParseProfile);
        Assert.Contains("未装配或地址未配置", context.Document.DegradedReasons);
        Assert.DoesNotContain("调用失败", context.Document.DegradedReasons);
        Assert.Contains("未装配或地址未配置", prepared.Extracted!.Note);

        var unconfigured = Substitute.For<IExternalDocumentParser>();
        unconfigured.IsConfigured(AiKnowledgeParseProfile.Docling).Returns(false);
        var degradedContext = CreateContext(profile: AiKnowledgeParseProfile.Docling);
        var degraded = await CreatePreparer(externalParser: unconfigured).PrepareAsync(
            degradedContext, CancellationToken.None);

        Assert.Contains("Docling外部解析器未装配或地址未配置", degraded.Extracted!.Note);
        Assert.Equal(AiKnowledgeParseProfile.Docling, degradedContext.Document.RequestedParseProfile);
        Assert.Contains("未装配或地址未配置", degradedContext.Document.DegradedReasons);
    }

    [Fact]
    public async Task 多模态引用应随准备结果透传给索引管线()
    {
        SetupReadableFile();
        var mediaRefExtractor = Substitute.For<IMediaRefExtractor>();
        var reference = new DocumentMediaRef(300, 1, 0, 2, "正文", 900);
        mediaRefExtractor.ExtractAsync(Arg.Any<DocumentMediaRefRequest>(), Arg.Any<CancellationToken>())
            .Returns(new DocumentMediaRefResult([reference], null));

        var prepared = await CreatePreparer(rag: new AiRagOptions { MediaRefsEnabled = true },
                mediaRefExtractor: mediaRefExtractor)
            .PrepareAsync(CreateContext(), CancellationToken.None);

        Assert.Equal(reference, Assert.Single(prepared.MediaRefs!));
        Assert.Contains(900L, AiKnowledgeMediaMeta.FromJson(prepared.MediaMetaJson)!.Thumbnails!);
    }

    private void SetupReadableFile()
    {
        _fileReader.ReadAsync(300, Arg.Any<CancellationToken>())
            .Returns(new StoredFileContent(new byte[10], "text/plain", "文件.txt", 1));
        _extractor.ExtractAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                Arg.Any<DocumentExtractionLimits>(), Arg.Any<CancellationToken>())
            .Returns(DocumentTextResult.Ok("正文"));
    }

    private IndexDocumentPreparer CreatePreparer(AiRagOptions? rag = null,
        IAiKnowledgeVisionTranscriber? transcriber = null, IDocumentPageRenderer? renderer = null,
        IMediaRefExtractor? mediaRefExtractor = null, IExternalDocumentParser? externalParser = null)
    {
        var attachmentProcessor = new IndexAttachmentProcessor(
            Substitute.For<IKnowledgeFileWriter>(), _extractor,
            mediaRefExtractor ?? new NullMediaRefExtractor(),
            NullLogger<IndexAttachmentProcessor>.Instance);
        var visionStage = new AiVisionTranscriptionStage(
            transcriber is null ? [] : [transcriber], renderer is null ? [] : [renderer],
            NullLogger<AiVisionTranscriptionStage>.Instance);
        return new(_documentStore, _fileReader, _extractor,
            new AiKnowledgeExtractionPostProcessor(visionStage, attachmentProcessor),
            Options.Create(rag ?? new AiRagOptions()),
            NullLogger<IndexDocumentPreparer>.Instance,
            externalParser ?? new NullExternalDocumentParser(),
            new AiKnowledgeOcrProofreadSource(_snapshotStore, _correctionStore));
    }

    private static AiKnowledgeIndexRunContext CreateContext(string? ocrMode = null, string fileName = "文件.txt",
        string? profile = null)
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, 1, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        var document = AiKnowledgeDocument.Create(KnowledgeId, 300, fileName, "text/plain", 10, 1,
            $"T{Guid.NewGuid():N}", ocrMode: ocrMode);
        if (profile is not null)
        {
            // 请求档与生效档同源：索引期回落只改 ParseProfile，请求值必须保留。
            document.RequestedParseProfile = profile;
            document.ParseProfile = profile;
        }
        document.Id = DocumentId;
        return new AiKnowledgeIndexRunContext(DocumentId, CancellationToken.None)
        {
            Document = document,
            Knowledge = knowledge,
            Lease = new AiKnowledgeIndexLease(DocumentId, KnowledgeId, 300, fileName, "text/plain", 10, 1, 1,
                Now.AddMinutes(5), "run-1")
        };
    }
}
