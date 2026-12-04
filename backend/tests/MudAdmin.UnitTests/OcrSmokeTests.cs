using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests;

/// <summary>
/// OCR 运行时冒烟（默认跳过）：设置 <c>MUDADMIN_OCR_IMAGE</c> 指向一张含文字的图片后运行，
/// 验证 SimdPaddleOCR 模型加载 + 推理链路（经 DocumentTextExtractor 图片分支）可用。
/// </summary>
public sealed class OcrSmokeTests
{
    [Fact]
    public async Task 图片OCR应识别出非空文本()
    {
        var path = Environment.GetEnvironmentVariable("MUDADMIN_OCR_IMAGE");
        if (string.IsNullOrEmpty(path))
        {
            return; // 未提供图片，跳过
        }
        Assert.True(File.Exists(path), $"OCR 图片不存在：{path}");

        var bytes = await File.ReadAllBytesAsync(path);
        var extractor = new DocumentTextExtractor(Options.Create(new AiOptions()));

        var result = await extractor.ExtractAsync(bytes.AsMemory(), Path.GetFileName(path),
            new DocumentExtractionLimits(100_000, 10));

        Console.WriteLine($"OCR_RESULT=[{result.Text}] error=[{result.Error}]");
        Assert.True(result.Success, result.Error);
        Assert.False(string.IsNullOrWhiteSpace(result.Text));
    }
}
