using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// OCR 运行时冒烟（默认跳过）：设置 <c>MUDADMIN_OCR_IMAGE</c> 指向一张含文字的图片后运行，
/// 验证 SimdPaddleOCR 模型加载 + 推理链路（经 DocumentTextExtractor 图片分支）可用。
/// 未配置环境变量时用 <see cref="Skip"/> 显式跳过并计入报告，禁止 return 冒充通过。
/// </summary>
public sealed class OcrSmokeTests
{
    [SkippableFact]
    public async Task 图片OCR应识别出非空文本()
    {
        var path = Environment.GetEnvironmentVariable("MUDADMIN_OCR_IMAGE");
        Skip.If(string.IsNullOrEmpty(path), "未提供 MUDADMIN_OCR_IMAGE 图片，跳过 OCR 运行时冒烟");

        Assert.True(File.Exists(path), $"OCR 图片不存在：{path}");

        var bytes = await File.ReadAllBytesAsync(path);
        var options = Options.Create(new AiOptions());
        var extractor = new DocumentTextExtractor(options, new NoopDocumentPageRenderer(), new NoopPageNormalizer(),
            new NoopDocumentLayoutAnalyzer(), new PaddleOcrEngine(options, NullLogger<PaddleOcrEngine>.Instance),
            NullLogger<DocumentTextExtractor>.Instance);

        var result = await extractor.ExtractAsync(bytes.AsMemory(), Path.GetFileName(path),
            new DocumentExtractionLimits(100_000, 10));

        Console.WriteLine($"OCR_RESULT=[{result.Text}] error=[{result.Error}]");
        Assert.True(result.Success, result.Error);
        Assert.False(string.IsNullOrWhiteSpace(result.Text));
    }
}
