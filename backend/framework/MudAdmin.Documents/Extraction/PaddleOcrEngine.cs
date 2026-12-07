using System.Collections.Concurrent;

using SkiaSharp;

using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.ModelProvider;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 文档 OCR（SimdPaddleOCR 纯托管推理 + 内置中文模型）。
/// <para>
/// 懒加载：仅在首次遇到图片 / 扫描件 PDF 时构建 <see cref="PaddleOcrAll"/>，避免拖慢宿主启动。
/// 模型加载或推理失败一律返回 null（调用方降级为“无法提取文本”），绝不抛出中断抽取主流程。
/// </para>
/// <para>
/// <b>可取消</b>：推理非线程安全，用 <see cref="SemaphoreSlim"/> 串行化；等待信号量与推理前后均检查
/// 取消令牌，超时/用户中止时不会继续占用线程池线程（docs/PRD/PRD-AI文档工具能力完善-v1.0.md F3）。
/// 推理本身是同步 P/Invoke 调用，无法中途抢占，因此“取消”边界为“排队期 + 推理前后”。
/// </para>
/// </summary>
internal sealed class PaddleOcrEngine : IDisposable
{
    private static readonly Lazy<PaddleOcrEngine> InstanceFactory = new(() => new PaddleOcrEngine(),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly Lazy<PaddleOcrAll?> _all;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public static PaddleOcrEngine Instance => InstanceFactory.Value;

    /// <summary>
    /// OCR 引擎是否可用（模型是否加载成功）。模型缺失/加载失败时为 false，
    /// 调用方据此<b>完全不尝试 OCR</b>，避免为必然失败的工作付渲染与排队成本。
    /// </summary>
    public bool IsAvailable => _all.Value is not null;

    private PaddleOcrEngine()
    {
        _all = new Lazy<PaddleOcrAll?>(CreateEngine, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>解码图片并 OCR，返回识别文本；失败返回 null；取消时抛 <see cref="OperationCanceledException"/>。</summary>
    public async Task<string?> RecognizeImageBytesAsync(byte[] imageBytes, CancellationToken ct = default)
    {
        var all = _all.Value;
        if (all is null || imageBytes.Length == 0)
        {
            return null;
        }
        try
        {
            ct.ThrowIfCancellationRequested();
            using var decoded = SKBitmap.Decode(imageBytes);
            return decoded is null ? null : await RecognizeBitmapAsync(all, decoded, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> RecognizeBitmapAsync(PaddleOcrAll all, SKBitmap decoded, CancellationToken ct)
    {
        SKBitmap? converted = null;
        var target = decoded;
        if (decoded.ColorType != SKColorType.Bgra8888)
        {
            converted = new SKBitmap(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(converted))
            {
                canvas.DrawBitmap(decoded, 0, 0);
            }
            target = converted;
        }
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                var pixels = target.GetPixelSpan();
                var result = all.Run(pixels, target.Width, target.Height, target.RowBytes, ImagePixelFormat.Bgra32);
                ct.ThrowIfCancellationRequested();
                return result.Text;
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            converted?.Dispose();
        }
    }

    private static PaddleOcrAll? CreateEngine()
    {
        try
        {
            var bundle = ChineseV6SmallModels.Default;
            var detector = ReadAll(bundle.Detection);
            var recognizer = ReadAll(bundle.Recognition);
            var dictionary = ReadAll(bundle.Dictionary);
            ReadOnlyMemory<byte>? classifier = bundle.Classification is null ? null : ReadAll(bundle.Classification);
            var modelSet = PaddleOcrModelSet.Load(detector, classifier, recognizer, dictionary);
            return new PaddleOcrAll(modelSet, new PaddleOcrOptions());
        }
        catch
        {
            return null;
        }
    }

    private static byte[] ReadAll(IPaddleOcrModelProvider provider)
    {
        using var stream = provider.OpenRead();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public void Dispose()
    {
        if (_all.IsValueCreated)
        {
            _all.Value?.Dispose();
        }
        _gate.Dispose();
    }
}
