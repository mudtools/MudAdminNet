using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Pdf;
using MudAdmin.Documents.Extraction.Regions;

using MudAdmin.UnitTests.Testing.TestDoubles;

using SkiaSharp;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class PdfRegionSemanticDescriberTests
{
    private static readonly DocumentExtractionLimits Enabled = new DocumentExtractionLimits(10_000, 10) with
    {
        RegionDescriptionEnabled = true,
        RegionDescribeModel = "vision",
    };

    [Fact]
    public async Task 开关关闭时不开启会话()
    {
        var port = new FakeRegionDescriber();
        var describer = Build(port);

        var result = await describer.DescribeAsync(Layout(), [], Page(), Enabled with { RegionDescriptionEnabled = false },
            new PdfPageTally(), default);

        Assert.Empty(result.Descriptions);
        Assert.Empty(result.Media);
        Assert.Equal(0, port.OpenSessionCalls);
    }

    [Fact]
    public async Task 仅开启多模态引用时应产出裁剪图且不开启视觉会话()
    {
        var port = new FakeRegionDescriber();
        var describer = Build(port);

        var result = await describer.DescribeAsync(Layout(), [], Page(),
            Enabled with { RegionDescriptionEnabled = false, MediaRefsEnabled = true },
            new PdfPageTally(), default);

        Assert.Empty(result.Descriptions);
        Assert.Single(result.Media);
        Assert.Equal(0, port.OpenSessionCalls);
    }

    [Fact]
    public async Task 无可用描述器时返回空且不记降级原因()
    {
        var port = new FakeRegionDescriber { HasSession = false };
        var describer = Build(port);
        var tally = new PdfPageTally();

        var result = await describer.DescribeAsync(Layout(), [], Page(), Enabled, tally, default);

        Assert.Empty(result.Descriptions);
        Assert.Empty(result.Media);
        Assert.Equal(1, port.OpenSessionCalls);
        Assert.Empty(tally.Reasons);
    }

    [Fact]
    public async Task 无几何信息时提前返回()
    {
        var port = new FakeRegionDescriber();
        var describer = Build(port);
        var tally = new PdfPageTally();
        var image = new DocumentPageImage(1, "image/png", PngBytes(), 0, 0, 0, 0);

        var result = await describer.DescribeAsync(Layout(), [], image, Enabled, tally, default);

        Assert.Empty(result.Descriptions);
        Assert.Empty(result.Media);
        Assert.Equal(0, port.OpenSessionCalls);
        Assert.Empty(tally.Reasons);
    }

    [Fact]
    public async Task 成功描述后计入已描述区域数并释放会话()
    {
        var port = new FakeRegionDescriber { Handler = (_, _) => Task.FromResult<string?>("  一张流程图  ") };
        var describer = Build(port);
        var tally = new PdfPageTally();
        var region = Layout().Regions[0];

        var result = await describer.DescribeAsync(Layout(), [], Page(), Enabled, tally, default);

        Assert.Equal("一张流程图", result.Descriptions[region]);
        Assert.Equal(1, tally.DescribedRegionCount);
        Assert.Equal(1, port.SessionDisposeCalls);
        Assert.Equal(["vision"], port.Models);
        Assert.Equal(["figure"], port.Hints);
    }

    [Fact]
    public async Task 描述异常记降级原因且不抛出()
    {
        var port = new FakeRegionDescriber
        {
            Handler = (_, _) => Task.FromException<string?>(new InvalidOperationException("模型超时")),
        };
        var describer = Build(port);
        var tally = new PdfPageTally();

        var result = await describer.DescribeAsync(Layout(), [], Page(),
            Enabled with { MediaRefsEnabled = true }, tally, default);

        Assert.Empty(result.Descriptions);
        // 图形区域裁剪图在调用描述端口之前已落库，描述失败不影响媒体引用
        Assert.Single(result.Media);
        Assert.Contains("region-describe-failed", tally.Reasons);
        Assert.Equal(0, tally.DescribedRegionCount);
    }

    [Fact]
    public async Task 达到区域数量上限后停止并记原因()
    {
        var port = new FakeRegionDescriber { Handler = (_, _) => Task.FromResult<string?>("描述") };
        var describer = Build(port);
        var tally = new PdfPageTally();
        var layout = new DocumentLayoutPage(1,
        [
            new DocumentLayoutRegion(DocumentRegionKind.Figure, "figure", 0.9, 0, 0, 30, 30),
            new DocumentLayoutRegion(DocumentRegionKind.Figure, "figure", 0.9, 40, 40, 80, 80),
        ]);

        var result = await describer.DescribeAsync(layout, [], Page(), Enabled with { RegionDescribeMaxCount = 1 },
            tally, default);

        Assert.Single(result.Descriptions);
        Assert.Contains("region-describe-count-limit", tally.Reasons);
        Assert.Single(port.Models);
    }

    [Fact]
    public async Task 图片无法解码时记原因且不调用模型()
    {
        var port = new FakeRegionDescriber();
        var describer = Build(port);
        var tally = new PdfPageTally();
        var image = new DocumentPageImage(1, "image/png", [1, 2, 3], 100, 100, 100, 100);

        var result = await describer.DescribeAsync(Layout(), [], image, Enabled, tally, default);

        Assert.Empty(result.Descriptions);
        Assert.Empty(result.Media);
        Assert.Contains("region-describe-decode-failed", tally.Reasons);
        Assert.Empty(port.Models);
    }

    private static PdfRegionSemanticDescriber Build(IPdfRegionDescriber port)
        => new(port, NullLogger<PdfRegionSemanticDescriber>.Instance);

    private static DocumentLayoutPage Layout()
        => new(1, [new DocumentLayoutRegion(DocumentRegionKind.Figure, "figure", 0.9, 0, 0, 50, 50)]);

    private static DocumentPageImage Page()
    {
        var bytes = PngBytes();
        return new DocumentPageImage(1, "image/png", bytes, 100, 100, 100, 100);
    }

    private static byte[] PngBytes()
    {
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
