using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.TestDoubles;

/// <summary>
/// OCR 引擎桩：默认不可用（不加载模型、不产生推理开销），用例可按需开启并注入识别结果，
/// 用于验证引擎降级、预算与失败分类（PRD-17 FR-OCR-4）。
/// <para>文本与印章共用同一 <see cref="Handler"/> 语义：印章用例只需断言“不入正文”。</para>
/// </summary>
internal sealed class FakeOcrEngine : IDocumentOcrEngine
{
    /// <summary>默认按“没有文字”返回，不代表引擎异常。</summary>
    public Func<byte[], OcrRecognitionResult> Handler { get; set; }
        = _ => new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound);

    /// <summary>印章识别结果：默认无印章文字。</summary>
    public Func<byte[], OcrRecognitionResult> SealHandler { get; set; }
        = _ => new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound);

    public int Calls { get; private set; }

    public int SealCalls { get; private set; }

    public bool IsAvailable { get; set; }

    public string? UnavailableReason => IsAvailable ? null : "测试桩：引擎不可用";

    public Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes,
        CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return Task.FromResult(new OcrRecognitionResult(null, DocumentOcrFailureKind.EngineUnavailable));
        }
        Calls++;
        return Task.FromResult(Handler(imageBytes.ToArray()));
    }

    public Task<OcrRecognitionResult> RecognizeSealAsync(ReadOnlyMemory<byte> imageBytes,
        CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return Task.FromResult(new OcrRecognitionResult(null, DocumentOcrFailureKind.EngineUnavailable));
        }
        SealCalls++;
        return Task.FromResult(SealHandler(imageBytes.ToArray()));
    }
}
