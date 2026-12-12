using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

/// <summary>
/// OCR 引擎桩：默认不可用（不加载模型、不产生推理开销），用例可按需开启并注入识别结果，
/// 用于验证引擎降级、预算与失败分类（PRD-17 FR-OCR-4）。
/// <para>文本与印章共用同一 <see cref="Handler"/> 语义：印章用例只需断言“不入正文”。</para>
/// <para><see cref="AsyncHandler"/> 供并发/取消用例使用（可 await，观测并发峰值）；<see cref="MaxConcurrency"/>
/// 记录识别调用中的最大同时在场数。</para>
/// </summary>
internal sealed class FakeOcrEngine : IDocumentOcrEngine
{
    /// <summary>默认按“没有文字”返回，不代表引擎异常。</summary>
    public Func<byte[], OcrRecognitionResult> Handler { get; set; }
        = _ => new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound);

    /// <summary>
    /// 异步识别钩子（并发/超时用例）：优先于 <see cref="Handler"/>；
    /// 传入图像字节与页级取消令牌，可等待真实时间以制造并发重叠或响应超时。
    /// </summary>
    public Func<byte[], CancellationToken, Task<OcrRecognitionResult>>? AsyncHandler { get; set; }

    /// <summary>印章识别结果：默认无印章文字。</summary>
    public Func<byte[], OcrRecognitionResult> SealHandler { get; set; }
        = _ => new OcrRecognitionResult(null, DocumentOcrFailureKind.NoTextFound);

    private int _calls;

    private int _sealCalls;

    private int _concurrency;

    private int _maxConcurrency;

    /// <summary>识别次数（并发安全：多 worker 会同时递增）。</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>印章识别次数（并发安全）。</summary>
    public int SealCalls => Volatile.Read(ref _sealCalls);

    /// <summary>识别调用中的并发峰值（并发安全）。</summary>
    public int MaxConcurrency => Volatile.Read(ref _maxConcurrency);

    public bool IsAvailable { get; set; }

    public string? UnavailableReason => IsAvailable ? null : "测试桩：引擎不可用";

    public async Task<OcrRecognitionResult> RecognizeAsync(ReadOnlyMemory<byte> imageBytes,
        CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return new OcrRecognitionResult(null, DocumentOcrFailureKind.EngineUnavailable);
        }
        Interlocked.Increment(ref _calls);
        UpdateMaxConcurrency(Interlocked.Increment(ref _concurrency));
        try
        {
            if (AsyncHandler is not null)
            {
                return await AsyncHandler(imageBytes.ToArray(), ct).ConfigureAwait(false);
            }
            var result = Handler(imageBytes.ToArray());
            // 与真实引擎一致：推理返回后仍响应取消，避免已超时的页继续走后续阶段
            ct.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _concurrency);
        }
    }

    public Task<OcrRecognitionResult> RecognizeSealAsync(ReadOnlyMemory<byte> imageBytes,
        CancellationToken ct = default)
    {
        if (!IsAvailable)
        {
            return Task.FromResult(new OcrRecognitionResult(null, DocumentOcrFailureKind.EngineUnavailable));
        }
        Interlocked.Increment(ref _sealCalls);
        return Task.FromResult(SealHandler(imageBytes.ToArray()));
    }

    private void UpdateMaxConcurrency(int current)
    {
        while (true)
        {
            var max = Volatile.Read(ref _maxConcurrency);
            if (current <= max || Interlocked.CompareExchange(ref _maxConcurrency, current, max) == max)
            {
                return;
            }
        }
    }
}
