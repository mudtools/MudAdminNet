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
/// 推理非线程安全，用锁串行化。
/// </para>
/// </summary>
internal sealed class PaddleOcrEngine : IDisposable
{
    private static readonly Lazy<PaddleOcrEngine> InstanceFactory = new(() => new PaddleOcrEngine(),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly Lazy<PaddleOcrAll?> _all;
    private readonly object _gate = new();

    public static PaddleOcrEngine Instance => InstanceFactory.Value;

    private PaddleOcrEngine()
    {
        _all = new Lazy<PaddleOcrAll?>(CreateEngine, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>解码图片并 OCR，返回识别文本；失败返回 null。</summary>
    public string? RecognizeImageBytes(byte[] imageBytes)
    {
        var all = _all.Value;
        if (all is null || imageBytes.Length == 0)
        {
            return null;
        }
        try
        {
            using var decoded = SKBitmap.Decode(imageBytes);
            return decoded is null ? null : RecognizeBitmap(all, decoded);
        }
        catch
        {
            return null;
        }
    }

    private string? RecognizeBitmap(PaddleOcrAll all, SKBitmap decoded)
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
            lock (_gate)
            {
                var pixels = target.GetPixelSpan();
                var result = all.Run(pixels, target.Width, target.Height, target.RowBytes, ImagePixelFormat.Bgra32);
                return result.Text;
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
    }
}
