using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Parsing.Media;

using NSubstitute;

using SkiaSharp;

namespace MudAdmin.UnitTests.Documents.Parsing.Media;

/// <summary>
/// 多模态引用抽取：锚点定位、缩略图落 OSS、失败与上限的降级注记。
/// </summary>
public sealed class MediaRefExtractorTests
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long SourceOssId = 300;

    private readonly IKnowledgeFileWriter _writer = Substitute.For<IKnowledgeFileWriter>();
    private readonly List<Uploaded> _uploads = [];

    public MediaRefExtractorTests()
    {
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                 Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                using var memory = new MemoryStream();
                ((Stream)call.Args()[3]).CopyTo(memory);
                var uploaded = new Uploaded((string)call.Args()[0]!, (string)call.Args()[1]!,
                    (string?)call.Args()[4], memory.ToArray());
                _uploads.Add(uploaded);
                return new AiStoredFileRef(900 + _uploads.Count, uploaded.Name, "image/png", memory.Length);
            });
    }

    [Fact]
    public async Task 命中锚点应上传缩略图并返回坐标引用()
    {
        var request = Request(new DocumentTextResult("前文图形说明后文", false, null)
        {
            Sections =
            [
                new DocumentSection("图形说明", Page: 3, Kind: DocumentSectionKind.Figure,
                    Media: new DocumentSectionMedia(20, 10, PngBytes(20, 10))),
            ],
        });

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        var reference = Assert.Single(result.Refs);
        Assert.Equal(SourceOssId, reference.SourceOssId);
        Assert.Equal(3, reference.Page);
        Assert.Equal(2, reference.StartPosition);
        Assert.Equal(6, reference.EndPosition);
        Assert.Equal("图形说明", reference.AnchorText);
        Assert.NotNull(reference.ThumbnailOssId);
        Assert.Null(result.Note);
        var upload = Assert.Single(_uploads);
        Assert.Equal("ai-knowledge-media/100/200", upload.Prefix);
        Assert.Equal("3-2.png", upload.Name);
    }

    [Fact]
    public async Task 空文本区域应跳过并注记()
    {
        var request = Request(new DocumentTextResult("前文后文", false, null)
        {
            Sections =
            [
                new DocumentSection("", Page: 1, RegionLabel: "figure",
                    Media: new DocumentSectionMedia(20, 10, PngBytes(20, 10))),
            ],
        });

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        Assert.Empty(result.Refs);
        Assert.Contains("没有可锚定文字", result.Note);
    }

    [Fact]
    public async Task 原文未命中应跳过并注记()
    {
        var request = Request(new DocumentTextResult("前文后文", false, null)
        {
            Sections =
            [
                new DocumentSection("图形说明", Page: 1, Kind: DocumentSectionKind.Figure,
                    Media: new DocumentSectionMedia(20, 10, PngBytes(20, 10))),
            ],
        });

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        Assert.Empty(result.Refs);
        Assert.Contains("未在全文命中", result.Note);
    }

    [Fact]
    public async Task 达到引用上限应停止抽取且不误报跳过()
    {
        var request = Request(new DocumentTextResult("图形一图形二", false, null)
        {
            Sections =
            [
                new DocumentSection("图形一", Page: 1, Media: new DocumentSectionMedia(20, 10, PngBytes(20, 10))),
                new DocumentSection("图形二", Page: 1, Media: new DocumentSectionMedia(20, 10, PngBytes(20, 10))),
            ],
        }, maxRefs: 1);

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        Assert.Single(result.Refs);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task 缩略图上传失败应保留原图引用并注记()
    {
        _writer.WriteAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<Stream>(),
                Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns<Task<AiStoredFileRef>>(_ => throw new InvalidOperationException("OSS 不可用"));
        var request = Request(new DocumentTextResult("图形说明", false, null)
        {
            Sections =
            [
                new DocumentSection("图形说明", Page: 2, Media: new DocumentSectionMedia(20, 10, PngBytes(20, 10))),
            ],
        });

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        var reference = Assert.Single(result.Refs);
        Assert.Null(reference.ThumbnailOssId);
        Assert.Contains("上传失败", result.Note);
    }

    [Fact]
    public async Task 超限边长应等比缩小缩略图()
    {
        var request = Request(new DocumentTextResult("图形说明", false, null)
        {
            Sections =
            [
                new DocumentSection("图形说明", Page: 1, Media: new DocumentSectionMedia(200, 100, PngBytes(200, 100))),
            ],
        }, maxEdge: 50);

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        Assert.NotNull(Assert.Single(result.Refs).ThumbnailOssId);
        var upload = Assert.Single(_uploads);
        using var bitmap = SKBitmap.Decode(upload.Bytes);
        Assert.NotNull(bitmap);
        Assert.Equal(50, bitmap.Width);
        Assert.Equal(25, bitmap.Height);
    }

    [Fact]
    public async Task 区域携带原图对象主键时应覆盖默认源对象()
    {
        var request = Request(new DocumentTextResult("图形说明", false, null)
        {
            Sections =
            [
                new DocumentSection("图形说明", Page: 1, Kind: DocumentSectionKind.Figure,
                    Media: new DocumentSectionMedia(20, 10, PngBytes(20, 10)), MediaSourceOssId: 901),
            ],
        });

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        Assert.Equal(901, Assert.Single(result.Refs).SourceOssId);
    }

    [Fact]
    public async Task 未带尺寸且无需缩小的载荷应编码为PNG保持对象类型一致()
    {
        byte[] JpegBytes(int width, int height)
        {
            using var bitmap = new SKBitmap(width, height);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Gray);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return data.ToArray();
        }

        var request = Request(new DocumentTextResult("图形说明", false, null)
        {
            Sections =
            [
                // 图片型附件直传：载荷是 JPEG 字节但未带尺寸，边长又未超限
                new DocumentSection("图形说明", Page: 1, Kind: DocumentSectionKind.Figure,
                    Media: new DocumentSectionMedia(0, 0, JpegBytes(20, 10))),
            ],
        });

        var result = await Create().ExtractAsync(request, CancellationToken.None);

        Assert.NotNull(Assert.Single(result.Refs).ThumbnailOssId);
        var upload = Assert.Single(_uploads);
        Assert.Equal("image/png", upload.ContentType);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], upload.Bytes.Take(4).ToArray());
    }

    private MediaRefExtractor Create() => new(_writer, NullLogger<MediaRefExtractor>.Instance);

    private static DocumentMediaRefRequest Request(DocumentTextResult extracted, int maxRefs = 50, int maxEdge = 1_024)
        => new(KnowledgeId, DocumentId, SourceOssId, "文档.pdf", extracted, maxRefs, maxEdge);

    private static byte[] PngBytes(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private sealed record Uploaded(string Name, string ContentType, string? Prefix, byte[] Bytes);
}
